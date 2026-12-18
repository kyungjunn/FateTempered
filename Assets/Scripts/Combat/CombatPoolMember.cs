using UnityEngine;
using UnityEngine.AI;

// 프리팹의 초기 충돌 설정을 첫 생성 때만 캐시한다. NGO의 스폰/디스폰은 소유자가 담당한다.
public sealed class CombatPoolMember : MonoBehaviour
{
    private CombatSpawnPool.Bucket bucket;
    private bool rented;
    private EnemyHealth health;
    private EnemyAI ai;
    private EnemyAttack attack;
    private NavMeshAgent agent;
    private Animator animator;
    private Collider[] colliders;
    private bool[] enabledAtBirth;
    private bool agentEnabled;
    private bool aiEnabled;
    private BatSonicProjectile wave;

    // 최초 대여 · 충돌·이동 기본값 캐시
    internal void Bind(CombatSpawnPool.Bucket source)
    {
        bucket = source;
        rented = true;
        if (TryGetComponent(out wave)) return;
        health = GetComponent<EnemyHealth>();
        ai = GetComponent<EnemyAI>();
        attack = GetComponent<EnemyAttack>();
        agent = GetComponent<NavMeshAgent>();
        animator = GetComponentInChildren<Animator>();
        agentEnabled = agent.enabled;
        aiEnabled = ai.enabled;
        colliders = GetComponentsInChildren<Collider>(true);
        enabledAtBirth = System.Array.ConvertAll(colliders, c => c.enabled);
    }

    // 중복 반환 차단 · 예약 호출과 화염 표식 정리
    internal void Return()
    {
        if (!rented) return;
        rented = false;
        if (health != null)
        {
            health.CancelInvoke();
            if (TryGetComponent<NinjaFlameMark>(out _))
                foreach (var mark in GetComponents<NinjaFlameMark>()) mark.ClearForPool();
            if (WizardCombat.HasAgentControl(agent))
            {
                Destroy(gameObject);
                return;
            }
        }
        gameObject.SetActive(false);
        if (wave != null) wave.ResetForReuse();
        bucket.Store(this);
    }

    // 새 위치 기준 초기화 → 활성화 → 경로·속도 복구
    internal void Reactivate(Vector3 position, Quaternion rotation)
    {
        rented = true;
        transform.SetPositionAndRotation(position, rotation);
        if (health != null)
        {
            health.ResetForReuse();
            attack.ResetForReuse();
            ai.ResetForReuse(position);
            ai.enabled = aiEnabled;
            agent.enabled = agentEnabled;
            for (int i = 0; i < colliders.Length; i++)
                if (colliders[i] != null) colliders[i].enabled = enabledAtBirth[i];
        }
        gameObject.SetActive(true);
        if (animator != null) animator.Rebind();
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.ResetPath();
            agent.isStopped = false;
            agent.velocity = Vector3.zero;
        }
    }
}
