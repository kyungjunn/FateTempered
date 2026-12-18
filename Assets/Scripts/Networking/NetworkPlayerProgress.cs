using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// 서버 권한 플레이어 성장 상태 복제
public sealed class NetworkPlayerProgress : NetworkBehaviour
{
    // 레벨·경험치 전송 묶음
    private struct ProgressSnapshot : INetworkSerializable, IEquatable<ProgressSnapshot>
    {
        // 현재 레벨·누적 경험치·다음 레벨 요구량
        public int Level;
        public int CurrentExp;
        public int RequiredExp;

        // 성장 상태 직렬화
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Level);
            serializer.SerializeValue(ref CurrentExp);
            serializer.SerializeValue(ref RequiredExp);
        }

        // 복제 변경 감지용 값 비교
        public bool Equals(ProgressSnapshot other)
        {
            return Level == other.Level && CurrentExp == other.CurrentExp && RequiredExp == other.RequiredExp;
        }

        // 객체 형식 성장 상태 비교
        public override bool Equals(object obj) => obj is ProgressSnapshot other && Equals(other);

        // 성장 상태 해시
        public override int GetHashCode() => unchecked((Level * 397) ^ (CurrentExp * 31) ^ RequiredExp);
    }

    // 서버 쓰기·전체 읽기 성장 원본
    private readonly NetworkVariable<ProgressSnapshot> snapshot = new NetworkVariable<ProgressSnapshot>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // 로컬 성장 시스템 연결
    private PlayerLevelSystem levelSystem;

    // 팀에 현재 카드를 복제한다. 선택권 소비는 소유자 요청으로만 처리한다.
    private struct Offer : INetworkSerializeByMemcpy, IEquatable<Offer>
    {
        public Vector3Int Slots;
        public int Ticket;
        public int Revision;
        public bool Equals(Offer other) => Slots == other.Slots && Ticket == other.Ticket && Revision == other.Revision;
    }

    private readonly NetworkVariable<Offer> offer = new();
    private PlayerAugments augments;
    private AugmentSO[] catalog;
    private PlayerStats stats;
    private PlayerHealth health;
    private NetworkGrowthHUD hud;

    private void PublishOffer()
    {
        var state = levelSystem.Choices;
        Vector3Int slots = new(-1, -1, -1);
        for (int i = 0; i < state.Options.Count; i++)
            slots[i] = Array.IndexOf(catalog, state.Options[i]);
        offer.Value = new Offer { Slots = slots, Ticket = state.Ticket, Revision = offer.Value.Revision + 1 };
        NetworkGameSession.Instance?.RefreshAugmentPause();
    }

    internal List<AugmentSO> DrawChoicesForOwner()
    {
        var pool = new List<AugmentSO>();
        foreach (var card in catalog)
            if (card.IsAvailableFor(gameObject) && !(card is SkillAugmentSO skill && augments.IsAtMaxStacks(skill))) pool.Add(card);
        return AugmentDraw.Fill(pool, new List<AugmentSO>(), 3, UnityEngine.Random.Range);
    }

    public AugmentSO GetChoice(int slot)
    {
        if (!IsSpawned || offer.Value.Ticket == 0 || slot < 0 || slot >= 3) return null;
        int id = offer.Value.Slots[slot];
        return id >= 0 && id < catalog.Length ? catalog[id] : null;
    }

    private bool HasLivingOffer => IsSpawned && offer.Value.Ticket != 0 &&
        health != null && !health.IsDead;

    internal bool HasLivingServerOffer => IsServer && HasLivingOffer;

    internal bool CanChoose => IsOwner && NetworkGameSession.IsCombatRunning && HasLivingOffer;

    internal int AvailableOfferRevision => HasLivingOffer ? offer.Value.Revision : 0;

    public void SelectChoice(int slot) => TrySelectChoice(offer.Value.Revision, slot);

    // 선택권과 후보 카드 일치 여부 확인
    internal bool TrySelectChoice(int revision, int slot)
    {
        var current = offer.Value;
        if (!CanChoose || revision != current.Revision ||
            (GetChoice(slot) == null && (slot != 0 || current.Slots.x >= 0))) return false;
        SelectChoiceRpc(current.Ticket, revision, slot);
        return true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void SelectChoiceRpc(int expectedTicket, int revision, int slot, RpcParams rpc = default)
    {
        if (rpc.Receive.SenderClientId != OwnerClientId || !NetworkGameSession.IsCombatRunning ||
            health.IsDead || expectedTicket == 0 || expectedTicket != offer.Value.Ticket ||
            revision != offer.Value.Revision || slot < 0 || slot >= 3) return;
        int id = offer.Value.Slots[slot];
        if (slot == 0 && id < 0 && levelSystem.Choices.Options.Count == 0)
        {
            levelSystem.Choices.Consume(expectedTicket);
            return;
        }
        if (id < 0 || id >= catalog.Length) return;
        AugmentSO selected = catalog[id];
        var choices = levelSystem.Choices;
        bool applied = choices.TryApply(expectedTicket, selected, () =>
        {
            if (selected is SkillAugmentSO skill)
            {
                if (!ApplySkillCard(skill)) return false;
                SyncSkillCardRpc(id);
                return true;
            }
            var card = (StatAugmentSO)selected;
            float total = stats.GetAugmentBonus(card.type) + card.value;
            stats.SetNetworkAugmentBonus(card.type, total);
            SyncBonusRpc(card.type, total);
            return true;
        });
        if (!applied && choices.Ticket == expectedTicket && choices.Options.Contains(selected))
        {
            var remaining = new List<AugmentSO>(choices.Options);
            remaining.Remove(selected);
            choices.Refresh(expectedTicket, remaining);
            PublishOffer();
        }
    }

    [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
    private void SyncBonusRpc(AugmentType type, float total) => stats.SetNetworkAugmentBonus(type, total);

    private bool ApplySkillCard(SkillAugmentSO card)
    {
        var result = augments.AcquireSkillCard(card);
        return result == SkillAcquireStatus.Instantiated || result == SkillAcquireStatus.Stacked;
    }

    [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
    private void SyncSkillCardRpc(int id) => ApplySkillCard((SkillAugmentSO)catalog[id]);

    // 필수 구성 검증·서버 발행 또는 클라이언트 구독
    public override void OnNetworkSpawn()
    {
        augments = GetComponent<PlayerAugments>();
        catalog = Array.FindAll(Resources.LoadAll<AugmentSO>("Augments/Data"), card => card is StatAugmentSO ||
            card is SkillAugmentSO);
        Array.Sort(catalog, (a, b) => string.CompareOrdinal(a.name, b.name));
        stats = GetComponent<PlayerStats>();
        health = GetComponent<PlayerHealth>();
        levelSystem = GetComponent<PlayerLevelSystem>();
        if (levelSystem == null)
        {
            Debug.LogError("NetworkPlayerProgress requires PlayerLevelSystem.", this);
            return;
        }

        if (IsOwner) hud = gameObject.AddComponent<NetworkGrowthHUD>();
        if (IsServer)
        {
            levelSystem.Choices.Changed += PublishOffer;
            levelSystem.onExpChanged += Publish;
            Publish();
            return;
        }

        snapshot.OnValueChanged += HandleChanged;
        Apply(snapshot.Value);
    }

    // 성장 이벤트·복제 구독 해제
    public override void OnNetworkDespawn()
    {
        if (levelSystem != null)
        {
            levelSystem.onExpChanged -= Publish;
            levelSystem.Choices.Changed -= PublishOffer;
        }
        if (hud != null) Destroy(hud);
        snapshot.OnValueChanged -= HandleChanged;
        levelSystem = null;
    }

    // 스폰된 서버의 성장 상태 발행
    private void Publish()
    {
        if (!IsSpawned || !IsServer || levelSystem == null) return;
        snapshot.Value = new ProgressSnapshot
        {
            Level = levelSystem.level,
            CurrentExp = levelSystem.currentExp,
            RequiredExp = levelSystem.requiredExp
        };
    }

    // 수신 성장 상태 반영 진입점
    private void HandleChanged(ProgressSnapshot previous, ProgressSnapshot current)
    {
        Apply(current);
    }

    // 미초기화 레벨 제외·클라이언트 성장 복제 반영
    private void Apply(ProgressSnapshot value)
    {
        if (levelSystem == null || value.Level <= 0) return;
        levelSystem.ApplyReplicated(value.Level, value.CurrentExp, value.RequiredExp);
    }
}
