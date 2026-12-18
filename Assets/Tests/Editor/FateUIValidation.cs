using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class FateUIValidation
{
    private const string LabPath = "Assets/Scenes/UI/UI_DesignLab.unity";

    [MenuItem("Tools/Validation/Check Fate UI")]
    public static void Run()
    {
        var scene = SceneManager.GetSceneByPath(LabPath);
        bool opened = !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(LabPath, OpenSceneMode.Additive);
        try
        {
            var roots = scene.GetRootGameObjects();
            var lab = roots.SelectMany(r => r.GetComponentsInChildren<UIDesignLab>(true)).Single();
            var scaler = lab.GetComponent<CanvasScaler>();
            Require(lab.GetComponent<Canvas>().renderMode == RenderMode.ScreenSpaceOverlay &&
                lab.GetComponent<GraphicRaycaster>() && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize &&
                scaler.referenceResolution == new Vector2(1920, 1080) &&
                scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.MatchWidthOrHeight &&
                Mathf.Approximately(scaler.matchWidthOrHeight, .5f), "Canvas settings");
            Require(roots.SelectMany(r => r.GetComponentsInChildren<InputSystemUIInputModule>()).Single().actionsAsset,
                "Input actions");
            Require(lab.tabs.Length == lab.pages.Length && lab.pages.Count(p => p.activeSelf) == 1, "Lab pages");
            Require(lab.samples.All(s => s && s.icon) && lab.samples.Select(s => s.rarity).Distinct().Count() == 3,
                "Sample cards");
            Require(lab.skills.Length == lab.seconds.Length && lab.skills.Length == lab.cooldowns.Length &&
                lab.slots.Length == lab.items.Length, "Lab slots");
            CheckPanel(lab.offer);
            var main = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/MainCanvas.prefab");
            CheckPanel(main.GetComponentInChildren<AugmentPanelUI>(true));
            foreach (var id in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/UI/Fate/Prefabs" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(id);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(prefab.GetComponentsInChildren<Component>(true).All(c => c), path);
                Require(prefab.GetComponentsInChildren<UIThemeBinding>(true).All(b => b.theme), path + " theme");
            }
            Debug.Log("FATE_UI_PASS");
        }
        finally
        {
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }

    // 디자인 실험 씬 패널 연결 상태 검사
    private static void CheckPanel(AugmentPanelUI panel)
    {
        var serialized = new SerializedObject(panel);
        foreach (string field in new[] { "statusText", "skipButton", "observationLabel" })
            Require(serialized.FindProperty(field).objectReferenceValue, field);
        Require(panel.optionUIs.Count == 3, "Offer size");
        foreach (var option in panel.optionUIs)
        {
            var click = option.GetComponent<Button>().onClick;
            Require(option.titleText && option.rarityText && option.descText && option.iconImage &&
                option.GetComponent<CardPresentation>() && click.GetPersistentEventCount() == 1 &&
                click.GetPersistentTarget(0) == option && click.GetPersistentMethodName(0) == nameof(option.OnClick),
                "Augment card binding");
        }
    }

    private static void Require(bool condition, string context)
    {
        if (!condition) throw new InvalidOperationException("Fate UI validation failed — " + context);
    }
}
