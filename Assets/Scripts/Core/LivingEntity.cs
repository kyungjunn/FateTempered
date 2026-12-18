using System;
using UnityEngine;

public abstract class LivingEntity : MonoBehaviour, IDamageable
{
    private int? replicatedMaxHealth;
    protected abstract int LocalMaxHealth { get; }
    public int MaxHealth => replicatedMaxHealth ?? LocalMaxHealth;
    public int CurrentHealth { get; protected set; }
    public bool IsDead { get; protected set; }
    public event Action<int, int> OnHealthChanged;

    // 복제본의 이전 최대 체력이 새 대여의 로컬 체력을 덮어쓰지 않게 한다.
    protected void ResetHealthForReuse()
    {
        replicatedMaxHealth = null;
        IsDead = false;
        CurrentHealth = LocalMaxHealth;
    }

    public void TakeDamage(int damage) => ApplyDamage(damage);

    // 피해 확정 순서 · 방어 보정 → 잔여 체력 차감 → 사망 판정
    public (int actualDamage, bool lethal) ApplyDamage(int damage)
    {
        if (GameResult.HasResult || damage <= 0 || IsDead || CurrentHealth <= 0 || !NetworkAuthority.CanSimulate(gameObject))
            return default;

        int actualDamage = Mathf.Clamp(ResolveDamage(damage), 0, CurrentHealth);
        if (actualDamage == 0) return default;

        CurrentHealth -= actualDamage;
        bool lethal = CurrentHealth == 0;
        IsDead = lethal;
        NotifyHealthChanged();
        OnDamageApplied(actualDamage, lethal);
        return (actualDamage, lethal);
    }

    // 수신 체력 반영 · 최초 동기화 이후 피격 판정
    public void ApplyReplicatedHealth(int currentHealth, int maxHealth)
    {
        if (NetworkAuthority.CanSimulate(gameObject)) return;

        bool wasDead = IsDead;
        bool hit = replicatedMaxHealth.HasValue && currentHealth < CurrentHealth;
        replicatedMaxHealth = Mathf.Max(0, maxHealth);
        CurrentHealth = Mathf.Clamp(currentHealth, 0, MaxHealth);
        IsDead = CurrentHealth == 0;
        NotifyHealthChanged();
        OnSnapshotApplied(wasDead, hit);
    }

    protected virtual int ResolveDamage(int damage) => damage;
    protected abstract void OnDamageApplied(int actualDamage, bool lethal);
    protected abstract void OnSnapshotApplied(bool wasDead, bool hit);
    protected virtual void NotifyHealthChanged() => OnHealthChanged?.Invoke(CurrentHealth, MaxHealth);
}
