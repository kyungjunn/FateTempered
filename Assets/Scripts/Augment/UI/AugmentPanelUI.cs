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
    [SerializeField] private TMP_FontAsset statusFont;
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
    private Vector2 statusAnchorMin;
    private Vector2 statusAnchorMax;
    private GameObject observationLabel;
    private System.Func<AugmentSO, bool> submitNetworkChoice;

    public bool IsBusy => state == PanelState.Loading;

    private void Awake()
    {
        EnsureStatusControls();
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
            optionUIs[i].Setup(augments[i]);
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
            RectTransform rect = statusText.rectTransform;
            rect.anchorMin = observing ? new Vector2(statusAnchorMin.x, 0.8f) : statusAnchorMin;
            rect.anchorMax = observing ? new Vector2(statusAnchorMax.x, 0.9f) : statusAnchorMax;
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

    // 상태 UI 확보
    private void EnsureStatusControls()
    {
        if (statusText == null)
        {
            TextMeshProUGUI existing = GetComponentInChildren<TextMeshProUGUI>(true);
            if (existing != null && existing.name == "StatusText")
            {
                statusText = existing;
            }
            else
            {
                GameObject textObject = new GameObject("StatusText", typeof(RectTransform));
                textObject.transform.SetParent(transform, false);
                RectTransform rect = textObject.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.1f, 0.08f);
                rect.anchorMax = new Vector2(0.9f, 0.18f);
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                statusText = textObject.AddComponent<TextMeshProUGUI>();
                statusText.alignment = TextAlignmentOptions.Center;
                statusText.fontSize = 24;
                statusText.color = Color.white;
            }
        }

        if (skipButton == null)
        {
            Button existingButton = GetComponentInChildren<Button>(true);
            if (existingButton != null && existingButton.name == "SkipButton")
            {
                skipButton = existingButton;
            }
            else
            {
                GameObject buttonObject = new GameObject("SkipButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                buttonObject.transform.SetParent(transform, false);
                RectTransform rect = buttonObject.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.35f, 0.02f);
                rect.anchorMax = new Vector2(0.65f, 0.08f);
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                skipButton = buttonObject.GetComponent<Button>();
                Image image = buttonObject.GetComponent<Image>();
                image.color = new Color(0.2f, 0.2f, 0.2f, 0.9f);
                GameObject labelObject = new GameObject("Text", typeof(RectTransform));
                labelObject.transform.SetParent(buttonObject.transform, false);
                TextMeshProUGUI label = labelObject.AddComponent<TextMeshProUGUI>();
                label.text = "이번 선택 건너뛰기";
                label.alignment = TextAlignmentOptions.Center;
                label.fontSize = 20;
                RectTransform labelRect = label.GetComponent<RectTransform>();
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = Vector2.zero;
                labelRect.offsetMax = Vector2.zero;
            }
        }

        if (statusFont != null)
        {
            statusText.font = statusFont;
            TextMeshProUGUI skipLabel = skipButton.GetComponentInChildren<TextMeshProUGUI>(true);
            if (skipLabel != null)
            {
                skipLabel.font = statusFont;
            }
        }

        statusText.richText = false;
        statusAnchorMin = statusText.rectTransform.anchorMin;
        statusAnchorMax = statusText.rectTransform.anchorMax;
        observationLabel = CreateObservationLabel();
        SetSkipVisible(false);
        SetStatus(string.Empty);
    }

    private GameObject CreateObservationLabel()
    {
        GameObject labelObject = new GameObject("ObservationLabel", typeof(RectTransform));
        labelObject.transform.SetParent(transform, false);
        RectTransform rect = (RectTransform)labelObject.transform;
        Vector2 topLeft = new Vector2(0f, 1f);
        rect.anchorMin = topLeft;
        rect.anchorMax = topLeft;
        rect.pivot = topLeft;
        rect.anchoredPosition = new Vector2(28f, -24f);
        rect.sizeDelta = new Vector2(160f, 40f);

        TextMeshProUGUI label = labelObject.AddComponent<TextMeshProUGUI>();
        label.font = statusText.font;
        label.fontSize = 24f;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.color = Color.white;
        label.raycastTarget = false;
        label.text = "관전 중";
        return labelObject;
    }
}
