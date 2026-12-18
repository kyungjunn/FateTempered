using UnityEngine;

// 협동 팀 퀘스트 정보 표시
public sealed class NetworkGrowthHUD : MonoBehaviour
{
    // 증강 선택 중 숨김 · 서버 전투 시각 기준 남은 시간
    private void OnGUI()
    {
        var lobby = NetworkGameSession.Instance?.Lobby;
        if (NetworkGameSession.IsCombatRunning && !NetworkGameSession.IsAugmentSelectionPaused &&
            lobby != null && lobby.TeamQuest.Goal > 0)
        {
            var quest = lobby.TeamQuest;
            int remaining = Mathf.Max(0, Mathf.CeilToInt((float)(quest.Deadline - lobby.CombatTime)));
            string label = quest.Kills >= quest.Goal ? "팀 퀘스트 완료" :
                remaining > 0 ? $"팀 처치 · {remaining}초" : "팀 퀘스트 시간 종료";
            GUI.Box(new Rect(14, Screen.height * 0.35f, 240, 46),
                $"{label}  {quest.Kills}/{quest.Goal}\n보상  {quest.Experience} EXP");
        }
    }
}
