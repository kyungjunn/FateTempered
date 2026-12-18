using UnityEngine;

// 경과 시간에 따른 생성 단계 · 간격 · 수량 · 최대 개체 수
internal static class SpawnDifficulty
{
    internal static int Step(bool dynamic, float elapsed, float duration) =>
        dynamic && duration > 0 ? Mathf.FloorToInt(Mathf.Max(0, elapsed) / duration) : 0;

    internal static float Interval(bool dynamic, int step, float initial, float decrease, float minimum, float multiplier) =>
        (dynamic ? Mathf.Max(minimum, initial - step * decrease) : initial) * multiplier;

    // 단계당 누적 증가량과 추가 생성 수 합산
    internal static int Count(int step, int initial, int stepsPerEnemy, int extra) =>
        initial + extra + (stepsPerEnemy > 0 ? step / stepsPerEnemy : 0);

    internal static int Cap(bool dynamic, int step, int initial, int increase, int maximum, float multiplier) =>
        Mathf.RoundToInt((dynamic ? Mathf.Min(maximum, initial + step * increase) : initial) * multiplier);
}
