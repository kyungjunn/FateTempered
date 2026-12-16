using System.Collections.Generic;
using UnityEngine;

// 로컬 플레이어 또는 선택 중인 팀원의 증강 카드를 표시한다.
public class UIManager : MonoBehaviour
{
    public static UIManager Instance;

    [Header("Panels")]
    public AugmentPanelUI augmentPanelUI;
    public StatsPanelUI statsPanelUI;
    public LoadingPanelUI loadingPanelUI;

    private PlayerAugmentChoices choices;
    private NetworkPlayerProgress networkProgress;
    private NetworkPlayerProgress displayedNetworkPlayer;
    private int? displayedNetworkOffer;
    private bool? teammateChoosing;

    private void OnEnable()
    {
        GameManager.OnLocalPlayerChanged += Bind;
        Bind(GameManager.Instance?.CurrentPlayer);
    }

    private void Bind(GameObject player)
    {
        NetworkPlayerProgress progress = NetworkGameSession.IsNetworkSessionActive && player != null
            ? player.GetComponent<NetworkPlayerProgress>() : null;
        if (networkProgress != progress)
        {
            networkProgress = progress;
            if (displayedNetworkOffer.HasValue)
                HideAugmentPanel();
        }

        if (choices != null) choices.Changed -= ShowNextTicket;
        choices = player != null && !NetworkGameSession.IsNetworkSessionActive
            ? player.GetComponent<PlayerLevelSystem>()?.Choices : null;
        if (choices == null) return;
        choices.Changed += ShowNextTicket;
        if (choices.Ticket != 0) ShowNextTicket();
    }

    private void LateUpdate()
    {
        if (augmentPanelUI == null || !NetworkGameSession.IsAugmentSelectionPaused ||
            GameManager.Instance == null || !GameManager.Instance.IsNetworkCombatActive)
        {
            if (displayedNetworkOffer.HasValue) HideAugmentPanel();
            return;
        }

        bool canChoose = networkProgress != null && networkProgress.CanChoose;
        var teammate = FindTeammateOffer();
        NetworkPlayerProgress progress = canChoose ? networkProgress : teammate;
        int revision = progress != null ? progress.AvailableOfferRevision : 0;
        if (displayedNetworkPlayer == progress && displayedNetworkOffer == revision)
        {
            if (canChoose) RefreshTeammateStatus(teammate != null);
            return;
        }

        teammateChoosing = null;

        displayedNetworkPlayer = progress;
        displayedNetworkOffer = revision;
        augmentPanelUI.transform.SetAsLastSibling();
        augmentPanelUI.gameObject.SetActive(true);
        GameManager.Instance.SetCursor(true);
        if (revision == 0)
        {
            augmentPanelUI.Invalidate();
            return;
        }

        var options = new List<AugmentSO>(3);
        for (int slot = 0; slot < 3; slot++)
        {
            AugmentSO card = progress.GetChoice(slot);
            if (card != null) options.Add(card);
        }
        if (canChoose)
        {
            augmentPanelUI.ShowNetworkOffer(options,
                card => progress.TrySelectChoice(revision, card != null ? options.IndexOf(card) : 0));
            RefreshTeammateStatus(teammate != null);
        }
        else
        {
            var lobby = NetworkGameSession.Instance.Lobby;
            string name = lobby.TryGetMember(progress.OwnerClientId, out var member) ? member.DisplayName : "팀원";
            augmentPanelUI.ShowObservedOffer(options, name);
        }
    }

    // Keep the local offer and its input delay intact when only the other player changes.
    private void RefreshTeammateStatus(bool choosing)
    {
        var lobby = NetworkGameSession.Instance.Lobby;
        bool? next = lobby != null && lobby.Snapshot.MemberCount == 2 ? choosing : null;
        if (teammateChoosing == next) return;
        teammateChoosing = next;
        if (!next.HasValue)
        {
            augmentPanelUI.ShowTeammateStatus(null, false);
            return;
        }

        var roster = lobby.Snapshot;
        var other = roster.Member0.ClientId == networkProgress.OwnerClientId ? roster.Member1 : roster.Member0;
        augmentPanelUI.ShowTeammateStatus(other.DisplayName, choosing);
    }

    private static NetworkPlayerProgress FindTeammateOffer()
    {
        var players = NetworkGameSession.Instance.NetworkManager.SpawnManager?.PlayerObjects;
        if (players == null) return null;
        foreach (var player in players)
        {
            if (player != null && !player.IsOwner && player.TryGetComponent(out NetworkPlayerProgress progress) &&
                progress.AvailableOfferRevision != 0)
                return progress;
        }
        return null;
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
        HideAugmentPanel();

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
        HideAugmentPanel();

        if (HasActiveSession())
        {
            GameManager.Instance.ResumeGame();
        }
    }

    private void HideAugmentPanel()
    {
        displayedNetworkPlayer = null;
        displayedNetworkOffer = null;
        if (augmentPanelUI != null)
        {
            augmentPanelUI.Invalidate();
            augmentPanelUI.gameObject.SetActive(false);
        }
    }

    // 일시정지형 증강 패널의 오프라인 세션 한정
    private static bool HasActiveSession()
    {
        return !NetworkGameSession.IsNetworkSessionActive
            && GameManager.Instance != null && GameManager.Instance.IsActiveSession;
    }
}
