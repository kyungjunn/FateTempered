using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// 오프라인은 SpawnManager, 온라인은 각 NetworkManager가 소유한다.
// 비활성 오브젝트는 원래 씬에 두어 맵과 함께 해제한다.
public sealed class CombatSpawnPool : MonoBehaviour
{
    internal sealed class Bucket : INetworkPrefabInstanceHandler
    {
        private readonly GameObject prefab;
        private readonly int limit;
        private readonly Stack<CombatPoolMember> free = new();

        public Bucket(GameObject source)
        {
            prefab = source;
            limit = prefab.TryGetComponent<BatSonicProjectile>(out _) ? 32 : 16;
        }

        internal GameObject Rent(Vector3 position, Quaternion rotation)
        {
            while (free.Count != 0)
            {
                var item = free.Pop();
                if (item == null) continue;
                item.Reactivate(position, rotation);
                return item.gameObject;
            }

            var clone = Object.Instantiate(prefab, position, rotation);
            clone.AddComponent<CombatPoolMember>().Bind(this);
            return clone;
        }

        // 유휴 보관 상한 · 초과분만 파괴
        internal void Store(CombatPoolMember item)
        {
            if (free.Count < limit) free.Push(item);
            else Object.Destroy(item.gameObject);
        }

        public NetworkObject Instantiate(ulong owner, Vector3 position, Quaternion rotation) =>
            Rent(position, rotation).GetComponent<NetworkObject>();

        public void Destroy(NetworkObject instance) => Release(instance.gameObject);
    }

    private readonly Dictionary<GameObject, Bucket> buckets = new();

    // 전용 상태를 가진 보스·비전투 배회 개체 제외
    private static bool Supported(GameObject source) =>
        source.TryGetComponent<BatSonicProjectile>(out _) ||
        (source.TryGetComponent<EnemyAI>(out _) && source.TryGetComponent<EnemyHealth>(out _) &&
         !source.TryGetComponent<BossEnemyAttack>(out _) && !source.TryGetComponent<PassiveEnemyRoamer>(out _));

    internal static CombatSpawnPool For(GameObject owner) =>
        owner.TryGetComponent(out CombatSpawnPool pool) ? pool : owner.AddComponent<CombatSpawnPool>();

    // 호스트·게스트 공통 프리팹별 생성·반환 핸들러
    internal static void Register(NetworkManager manager)
    {
        var pool = For(manager.gameObject);
        foreach (var entry in manager.NetworkConfig.Prefabs.Prefabs)
        {
            var source = entry.Prefab;
            if (source == null || !Supported(source)) continue;
            if (!pool.buckets.TryGetValue(source, out var bucket))
                pool.buckets.Add(source, bucket = new Bucket(source));
            manager.PrefabHandler.AddHandler(source, bucket);
        }
    }

    internal GameObject Rent(GameObject source, Vector3 position, Quaternion rotation)
    {
        if (!buckets.TryGetValue(source, out var bucket))
        {
            if (!Supported(source)) return Instantiate(source, position, rotation);
            buckets.Add(source, bucket = new Bucket(source));
        }
        return bucket.Rent(position, rotation);
    }

    internal static void Release(GameObject instance)
    {
        if (instance.TryGetComponent(out CombatPoolMember member)) member.Return();
        else Destroy(instance);
    }
}
