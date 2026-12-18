using UnityEngine;

// 전투 시각과 서버가 확정한 개인별 적용 결과를 표시한다.
public sealed class NetworkGrowthHUD : MonoBehaviour
{
    private NetworkLobbyState.TeamQuestSnapshot lastQuest;
    private int lastRemaining;
    private GUIStyle style;
    internal string Caption { get; private set; }

    private void OnGUI()
    {
        var session = NetworkGameSession.Instance;
        var lobby = session?.Lobby;
        if (!NetworkGameSession.IsCombatRunning || NetworkGameSession.IsAugmentSelectionPaused ||
            lobby == null || lobby.TeamQuest.Goal <= 0) return;

        var quest = lobby.TeamQuest;
        bool active = quest.Phase == TeamQuestPhase.Active;
        int remaining = quest.RemainingSeconds(lobby.CombatTime);
        if (Caption == null || remaining != lastRemaining || !quest.Equals(lastQuest))
        {
            lastQuest = quest;
            lastRemaining = remaining;
            Caption = Describe(quest, remaining, session.IsHost);
        }

        style ??= new GUIStyle(GUI.skin.label)
        {
            fontSize = 13, richText = true, alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(12, 8, 4, 4)
        };
        var rect = new Rect(14, Screen.height * 0.35f, Mathf.Min(292, Screen.width - 28), active ? 82 : 66);
        Color previous = GUI.color;
        GUI.color = new Color(0.10f, 0.075f, 0.06f, 0.88f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
        GUI.Label(rect, Caption, style);
    }

    private string Describe(NetworkLobbyState.TeamQuestSnapshot quest, int seconds, bool host)
    {
        string title = quest.Objective switch
        {
            TeamQuestObjective.Damage => "팀 누적 피해",
            TeamQuestObjective.SharedKills => "협공 처치",
            _ => "팀 처치"
        };
        string goal = $"{title}   {quest.Progress}/{quest.Goal}";
        if (quest.Phase == TeamQuestPhase.Active)
        {
            string rule = quest.Objective switch
            {
                TeamQuestObjective.Damage => "적에게 실제로 준 피해를 합산합니다.",
                TeamQuestObjective.SharedKills => "두 명이 함께 공격한 적을 처치하세요.",
                _ => "팀원이 처치한 적을 합산합니다."
            };
            string penalty = quest.Penalty == TeamQuestPenalty.Skill ? "스킬 증강 1중첩 감소" : "증강 능력치 한 종류 25% 감소";
            return $"<color=#FFD095>{goal}   ·   {seconds}초</color>\n{rule}\n성공   {Reward(quest.Reward, quest.RewardAmount)}\n실패   {penalty}";
        }

        var effect = host ? quest.HostEffect : quest.GuestEffect;
        bool won = quest.Phase == TeamQuestPhase.Succeeded;
        string outcome = won ? "<color=#9CE7AB>성공</color>" : "<color=#FF9B88>실패</color>";
        string applied;
        if (won) applied = Reward(quest.Reward, (int)effect.Amount);
        else if (effect.Amount == 0) applied = "해당 증강 없음 · 손실 없음";
        else if (quest.Penalty == TeamQuestPenalty.Skill)
            applied = GetComponent<NetworkPlayerProgress>().QuestSkillName(effect.Index) + " -1중첩";
        else applied = $"{PlayerResultUI.GetStatName((AugmentType)effect.Index)} -{effect.Amount:0.###}";
        return $"{outcome}   {goal}\n{applied}\n다음 팀 퀘스트까지 {seconds}초";
    }

    private static string Reward(TeamQuestReward reward, int amount) => reward switch
    {
        TeamQuestReward.Heal => $"체력 +{amount}",
        TeamQuestReward.Augment => $"증강 선택권 +{amount}",
        _ => $"경험치 +{amount}"
    };
}
