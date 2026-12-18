using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

// 같은 플레이어를 쫓는 적 무리가 겹치지 않고 둘레로 퍼지는지 검사. 빈 임시 씬, 저장 없음.
[InitializeOnLoad]
// 다수 적 동시 전투 검증
public static class EnemyCrowdValidation
{
    private const string SessionKey = "EnemyCrowdValidation.Pending";
    private const string SkeletonPath = "Assets/Prefabs/Enemy/SkeletonEnemy.prefab";
    private const string SlimePath = "Assets/Prefabs/Enemy/LevelOne/SlimeEnemy.prefab";
    private static IEnumerator routine;
    private static NavMeshDataInstance navMesh;
    private static double deadline;
    private static int checks;

    static EnemyCrowdValidation()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    [MenuItem("Tools/Validation/Enemy Crowd")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(SessionKey, true);
        EditorApplication.EnterPlaymode();
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(SessionKey, false)) return;
        SessionState.SetBool(SessionKey, false);
        checks = 0;
        deadline = EditorApplication.timeSinceStartup + 60;
        routine = Validate();
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Crowd validation exceeded 60 seconds");
            if (routine.MoveNext()) return;
            Finish();
            Debug.Log("ENEMY_CROWD_PASS checks=" + checks);
        }
        catch (Exception exception)
        {
            Finish();
            Debug.LogError("ENEMY_CROWD_FAIL " + exception.Message);
            Debug.LogException(exception);
        }
    }

    private static void Finish()
    {
        EditorApplication.update -= Tick;
        if (navMesh.valid) navMesh.Remove();
        EditorApplication.ExitPlaymode();
    }

    // 다수 적 접근 시 포위와 간격 유지 검증
    private static IEnumerator Validate()
    {
        var sources = new List<NavMeshBuildSource>
        {
            new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Box, size = new Vector3(60, 0.2f, 60),
                transform = Matrix4x4.TRS(Vector3.down * 0.1f, Quaternion.identity, Vector3.one), area = 0 }
        };
        var data = NavMeshBuilder.BuildNavMeshData(NavMesh.GetSettingsByIndex(0), sources,
            new Bounds(Vector3.zero, new Vector3(64, 10, 64)), Vector3.zero, Quaternion.identity);
        navMesh = NavMesh.AddNavMeshData(data);
        Require(navMesh.valid, "test NavMesh created");

        var player = new GameObject("CrowdPlayer");
        player.tag = "Player";
        player.AddComponent<PlayerHealth>(); // EnemyTargetRegistry에 등록된다
        player.transform.position = Vector3.zero;

        foreach (string path in new[] { SkeletonPath, SlimePath })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Require(prefab != null, path + " exists");
            const int count = 8;
            var enemies = new List<GameObject>(count);
            // 모두 한쪽(+Z)에서 몰려오게 배치: 회피만 있으면 한 줄로 겹친다.
            for (int i = 0; i < count; i++)
            {
                var enemy = Object.Instantiate(prefab, new Vector3((i - count / 2) * 0.4f, 0f, 9f + (i % 2)), Quaternion.identity);
                if (enemy.TryGetComponent(out EnemyAttack attack)) attack.enabled = false; // 피해 없이 이동만 본다
                enemies.Add(enemy);
            }

            float until = Time.time + 5f;
            while (Time.time < until) yield return null;

            string label = prefab.name;
            float radius = enemies[0].GetComponent<NavMeshAgent>().radius;
            float minPair = float.PositiveInfinity;
            var bearings = new List<float>(count);
            int near = 0;
            float engage = enemies[0].GetComponent<EnemyAttack>().AttackRange * 3f;
            for (int i = 0; i < count; i++)
            {
                Vector3 a = enemies[i].transform.position;
                for (int j = i + 1; j < count; j++)
                {
                    Vector3 d = a - enemies[j].transform.position;
                    d.y = 0f;
                    minPair = Mathf.Min(minPair, d.magnitude);
                }
                Vector3 fromPlayer = a - player.transform.position;
                fromPlayer.y = 0f;
                if (fromPlayer.magnitude <= engage) near++;
                bearings.Add(Mathf.Atan2(fromPlayer.z, fromPlayer.x) * Mathf.Rad2Deg);
            }
            bearings.Sort();
            float maxGap = 360f - bearings[bearings.Count - 1] + bearings[0];
            for (int i = 1; i < bearings.Count; i++) maxGap = Mathf.Max(maxGap, bearings[i] - bearings[i - 1]);
            float spread = 360f - maxGap;

            Debug.Log($"[Crowd] {label}: near={near}/{count} minPair={minPair:F2} (agent r={radius:F2}) spread={spread:F0}deg");
            Require(near == count, label + ": every enemy reached the player");
            Require(minPair >= radius * 1.5f, label + ": no two enemies overlap (min pair >= 1.5 r)");
            Require(spread >= 200f, label + ": enemies surround the player (angular spread >= 200deg)");

            foreach (var enemy in enemies) Object.Destroy(enemy);
            yield return null;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
        Debug.Log("PASS: " + message);
    }
}
