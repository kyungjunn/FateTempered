using UnityEngine;

[RequireComponent(typeof(PlayerDamageDealer))]
// 원거리 기본 공격: 발사 간격, 증강 투사체, 피해 전달.
public class ProjectilePlayerAttack : MonoBehaviour, IPlayerBasicAttack
{
    [SerializeField] private PlayerStats stats;
    [SerializeField] private DamageProjectile projectilePrefab;
    [SerializeField] private Transform projectileOrigin;
    [SerializeField] private float speed = 14f;
    [SerializeField] private float maxDistance = 14f;
    [SerializeField] private float damageMultiplier = 1f;
    [SerializeField] private float attackCooldown = 0.5f;
    [SerializeField, Min(0.01f)] private float parallelProjectileSpacing = 0.5f;

    private PlayerDamageDealer damageDealer;
    private PlayerAugments playerAugments;
    private WizardCombat wizardCombat;
    private float nextAttackTime;

    private float AttackDamage => stats != null ? stats.AttackDamage : 10f;
    // 공격 속도가 있으면 역수로 발사 간격 계산.
    private float AttackCooldown => stats != null && stats.AttackSpeed > 0f ? 1f / stats.AttackSpeed : attackCooldown;

    private void Awake()
    {
        if (stats == null)
        {
            stats = GetComponent<PlayerStats>();
        }

        damageDealer = GetComponent<PlayerDamageDealer>();
        playerAugments = GetComponent<PlayerAugments>();
        wizardCombat = GetComponent<WizardCombat>();
    }

    // 공격 허용 여부 확인 후 투사체 발사
    public bool TryAttack()
    {
        if (NetworkPlayerCombat.TryRouteAttack(this))
        {
            return false;
        }

        // 필수 참조와 쿨타임 검사: 실패 시 발사하지 않음.
        if (projectilePrefab == null || projectileOrigin == null || damageDealer == null)
        {
            return false;
        }

        if (Time.time < nextAttackTime)
        {
            return false;
        }

        if (wizardCombat == null)
            wizardCombat = GetComponent<WizardCombat>();

        bool empoweredWizardAttack = wizardCombat != null && wizardCombat.IsOverdriveActive;
        float overdriveDamage = wizardCombat != null ? wizardCombat.BasicDamageMultiplier : 1f;
        float visualScale = wizardCombat != null ? wizardCombat.BasicVisualScale : 1f;
        int additionalPierces = wizardCombat != null ? wizardCombat.BasicAdditionalPierces : 0;
        int damage = Mathf.Max(1, Mathf.RoundToInt(AttackDamage * damageMultiplier * overdriveDamage));
        // 증강값으로 추가 발사 수와 전체 산탄 각도 산출.
        int extraProjectileCount = 0;
        int parallelExtraCount = 0;
        float spreadDegrees = 0f;

        if (playerAugments != null)
        {
            extraProjectileCount = Mathf.Max(0, Mathf.RoundToInt(
                playerAugments.GetCombatAugmentValue(PlayerCombatAugmentEffect.BasicProjectileCount)));
            parallelExtraCount = Mathf.Max(0, Mathf.RoundToInt(
                playerAugments.GetCombatAugmentValue(PlayerCombatAugmentEffect.BasicProjectileParallelCount)));
            spreadDegrees = Mathf.Max(0f, playerAugments.GetCombatAugmentSpread(
                PlayerCombatAugmentEffect.BasicProjectileCount));
        }

        PlayerProjectilePool pool = PlayerProjectilePool.GetOrCreate(damageDealer);
        int projectileCount = 1 + extraProjectileCount + parallelExtraCount;
        bool useParallelPattern = parallelExtraCount > 0;
        Vector3? parallelDirection = useParallelPattern
            ? projectilePrefab.ResolveAim(projectileOrigin.position, projectileOrigin.forward, maxDistance, transform)
            : (Vector3?)null;
        for (int shotIndex = 0; shotIndex < projectileCount; shotIndex++)
        {
            float yaw = !useParallelPattern && projectileCount > 1
                ? Mathf.Lerp(-spreadDegrees * 0.5f, spreadDegrees * 0.5f,
                    shotIndex / (float)(projectileCount - 1))
                : 0f;
            Quaternion yawRotation = Quaternion.AngleAxis(yaw, projectileOrigin.up);
            Vector3 spawnPosition = projectileOrigin.position;
            if (useParallelPattern)
            {
                float lateralOffset = (shotIndex - (projectileCount - 1) * 0.5f) * parallelProjectileSpacing;
                spawnPosition += projectileOrigin.right * lateralOffset;
            }

            // 발사 방향과 투사체 프리팹의 자체 회전을 함께 적용.
            Quaternion projectileRotation = yawRotation * projectileOrigin.rotation * projectilePrefab.transform.localRotation;
            Vector3 direction = yawRotation * projectileOrigin.forward;

            DamageProjectile projectile = pool.Rent(projectilePrefab, spawnPosition, projectileRotation);

            // 피해 주체, 피해 유형, 속도, 사거리, 진행 방향 전달.
            projectile.Initialize(
                damageDealer,
                PlayerDamageType.BasicAttack,
                damage,
                speed,
                maxDistance,
                direction,
                visualScale: visualScale,
                additionalPierces: additionalPierces,
                empoweredWizardAttack: empoweredWizardAttack, hasWizardVisual: wizardCombat != null, resolvedDirection: parallelDirection);
        }

        nextAttackTime = Time.time + AttackCooldown;
        // 성공적으로 발사한 뒤에만 다음 발사 가능 시각 갱신.
        return true;
    }

    private void OnValidate()
    {
        speed = Mathf.Max(0.1f, speed);
        maxDistance = Mathf.Max(0.1f, maxDistance);
        damageMultiplier = Mathf.Max(0.1f, damageMultiplier);
        attackCooldown = Mathf.Max(0.1f, attackCooldown);
        parallelProjectileSpacing = Mathf.Max(0.01f, parallelProjectileSpacing);
    }
}
