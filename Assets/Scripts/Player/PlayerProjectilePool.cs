using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public enum ProjectileVisualMode { None, Basic, Empowered }

// 프리팹별 투사체 재사용 · 로컬·네트워크 공통 초기화
public sealed class PlayerProjectilePool : MonoBehaviour
{
    internal sealed class Bucket : INetworkPrefabInstanceHandler
    {
        private readonly DamageProjectile prefab;
        private readonly Stack<DamageProjectile> inactive = new();
        public Bucket(DamageProjectile prefab) => this.prefab = prefab;

        public DamageProjectile Rent(Vector3 position, Quaternion rotation)
        {
            DamageProjectile shot = null;
            while (!shot && inactive.Count > 0) shot = inactive.Pop();
            if (!shot) shot = Object.Instantiate(prefab, position, rotation);
            shot.BeginRental(this, position, rotation);
            return shot;
        }

        public void Return(DamageProjectile shot)
        {
            shot.EndRental();
            if (inactive.Count < 32) inactive.Push(shot);
            else Object.Destroy(shot.gameObject);
        }

        public NetworkObject Instantiate(ulong owner, Vector3 position, Quaternion rotation) =>
            Rent(position, rotation).GetComponent<NetworkObject>();

        public void Destroy(NetworkObject instance)
        {
            var shot = instance.GetComponent<DamageProjectile>();
            if (shot.Rented) Return(shot);
            else Object.Destroy(instance.gameObject);
        }
    }

    private readonly Dictionary<DamageProjectile, Bucket> buckets = new();
    private Bucket For(DamageProjectile prefab)
    {
        if (!buckets.TryGetValue(prefab, out var bucket))
            buckets.Add(prefab, bucket = new Bucket(prefab));
        return bucket;
    }

    private static PlayerProjectilePool On(GameObject owner) =>
        owner.TryGetComponent(out PlayerProjectilePool pool) ? pool : owner.AddComponent<PlayerProjectilePool>();

    // 네트워크 세션은 매니저 공유 · 오프라인은 공격자별 분리
    public static PlayerProjectilePool GetOrCreate(PlayerDamageDealer dealer)
    {
        var network = dealer.GetComponent<NetworkObject>();
        return On(network != null && network.IsSpawned ? network.NetworkManager.gameObject : dealer.gameObject);
    }

    // 프리팹별 네트워크 생성·반환 경로 통일
    public static void Register(NetworkManager manager)
    {
        var pool = On(manager.gameObject);
        foreach (var entry in manager.NetworkConfig.Prefabs.Prefabs)
            if (entry.Prefab != null && entry.Prefab.TryGetComponent(out DamageProjectile prefab))
                manager.PrefabHandler.AddHandler(entry.Prefab, pool.For(prefab));
    }

    public DamageProjectile Rent(DamageProjectile prefab, Vector3 position, Quaternion rotation) =>
        For(prefab).Rent(position, rotation);
}
