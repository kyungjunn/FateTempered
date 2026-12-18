using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// 결과 화면 생성 · 팀원별 전투 기록 배치
public static class ResultUISetup
{
    private const string PrefabPath = "Assets/Prefabs/UI/MainCanvas.prefab";
    private const string FontPath = "Assets/Fonts/양진체v0.93 SDF.asset";
    private const string PortraitFolder = "Assets/Images/CharacterPortraits/";
    private static readonly Color OverlayColor = new Color32(32, 28, 27, 255);
    private static readonly Color FrameColor = new Color32(44, 36, 33, 255);
    private static readonly Color ColumnColor = new Color32(53, 43, 38, 255);
    private static readonly Color InsetColor = new Color32(39, 31, 28, 255);
    private static readonly Color AccentColor = new Color32(241, 171, 99, 255);
    private static readonly Color TextColor = new Color32(255, 241, 218, 255);
    private static readonly Color MutedTextColor = new Color32(209, 185, 165, 255);

    [MenuItem("Tools/UI/Build Result UI")]
    public static void BuildResultUI()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play mode before rebuilding the result UI.");

        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null)
            throw new InvalidOperationException("The existing Korean UI font is missing: " + FontPath);

        Sprite swordPortrait = LoadPortrait("Sword");
        Sprite ninjaPortrait = LoadPortrait("Ninja");
        Sprite wizardPortrait = LoadPortrait("Wizard");
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            throw new InvalidOperationException("The MainCanvas prefab is missing: " + PrefabPath);

        GameObject prefabRoot = null;
        try
        {
            prefabRoot = PrefabUtility.LoadPrefabContents(PrefabPath);
            if (prefabRoot == null)
                throw new InvalidOperationException("Could not load prefab contents: " + PrefabPath);

            CanvasScaler scaler = prefabRoot.GetComponent<CanvasScaler>();
            if (scaler == null)
                throw new InvalidOperationException("MainCanvas must have a CanvasScaler.");
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            RemoveOwnedChild(prefabRoot.transform, "ResultPanel");
            RemoveOwnedChild(prefabRoot.transform, "RevivalCountdownPanel");

            ResultPanelUI resultView = prefabRoot.GetComponent<ResultPanelUI>();
            if (resultView == null)
                resultView = prefabRoot.AddComponent<ResultPanelUI>();
            RevivalCountdownUI countdownView = prefabRoot.GetComponent<RevivalCountdownUI>();
            if (countdownView == null)
                countdownView = prefabRoot.AddComponent<RevivalCountdownUI>();

            RectTransform countdownPanel = BuildCountdownPanel(prefabRoot.transform, font);
            RectTransform resultPanel = BuildResultPanel(prefabRoot.transform, font,
                swordPortrait, ninjaPortrait, wizardPortrait);
            resultPanel.SetAsLastSibling();

            BindResultView(resultView, resultPanel.gameObject,
                GetChildText(resultPanel, "ResultStatusText"), GetChildText(resultPanel, "MatchDurationText"),
                GetChildButton(resultPanel, "ReturnToLobbyButton"), GetChildButton(resultPanel, "LeaveResultButton"),
                GetChildButton(resultPanel, "RestartOfflineButton"), GetChildButton(resultPanel, "ReturnOfflineMenuButton"),
                resultPanel.GetComponentsInChildren<PlayerResultUI>(true));
            BindCountdownView(countdownView, countdownPanel.gameObject,
                GetChildText(countdownPanel, "RevivalCountdownText"));

            if (PrefabUtility.SaveAsPrefabAsset(prefabRoot, PrefabPath) == null)
                throw new InvalidOperationException("Failed to save the result UI into " + PrefabPath);
            Debug.Log("RESULT_UI_BUILT: MainCanvas now contains the result overlay and revival countdown UI.");
        }
        finally
        {
            if (prefabRoot != null)
                PrefabUtility.UnloadPrefabContents(prefabRoot);
        }
    }

    private static Sprite LoadPortrait(string character)
    {
        string path = PortraitFolder + character + "Idle.png";
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null)
            throw new InvalidOperationException("Missing character portrait sprite: " + path);
        return sprite;
    }

    private static void RemoveOwnedChild(Transform parent, string childName)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform child = parent.GetChild(i);
            if (child.name == childName)
                Object.DestroyImmediate(child.gameObject);
        }
    }

    private static RectTransform BuildCountdownPanel(Transform parent, TMP_FontAsset font)
    {
        const float width = 660f;
        const float height = 66f;
        RectTransform panel = Box(parent, "RevivalCountdownPanel", (1280f - width) * 0.5f, 18f,
            width, height, new Color32(53, 43, 38, 245));
        TMP_Text text = Label(panel, "RevivalCountdownText", "", 12f, 7f,
            width - 24f, height - 14f, 21f, font, TextColor, true);
        text.alignment = TextAlignmentOptions.Center;
        return panel;
    }

    private static RectTransform BuildResultPanel(Transform parent, TMP_FontAsset font,
        Sprite swordPortrait, Sprite ninjaPortrait, Sprite wizardPortrait)
    {
        RectTransform panel = FullScreenPanel(parent, "ResultPanel", OverlayColor);
        panel.gameObject.SetActive(false);
        Box(panel, "ResultFrame", 24f, 16f, 1232f, 688f, FrameColor).GetComponent<Image>().raycastTarget = false;

        Label(panel, "ResultTitle", "전투 종료", 52f, 31f, 620f, 42f,
            31f, font, TextColor, true).overflowMode = TextOverflowModes.Overflow;
        TMP_Text status = Label(panel, "ResultStatusText", "전투 결과를 확인하세요.", 52f, 76f,
            805f, 30f, 18f, font, MutedTextColor, false);
        TMP_Text duration = Label(panel, "MatchDurationText", "경기 시간: 00:00", 875f, 38f,
            353f, 42f, 22f, font, TextColor, true);
        duration.alignment = TextAlignmentOptions.MidlineRight;
        Box(panel, "HeaderDivider", 52f, 116f, 1176f, 2f, AccentColor).GetComponent<Image>().raycastTarget = false;

        BuildPlayerColumn(panel, "PlayerColumn0", 56f, 130f,
            swordPortrait, swordPortrait, ninjaPortrait, wizardPortrait, font);
        BuildPlayerColumn(panel, "PlayerColumn1", 674f, 130f,
            ninjaPortrait, swordPortrait, ninjaPortrait, wizardPortrait, font);
        BuildButton(panel, "ReturnToLobbyButton", "로비로 돌아가기", 164f, 638f, 220f, 54f, font);
        BuildButton(panel, "LeaveResultButton", "나가기", 398f, 638f, 220f, 54f, font);
        BuildButton(panel, "RestartOfflineButton", "다시 시작", 662f, 638f, 220f, 54f, font);
        BuildButton(panel, "ReturnOfflineMenuButton", "메뉴로 돌아가기", 896f, 638f, 220f, 54f, font);

        return panel;
    }

    // 참가자별 결과 열 · 전투 통계와 증강 목록
    private static void BuildPlayerColumn(Transform parent, string name, float x, float y,
        Sprite portrait, Sprite swordPortrait, Sprite ninjaPortrait, Sprite wizardPortrait,
        TMP_FontAsset font)
    {
        RectTransform column = Box(parent, name, x, y, 550f, 486f, ColumnColor);
        Image portraitImage = Box(column, "Portrait", 16f, 14f, 88f, 88f, Color.white)
            .GetComponent<Image>();
        portraitImage.sprite = portrait;
        portraitImage.preserveAspect = true;
        portraitImage.raycastTarget = false;

        PlayerResultUI view = column.gameObject.AddComponent<PlayerResultUI>();
        TMP_Text playerName = Label(column, "PlayerNameText", "플레이어", 118f, 14f,
            414f, 32f, 22f, font, TextColor, true);
        TMP_Text champion = Label(column, "ChampionText", "캐릭터: —", 118f, 48f,
            414f, 24f, 16f, font, MutedTextColor, false);
        TMP_Text clientId = Label(column, "ClientIdText", "플레이어 ID: —", 118f, 74f,
            414f, 22f, 14f, font, MutedTextColor, false);

        AddSectionTitle(column, "CombatStatsHeading", "전투 기록", 16f, 110f, font);
        TMP_Text damage = StatLabel(column, "DamageDealtText", "누적 피해량: 0", 16f, 137f, 253f, font);
        TMP_Text kills = StatLabel(column, "KillsText", "처치: 0", 281f, 137f, 253f, font);
        TMP_Text level = StatLabel(column, "LevelText", "최종 레벨: 0", 16f, 163f, 253f, font);
        TMP_Text aliveTime = StatLabel(column, "AliveTimeText", "생존 시간: 00:00", 281f, 163f, 253f, font);

        AddSectionTitle(column, "FinalStatsHeading", "최종 능력치", 16f, 195f, font);
        TMP_Text attackDamage = StatLabel(column, "AttackDamageText", "공격력: 0", 16f, 222f, 166f, font);
        TMP_Text maxHp = StatLabel(column, "MaxHpText", "최대 체력: 0", 190f, 222f, 166f, font);
        TMP_Text defense = StatLabel(column, "DefenseText", "방어력: 0", 364f, 222f, 170f, font);
        TMP_Text moveSpeed = StatLabel(column, "MoveSpeedText", "이동 속도: 0", 16f, 248f, 253f, font);
        TMP_Text attackSpeed = StatLabel(column, "AttackSpeedText", "공격 속도: 0", 281f, 248f, 253f, font);

        AddSectionTitle(column, "AugmentHeading", "획득 증강", 16f, 282f, font);
        RectTransform augmentContent;
        Image augmentIcon;
        TMP_Text augmentText;
        TMP_Text noAugments;
        BuildAugmentScroll(column, font, out augmentContent, out augmentIcon, out augmentText, out noAugments);

        SerializedObject serialized = new SerializedObject(view);
        Bind(serialized, "playerNameText", playerName);
        Bind(serialized, "championText", champion);
        Bind(serialized, "clientIdText", clientId);
        Bind(serialized, "portraitImage", portraitImage);
        Bind(serialized, "swordPortrait", swordPortrait);
        Bind(serialized, "ninjaPortrait", ninjaPortrait);
        Bind(serialized, "wizardPortrait", wizardPortrait);
        Bind(serialized, "damageDealtText", damage);
        Bind(serialized, "killsText", kills);
        Bind(serialized, "levelText", level);
        Bind(serialized, "aliveTimeText", aliveTime);
        Bind(serialized, "attackDamageText", attackDamage);
        Bind(serialized, "maxHpText", maxHp);
        Bind(serialized, "defenseText", defense);
        Bind(serialized, "moveSpeedText", moveSpeed);
        Bind(serialized, "attackSpeedText", attackSpeed);
        Bind(serialized, "augmentListContent", augmentContent);
        Bind(serialized, "augmentRowTemplate", augmentIcon.transform.parent.gameObject);
        Bind(serialized, "augmentRowIcon", augmentIcon);
        Bind(serialized, "augmentRowText", augmentText);
        Bind(serialized, "noAugmentsText", noAugments);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void BuildAugmentScroll(Transform parent, TMP_FontAsset font,
        out RectTransform content, out Image rowIcon, out TMP_Text rowText, out TMP_Text noAugmentsText)
    {
        RectTransform scrollRoot = Box(parent, "AugmentScrollView", 16f, 309f, 518f, 163f, InsetColor);
        ScrollRect scroll = scrollRoot.gameObject.AddComponent<ScrollRect>();
        RectTransform viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D))
            .GetComponent<RectTransform>();
        viewport.SetParent(scrollRoot, false);
        Place(viewport, 8f, 7f, 502f, 149f);
        Image viewportImage = viewport.GetComponent<Image>();
        viewportImage.color = new Color32(38, 31, 28, 255);
        viewportImage.raycastTarget = false;

        content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup),
            typeof(ContentSizeFitter)).GetComponent<RectTransform>();
        content.SetParent(viewport, false);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;
        VerticalLayoutGroup layout = content.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(2, 2, 2, 2);
        layout.spacing = 4f;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        ContentSizeFitter fitter = content.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        RectTransform row = Box(content, "AugmentRowTemplate", 0f, 0f, 502f, 34f,
            new Color32(53, 43, 38, 255));
        row.gameObject.SetActive(false);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;
        HorizontalLayoutGroup rowLayout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        rowLayout.padding = new RectOffset(6, 6, 2, 2);
        rowLayout.spacing = 8f;
        rowLayout.childAlignment = TextAnchor.MiddleLeft;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;
        rowLayout.childForceExpandWidth = false;
        rowLayout.childForceExpandHeight = true;
        row.GetComponent<Image>().raycastTarget = false;

        RectTransform iconRect = new GameObject("Icon", typeof(RectTransform), typeof(Image))
            .GetComponent<RectTransform>();
        iconRect.SetParent(row, false);
        rowIcon = iconRect.GetComponent<Image>();
        rowIcon.preserveAspect = true;
        rowIcon.raycastTarget = false;
        LayoutElement iconLayout = iconRect.gameObject.AddComponent<LayoutElement>();
        iconLayout.preferredWidth = 28f;
        iconLayout.preferredHeight = 28f;
        iconLayout.flexibleWidth = 0f;

        rowText = Label(row, "Text", "증강 이름", 0f, 0f, 430f, 30f,
            15f, font, TextColor, false);
        LayoutElement textLayout = rowText.gameObject.AddComponent<LayoutElement>();
        textLayout.minWidth = 0f;
        textLayout.preferredHeight = 30f;
        textLayout.flexibleWidth = 1f;

        noAugmentsText = Label(viewport, "NoAugmentsText", "증강 없음", 0f, 0f,
            502f, 149f, 16f, font, MutedTextColor, false);
        RectTransform noAugmentsRect = (RectTransform)noAugmentsText.transform;
        noAugmentsRect.anchorMin = Vector2.zero;
        noAugmentsRect.anchorMax = Vector2.one;
        noAugmentsRect.pivot = new Vector2(0.5f, 0.5f);
        noAugmentsRect.offsetMin = Vector2.zero;
        noAugmentsRect.offsetMax = Vector2.zero;
        noAugmentsText.alignment = TextAlignmentOptions.Center;
        noAugmentsText.raycastTarget = false;

        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.inertia = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.verticalNormalizedPosition = 1f;
    }

    private static void AddSectionTitle(Transform parent, string name, string text, float x,
        float y, TMP_FontAsset font)
    {
        Label(parent, name, text, x, y, 518f, 22f, 16f, font, AccentColor, true)
            .overflowMode = TextOverflowModes.Overflow;
    }

    private static TMP_Text StatLabel(Transform parent, string name, string text,
        float x, float y, float width, TMP_FontAsset font)
    {
        return Label(parent, name, text, x, y, width, 24f, 15.5f, font, TextColor, false);
    }

    private static RectTransform FullScreenPanel(Transform parent, string name, Color color)
    {
        RectTransform rect = Box(parent, name, 0f, 0f, 1280f, 720f, color);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.GetComponent<Image>().raycastTarget = true;
        return rect;
    }

    private static RectTransform Box(Transform parent, string name, float x, float y,
        float width, float height, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        Place(rect, x, y, width, height);
        go.GetComponent<Image>().color = color;
        return rect;
    }

    private static TMP_Text Label(Transform parent, string name, string value,
        float x, float y, float width, float height, float size, TMP_FontAsset font,
        Color color, bool bold)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        Place(rect, x, y, width, height);
        TMP_Text text = go.GetComponent<TextMeshProUGUI>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.color = color;
        text.richText = false;
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    private static Button BuildButton(Transform parent, string name, string caption,
        float x, float y, float width, float height, TMP_FontAsset font)
    {
        RectTransform rect = Box(parent, name, x, y, width, height, Color.white);
        Image image = rect.GetComponent<Image>();
        image.raycastTarget = true;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        Navigation navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color32(113, 72, 49, 255);
        colors.highlightedColor = new Color32(152, 98, 66, 255);
        colors.pressedColor = new Color32(92, 55, 41, 255);
        colors.selectedColor = colors.highlightedColor;
        colors.disabledColor = new Color32(87, 72, 61, 204);
        button.colors = colors;
        TMP_Text label = Label(rect, "Label", caption, 10f, 0f, width - 20f, height,
            18f, font, TextColor, true);
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void BindResultView(ResultPanelUI view, GameObject panel,
        TMP_Text status, TMP_Text duration,
        Button returnToLobby, Button leave, Button restartOffline, Button returnOffline,
        PlayerResultUI[] columns)
    {
        SerializedObject serialized = new SerializedObject(view);
        Bind(serialized, "resultPanel", panel);
        Bind(serialized, "resultTitleText", GetChildText(panel.transform, "ResultTitle"));
        Bind(serialized, "resultStatusText", status);
        Bind(serialized, "matchDurationText", duration);
        Bind(serialized, "returnToLobbyButton", returnToLobby);
        Bind(serialized, "leaveNetworkButton", leave);
        Bind(serialized, "restartOfflineButton", restartOffline);
        Bind(serialized, "returnOfflineToMenuButton", returnOffline);
        SerializedProperty playerColumns = serialized.FindProperty("playerColumns");
        if (playerColumns == null || !playerColumns.isArray)
            throw new InvalidOperationException("ResultPanelUI.playerColumns must be a serialized array.");
        playerColumns.arraySize = columns.Length;
        for (int i = 0; i < columns.Length; i++)
            playerColumns.GetArrayElementAtIndex(i).objectReferenceValue = columns[i];
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    // 부활 대기 화면 참조 연결
    private static void BindCountdownView(RevivalCountdownUI view, GameObject panel, TMP_Text text)
    {
        SerializedObject serialized = new SerializedObject(view);
        Bind(serialized, "countdownPanel", panel);
        Bind(serialized, "countdownText", text);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static TMP_Text GetChildText(Transform parent, string name)
    {
        Transform child = parent.Find(name);
        TMP_Text text = child != null ? child.GetComponent<TMP_Text>() : null;
        if (text == null)
            throw new InvalidOperationException("Missing text component " + name + " under " + parent.name + ".");
        return text;
    }

    private static Button GetChildButton(Transform parent, string name)
    {
        Transform child = parent.Find(name);
        Button button = child != null ? child.GetComponent<Button>() : null;
        if (button == null)
            throw new InvalidOperationException("Missing button component " + name + " under " + parent.name + ".");
        return button;
    }

    private static void Bind(SerializedObject target, string field, Object value)
    {
        SerializedProperty property = target.FindProperty(field);
        if (property == null || property.propertyType != SerializedPropertyType.ObjectReference)
            throw new InvalidOperationException(target.targetObject.GetType().Name +
                " has no serialized object-reference field " + field + ".");
        property.objectReferenceValue = value;
    }
}
