using UnityEngine;

// 로컬 플레이어의 선택 상태를 패널에 표시한다.
public class UIManager : MonoBehaviour
{
    public static UIManager Instance;

    [Header("Panels")]
    public AugmentPanelUI augmentPanelUI;
    public StatsPanelUI statsPanelUI;
    public LoadingPanelUI loadingPanelUI;

    private PlayerAugmentChoices choices;

    private void OnEnable()
    {
        GameManager.OnLocalPlayerChanged += Bind;
        Bind(GameManager.Instance?.CurrentPlayer);
    }

    private void Bind(GameObject player)
    {
        if (choices != null) choices.Changed -= ShowNextTicket;
        choices = player != null && !NetworkGameSession.IsNetworkSessionActive
            ? player.GetComponent<PlayerLevelSystem>()?.Choices : null;
        if (choices == null) return;
        choices.Changed += ShowNextTicket;
        if (choices.Ticket != 0) ShowNextTicket();
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            // 중복 거부
            enabled = false;
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnDisable()
    {
        if (Instance != this) return;
        GameManager.OnLocalPlayerChanged -= Bind;
        Bind(null);
        bool resume = GameManager.Instance != null && GameManager.Instance.IsActiveSession;
        ClearSession(resume);
    }

    public void ShowLoadingUI(bool isShow)
    {
        if (loadingPanelUI == null)
        {
            return;
        }

        if (isShow)
        {
            loadingPanelUI.ResetLoadingUI();
            loadingPanelUI.gameObject.SetActive(true);
        }
        else
        {
            loadingPanelUI.gameObject.SetActive(false);
        }
    }

    // 화면과 비동기 표시만 정리한다. 선택권 수명은 플레이어가 관리한다.
    public void ClearSession(bool resume)
    {

        ShowLoadingUI(false);

        if (augmentPanelUI != null)
        {
            augmentPanelUI.Invalidate();
            augmentPanelUI.gameObject.SetActive(false);
        }

        if (resume && HasActiveSession())
        {
            GameManager.Instance.ResumeGame();
        }
    }

    private void ShowNextTicket()
    {
        if (!HasActiveSession())
        {
            ClearSession(false);
            return;
        }

        if (choices == null || choices.Ticket == 0 || augmentPanelUI == null || AugmentManager.Instance == null)
        {
            ClosePanelAndResume();
            return;
        }

        int currentTicketId = choices.Ticket;
        int sessionId = GameManager.Instance?.SessionId ?? 0;
        var options = choices.Options;
        augmentPanelUI.gameObject.SetActive(true);

        if (options.Count == 0)
        {
            augmentPanelUI.ShowExhausted("선택할 증강이 없습니다. 이번 선택을 건너뛰려면 확인하세요.", sessionId, currentTicketId);
        }
        else
        {
            augmentPanelUI.Setup(options, sessionId, currentTicketId);
        }

        if (HasActiveSession())
        {
            GameManager.Instance.PauseGame();
        }
    }

    private void ClosePanelAndResume()
    {

        if (augmentPanelUI != null)
        {
            augmentPanelUI.Invalidate();
            augmentPanelUI.gameObject.SetActive(false);
        }

        if (HasActiveSession())
        {
            GameManager.Instance.ResumeGame();
        }
    }

    // 일시정지형 증강 패널의 오프라인 세션 한정
    private static bool HasActiveSession()
    {
        return !NetworkGameSession.IsNetworkSessionActive
            && GameManager.Instance != null && GameManager.Instance.IsActiveSession;
    }
}
