using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Map 전용 반복 스폰 후보. 시작 지점 네 개는 기존 EnemySpawnPoint 태그로만 수집한다.
public sealed class EnemySpawnLayout : MonoBehaviour
{
    [SerializeField] private Transform[] additionalPoints;
    [SerializeField, Range(9f, 11.5f)] private float engagementDistance = 10.5f;
    private NavMeshPath path;

    public bool TryFindPosition(IReadOnlyList<Transform> openings, IReadOnlyList<GameObject> enemies,
        GameObject prefab, float minDistance, float maxDistance, int attempts, out Vector3 position)
    {
        position = default;
        PlayerHealth target = SelectPlayer(enemies);
        if (target == null || prefab == null) return false;
        if (!NavMesh.SamplePosition(target.transform.position, out NavMeshHit origin, 3f, NavMesh.AllAreas))
            return false;

        float radius = prefab.TryGetComponent(out NavMeshAgent agent) ? agent.radius : 0.6f;
        float clearance = radius >= 1.5f ? 5f : Mathf.Max(1f, radius + 0.2f);
        int count = openings.Count + (additionalPoints?.Length ?? 0);
        if (count == 0) return false;
        int first = Random.Range(0, count);
        // 가까운 마커를 먼저 쓰고, 멀리 떨어진 마커는 접근 방향으로 사용한다.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < count; i++)
            {
                int index = (first + i) % count;
                Transform marker = index < openings.Count ? openings[index] : additionalPoints[index - openings.Count];
                if (marker == null || !marker.gameObject.activeInHierarchy) continue;
                Vector3 offset = marker.position - origin.position;
                offset.y = 0f;
                bool nearby = offset.sqrMagnitude <= 11.5f * 11.5f;
                if (nearby != (pass == 0) || offset.sqrMagnitude < 0.01f) continue;
                Vector3 candidate = nearby ? marker.position : origin.position + offset.normalized * engagementDistance;
                if (CanPlace(candidate, origin.position, enemies, minDistance, maxDistance, clearance, out position))
                    return true;
            }
        }

        // 구석, 두 플레이어 사이, 장애물 뒤에서도 거리와 경로 조건을 그대로 적용한다.
        float angle = Random.Range(0f, 360f);
        for (int i = 0; i < attempts; i++)
        {
            Vector3 offset = Quaternion.Euler(0, angle + 360f * i / attempts, 0) * Vector3.forward;
            if (CanPlace(origin.position + offset * engagementDistance, origin.position, enemies,
                minDistance, maxDistance, clearance, out position)) return true;
        }
        return false;
    }

    // 주변 18m 이내 적 수가 가장 적은 생존자 우선
    private static PlayerHealth SelectPlayer(IReadOnlyList<GameObject> enemies)
    {
        var players = EnemyTargetRegistry.Players;
        PlayerHealth selected = null;
        int lowest = int.MaxValue;
        int first = players.Count > 1 ? Random.Range(0, players.Count) : 0;
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[(first + i) % players.Count];
            if (!EnemyTargetRegistry.IsAlive(player)) continue;
            int nearby = 0;
            for (int j = 0; j < enemies.Count; j++)
            {
                var enemy = enemies[j];
                if (enemy != null && enemy.activeInHierarchy &&
                    (enemy.transform.position - player.transform.position).sqrMagnitude < 18f * 18f) nearby++;
            }
            if (nearby >= lowest) continue;
            selected = player;
            lowest = nearby;
        }
        return selected;
    }

    // 이동 가능 지점 투영 · 모든 생존자와의 최소 거리 보장
    private bool CanPlace(Vector3 candidate, Vector3 target, IReadOnlyList<GameObject> enemies,
        float minDistance, float maxDistance, float clearance, out Vector3 position)
    {
        position = default;
        if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 0.65f, NavMesh.AllAreas)) return false;
        Vector3 point = hit.position;
        if ((target - point).sqrMagnitude > 11.6f * 11.6f) return false;
        foreach (PlayerHealth player in EnemyTargetRegistry.Players)
        {
            if (!EnemyTargetRegistry.IsAlive(player)) continue;
            Vector3 delta = player.transform.position - point;
            delta.y = 0;
            if (delta.sqrMagnitude < minDistance * minDistance) return false;
        }
        if (maxDistance > 0f && (target - point).sqrMagnitude > maxDistance * maxDistance) return false;
        for (int i = 0; i < enemies.Count; i++)
        {
            var enemy = enemies[i];
            if (enemy == null || !enemy.activeInHierarchy) continue;
            float spacing = clearance + (enemy.TryGetComponent(out NavMeshAgent other) ? other.radius : 0.6f);
            if ((point - enemy.transform.position).sqrMagnitude < spacing * spacing) return false;
        }
        if (!NavMesh.FindClosestEdge(point, out NavMeshHit edge, NavMesh.AllAreas) || edge.distance < clearance)
            return false;
        path ??= new NavMeshPath();
        if (!NavMesh.CalculatePath(point, target, NavMesh.AllAreas, path) ||
            path.status != NavMeshPathStatus.PathComplete) return false;
        position = point;
        return true;
    }
}
