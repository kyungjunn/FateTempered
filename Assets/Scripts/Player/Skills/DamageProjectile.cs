// 관통 직격·단발 범위 폭발 공통 투사체
using System;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public sealed class DamageProjectile : MonoBehaviour
{
    [Header("Launch height correction")]
    [SerializeField, Range(0f, 30f)] private float horizontalAimAngle = 8f;
    [SerializeField, Range(0f, 60f)] private float verticalAimAngle = 35f;
    private static readonly ProjectileHeightAim HeightAim = new ProjectileHeightAim();

    private PlayerDamageDealer damageDealer;
    private PlayerSkillController skillOwner;
    // 서버 스폰 수명·클라이언트 시각 효과 복제 연결
    private NetworkObject networkObject;
    private NetworkProjectile networkProjectile;
    private PlayerDamageType damageType;
    private Vector3 spawnPosition;
    private float maxDistance;
    private float moveSpeed;
    private int damage;
    private Vector3 moveDirection;
    private Rigidbody body;
    private bool initialized;
    private float explosionRadius;
    private ParticleSystem[] particles;
    private WizardProjectileVisual wizardProjectileVisual;
    private int remainingPierces;
    private readonly HashSet<EnemyHealth> directHits = new HashSet<EnemyHealth>();
    private readonly SkillAreaQuery explosionQuery = new SkillAreaQuery();

    private struct ParticleSnapshot
    {
        public ParticleSystem Particle;
        public ParticleSystemScalingMode ScalingMode;
        public bool Loop;
        public bool PlayOnAwake;
        public ParticleSystem.MinMaxCurve StartLifetime;
        public float StartLifetimeMultiplier;
        public ParticleSystem.MinMaxCurve StartSpeed;
        public ParticleSystem.MinMaxCurve StartSize;
        public float StartSizeMultiplier;
        public int MaxParticles;
        public ParticleSystem.MinMaxGradient StartColor;
        public bool ColorOverLifetimeEnabled;
        public ParticleSystem.MinMaxGradient ColorOverLifetime;
        public bool EmissionEnabled;
        public ParticleSystem.MinMaxCurve RateOverTime;
        public float RateOverTimeMultiplier;

        public static ParticleSnapshot Capture(ParticleSystem particle)
        {
            ParticleSystem.MainModule main = particle.main;
            ParticleSystem.ColorOverLifetimeModule color = particle.colorOverLifetime;
            ParticleSystem.EmissionModule emission = particle.emission;
            return new ParticleSnapshot
            {
                Particle = particle,
                ScalingMode = main.scalingMode,
                Loop = main.loop,
                PlayOnAwake = main.playOnAwake,
                StartLifetime = CopyCurve(main.startLifetime),
                StartLifetimeMultiplier = main.startLifetimeMultiplier,
                StartSpeed = CopyCurve(main.startSpeed),
                StartSize = CopyCurve(main.startSize),
                StartSizeMultiplier = main.startSizeMultiplier,
                MaxParticles = main.maxParticles,
                StartColor = CopyGradient(main.startColor),
                ColorOverLifetimeEnabled = color.enabled,
                ColorOverLifetime = CopyGradient(color.color),
                EmissionEnabled = emission.enabled,
                RateOverTime = CopyCurve(emission.rateOverTime),
                RateOverTimeMultiplier = emission.rateOverTimeMultiplier
            };
        }

        public void Restore(bool suppressPlayOnAwake)
        {
            if (Particle == null)
                return;

            ParticleSystem.MainModule main = Particle.main;
            main.scalingMode = ScalingMode;
            main.loop = Loop;
            main.playOnAwake = suppressPlayOnAwake ? false : PlayOnAwake;
            main.startLifetime = StartLifetime;
            main.startLifetimeMultiplier = StartLifetimeMultiplier;
            main.startSpeed = StartSpeed;
            main.startSize = StartSize;
            main.startSizeMultiplier = StartSizeMultiplier;
            main.maxParticles = MaxParticles;
            main.startColor = StartColor;

            ParticleSystem.ColorOverLifetimeModule color = Particle.colorOverLifetime;
            color.enabled = ColorOverLifetimeEnabled;
            color.color = ColorOverLifetime;

            ParticleSystem.EmissionModule emission = Particle.emission;
            emission.enabled = EmissionEnabled;
            emission.rateOverTime = RateOverTime;
            emission.rateOverTimeMultiplier = RateOverTimeMultiplier;
        }
    }

    // Unity getters expose native-backed curves/gradients; a struct copy is not an immutable baseline.
    private static ParticleSystem.MinMaxCurve CopyCurve(ParticleSystem.MinMaxCurve value)
    {
        if (value.curveMin != null)
            value.curveMin = CopyAnimationCurve(value.curveMin);
        if (value.curveMax != null)
            value.curveMax = CopyAnimationCurve(value.curveMax);
        return value;
    }

    private static AnimationCurve CopyAnimationCurve(AnimationCurve value)
    {
        return new AnimationCurve(value.keys) { preWrapMode = value.preWrapMode, postWrapMode = value.postWrapMode };
    }

    private static ParticleSystem.MinMaxGradient CopyGradient(ParticleSystem.MinMaxGradient value)
    {
        if (value.gradientMin != null)
            value.gradientMin = CopyColorGradient(value.gradientMin);
        if (value.gradientMax != null)
            value.gradientMax = CopyColorGradient(value.gradientMax);
        return value;
    }

    private static Gradient CopyColorGradient(Gradient value)
    {
        var copy = new Gradient { mode = value.mode };
        copy.SetKeys(value.colorKeys, value.alphaKeys);
        return copy;
    }

    private PlayerProjectilePool.Bucket bucket;
    private Transform[] children;
    private Vector3[] scales;
    private Collider[] colliders;
    private bool[] colliderStates;
    private ParticleSnapshot[] particleDefaults;
    private uint rentalVersion;
    internal bool Rented => bucket != null;

    internal void BeginRental(PlayerProjectilePool.Bucket source, Vector3 position, Quaternion rotation)
    {
        rentalVersion++;
        bucket = source;
        if (children == null)
        {
            children = new Transform[transform.childCount];
            scales = new Vector3[children.Length];
            for (int i = 0; i < children.Length; i++)
            {
                children[i] = transform.GetChild(i);
                scales[i] = children[i].localScale;
            }
            colliders = GetComponentsInChildren<Collider>(true);
            colliderStates = Array.ConvertAll(colliders, c => c.enabled);
            particleDefaults = Array.ConvertAll(GetComponentsInChildren<ParticleSystem>(true), ParticleSnapshot.Capture);
        }
        transform.SetPositionAndRotation(position, rotation);
        body = GetComponent<Rigidbody>();
        body.position = position;
        body.rotation = rotation;
        for (int i = 0; i < children.Length; i++) children[i].localScale = scales[i];
        for (int i = 0; i < colliders.Length; i++) colliders[i].enabled = colliderStates[i];
        foreach (var snapshot in particleDefaults)
        {
            snapshot.Particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            snapshot.Restore(false);
        }
        gameObject.SetActive(true);
        foreach (var snapshot in particleDefaults)
            if (snapshot.PlayOnAwake) snapshot.Particle.Play(false);
    }

    internal void EndRental()
    {
        CancelInvoke();
        if (skillOwner != null) skillOwner.ActiveSkillsCancelled -= CancelEndedSession;
        initialized = false;
        skillOwner = null;
        damageDealer = null;
        particles = null;
        rentalVersion++;
        bucket = null;
        explosionQuery.ClearResults();
        directHits.Clear();
        wizardProjectileVisual?.ResetForPool();
        gameObject.SetActive(false);
    }

    private void Release()
    {
        if (bucket != null) bucket.Return(this);
        else Destroy(gameObject);
    }

    private void ConfigureWizard(bool enabledVisual, bool empowered)
    {
        wizardProjectileVisual = GetComponent<WizardProjectileVisual>();
        if (!enabledVisual && wizardProjectileVisual == null) return;
        if (wizardProjectileVisual == null) wizardProjectileVisual = gameObject.AddComponent<WizardProjectileVisual>();
        wizardProjectileVisual.CacheSourceParticles(GetComponentsInChildren<ParticleSystem>(true));
        var mode = !enabledVisual ? ProjectileVisualMode.None :
            empowered ? ProjectileVisualMode.Empowered : ProjectileVisualMode.Basic;
        wizardProjectileVisual.PrepareLease(mode);
        wizardProjectileVisual.PlayForLaunch(mode);
    }

    internal Vector3 ResolveAim(Vector3 origin, Vector3 direction, float range, Transform owner) =>
        HeightAim.Resolve(origin, direction, range, owner, horizontalAimAngle, verticalAimAngle);

    // 발사 설정
    public void Initialize(PlayerDamageDealer dealer, PlayerDamageType type, int value,
        float speed, float distance, Vector3 direction, float blastRadius = 0f, float visualScale = 1f,
        int additionalPierces = 0, bool empoweredWizardAttack = false, bool hasWizardVisual = false, Vector3? resolvedDirection = null)
    {
        NetworkObject dealerNetworkObject = dealer != null ? dealer.GetComponentInParent<NetworkObject>() : null;
        bool dealerIsNetworkSpawned = dealerNetworkObject != null && dealerNetworkObject.IsSpawned;
        NetworkManager networkManager = dealerIsNetworkSpawned
            ? dealerNetworkObject.NetworkManager
            : null;
        bool networkedShot = dealerIsNetworkSpawned;
        NetworkObject projectileNetworkObject = null;
        NetworkProjectile projectileNetwork = null;

        // 네트워크 발사자의 서버 권한·동일 매니저·서버 권한 프리팹 검증
        if (networkedShot)
        {
            if (networkManager == null || !networkManager.IsListening || !networkManager.IsServer)
                FailNetworkedInitialization("Initialize must run on the server for a spawned dealer.");

            projectileNetworkObject = GetComponent<NetworkObject>();
            NetworkTransform networkTransform = GetComponent<NetworkTransform>();
            projectileNetwork = GetComponent<NetworkProjectile>();
            if (projectileNetworkObject == null || networkTransform == null || projectileNetwork == null)
                FailNetworkedInitialization(
                    "the projectile root must have NetworkObject, server-authoritative NetworkTransform, and NetworkProjectile components.");
            if (networkTransform.AuthorityMode != NetworkTransform.AuthorityModes.Server ||
                !networkTransform.IsServerAuthoritative())
                FailNetworkedInitialization("the projectile NetworkTransform must be server-authoritative.");
            if (projectileNetworkObject.NetworkManager != networkManager)
                FailNetworkedInitialization("the projectile and dealer must use the same NetworkManager.");
        }

        damageDealer = dealer;
        if (skillOwner != null)
            skillOwner.ActiveSkillsCancelled -= CancelEndedSession;
        skillOwner = dealer != null ? dealer.GetComponent<PlayerSkillController>() : null;
        if (skillOwner != null)
            skillOwner.ActiveSkillsCancelled += CancelEndedSession;
        networkObject = projectileNetworkObject;
        networkProjectile = projectileNetwork;
        damageType = type;
        damage = Mathf.Max(1, value);
        maxDistance = Mathf.Max(0.1f, distance);
        moveSpeed = Mathf.Max(0f, speed);
        moveDirection = resolvedDirection ?? ResolveAim(transform.position, direction, maxDistance,
            dealer != null ? dealer.transform : null);
        if (direction.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.FromToRotation(direction.normalized, moveDirection) * transform.rotation;
        spawnPosition = transform.position;
        explosionRadius = Mathf.Max(0f, blastRadius);
        remainingPierces = Mathf.Max(0, additionalPierces);
        directHits.Clear();
        ConfigureWizard(hasWizardVisual, empoweredWizardAttack);
        // 대형 궁극기 조기 적중 방지용 시각 요소 전용 크기 조정
        ApplyVisualScale(visualScale);
        if (explosionRadius > 0f || !Mathf.Approximately(visualScale, 1f))
        {
            particles = GetComponentsInChildren<ParticleSystem>(true);
            SetParticleHierarchyScaling(particles);
        }
        initialized = true;

        body = GetComponent<Rigidbody>();
        body.detectCollisions = true;
        body.useGravity = false;
        body.isKinematic = true;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        // 복제 초기값 준비 후 서버 스폰, 실패 시 투사체 폐기
        if (networkedShot)
        {
            try
            {
                networkProjectile.PrepareForSpawn(networkManager, visualScale,
                    hasWizardVisual, empoweredWizardAttack, explosionRadius > 0f);
                projectileNetworkObject.Spawn(true);
            }
            catch (Exception exception)
            {
                initialized = false;
                Destroy(gameObject);
                throw new InvalidOperationException(
                    $"Failed to spawn network projectile '{name}'. Check that its prefab is registered with the NetworkManager.",
                    exception);
            }

            if (!projectileNetworkObject.IsSpawned)
            {
                initialized = false;
                Destroy(gameObject);
                throw new InvalidOperationException(
                    $"Failed to spawn network projectile '{name}'. Check that its prefab is registered with the NetworkManager.");
            }
        }
    }

    // 세션 종료 시 서버 투사체 제거·클라이언트 디스폰 전파
    private void CancelEndedSession()
    {
        // 종료 시 폭발 피해 방지용 Finish 경로 제외
        if (skillOwner == null || !skillOwner.IsSessionEnded || !HasServerSimulationAuthority())
            return;

        initialized = false;
        if (networkObject != null && networkObject.IsSpawned)
            networkProjectile.Despawn();
        else
            Release();
    }

    private void OnDestroy()
    {
        if (skillOwner != null)
            skillOwner.ActiveSkillsCancelled -= CancelEndedSession;
    }

    // 이동 / 사거리 종료
    private void FixedUpdate()
    {
        // 클라이언트 복제본의 독립 이동·종료 판정 차단
        if (!initialized || !HasServerSimulationAuthority())
            return;

        float remaining = maxDistance - Vector3.Distance(body.position, spawnPosition);
        if (remaining <= 0.001f)
        {
            Finish(null, Vector3.zero);
            return;
        }

        float step = Mathf.Min(moveSpeed * Time.fixedDeltaTime, remaining);
        body.MovePosition(body.position + moveDirection * step);
    }

    // 적 적중
    private void OnTriggerEnter(Collider other)
    {
        // 서버 시뮬레이션 전용 적중·피해 판정
        if (!initialized || !HasServerSimulationAuthority() || damageDealer == null ||
            other.transform.root == damageDealer.transform)
            return;

        EnemyHealth enemy = other.GetComponentInParent<EnemyHealth>();
        if (enemy == null || enemy.IsDead || !directHits.Add(enemy))
            return;

        if (explosionRadius <= 0f && remainingPierces > 0)
        {
            uint version = rentalVersion;
            remainingPierces--;
            damageDealer.DealDamage(enemy, damage, damageType, spawnPosition);
            if (version != rentalVersion || !initialized) return;
            Vector3 hitPosition = other.ClosestPoint(transform.position);
            wizardProjectileVisual?.OnSuccessfulHit(hitPosition);
            if (networkObject != null && networkObject.IsSpawned)
                networkProjectile.SendPiercingHitVisual(hitPosition);
            return;
        }

        Finish(enemy, other.ClosestPoint(transform.position));
    }

    // 서버 피해 확정·종료 연출 전파·네트워크 디스폰
    private void Finish(EnemyHealth directTarget, Vector3 hitPosition)
    {
        if (!initialized)
            return;

        if (!HasServerSimulationAuthority())
            return;

        initialized = false;
        uint version = rentalVersion;
        bool networkedProjectile = networkObject != null && networkObject.IsSpawned;
        if (explosionRadius <= 0f)
        {
            if (directTarget != null && damageDealer != null)
            {
                damageDealer.DealDamage(directTarget, damage, damageType, spawnPosition);
                if (version != rentalVersion) return;
                wizardProjectileVisual?.OnSuccessfulHit(hitPosition, true);
                if (networkedProjectile)
                    networkProjectile.SendFinishVisual(hitPosition, true, false);
            }

            if (directTarget != null && wizardProjectileVisual != null)
            {
                StopWizardFlight();
                if (networkedProjectile) networkProjectile.DespawnAfter(0.2f);
                else Invoke(nameof(Release), 0.2f);
                return;
            }
            if (networkedProjectile)
                networkProjectile.Despawn();
            else
                Release();
            return;
        }

        explosionQuery.DealDamage(damageDealer, body.position, explosionRadius, damage,
            damageType, spawnPosition, directTarget);
        if (version != rentalVersion) return;
        if (directTarget != null)
            wizardProjectileVisual?.OnSuccessfulHit(hitPosition, true);

        PlayExplosionBurst();
        if (networkedProjectile)
        {
            networkProjectile.SendFinishVisual(hitPosition, directTarget != null, true);
            networkProjectile.DespawnAfter(0.6f);
        }
        else
        {
            Invoke(nameof(Release), 0.6f);
        }
    }

    // 클라이언트 복제본 시각 초기화·물리 충돌과 피해 판정 비활성화
    internal void InitializeNetworkReplica(float replicatedVisualScale, bool hasWizardVisual,
        bool empoweredWizardAttack, bool hasExplosion)
    {
        networkObject = GetComponent<NetworkObject>();
        networkProjectile = GetComponent<NetworkProjectile>();

        ConfigureWizard(hasWizardVisual, empoweredWizardAttack);

        ApplyVisualScale(replicatedVisualScale);
        if (hasExplosion || !Mathf.Approximately(replicatedVisualScale, 1f))
        {
            particles = GetComponentsInChildren<ParticleSystem>(true);
            SetParticleHierarchyScaling(particles);
        }

        body = GetComponent<Rigidbody>();
        body.useGravity = false;
        body.isKinematic = true;
        body.detectCollisions = false;
        foreach (Collider hitbox in GetComponentsInChildren<Collider>(true))
            hitbox.enabled = false;
    }

    // 서버 통지에 따른 클라이언트 적중·종료·폭발 연출
    internal void PlayNetworkVisual(Vector3 hitPosition, bool hasHit, bool projectileFinishes, bool explodes)
    {
        if (hasHit)
            wizardProjectileVisual?.OnSuccessfulHit(hitPosition, projectileFinishes);

        if (explodes)
            PlayExplosionBurst();
        else if (projectileFinishes && wizardProjectileVisual != null)
            StopWizardFlight();
    }

    private void StopWizardFlight()
    {
        if (particleDefaults != null)
            foreach (var snapshot in particleDefaults)
                snapshot.Particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        wizardProjectileVisual.StopFlightKeepingHitSpark();
    }

    private void PlayExplosionBurst()
    {
        foreach (Collider hitbox in GetComponentsInChildren<Collider>())
            hitbox.enabled = false;

        if (particles == null)
            particles = GetComponentsInChildren<ParticleSystem>(true);

        // 투사체 파티클 재사용 단발 정지 폭발 연출
        foreach (ParticleSystem particle in particles)
        {
            particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particle.main;
            main.loop = false;
            main.startLifetime = 0.4f;
            main.startSpeed = 3f;
            var emission = particle.emission;
            emission.enabled = false;
            particle.Play(false);
            particle.Emit(24);
        }
    }

    private void ApplyVisualScale(float visualScale)
    {
        float scale = Mathf.Max(0.1f, visualScale);
        foreach (Transform child in transform)
            child.localScale *= scale;
    }

    private static void SetParticleHierarchyScaling(ParticleSystem[] particleSystems)
    {
        foreach (ParticleSystem particle in particleSystems)
        {
            var main = particle.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        }
    }

    // 오프라인·미스폰 또는 네트워크 서버의 시뮬레이션 허용
    private bool HasServerSimulationAuthority()
    {
        if (networkObject == null)
            networkObject = GetComponent<NetworkObject>();

        return networkObject == null || !networkObject.IsSpawned ||
               (networkObject.NetworkManager != null && networkObject.NetworkManager.IsServer);
    }

    // 네트워크 초기화 계약 위반 시 폐기·예외 보고
    private void FailNetworkedInitialization(string reason)
    {
        initialized = false;
        Destroy(gameObject);
        throw new InvalidOperationException($"Cannot initialize networked projectile '{name}': {reason}");
    }

}
