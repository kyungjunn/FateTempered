#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.IO;
using UnityEngine;

// --lan-test-balance. 레벨이나 보스 체력 강제 변경 없이 실제 생성·피해·경험치 경로를 계측한다.
public sealed partial class LanRoomScenario
{
    private bool balanceTest;

    private IEnumerator MeasureBalance(bool network)
    {
        if (network)
        {
            Mark(report.role + "-balance", 1, "ready");
            yield return Wait(() => MarkExists(host ? "client-balance" : "host-balance", 1), "balance peers ready");
        }
        if (!network || host)
            yield return RunBalanceCombat(network);
        else
        {
            yield return Wait(() => FindFirstObjectByType<BossWeakPoint>() != null, "replicated balance boss", 300);
            yield return Wait(() => MarkExists("balance-boss-hp", 1), "authoritative boss HP");
            int hp = int.Parse(File.ReadAllText(Path.Combine(directory, "balance-boss-hp-1")));
            var replica = FindFirstObjectByType<BossWeakPoint>().GetComponent<EnemyHealth>();
            yield return Wait(() => replica != null && replica.MaxHealth == hp, "replicated boss max HP " + hp);
            yield return Wait(() => GameResult.HasResult || Session.State == NetworkGameSessionState.Browsing,
                "server result after boss fight", 160);
            Require(GameResult.HasResult, "Host must publish the result before leaving.");
        }

        yield return Wait(IsResultPanelVisible, "balance results visible");
        MatchResult result = GameResult.Data.Value;
        Require(result.Outcome == MatchOutcome.Victory && result.Players.Length == (network ? 2 : 1),
            "Victory with complete roster");
        VerifyResultPanel(network, host, result, network ? (host ? "TestHost" : "TestGuest") :
            LocalPlayerProfile.LoadDisplayName());
        yield return Screenshot(1, "balance-victory");
        string signature = MatchResultSignature(result);
        Mark(report.role + "-balance-result", 1, signature);
        if (network)
        {
            string peer = host ? "client" : "host";
            yield return Wait(() => MarkExists(peer + "-balance-result", 1), "peer victory");
            Require(File.ReadAllText(Path.Combine(directory, peer + "-balance-result-1")) == signature,
                "Balance result matches on both peers");
        }
        report.cycles++;
    }

    private IEnumerator RunBalanceCombat(bool network)
    {
        var players = FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None);
        Require(players.Length == (network ? 2 : 1), "Expected balance participants");
        if (network && !players[0].GetComponent<Unity.Netcode.NetworkObject>().IsOwner)
            (players[0], players[1]) = (players[1], players[0]);
        var dealers = Array.ConvertAll(players, p => p.GetComponent<PlayerDamageDealer>());
        var levels = Array.ConvertAll(players, p => p.GetComponent<PlayerLevelSystem>());
        Require(Array.TrueForAll(levels, level => level.level == 1 && level.currentExp == 0),
            "Fresh level 1 players without setup XP");
        var paid = new int[players.Length];
        var last = Array.ConvertAll(levels, l => l.level);
        var cost = Array.ConvertAll(levels, l => l.requiredExp);
        for (int j = 0; j < levels.Length; j++)
        {
            int index = j;
            levels[index].onLevelUp += () =>
            {
                paid[index] += cost[index];
                cost[index] = levels[index].requiredExp;
            };
        }
        int kills = 0, damage = 0, bossHp = 0, peak = 0, swings = 0;
        const float attackPeriod = 1.2f;
        float start = Time.time, next = attackPeriod, bossAt = -1, sample = 0;
        double deadline = Time.realtimeSinceStartupAsDouble + 300;
        UnityEngine.Random.InitState(1218);
        var rows = new System.Text.StringBuilder("seconds,event,alive,spawned,kills,level1,xp1,level2,xp2,incoming,bossHP\n");
        void Log(string kind)
        {
            int alive = SpawnManager.Instance.AliveEnemyCount;
            string line = FormattableString.Invariant(
                $"{Time.time-start:F2},{kind},{alive},{alive+kills},{kills},{levels[0].level},{paid[0]+levels[0].currentExp},{(network?levels[1].level:0)},{(network?paid[1]+levels[1].currentExp:0)},{damage},{bossHp}");
            rows.AppendLine(line);
            if (kind != "sample") Record("balance " + line);
        }

        Log("start");
        EnemyHealth boss = null;
        while (!GameResult.HasResult)
        {
            float elapsed = Time.time - start;
            Require(elapsed < 2000 && Time.realtimeSinceStartupAsDouble < deadline, "Balance run deadline");
            foreach (var player in players)
            {
                Require(!player.IsDead, "Damage exceeded healing window");
                damage += player.Heal(player.MaxHealth);
            }
            if (elapsed >= sample)
            {
                sample += 5;
                peak = Mathf.Max(peak, SpawnManager.Instance.AliveEnemyCount);
                Log("sample");
            }
            if (bossAt < 0 && FindFirstObjectByType<BossWeakPoint>() is BossWeakPoint weakPoint)
            {
                boss = weakPoint.GetComponent<EnemyHealth>();
                bossAt = elapsed;
                bossHp = boss.MaxHealth;
                if (network) Mark("balance-boss-hp", 1, bossHp.ToString());
                Require(levels[0].level >= 7 || (network && levels[1].level >= 7), "No early boss");
                Log("boss");
            }
            if (elapsed >= next && !SpawnManager.Instance.BossDefeated)
            {
                next += attackPeriod;
                var enemies = FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None);
                EnemyHealth first = null;
                for (int i = 0; i < players.Length; i++)
                {
                    if (SpawnManager.Instance.BossDefeated) break;
                    // 협동은 6초마다 집중 공격과 개별 공격을 교대한다.
                    bool together = i == 1 && (swings / 5) % 2 == 0;
                    EnemyHealth target = boss != null ? boss :
                        together && first != null && !first.IsDead ? first :
                        NearestEnemy(enemies, players[i].transform.position, together ? null : first);
                    if (target == null) continue;
                    if (i == 0) first = target;
                    // 위치에 따른 보스 후방 배율 없이 초당 피해 기준을 고정한다.
                    int hit = dealers[i].DealDamage(target, 10, PlayerDamageType.BasicAttack, target.transform.position);
                    Require(hit > 0, "Authority dealt a combat hit");
                    if (target.IsDead) kills++;
                    for (int j = 0; j < levels.Length; j++)
                    {
                        var level = levels[j];
                        if (level.level != last[j])
                        {
                            last[j] = level.level;
                            Log("level" + (j + 1));
                        }
                        // 빌드 차이를 배제하고 레벨업 선택권만 소비한다.
                        while (level.Choices.Ticket > 0)
                            Require(level.Choices.Consume(level.Choices.Ticket), "Spend test ticket");
                    }
                    if (target == boss && target.IsDead) Log("kill");
                }
                swings++;
            }
            if (!GameManager.Instance.IsPaused) Time.timeScale = 16f;
            yield return null;
        }
        Time.timeScale = 1;
        File.WriteAllText(Path.Combine(directory, report.role + "-balance.csv"), rows.ToString());
        Require(bossAt > 0 && SpawnManager.Instance.BossDefeated, "Observed actual boss kill");
        int resultKills = 0;
        foreach (var result in GameResult.Data.Value.Players) resultKills += result.Kills;
        Require(resultKills == kills, "Result includes every kill and the final boss");
        Record("balance sampled peak " + peak);
    }

    private static EnemyHealth NearestEnemy(EnemyHealth[] enemies, Vector3 position, EnemyHealth skip)
    {
        EnemyHealth best = null;
        float distance = float.MaxValue;
        foreach (var enemy in enemies)
        {
            if (enemy.IsDead || enemy == skip) continue;
            float d = (enemy.transform.position - position).sqrMagnitude;
            if (d >= distance) continue;
            distance = d;
            best = enemy;
        }
        return best != null ? best : skip != null && !skip.IsDead ? skip : null;
    }
}
#endif
