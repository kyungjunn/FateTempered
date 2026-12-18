#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Netcode;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AI;

// --lan-test-crowd 전용. 일반 LAN 회귀 검사와 별도로 실제 두 플레이어에서 실행한다.
public sealed partial class LanRoomScenario
{
    private bool crowdTest;
    private long receivedBytes;
    private readonly List<EnemyHealth> crowd = new(100);

    private void OnCrowdTraffic(NetworkEvent kind, ulong sender, ArraySegment<byte> data, float time)
    {
        if (kind == NetworkEvent.Data) receivedBytes += data.Count;
    }

    private void AddEnemies(int count, GameObject slime, GameObject bat, Vector3 center)
    {
        var manager = SpawnManager.Instance;
        for (int i = crowd.Count; i < count; i++)
        {
            // 근거리 60%, 중거리 20%, 원거리 20%. 모든 단계에서 동일한 순서로 추가한다.
            float radius = (i % 5) switch { 3 => 21f, 4 => 37f, _ => 6f + i % 4 };
            float angle = i * 2.3999632f;
            var point = center + radius * new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            Require(NavMesh.SamplePosition(point, out var hit, 5f, NavMesh.AllAreas), "Crowd spawn on NavMesh");
            var enemy = manager.SpawnEnemyAt(manager.transform, i % 5 == 0 ? bat : slime, hit.position);
            Require(enemy != null, "Server spawns a reinforcement.");
            crowd.Add(enemy.GetComponent<EnemyHealth>());
        }
    }

    private void ValidateCrowd(int count)
    {
        var enemies = FindObjectsByType<EnemyAI>(FindObjectsSortMode.None);
        Require(enemies.Length == count && PlayerCount() == 2, "Exact crowd and player counts");
        foreach (var enemy in enemies)
        {
            var agent = enemy.GetComponent<NavMeshAgent>();
            Require(enemy.enabled == host && agent.enabled == host && (!host || agent.isOnNavMesh) &&
                !enemy.GetComponent<EnemyHealth>().IsDead && enemy.GetComponent<NetworkObject>().IsSpawned,
                "Live replicated crowd with server navigation");
        }
    }

    private IEnumerator MeasureCrowd()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        var manager = Session.NetworkManager;
        var transport = manager.NetworkConfig.NetworkTransport;
        var players = FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None);
        Require(players.Length == 2, "Two live benchmark players");
        var center = (players[0].transform.position + players[1].transform.position) * .5f;
        GameObject slime = null, bat = null;
        if (host)
        {
            SpawnManager.Instance.enabled = false;
            foreach (var enemy in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
                enemy.GetComponent<NetworkObject>().Despawn(true);
            foreach (var entry in manager.NetworkConfig.Prefabs.Prefabs)
            {
                if (entry.Prefab == null) continue;
                if (entry.Prefab.name == "SlimeEnemy") slime = entry.Prefab;
                if (entry.Prefab.name == "BatEnemy") bat = entry.Prefab;
            }
            Require(slime != null && bat != null, "Registered slime and bat prefabs");
        }

        string output = Path.Combine(directory, report.role + "-crowd.csv");
        File.WriteAllText(output, "role,enemies,seconds,frames,fps,p95_ms,p99_ms,gc_bytes,gc_per_frame,gc_collections,rx_bytes,rx_bytes_sec,damage_taken\n");
        Record($"crowd {Screen.width}x{Screen.height} quality={QualitySettings.GetQualityLevel()} tick={manager.NetworkConfig.TickRate}");
        var frames = new double[16384];
        using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        Require(gc.Valid, "Unity GC allocation counter available");
        transport.OnTransportEvent += OnCrowdTraffic;
        try
        {
            foreach (int count in new[] { 30, 50, 100 })
            {
                if (host)
                {
                    UnityEngine.Random.InitState(1218 + count);
                    AddEnemies(count, slime, bat, center);
                }
                yield return Wait(() => EnemyCount() == count, $"replicated {count} enemies", 15);
                ValidateCrowd(count);
                Mark(report.role + "-loaded", count, "ok");
                yield return Wait(() => MarkExists(host ? "client-loaded" : "host-loaded", count), "peer crowd ready");
                double ready = Time.realtimeSinceStartupAsDouble + 3;
                while (Time.realtimeSinceStartupAsDouble < ready)
                {
                    if (host) foreach (var p in players) p.Heal(p.MaxHealth);
                    yield return null;
                }

                // 측정 루프에서 파일 접근, 로그, 배열 생성 및 씬 검색을 하지 않는다.
                int n = 0, damage = 0, hits = 0;
                long allocated = 0, bytesAtStart = receivedBytes;
                int collections = GC.CollectionCount(0);
                double start = Time.realtimeSinceStartupAsDouble, now = start;
                while (now - start < 10)
                {
                    if (host)
                    {
                        foreach (var p in players) damage += p.Heal(p.MaxHealth);
                        // 체력 동기화와 피격 연출을 포함하되 몬스터 수는 유지한다.
                        if (now - start >= hits * .2 && hits < 50)
                            crowd[hits++ % count].TakeDamage(1);
                    }
                    yield return null;
                    double previous = now;
                    now = Time.realtimeSinceStartupAsDouble;
                    frames[n++] = (now - previous) * 1000;
                    allocated += gc.LastValue;
                }
                double elapsed = now - start;
                long bytes = receivedBytes - bytesAtStart;
                collections = GC.CollectionCount(0) - collections;
                Require(gc.Count > 0 && allocated > 0 && bytes > 0, "Valid GC and transport samples");
                Require(!host || hits == 50 && damage > 0, "Active two-way combat");
                ValidateCrowd(count);
                Array.Sort(frames, 0, n);
                double p95 = frames[(int)Math.Ceiling(n * .95) - 1], p99 = frames[(int)Math.Ceiling(n * .99) - 1];
                string row = FormattableString.Invariant($"{report.role},{count},{elapsed:F4},{n},{n/elapsed:F2},{p95:F3},{p99:F3},{allocated},{(double)allocated/n:F1},{collections},{bytes},{bytes/elapsed:F1},{damage}");
                File.AppendAllText(output, row + "\n");
                Record(row);
                Mark(report.role + "-measured", count, "ok");
                yield return Wait(() => MarkExists(host ? "client-measured" : "host-measured", count), "both measured");
            }
        }
        finally { transport.OnTransportEvent -= OnCrowdTraffic; }
    }
}
#endif
