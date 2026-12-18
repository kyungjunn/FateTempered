using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// 증강 선택 패널.
public class AugmentPanelUI : MonoBehaviour
{
    // 패널 진행 상태
    private enum PanelState
    {
        Closed,
        Observing,
        Ready,
        Loading,
        Failure,
        Exhausted
    }

    // 선택 방지 시간
    [SerializeField] private float selectionDelay = 0.35f;
    // 상태 안내
    [SerializeField] private TextMeshProUGUI statusText;
    [SerializeField] private GameObject observationLabel;
    // 선택 건너뛰기
    [SerializeField] private Button skipButton;

    // 증강 선택지
    public List<AugmentOptionUI> optionUIs;

    // 현재 선택 정보
    private PanelState state = PanelState.Closed;
    private Coroutine enableSelectionRoutine;
    private Coroutine applyRoutine;
    private int ticketId;
    private int sessionId;
    private bool consumed;
    private System.Func<AugmentSO, bool> submitNetworkChoice;

    public bool IsBusy => state == PanelState.Loading;

    private void Awake()
    {
        statusText.richText = false;
        SetSkipVisible(false);
        SetStatus(string.Empty);
        if (skipButton != null)
        {
            skipButton.onClick.AddListener(SkipCurrentTicket);
        }
    }

    // 선택지 초기화
    public void Setup(List<AugmentSO> augments, int session, int ticket)
    {
        sessionId = session;
        ticketId = ticket;
        submitNetworkChoice = null;
        ShowChoices(augments);
    }

    internal void ShowNetworkOffer(List<AugmentSO> augments, System.Func<AugmentSO, bool> submit)
    {
        if (augments.Count == 0)
            ShowExhausted("선택할 증강이 없습니다. 이번 선택을 건너뛰려면 확인하세요.", 0, 0);
        else
            ShowChoices(augments);
        submitNetworkChoice = submit;
    }

    // 관전 카드 표시 · 선택 권한 분리
    internal void ShowObservedOffer(List<AugmentSO> augments, string playerName)
    {
        StopRoutines();
        submitNetworkChoice = null;
        consumed = true;
        state = PanelState.Observing;
        ShowOptions(augments);
        SetSkipVisible(false);
        SetStatus(augments.Count > 0 ? $"{playerName} · 증강 선택 중" : $"{playerName} · 선택 가능한 증강 없음");
    }

    internal void ShowTeammateStatus(string playerName, bool choosing)
    {
        if (state != PanelState.Ready) return;
        SetStatus(playerName == null ? string.Empty :
            $"{playerName} · {(choosing ? "증강 선택 중" : "대기 중")}");
    }

    private void ShowChoices(List<AugmentSO> augments)
    {
        StopRoutines();
        consumed = false;
        state = PanelState.Ready;
        SetStatus(string.Empty);
        SetSkipVisible(false);
        ShowOptions(augments);
        enableSelectionRoutine = StartCoroutine(EnableSelectionAfterDelay());
    }

    // 선택지 소진 표시
    public void ShowExhausted(string message, int session, int ticket)
    {
        StopRoutines();
        submitNetworkChoice = null;
        sessionId = session;
        ticketId = ticket;
        consumed = false;
        state = PanelState.Exhausted;
        ShowOptions(null);
        SetStatus(message);
        SetSkipVisible(true);
        SetAllInteractable(false);
    }

    // 증강 선택
    public void Select(AugmentSO augment)
    {
        if (state != PanelState.Ready || augment == null || consumed)
        {
            return;
        }

        if (submitNetworkChoice != null && !submitNetworkChoice(augment)) return;

        foreach (var option in optionUIs) option.SetSelected(option.CurrentAugment == augment);
        ShowApplying();
        if (AudioManager.Instance != null)
        {
            AudioManager.Instance.PlayLevelUp();
        }

        if (submitNetworkChoice == null)
            applyRoutine = StartCoroutine(AugmentManager.Instance.SelectOffline(augment, sessionId, ticketId, ShowRetry));
    }

    private void ShowRetry(List<AugmentSO> next, string error)
    {
        if (next.Count == 0)
        {
            ShowExhausted("선택할 증강이 없습니다. 이번 선택을 건너뛰려면 확인하세요.", sessionId, ticketId);
            return;
        }

        state = PanelState.Failure;
        SetStatus(error);
        ShowOptions(next);
        enableSelectionRoutine = StartCoroutine(EnableSelectionAfterDelay());
    }

    // 현재 선택 건너뛰기
    public void SkipCurrentTicket()
    {
        if (consumed || state != PanelState.Exhausted)
        {
            return;
        }

        if (submitNetworkChoice != null)
        {
            if (submitNetworkChoice(null)) ShowApplying();
            return;
        }
        AugmentManager.Instance?.SkipExhausted(sessionId, ticketId);
    }

    private void ShowApplying()
    {
        state = PanelState.Loading;
        SetAllInteractable(false);
        SetSkipVisible(false);
        SetStatus("증강을 적용하는 중...");
    }

    // 패널 상태 무효화
    public void Invalidate()
    {
        StopRoutines();
        submitNetworkChoice = null;
        consumed = true;
        state = PanelState.Closed;
        ShowOptions(null);
        SetStatus(string.Empty);
        SetSkipVisible(false);
    }

    // 지연 후 입력 허용
    private IEnumerator EnableSelectionAfterDelay()
    {
        yield return new WaitForSecondsRealtime(selectionDelay);
        enableSelectionRoutine = null;

        if (state == PanelState.Loading || consumed)
        {
            yield break;
        }

        state = PanelState.Ready;
        SetAllInteractable(true);
    }

    // 선택지 표시
    private void ShowOptions(List<AugmentSO> augments)
    {
        for (int i = 0; i < optionUIs.Count; i++)
        {
            optionUIs[i].SetInteractable(false);
            optionUIs[i].gameObject.SetActive(false);
            optionUIs[i].Clear();
        }

        if (augments == null)
        {
            return;
        }

        for (int i = 0; i < augments.Count && i < optionUIs.Count; i++)
        {
            optionUIs[i].gameObject.SetActive(true);
            optionUIs[i].Setup(augments[i], state == PanelState.Observing);
            optionUIs[i].SetInteractable(false);
        }
    }

    private void SetAllInteractable(bool interactable)
    {
        for (int i = 0; i < optionUIs.Count; i++)
        {
            if (optionUIs[i].gameObject.activeSelf)
            {
                optionUIs[i].SetInteractable(interactable);
            }
        }
    }

    private void SetStatus(string message)
    {
        bool observing = state == PanelState.Observing;
        if (observationLabel != null) observationLabel.SetActive(observing);
        if (statusText != null)
        {
            statusText.text = message;
            statusText.gameObject.SetActive(!string.IsNullOrEmpty(message));
        }
    }

    private void SetSkipVisible(bool visible)
    {
        if (skipButton != null)
        {
            skipButton.gameObject.SetActive(visible);
        }
    }

    // 실행 중 코루틴 정리
    private void StopRoutines()
    {
        if (enableSelectionRoutine != null)
        {
            StopCoroutine(enableSelectionRoutine);
            enableSelectionRoutine = null;
        }

        if (applyRoutine != null)
        {
            StopCoroutine(applyRoutine);
            applyRoutine = null;
        }
    }

    private void OnDisable()
    {
        StopRoutines();
    }

    private void OnValidate()
    {
        selectionDelay = Mathf.Max(0f, selectionDelay);
    }
}
