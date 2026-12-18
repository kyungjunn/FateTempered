using UnityEngine;

// 데미지를 입을 수 있는 모든 대상 인터페이스
public interface IDamageable
{
    // 공통 피격 진입점 · 대상별 피해 처리
    void TakeDamage(int damage);
}
