using UnityEngine;

// 시전자별 화상 · 돌진 적중 시 표식 소모
public sealed class NinjaFlameMark : MonoBehaviour
{
    private const float Lifetime = 3f;
    private PlayerSkillController owner;
    private EnemyHealth target;
    private int burnDamage;
    private float expires;
    private float nextTick;
    private bool marked;

    // 시전자별 화염 표식 갱신 · 지속시간 연장
    internal static void Refresh(EnemyHealth enemy, PlayerSkillController caster, int burn, bool mark)
    {
        if ((!mark && burn <= 0) || enemy.IsDead) return;
        var effect = Find(enemy, caster);
        if (effect == null)
        {
            effect = enemy.gameObject.AddComponent<NinjaFlameMark>();
            effect.owner = caster;
            effect.target = enemy;
            effect.nextTick = Time.time + 1f;
            caster.ActiveSkillsCancelled += effect.Clear;
        }
        effect.expires = Time.time + Lifetime;
        effect.marked = mark;
        effect.burnDamage = burn;
    }

    // 유효한 표식 한 번만 소비
    internal static bool Consume(EnemyHealth enemy, PlayerSkillController caster)
    {
        var effect = Find(enemy, caster);
        if (effect == null || !effect.marked || Time.time > effect.expires) return false;
        effect.marked = false;
        return true;
    }

    private static NinjaFlameMark Find(EnemyHealth enemy, PlayerSkillController caster)
    {
        foreach (var effect in enemy.GetComponents<NinjaFlameMark>())
            if (effect.enabled && effect.owner == caster) return effect;
        return null;
    }

    private void Update()
    {
        if (owner == null || owner.IsSessionEnded || owner.IsPlayerDead || target.IsDead || !NetworkAuthority.IsCombatReady)
        {
            Clear();
            return;
        }

        if (Time.timeScale <= 0f) return;

        while (burnDamage > 0 && nextTick <= expires && nextTick <= Time.time && !target.IsDead)
        {
            nextTick += 1f;
            owner.DamageDealer.DealDamage(target, burnDamage, PlayerDamageType.Skill);
        }
        if (Time.time >= expires) Clear();
    }

    internal void ClearForPool()
    {
        if (enabled) Clear();
    }

    private void Clear()
    {
        enabled = false;
        if (owner != null) owner.ActiveSkillsCancelled -= Clear;
        Destroy(this);
    }

    private void OnDestroy()
    {
        if (owner != null) owner.ActiveSkillsCancelled -= Clear;
    }
}
