using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using Random = UnityEngine.Random;

// 한 경기의 서버 전용 팀 퀘스트. 소유 클라이언트는 복제된 상태만 읽는다.
internal sealed class NetworkTeamQuest : IDisposable
{
    private readonly NetworkLobbyState lobby;
    private readonly IReadOnlyDictionary<ulong, NetworkObject> players;
    private readonly Scene map;
    private readonly int killGoal, experience;
    private readonly float duration;
    private readonly List<PlayerDamageDealer> dealers = new(2);
    private TeamQuestRun run;
    private NetworkLobbyState.TeamQuestSnapshot quest;
    private float cooldown;

    internal NetworkTeamQuest(NetworkLobbyState lobby, IReadOnlyDictionary<ulong, NetworkObject> players,
        Scene map, int goal, int experience, float duration)
    {
        this.lobby = lobby;
        this.players = players;
        this.map = map;
        killGoal = Mathf.Max(1, goal);
        this.experience = Mathf.Max(1, experience);
        this.duration = Mathf.Max(1f, duration);
        foreach (var player in players.Values)
        {
            var dealer = player.GetComponent<PlayerDamageDealer>();
            dealer.OnTargetDamaged += RecordDamage;
            dealers.Add(dealer);
        }
        EnemyHealth.OnEnemyKilled += RecordKill;
        Draw();
    }

    public void Dispose()
    {
        EnemyHealth.OnEnemyKilled -= RecordKill;
        foreach (var dealer in dealers)
            if (dealer != null) dealer.OnTargetDamaged -= RecordDamage;
        if (lobby != null) lobby.PublishTeamQuest(default);
    }

    // 직전 목표를 제외하고 추첨한다. 혼자 남은 경우 협공 목표를 발급하지 않는다.
    private void Draw()
    {
        int count = players.Count >= 2 ? 3 : 2;
        int previous = (int)quest.Objective;
        bool exclude = quest.Round > 0 && previous < count;
        int index = Random.Range(0, exclude ? count - 1 : count);
        if (exclude && index >= previous) index++;
        var objective = (TeamQuestObjective)index;
        int goal = objective switch
        {
            TeamQuestObjective.Damage => killGoal * 25,
            TeamQuestObjective.SharedKills => Mathf.Max(1, killGoal / 3),
            _ => killGoal
        };

        bool injured = false, hasStats = false, hasSkills = false;
        foreach (var player in players.Values)
        {
            if (player == null || !player.IsSpawned) continue;
            var hp = player.GetComponent<PlayerHealth>();
            injured |= !hp.IsDead && hp.CurrentHealth < hp.MaxHealth;
            hasStats |= player.GetComponent<PlayerStats>().GetAugmentedStatTypes().Count > 0;
            hasSkills |= player.GetComponent<PlayerAugments>().OwnedSkills.Count > 0;
        }
        var reward = (TeamQuestReward)Random.Range(0, 3);
        if (reward == TeamQuestReward.Heal && !injured) reward = TeamQuestReward.Experience;
        // 팀 보유 증강 우선 · 두 종류 모두 있거나 없으면 무작위
        bool loseSkill = hasStats == hasSkills ? Random.value < 0.5f : hasSkills;
        Begin(objective, goal, reward, loseSkill ? TeamQuestPenalty.Skill : TeamQuestPenalty.Stat, duration);
    }

    internal void Begin(TeamQuestObjective objective, int goal, TeamQuestReward reward,
        TeamQuestPenalty penalty, float seconds, float cooldownSeconds = 30f)
    {
        if (!lobby.IsServer || lobby.Snapshot.Phase != NetworkLobbyPhase.Running) return;
        cooldown = Mathf.Max(1f, cooldownSeconds);
        seconds = Mathf.Max(1f, seconds);
        run = new TeamQuestRun(goal, lobby.CombatTime + seconds);
        quest = new NetworkLobbyState.TeamQuestSnapshot
        {
            Round = quest.Round + 1, Objective = objective, Goal = run.Goal, Deadline = run.Deadline, PhaseDuration = seconds,
            Reward = reward, Penalty = penalty,
            RewardAmount = reward == TeamQuestReward.Experience ? experience : reward == TeamQuestReward.Heal ? 20 : 1
        };
        lobby.PublishTeamQuest(quest);
    }

    internal void Tick()
    {
        if (!NetworkGameSession.IsCombatRunning || lobby.IsAugmentPaused) return;
        double now = lobby.CombatTime;
        if (run.Phase != TeamQuestPhase.Active)
        {
            if (now >= quest.NextAt) Draw();
            return;
        }
        // 협공 중 이탈 · 실패 처리 없이 목표 교체
        if (quest.Objective == TeamQuestObjective.SharedKills && players.Count < 2)
        {
            Draw();
            return;
        }
        if (run.Expire(now)) Resolve(now);
    }

    private void RecordDamage(EnemyHealth enemy, Vector3 position, int damage, PlayerDamageType source)
    {
        if (quest.Objective == TeamQuestObjective.Damage) Advance(enemy, damage);
    }

    private void RecordKill(EnemyHealth enemy)
    {
        if (quest.Objective == TeamQuestObjective.Damage) return;
        if (quest.Objective == TeamQuestObjective.SharedKills &&
            (players.Count < 2 || !enemy.TryGetComponent(out EnemyAggro aggro) ||
             aggro.Contributors.Count < 2)) return;
        Advance(enemy, 1);
    }

    private void Advance(EnemyHealth enemy, int amount)
    {
        if (run.Phase != TeamQuestPhase.Active || !NetworkGameSession.IsCombatRunning ||
            enemy == null || enemy.gameObject.scene != map || !enemy.TryGetComponent(out NetworkObject obj) ||
            !obj.IsSpawned || obj.NetworkManager != lobby.NetworkManager) return;
        double now = lobby.CombatTime;
        if (!run.Advance(amount, now)) return;
        quest.Progress = run.Progress;
        if (run.Phase == TeamQuestPhase.Succeeded) Resolve(now);
        else lobby.PublishTeamQuest(quest);
    }

    // 상태 확정 후 보상·손실을 적용해 경험치나 증강 이벤트가 재진입해도 한 번만 처리한다.
    private void Resolve(double now)
    {
        quest.Phase = run.Phase;
        quest.PhaseDuration = cooldown;
        quest.NextAt = now + cooldown;
        foreach (var player in players.Values)
        {
            if (player == null || !player.IsSpawned) continue;
            var effect = player.GetComponent<NetworkPlayerProgress>().ApplyQuestResult(quest);
            if (player.IsOwner) quest.HostEffect = effect;
            else quest.GuestEffect = effect;
        }
        lobby.PublishTeamQuest(quest);
    }
}
