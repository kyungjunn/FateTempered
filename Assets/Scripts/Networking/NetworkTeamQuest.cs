using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// 서버의 전투별 처치 집계 · 완료 시 남은 팀원 경험치 지급
internal sealed class NetworkTeamQuest : IDisposable
{
    private readonly NetworkLobbyState lobby;
    private readonly IReadOnlyDictionary<ulong, NetworkObject> players;
    private readonly Scene map;
    private readonly int experience;
    private readonly TeamQuestRun run;

    internal NetworkTeamQuest(NetworkLobbyState lobby, IReadOnlyDictionary<ulong, NetworkObject> players,
        Scene map, int goal, int experience, float duration)
    {
        this.lobby = lobby;
        this.players = players;
        this.map = map;
        this.experience = Mathf.Max(1, experience);
        run = new TeamQuestRun(goal, lobby.CombatTime + Mathf.Max(1f, duration));
        lobby.PublishTeamQuest(run, this.experience);
        EnemyHealth.OnEnemyKilled += RecordKill;
    }

    public void Dispose() => EnemyHealth.OnEnemyKilled -= RecordKill;

    // 현재 경기의 맵·세션 확인 → 목표 달성 시 팀 경험치 지급
    private void RecordKill(EnemyHealth enemy)
    {
        if (run.Completed || !NetworkGameSession.IsCombatRunning || enemy == null || enemy.gameObject.scene != map ||
            !enemy.TryGetComponent(out NetworkObject obj) || !obj.IsSpawned || obj.NetworkManager != lobby.NetworkManager)
            return;
        bool completed = run.RecordKill(lobby.CombatTime);
        lobby.PublishTeamQuest(run, experience);
        if (!completed) return;
        foreach (var player in players.Values)
            if (player != null && player.IsSpawned && player.TryGetComponent(out PlayerLevelSystem level))
                level.AddExp(experience);
    }
}
