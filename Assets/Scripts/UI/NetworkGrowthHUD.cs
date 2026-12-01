using UnityEngine;
using UnityEngine.InputSystem;

// 협동 전투 성장 정보 표시
public sealed class NetworkGrowthHUD : MonoBehaviour
{
    private NetworkPlayerProgress progress;
    private void Awake() => progress = GetComponent<NetworkPlayerProgress>();

    private void Update()
    {
        if (!progress.CanChoose || Keyboard.current == null) return;
        if (Keyboard.current.digit1Key.wasPressedThisFrame) progress.SelectChoice(0);
        else if (Keyboard.current.digit2Key.wasPressedThisFrame) progress.SelectChoice(1);
        else if (Keyboard.current.digit3Key.wasPressedThisFrame) progress.SelectChoice(2);
    }

    private void OnGUI()
    {
        var lobby = NetworkGameSession.Instance?.Lobby;
        if (NetworkGameSession.IsCombatRunning && lobby != null && lobby.TeamQuest.Goal > 0)
        {
            var quest = lobby.TeamQuest;
            int remaining = Mathf.Max(0, Mathf.CeilToInt((float)(quest.Deadline - lobby.NetworkManager.ServerTime.Time)));
            string label = quest.Kills >= quest.Goal ? "팀 퀘스트 완료" :
                remaining > 0 ? $"팀 처치 · {remaining}초" : "팀 퀘스트 시간 종료";
            GUI.Box(new Rect(14, Screen.height * 0.35f, 240, 46),
                $"{label}  {quest.Kills}/{quest.Goal}\n보상  {quest.Experience} EXP");
        }
        if (!progress.CanChoose) return;
        const int width = 240;
        GUILayout.BeginArea(new Rect(Screen.width - width - 14, Screen.height * 0.35f, width, 170), GUI.skin.box);
        GUILayout.Label("레벨업 · 숫자 키로 증강 선택");
        if (progress.GetChoice(0) == null && GUILayout.Button("[1] 후보 없음 · 건너뛰기"))
            progress.SelectChoice(0);
        for (int slot = 0; slot < 3; slot++)
        {
            AugmentSO card = progress.GetChoice(slot);
            if (card != null && GUILayout.Button($"[{slot + 1}]  {card.GetDisplayName()}"))
                progress.SelectChoice(slot);
        }
        GUILayout.EndArea();
    }
}
