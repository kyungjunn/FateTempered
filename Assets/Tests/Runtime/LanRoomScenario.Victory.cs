#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;

public sealed partial class LanRoomScenario
{
    private const int FinishingHp = 10;

    // 일반 몬스터가 상한까지 차 있어도 해금 몬스터가 들어갈 자리를 확보한다.
    private static void UnlockTreeBoss(GameObject player)
    {
        Require(FindFirstObjectByType<BossWeakPoint>() == null, "No boss before unlocking.");
        var level = player.GetComponent<PlayerLevelSystem>();
        foreach (var enemy in FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None))
        {
            // 2·3·7레벨 해금 적 네 마리가 최소 생존 상한(6)에 함께 들어갈 수 있게 한다.
            if (SpawnManager.Instance.AliveEnemyCount <= 2) break;
            enemy.TakeDamage(enemy.CurrentHealth);
        }

        // 레벨 이벤트와 실제 스폰 경로를 사용하되 준비 중 발생한 카드 선택만 건너뛴다.
        for (int next = level.level + 1; next <= 7; next++)
        {
            level.AddExp(level.requiredExp - level.currentExp);
            Require(level.level == next, "Server XP advances one level.");
        }
        while (level.Choices.Ticket != 0)
            Require(level.Choices.Consume(level.Choices.Ticket), "Setup ticket consumed.");
        Require(!SpawnManager.Instance.BossDefeated && !GameResult.Data.HasValue,
            "Ordinary kills and level unlocks do not end a match.");
    }

    private IEnumerator VerifyBossKill(bool host, int cycle)
    {
        GameObject player = GameManager.Instance.CurrentPlayer;
        yield return Wait(() => !UIManager.Instance.loadingPanelUI.gameObject.activeInHierarchy,
            "loading screen closed before boss fight");
        if (host) UnlockTreeBoss(player);
        yield return Wait(() => FindFirstObjectByType<BossWeakPoint>() != null &&
            GameObject.Find("BossHealthHUD") != null && Time.timeScale == 1f, "level 7 boss and HUD");
        var boss = FindFirstObjectByType<BossWeakPoint>().GetComponent<EnemyHealth>();
        Require(boss.GetComponent<NetworkObject>().IsSpawned && boss.CurrentHealth > 1,
            "The real boss is network spawned.");
        var dealer = player.GetComponent<PlayerDamageDealer>();
        if (!host)
        {
            Require(dealer.DealDamage(boss, boss.CurrentHealth, PlayerDamageType.BasicAttack) == 0 && !boss.IsDead,
                "Client replica cannot declare victory.");
            Mark("client-boss-ready", cycle, "ready");
            yield return Wait(() => boss.CurrentHealth == FinishingHp && NetworkAuthority.CanProcessCombatInput &&
                Vector3.Distance(boss.transform.position, player.transform.position) < 3f,
                "boss in guest sword range with replicated HP");
            yield return Screenshot(cycle, "boss");
            player.GetComponent<MeleePlayerAttack>().TryAttack();
            Record("guest requested the finishing sword attack");
            yield break;
        }

        yield return Wait(() => MarkExists("client-boss-ready", cycle), "guest rejected local boss damage");
        var guest = Array.Find(FindObjectsByType<NetworkObject>(FindObjectsSortMode.None),
            candidate => candidate.IsSpawned && candidate.IsPlayerObject && !candidate.IsOwner);
        Require(guest != null, "Guest can contribute on the server.");

        // 고정된 검 사거리에서 소유 클라이언트의 평타 요청 → 서버 피격 판정까지 검증한다.
        boss.GetComponent<EnemyAI>().enabled = false;
        boss.GetComponent<UnityEngine.AI.NavMeshAgent>().enabled = false;
        boss.transform.SetPositionAndRotation(guest.transform.position + guest.transform.forward * 2.55f,
            Quaternion.LookRotation(-guest.transform.forward));
        // 변경된 성장 곡선에서도 처치 보상과 양쪽의 레벨업이 동시에 발생하도록 설정한다.
        foreach (var member in new[] { player, guest.gameObject })
        {
            var level = member.GetComponent<PlayerLevelSystem>();
            level.AddExp(level.requiredExp - level.currentExp - boss.ExpReward);
        }
        int openingDamage = boss.CurrentHealth - FinishingHp;
        Mark("boss-health", cycle, boss.CurrentHealth.ToString());
        Require(dealer.DealDamage(boss, openingDamage, PlayerDamageType.BasicAttack, boss.transform.position)
            == openingDamage && !boss.IsDead, "Host leaves the boss alive for the guest.");
        yield return Screenshot(cycle, "boss");
    }

    private static void VerifyVictoryCleanup(GameObject player)
    {
        Require(!GameManager.Instance.IsActiveSession && Time.timeScale == 1f &&
            !UIManager.Instance.augmentPanelUI.gameObject.activeInHierarchy && GameObject.Find("BossHealthHUD") == null,
            "Boss XP cannot leave the game paused or cover results with combat UI.");
        var health = player.GetComponent<PlayerHealth>();
        Require(!health.IsDead && health.ApplyDamage(health.MaxHealth * 10).actualDamage == 0,
            "Survivors cannot take pending damage after the result.");
    }

    private IEnumerator VerifyOfflineVictory(GameManager game, string playerName)
    {
        int session = game.SessionId;
        GameObject player = game.CurrentPlayer;
        UnlockTreeBoss(player);
        yield return Wait(() => FindFirstObjectByType<BossWeakPoint>() != null, "offline level 7 boss");
        var boss = FindFirstObjectByType<BossWeakPoint>().GetComponent<EnemyHealth>();
        int kills = player.GetComponent<PlayerRunStats>().Kills;
        int damage = player.GetComponent<PlayerDamageDealer>().DealDamage(boss, boss.CurrentHealth,
            PlayerDamageType.BasicAttack);
        Require(damage > 0 && boss.IsDead, "Offline player kills the real boss.");
        yield return Wait(IsResultPanelVisible, "offline victory panel");
        yield return null;
        MatchResult result = GameResult.Data.Value;
        Require(result.Outcome == MatchOutcome.Victory && result.Players.Length == 1 &&
            result.Players[0].Kills == kills + 1 && result.Players[0].DamageDealt == damage,
            "Offline victory includes final kill and damage.");
        VerifyVictoryCleanup(player);
        VerifyResultPanel(false, false, result, playerName);
        yield return Screenshot(6, "offline-victory");
        Click("RestartOfflineButton");
        yield return Wait(() => GameManager.Instance != null && GameManager.Instance.IsActiveSession &&
            GameManager.Instance.SessionId != session && GameManager.Instance.CurrentPlayer != null &&
            GameManager.Instance.CurrentPlayer.GetComponent<PlayerLevelSystem>().level == 1 &&
            !GameResult.Data.HasValue && !SpawnManager.Instance.BossDefeated && IsResultPanelHidden(),
            "offline victory restarts with fresh state", 100);
    }
}
#endif
