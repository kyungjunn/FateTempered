using System.Collections.Generic;
using UnityEngine;

// 고정 위치에서 한 번 재생하는 파티클만 재사용한다. 지속형·추종형은 기존 관찰 경로 유지.
public sealed class SkillBurstPool : MonoBehaviour
{
    private const int IdleLimit = 16;
    private readonly Dictionary<GameObject, Stack<Entry>> buckets = new();
    private readonly List<Entry> active = new();

    internal sealed class Entry
    {
        internal readonly GameObject Object;
        internal readonly ParticleSystem[] Particles;
        internal readonly float Lifetime;
        internal readonly Stack<Entry> Free;
        internal int ActiveIndex = -1;
        internal float Expires;
        internal NetworkSkillPresentation Sender;
        internal int EffectId;
        private readonly SkillBurstPool pool;

        internal Entry(SkillBurstPool pool, GameObject instance, Stack<Entry> free)
        {
            this.pool = pool;
            Object = instance;
            Free = free;
            Particles = instance.GetComponentsInChildren<ParticleSystem>(true);
            float duration = .2f;
            foreach (var system in Particles)
            {
                var main = system.main;
                main.loop = false;
                if (free != null)
                {
                    main.playOnAwake = false;
                    main.stopAction = ParticleSystemStopAction.None;
                    var collision = system.collision;
                    collision.enabled = false;
                    var trigger = system.trigger;
                    trigger.enabled = false;
                }
                if (system.gameObject.activeInHierarchy)
                    duration = Mathf.Max(duration, main.duration + main.startLifetime.constantMax + main.startDelay.constantMax);
            }
            Lifetime = Mathf.Clamp(duration + .5f, .75f, 5f);
        }

        internal void Release()
        {
            if (pool != null) pool.Return(this);
        }
    }

    internal static SkillBurstPool For(GameObject owner) =>
        owner.TryGetComponent(out SkillBurstPool pool) ? pool : owner.AddComponent<SkillBurstPool>();

    // 복제 허용 범위 · 트랜스폼과 파티클 구성만 허용
    private static bool IsParticleOnly(GameObject prefab)
    {
        foreach (var component in prefab.GetComponentsInChildren<Component>(true))
            if (!(component is Transform || component is ParticleSystem || component is ParticleSystemRenderer))
                return false;
        return true;
    }

    internal Entry Play(GameObject prefab, Vector3 position, Quaternion rotation, float scale,
        float lifetime, bool replicate = true, bool remote = false)
    {
        if (!buckets.TryGetValue(prefab, out var free))
        {
            free = IsParticleOnly(prefab) ? new Stack<Entry>() : null;
            buckets.Add(prefab, free);
        }
        // 인스펙터에서 복합 효과로 교체한 경우 원래 생성·스냅샷 경로를 사용한다.
        if (remote && free == null) throw new System.InvalidOperationException("Invalid burst replica prefab.");
        Entry item = null;
        while (free != null && free.Count > 0 && (item == null || item.Object == null)) item = free.Pop();
        if (item == null || item.Object == null)
            item = new Entry(this, Instantiate(prefab, position, rotation), free);

        var instance = item.Object;
        instance.transform.SetPositionAndRotation(position, rotation);
        instance.transform.localScale = prefab.transform.localScale * scale;
        instance.SetActive(true);
        foreach (var system in item.Particles)
        {
            if (!system.gameObject.activeInHierarchy) continue;
            system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            system.Play(false);
        }
        float duration = lifetime > 0 ? lifetime : item.Lifetime;
        if (free == null)
        {
            if (replicate) NetworkSkillPresentation.Track(gameObject, instance, prefab, false);
            Destroy(instance, duration);
            return item;
        }
        item.Expires = remote ? float.PositiveInfinity : Time.time + duration;
        item.ActiveIndex = active.Count;
        active.Add(item);
        if (replicate && !remote) NetworkSkillPresentation.TrackBurst(gameObject, prefab, item, scale);
        return item;
    }

    // 로컬 재생 시간 만료 · 원격 효과는 서버 종료 신호 대기
    private void Update()
    {
        for (int i = active.Count - 1; i >= 0; --i)
            if (active[i].Object == null || Time.time >= active[i].Expires) Return(active[i]);
    }

    // 끝 항목으로 빈칸 교체 · 목록 이동 비용 절감
    private void Return(Entry item)
    {
        int index = item.ActiveIndex;
        if (index < 0) return;
        var last = active[active.Count - 1];
        active[index] = last;
        last.ActiveIndex = index;
        active.RemoveAt(active.Count - 1);
        item.ActiveIndex = -1;
        if (item.Sender != null) item.Sender.EndBurst(item.EffectId);
        item.Sender = null;
        if (item.Object == null) return;
        if (item.Free.Count >= IdleLimit) { Destroy(item.Object); return; }
        item.Object.SetActive(false);
        item.Free.Push(item);
    }

    private void OnDestroy()
    {
        foreach (var item in active) if (item.Object != null) Destroy(item.Object);
        foreach (var free in buckets.Values)
            if (free != null)
                foreach (var item in free) if (item.Object != null) Destroy(item.Object);
    }
}
