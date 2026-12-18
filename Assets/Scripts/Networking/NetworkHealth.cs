using System;
using Unity.Netcode;
using UnityEngine;

// 서버의 현재·최대 체력을 하나의 스냅샷으로 전체 복제본에 동기화
// 스폰 전·오프라인 체력 계산은 기존 체력 컴포넌트 담당
public sealed class NetworkHealth : NetworkBehaviour
{
    // 현재·최대 체력의 일관된 전송 단위
    private struct HealthSnapshot : INetworkSerializable, IEquatable<HealthSnapshot>
    {
        // 서버에서 확정된 현재 체력·최대 체력
        public int CurrentHealth;
        public int MaxHealth;

        // 스냅샷 기준 사망 여부
        public bool IsDead => CurrentHealth <= 0;

        // 최대 체력 음수 제거 및 현재 체력 범위 제한
        public HealthSnapshot(int currentHealth, int maxHealth)
        {
            MaxHealth = Mathf.Max(0, maxHealth);
            CurrentHealth = Mathf.Clamp(currentHealth, 0, MaxHealth);
        }

        // 현재·최대 체력의 고정 순서 직렬화
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref CurrentHealth);
            serializer.SerializeValue(ref MaxHealth);
        }

        // 두 체력 값 비교를 통한 변경 감지
        public bool Equals(HealthSnapshot other)
        {
            return CurrentHealth == other.CurrentHealth && MaxHealth == other.MaxHealth;
        }

        // 박싱된 스냅샷의 타입·값 동등성 비교
        public override bool Equals(object obj)
        {
            return obj is HealthSnapshot other && Equals(other);
        }

        // 현재·최대 체력 조합 해시
        public override int GetHashCode()
        {
            return unchecked((CurrentHealth * 397) ^ MaxHealth);
        }
    }

    // 전체 읽기·서버 쓰기 전용 체력 복제 상태
    private readonly NetworkVariable<HealthSnapshot> healthSnapshot = new NetworkVariable<HealthSnapshot>(
        default,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private LivingEntity health;

    // 최초 체력 동기화 · 서버 발행과 복제본 구독 분리
    public override void OnNetworkSpawn()
    {
        health = GetComponent<LivingEntity>();
        if (health == null) return;

        if (IsServer)
        {
            health.OnHealthChanged += PublishHealthSnapshot;
            PublishHealthSnapshot(health.CurrentHealth, health.MaxHealth);
        }
        else
        {
            healthSnapshot.OnValueChanged += HandleHealthSnapshotChanged;
            var snapshot = healthSnapshot.Value;
            health.ApplyReplicatedHealth(snapshot.CurrentHealth, snapshot.MaxHealth);
        }
    }

    // 재스폰 시 체력 이벤트 중복 구독 방지
    public override void OnNetworkDespawn()
    {
        healthSnapshot.OnValueChanged -= HandleHealthSnapshotChanged;
        if (health != null) health.OnHealthChanged -= PublishHealthSnapshot;
        health = null;
    }

    private void PublishHealthSnapshot(int currentHealth, int maxHealth)
    {
        if (IsSpawned && IsServer)
            healthSnapshot.Value = new HealthSnapshot(currentHealth, maxHealth);
    }

    private void HandleHealthSnapshotChanged(HealthSnapshot previous, HealthSnapshot current)
    {
        health.ApplyReplicatedHealth(current.CurrentHealth, current.MaxHealth);
    }
}
