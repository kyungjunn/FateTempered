using UnityEngine;

public class PlayerAttackStateBehaviour : StateMachineBehaviour
{
    // 공격 애니메이션 종료 → 플레이어 공격 상태 해제
    public override void OnStateExit(
        Animator animator,
        AnimatorStateInfo stateInfo,
        int layerIndex)
    {
        PlayerController controller =
            animator.GetComponentInParent<PlayerController>();

        if (controller != null)
        {
            controller.EndAttackState();
        }
    }
}