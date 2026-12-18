using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.AI;

// 서버 전용 적 시뮬레이션, 클라이언트는 NetworkTransform·NetworkAnimator·NetworkHealth로 표시
// 스폰 전·오프라인은 기존 적 컴포넌트 활성 상태 유지
public sealed class EnemyNetworkRole : NetworkBehaviour
{
    // 클라이언트 보스 공격 예고 표시 대상
    private BossEnemyAttack bossAttack;

    // 서버 전용 · 프리팹 기본값 보존 · 풀 반환 시 복구
    private NetworkTransform motion;
    private NetworkTickSystem ticks;
    private EnemyHealth health;
    private EnemyAttack attack;
    private Animator culledAnimator;
    private float basePosition, baseAngle;
    private int interval, remaining, fullFrame;

    // 보스·배회형은 기본 전송 유지 · 일반 몬스터만 거리별 조절
    private void Awake()
    {
        bossAttack = GetComponent<BossEnemyAttack>();
        if (bossAttack != null || !TryGetComponent<EnemyAI>(out _)) return;
        motion = GetComponent<NetworkTransform>();
        health = GetComponent<EnemyHealth>();
        attack = GetComponent<EnemyAttack>();
    }

    // 서버 내비게이션 위치 보정·클라이언트 AI 및 물리 시뮬레이션 차단
    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            // 활성 에이전트가 NavMesh 밖인 경우 반경 2 이내 유효 위치로 이동
            if (TryGetComponent(out NavMeshAgent agent) && agent.enabled && !agent.isOnNavMesh &&
                NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 2f, agent.areaMask))
            {
                agent.Warp(hit.position);
            }
            if (motion != null)
            {
                basePosition = motion.PositionThreshold;
                baseAngle = motion.RotAngleThreshold;
                interval = 1;
                remaining = 0;
                fullFrame = -1;
                ticks = NetworkManager.NetworkTickSystem;
                ticks.Tick += UpdateMotionThresholds;
            }
            return;
        }

        SetSimulation(false);
        // 게스트의 일반 적만 화면 밖 본 갱신 생략. 서버 공격 이벤트와 루트 모션은 유지한다.
        if (motion != null)
        {
            var animator = GetComponentInChildren<Animator>();
            if (animator != null && !animator.applyRootMotion &&
                animator.cullingMode == AnimatorCullingMode.AlwaysAnimate)
            {
                culledAnimator = animator;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            }
        }
    }

    // 풀 반환 전 틱 구독 해제 · 다음 스폰에 이전 거리 설정 전파 방지
    public override void OnNetworkDespawn()
    {
        if (culledAnimator != null)
        {
            culledAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            culledAnimator = null;
        }
        if (ticks == null) return;
        ticks.Tick -= UpdateMotionThresholds;
        ticks = null;
        if (motion != null) RestoreThresholds();
    }

    // 거리 경계 완충 · 접근 시 14/28m, 이탈 시 16/32m
    internal static int MotionInterval(int previous, float distanceSquared)
    {
        float near = previous == 1 ? 16f : 14f;
        float far = previous == 3 ? 28f : 32f;
        if (distanceSquared <= near * near) return 1;
        return distanceSquared > far * far ? 3 : 2;
    }

    // NGO 위치 검사 직전 · 모든 관찰자 중 가장 가까운 생존 플레이어 기준
    private void UpdateMotionThresholds()
    {
        // 저프레임 보정 · 한 프레임의 복수 틱에서 정밀 전송 기회 유지
        if (fullFrame == Time.frameCount) return;
        int next = health.IsDead || attack.IsAttackCycleActive ||
            !EnemyTargetRegistry.TryGetClosestSqrDistance(transform.position, out float distanceSquared)
            ? 1 : MotionInterval(interval, distanceSquared);

        // 구간 전환·정지 잔차 보정 · 30Hz 기준 1/2/3틱마다 기본 임계값 복원
        if (next != interval || remaining == 0)
        {
            interval = next;
            remaining = interval - 1;
            fullFrame = Time.frameCount;
            RestoreThresholds();
            return;
        }

        // 중간 틱 · 급이동과 급회전은 즉시 전송 허용
        remaining--;
        motion.PositionThreshold = Mathf.Max(basePosition, interval == 2 ? .20f : .35f);
        motion.RotAngleThreshold = Mathf.Max(baseAngle, interval == 2 ? 6f : 12f);
    }

    private void RestoreThresholds()
    {
        motion.PositionThreshold = basePosition;
        motion.RotAngleThreshold = baseAngle;
    }

    // AI·배회·충돌 가드·내비게이션 활성 제어, Rigidbody는 키네마틱 고정
    private void SetSimulation(bool simulate)
    {
        if (TryGetComponent(out EnemyAI ai)) ai.enabled = simulate;
        if (TryGetComponent(out PassiveEnemyRoamer roamer)) roamer.enabled = simulate;
        if (TryGetComponent(out BossPlayerCollisionGuard guard)) guard.enabled = simulate;
        if (TryGetComponent(out NavMeshAgent agent)) agent.enabled = simulate;
        if (TryGetComponent(out Rigidbody body)) body.isKinematic = true;
    }

    // 스폰된 서버만 강공격 예고 위치·표시 여부 전송
    public void SendStrongAttackIndicator(Vector3 center, bool show)
    {
        if (!IsSpawned || !IsServer) return;
        StrongAttackIndicatorRpc(center, show);
    }

    // 서버 → 서버 외 클라이언트: 보스 공격 예고 연출만 반영
    [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
    private void StrongAttackIndicatorRpc(Vector3 center, bool show)
    {
        if (bossAttack != null) bossAttack.ApplyReplicatedIndicator(center, show);
    }
}
