using UnityEngine;

[CreateAssetMenu(fileName = "AugmentChoiceReward", menuName = "Game/Quest Rewards/Augment Choice")]
public sealed class AugmentChoiceRewardSO : QuestRewardSO
{
    public override string Description => $"증강 선택 {amount}회";
    // 활성 세션·현재 플레이어
    protected override bool CanApplyTo(GameObject player) => player.GetComponent<PlayerLevelSystem>() != null
        && AugmentManager.Instance != null
        && GameManager.Instance != null
        && GameManager.Instance.IsActiveSession
        && GameManager.Instance.CurrentPlayer == player;
    // 보상으로 개인 증강 선택권 지급
    protected override float Grant(GameObject player)
    {
        player.GetComponent<PlayerLevelSystem>().GrantChoices(amount);
        return amount;
    }
}
