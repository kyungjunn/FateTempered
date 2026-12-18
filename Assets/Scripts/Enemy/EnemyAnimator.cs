using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
// Enemy AI 상태와 NavMeshAgent 이동 값을 Animator 파라미터에 반영
public class EnemyAnimator : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private NavMeshAgent agent;
    [SerializeField] private float moveSpeedDampTime = 0.1f;

    private EnemyAttack enemyAttack;
    private NetworkAnimator networkAnimator;
    private bool quantizeMovement;
    private float smoothedSpeed;
    private int speedStep;
    private const int SpeedSteps = 16;

    private static readonly int MoveSpeedHash = Animator.StringToHash("MoveSpeed");
    private static readonly int AttackHash = Animator.StringToHash("Attack");
    private static readonly int StrongAttackHash = Animator.StringToHash("StrongAttack");
    private static readonly int HitHash = Animator.StringToHash("Hit");
    private static readonly int DeathHash = Animator.StringToHash("Death");

    private void Awake()
    {
        if (animator == null)
        {
            // 크기 조절용 자식 모델에 Animator가 있는 적도 같은 제어 코드를 사용
            animator = GetComponentInChildren<Animator>();
        }

        if (agent == null)
        {
            agent = GetComponent<NavMeshAgent>();
        }

        enemyAttack = GetComponent<EnemyAttack>();
        networkAnimator = GetComponentInChildren<NetworkAnimator>();
        quantizeMovement = TryGetComponent<EnemyAI>(out _) && !(enemyAttack is BossEnemyAttack);
    }

    private void OnEnable()
    {
        smoothedSpeed = 0f;
        speedStep = -1;
    }

    private void Update()
    {
        // 클라이언트는 NetworkAnimator가 서버 MoveSpeed를 복제한다.
        if (animator == null || agent == null || !NetworkAuthority.CanSimulate(gameObject))
        {
            return;
        }

        float moveSpeed = 0f;

        // 실제 이동 속도를 0~1 값으로 변환해 이동 애니메이션에 전달
        if (agent.enabled && agent.speed > 0.01f)
        {
            moveSpeed = Mathf.Clamp01(agent.velocity.magnitude / agent.speed);
        }

        if (!quantizeMovement || networkAnimator == null || !networkAnimator.IsSpawned)
        {
            animator.SetFloat(MoveSpeedHash, moveSpeed, moveSpeedDampTime, Time.deltaTime);
            return;
        }

        // NetworkAnimator는 float의 미세한 변화도 전송한다. 이동 연출만 1/16 간격으로 갱신한다.
        float blend = moveSpeedDampTime > 0f ? 1f - Mathf.Exp(-Time.deltaTime / moveSpeedDampTime) : 1f;
        smoothedSpeed = Mathf.Lerp(smoothedSpeed, moveSpeed, blend);
        int step = Mathf.RoundToInt(smoothedSpeed * SpeedSteps);
        if (step == speedStep) return;
        speedStep = step;
        animator.SetFloat(MoveSpeedHash, (float)step / SpeedSteps);
    }

    public void PlayAttack()
    {
        SetTrigger(AttackHash);
    }

    public void PlayStrongAttack()
    {
        ResetTrigger(AttackHash);
        SetTrigger(StrongAttackHash);
    }

    public void PlayHit()
    {
        SetTrigger(HitHash);
    }

    public void PlayDeath()
    {
        SetTrigger(DeathHash);
    }

    public void ApplyAttackDamageFromAnimationEvent()
    {
        enemyAttack?.ApplyAttackDamageFromAnimationEvent();
    }

    // 일부 공격 클립이 OnAttackHit 이벤트 이름을 사용해도 같은 타격 처리로 연결
    public void OnAttackHit()
    {
        enemyAttack?.OnAttackHit();
    }

    // 공격·피격 트리거 · 로컬 재생과 서버 복제 분기
    private void SetTrigger(int triggerHash)
    {
        if (animator == null)
        {
            return;
        }

        if (networkAnimator != null && networkAnimator.IsSpawned)
        {
            // 서버만 트리거를 복제한다. 클라이언트 사망 연출은 NetworkHealth 경로가 담당.
            if (networkAnimator.IsServer) networkAnimator.SetTrigger(triggerHash);
            return;
        }

        animator.SetTrigger(triggerHash);
    }

    private void ResetTrigger(int triggerHash)
    {
        if (animator == null) return;
        if (networkAnimator != null && networkAnimator.IsSpawned)
        {
            if (networkAnimator.IsServer) networkAnimator.ResetTrigger(triggerHash);
            return;
        }
        animator.ResetTrigger(triggerHash);
    }

    private void OnValidate()
    {
        moveSpeedDampTime = Mathf.Max(0f, moveSpeedDampTime);
    }
}
