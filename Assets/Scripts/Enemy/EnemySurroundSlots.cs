using System.Collections.Generic;
using UnityEngine;

// 같은 대상을 추적하는 적들은 한 프레임의 방위각 계산 결과를 공유한다.
public static class EnemySurroundSlots
{
    private sealed class Group
    {
        internal readonly List<EnemyAI> Members = new(8);
        internal readonly Dictionary<EnemyAI, float> Angles = new(8);
        internal int Frame = -1;
    }

    private static readonly Dictionary<Transform, Group> groups = new();
    private static readonly List<(EnemyAI Enemy, float Bearing)> sorted = new(32);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        groups.Clear();
        sorted.Clear();
    }

    public static void Assign(EnemyAI enemy, Transform target)
    {
        if (enemy == null) return;
        Release(enemy);
        if (target == null) return;
        if (!groups.TryGetValue(target, out var group))
            groups.Add(target, group = new Group());
        group.Members.Add(enemy);
        group.Frame = -1;
    }

    public static void Release(EnemyAI enemy)
    {
        foreach (var pair in groups)
        {
            var group = pair.Value;
            if (!group.Members.Remove(enemy)) continue;
            group.Angles.Remove(enemy);
            group.Frame = -1;
            if (group.Members.Count == 0) groups.Remove(pair.Key);
            return;
        }
    }

    public static int CountFor(Transform target) =>
        target != null && groups.TryGetValue(target, out var group) ? group.Members.Count : 0;

    public static float GetSlotAngle(EnemyAI enemy, Transform target)
    {
        if (groups.TryGetValue(target, out var group) && group.Members.Count > 1)
        {
            if (group.Frame != Time.frameCount) Rebuild(group, target.position);
            if (group.Angles.TryGetValue(enemy, out float angle)) return angle;
        }
        return Bearing(enemy.transform.position, target.position);
    }

    private static void Rebuild(Group group, Vector3 center)
    {
        group.Frame = Time.frameCount;
        group.Angles.Clear();
        group.Members.RemoveAll(member => member == null);
        sorted.Clear();
        foreach (var member in group.Members)
            sorted.Add((member, Bearing(member.transform.position, center)));
        if (sorted.Count == 0) return;
        sorted.Sort((a, b) => a.Bearing.CompareTo(b.Bearing));

        // 기존 원형 평균 편차와 균등 간격을 유지한다.
        float step = Mathf.PI * 2f / sorted.Count;
        float sin = 0f, cos = 0f;
        for (int i = 0; i < sorted.Count; i++)
        {
            float offset = sorted[i].Bearing - i * step;
            sin += Mathf.Sin(offset);
            cos += Mathf.Cos(offset);
        }
        float baseAngle = Mathf.Atan2(sin, cos);
        for (int i = 0; i < sorted.Count; i++)
            group.Angles[sorted[i].Enemy] = baseAngle + i * step;
        sorted.Clear();
    }

    private static float Bearing(Vector3 position, Vector3 center) =>
        Mathf.Atan2(position.z - center.z, position.x - center.x);
}
