using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class CardPresentation : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    ISelectHandler, IDeselectHandler
{
    [SerializeField] private UIThemeBinding[] accents;
    [SerializeField] private Image glow;
    [SerializeField] private Image selectedMark;
    [SerializeField] private Sprite fallback;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private Button button;
    [SerializeField] private float entranceSeconds = .24f;
    [SerializeField] private float hoverScale = 1.04f;
    [SerializeField] private float disabledAlpha = .58f;
    private static readonly Regex Number = new(@"[+-]?\d+(?:\.\d+)?%?");
    private bool hovered, focused, selected, observing;
    private Vector3 restScale;
    private Coroutine motion;

    private void Awake() => restScale = transform.localScale;

    public void Bind(AugmentOptionUI option, AugmentSO data, bool readOnly)
    {
        selected = hovered = focused = false;
        observing = readOnly;
        var tone = data.rarity switch
        {
            RarityType.Legendary => UIThemeSO.Tone.Legendary,
            RarityType.Epic => UIThemeSO.Tone.Epic,
            RarityType.Rare => UIThemeSO.Tone.Rare,
            _ => UIThemeSO.Tone.Common
        };
        foreach (var accent in accents)
        {
            accent.tone = tone;
            accent.Apply();
        }
        option.iconImage.sprite = data.icon ? data.icon : fallback;
        option.rarityText.text = data.rarity.ToString().ToUpperInvariant();
        string hex = ColorUtility.ToHtmlStringRGB(accents[0].theme.Resolve(tone));
        option.descText.text = Number.Replace(data.description?.Trim() ?? "", $"<color=#{hex}>$0</color>");
        if (!Application.isPlaying || !isActiveAndEnabled) return;
        Refresh(false);
        // 관전 중 입장 애니메이션 생략 · 카드 즉시 표시
        if (!observing) Animate(restScale, entranceSeconds, true);
    }

    public void SetSelected(bool value)
    {
        selected = value;
        Refresh();
    }

    // 선택·포인터 상태에 맞춘 카드 강조
    public void Refresh(bool animate = true)
    {
        if (!isActiveAndEnabled || !Application.isPlaying) return;
        bool highlight = selected || (button.IsInteractable() && (hovered || focused));
        selectedMark.enabled = selected;
        glow.enabled = highlight;
        group.alpha = observing || selected || button.IsInteractable() ? 1 : disabledAlpha;
        if (!animate || observing) return;
        Vector3 target = restScale * (highlight ? hoverScale : 1);
        if (motion != null || target != transform.localScale) Animate(target, .12f, false);
    }

    private void Animate(Vector3 target, float duration, bool entering)
    {
        if (motion != null) StopCoroutine(motion);
        motion = StartCoroutine(Tween(target, duration, entering));
    }

    // 카드 상태 전환 애니메이션
    private IEnumerator Tween(Vector3 target, float duration, bool entering)
    {
        Vector3 start = entering ? restScale * .89f : transform.localScale;
        float opacity = group.alpha;
        for (float elapsed = 0; elapsed < duration; elapsed += Time.unscaledDeltaTime)
        {
            float t = Mathf.SmoothStep(0, 1, elapsed / duration);
            transform.localScale = Vector3.Lerp(start, target, t);
            if (entering) group.alpha = opacity * t;
            yield return null;
        }
        transform.localScale = target;
        if (entering) group.alpha = opacity;
        motion = null;
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        motion = null;
        transform.localScale = restScale;
    }

    public void OnPointerEnter(PointerEventData e) { hovered = true; Refresh(); }
    public void OnPointerExit(PointerEventData e) { hovered = false; Refresh(); }
    public void OnSelect(BaseEventData e) { focused = true; Refresh(); }
    public void OnDeselect(BaseEventData e) { focused = false; Refresh(); }
}
