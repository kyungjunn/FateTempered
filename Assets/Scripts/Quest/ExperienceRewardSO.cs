using UnityEngine;

[CreateAssetMenu(fileName = "ExperienceReward", menuName = "Game/Quest Rewards/Experience")]
public sealed class ExperienceRewardSO : QuestRewardSO
{
    public override string Description => $"경험치 {amount}";
    protected override bool CanApplyTo(GameObject player) => player.GetComponent<PlayerLevelSystem>() != null;
    // 경험치 보상 → 플레이어 성장 처리
    protected override float Grant(GameObject player)
    {
        player.GetComponent<PlayerLevelSystem>().AddExp(amount);
        return amount;
    }
}
