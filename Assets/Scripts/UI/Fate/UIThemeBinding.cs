using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Disable this component for a local Graphic color/font override.
[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Graphic))]
public sealed class UIThemeBinding : MonoBehaviour
{
    public UIThemeSO theme;
    public UIThemeSO.Tone tone;
    public bool title;
    [Range(0, 1)] public float opacity = 1;
    [SerializeField] private Selectable control;

    public void Apply()
    {
        if (!theme || !isActiveAndEnabled) return;
        var graphic = GetComponent<Graphic>();
        Color color = theme.Resolve(tone);
        color.a *= opacity;
        graphic.color = color;
        if (graphic is TMP_Text label)
        {
            var font = title ? theme.titleFont : theme.bodyFont;
            if (font && label.font != font) label.font = font;
        }
        if (control) control.colors = theme.interaction;
    }

    private void OnEnable()
    {
#if UNITY_EDITOR
        Subscribe();
#endif
        Apply();
    }

#if UNITY_EDITOR
    private UIThemeSO subscribed;

    private void Subscribe()
    {
        if (subscribed) subscribed.Changed -= Apply;
        subscribed = theme;
        if (subscribed) subscribed.Changed += Apply;
    }

    private void OnValidate()
    {
        UnityEditor.EditorApplication.delayCall -= Refresh;
        UnityEditor.EditorApplication.delayCall += Refresh;
    }

    private void Refresh()
    {
        if (!this || !isActiveAndEnabled) return;
        Subscribe();
        Apply();
    }

    private void OnDisable()
    {
        if (subscribed) subscribed.Changed -= Apply;
        UnityEditor.EditorApplication.delayCall -= Refresh;
    }
#endif
}
