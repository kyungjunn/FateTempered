using TMPro;
using UnityEngine;
using UnityEngine.UI;

[CreateAssetMenu(menuName = "FateTempered/UI Theme")]
public sealed class UIThemeSO : ScriptableObject
{
    public enum Tone
    {
        Background, Panel, Frame, Accent, Text, Muted, Health, Mana, Experience,
        Common, Rare, Epic, Legendary, Dim, Button
    }

    public Color background, panel, frame, accent, text, muted, health, mana, experience;
    public Color common, rare, epic, legendary, dim, button;
    public TMP_FontAsset titleFont, bodyFont;
    public ColorBlock interaction = ColorBlock.defaultColorBlock;

    // 색상 역할별 테마 팔레트 조회
    public Color Resolve(Tone tone) => tone switch
    {
        Tone.Background => background, Tone.Panel => panel, Tone.Frame => frame,
        Tone.Accent => accent, Tone.Text => text, Tone.Muted => muted,
        Tone.Health => health, Tone.Mana => mana, Tone.Experience => experience,
        Tone.Common => common, Tone.Rare => rare, Tone.Epic => epic,
        Tone.Legendary => legendary, Tone.Dim => dim, Tone.Button => button,
        _ => text
    };

#if UNITY_EDITOR
    public event System.Action Changed;

    private void OnValidate()
    {
        UnityEditor.EditorApplication.delayCall -= Notify;
        UnityEditor.EditorApplication.delayCall += Notify;
    }

    private void Notify() => Changed?.Invoke();
#endif
}
