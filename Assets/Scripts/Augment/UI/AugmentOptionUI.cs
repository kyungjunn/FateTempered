using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class AugmentOptionUI : MonoBehaviour
{
    [SerializeField] private Button button;
    [SerializeField] private CardPresentation presentation;

    public Image iconImage;
    public Image backgroundImage;

    public TextMeshProUGUI titleText;
    public TextMeshProUGUI descText;
    public TextMeshProUGUI rarityText;

    private AugmentSO currentAugment;
    private AugmentPanelUI panel;

    private void Awake()
    {
        CacheButton();
        panel = GetComponentInParent<AugmentPanelUI>(true);
    }

    public void Setup(AugmentSO augment) => Setup(augment, false);

    internal void Setup(AugmentSO augment, bool readOnly)
    {
        currentAugment = augment;

        if (titleText != null)
        {
            titleText.text = augment != null ? augment.GetDisplayName() : string.Empty;
        }

        if (augment == null)
        {
            descText.text = rarityText.text = string.Empty;
            iconImage.sprite = null;
            return;
        }

        presentation.Bind(this, augment, readOnly);
    }

    public AugmentSO CurrentAugment => currentAugment;

    // 슬롯 재사용 · 이전 카드 연결 해제
    public void Clear()
    {
        Setup(null);
    }

    public void SetInteractable(bool interactable)
    {
        CacheButton();

        if (button != null)
        {
            if (button.interactable == interactable) return;
            button.interactable = interactable;
            presentation?.Refresh();
        }
    }

    public void SetSelected(bool selected) => presentation?.SetSelected(selected);

    // 카드 선택 입력 전달
    public void OnClick()
    {
        CacheButton();

        if (button != null && !button.interactable)
        {
            return;
        }

        if (panel == null)
        {
            panel = GetComponentInParent<AugmentPanelUI>(true);
        }

        panel?.Select(currentAugment);
    }

    private void CacheButton()
    {
        if (button == null)
        {
            button = GetComponentInChildren<Button>(true);
        }
    }
}
