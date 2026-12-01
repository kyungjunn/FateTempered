using System;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// 에디터 도구: 네트워크 진입·로비 씬 생성; 전투 프리팹·오프라인 씬 제외
public static class NetworkLobbySetup
{
    // 생성 대상 씬 경로
    public const string EntryPath = "Assets/Scenes/NetworkEntry.unity";
    public const string LobbyPath = "Assets/Scenes/TeamLobby.unity";
    // 공용 UI 색상·한글 폰트
    private static readonly Color Background = new Color32(32, 28, 27, 255);
    private static readonly Color Surface = new Color32(53, 43, 38, 255);
    private static readonly Color Accent = new Color32(113, 72, 49, 255);
    private static TMP_FontAsset font;

    // 누락 씬 생성·빌드 목록 활성화·기존 씬 배치 복원
    [MenuItem("Tools/Networking/Create LAN Lobby Scenes")]
    public static void CreateScenes()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play mode before creating LAN scenes.");
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty)
                throw new InvalidOperationException("Save your current scenes before creating LAN scenes.");
        font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Fonts/양진체v0.93 SDF.asset");
        if (font == null) throw new InvalidOperationException("The existing Korean UI font is missing.");
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(EntryPath) == null) CreateEntry();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(LobbyPath) == null) CreateLobby();
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            AddScene(scenes, EntryPath);
            AddScene(scenes, LobbyPath);
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("LAN_SCENES_CREATED: NetworkEntry and TeamLobby enabled; existing offline scenes unchanged.");
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }

    // 빌드 씬 중복 방지·기존 항목 활성화
    private static void AddScene(List<EditorBuildSettingsScene> scenes, string path)
    {
        int index = scenes.FindIndex(scene => scene.path == path);
        if (index < 0) scenes.Add(new EditorBuildSettingsScene(path, true));
        else scenes[index] = new EditorBuildSettingsScene(path, true);
    }

    // 진입 씬: 네트워크 세션·방 탐색·프로필·생성·퇴장 UI
    private static void CreateEntry()
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("NetworkSession");
        var transport = root.AddComponent<UnityTransport>();
        var manager = root.AddComponent<NetworkManager>();
        manager.NetworkConfig.NetworkTransport = transport;
        manager.NetworkConfig.EnableSceneManagement = true;
        manager.NetworkConfig.ConnectionApproval = true;
        manager.NetworkConfig.TickRate = 30;
        manager.NetworkConfig.LoadSceneTimeOut = 60;
        // 기본 플레이어 자동 생성 없음; 세션에서 캐릭터별 스폰 관리
        manager.NetworkConfig.PlayerPrefab = null;
        var registry = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkCombatSetup.RegistryPath);
        if (registry == null) throw new InvalidOperationException("Shared registered combat prefabs are missing.");
        manager.NetworkConfig.Prefabs.NetworkPrefabsLists.Clear();
        manager.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(registry);
        root.AddComponent<LanRoomDiscovery>();
        var session = root.AddComponent<NetworkGameSession>();
        var sessionData = new SerializedObject(session);
        var players = sessionData.FindProperty("playerPrefabs");
        players.arraySize = 3;
        // PlayerCharacterId 순서와 프리팹 인덱스 일치
        string[] names = { "SwordPlayer", "NinjaPlayer", "WizardPlayer" };
        for (int i = 0; i < names.Length; i++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/" + names[i] + ".prefab");
            if (prefab == null) throw new InvalidOperationException("Missing player prefab: " + names[i]);
            players.GetArrayElementAtIndex(i).objectReferenceValue = prefab;
        }
        sessionData.ApplyModifiedPropertiesWithoutUndo();
        var cameraRoot = new GameObject("EntryCamera", typeof(Camera), typeof(AudioListener));
        var camera = cameraRoot.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Background;
        camera.cullingMask = 0;
        cameraRoot.tag = "MainCamera";
        var events = new GameObject("EntryEventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        events.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
        var canvas = Canvas("NetworkEntryCanvas", 0);
        var view = canvas.gameObject.AddComponent<NetworkEntryUI>();
        var fields = new SerializedObject(view);
        Bind(fields, "entryCameraRoot", cameraRoot);
        Bind(fields, "entryEventSystemRoot", events);

        var start = Panel(canvas, "StartPanel", Background);
        var backdrop = start.GetComponent<Image>();
        backdrop.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Images/EmberTitle.png");
        backdrop.color = Color.white;
        Bind(fields, "startPanel", start.gameObject);
        Label(start, "Title", PlayerSettings.productName, 110, 85, 760, 140, 64).overflowMode = TextOverflowModes.Overflow;
        Label(start, "Subtitle", "3D 로그라이크 액션 디펜스", 110, 225, 1060, 48, 25);
        Bind(fields, "gameStartButton", Button(start, "GameStartButton", "게임 시작", 110, 330, 320, 64));
        Label(start, "Scope", "2인 협동 · 로컬 프로필 · 로그인 없이 LAN 연결", 110, 420, 1060, 50, 21);

        var browser = Panel(canvas, "BrowserPanel", Background);
        Bind(fields, "browserPanel", browser.gameObject);
        Label(browser, "Title", "팀 찾기", 70, 40, 550, 60, 38);
        Label(browser, "ProfileLabel", "내 프로필", 70, 118, 130, 42);
        Bind(fields, "displayNameInput", Input(browser, "ProfileNameInput", "플레이어 이름", 210, 112, 390, 50));
        Bind(fields, "saveProfileButton", Button(browser, "SaveProfileButton", "이름 저장", 620, 112, 170, 50));
        Bind(fields, "openCreateRoomButton", Button(browser, "CreateRoomButton", "방 만들기", 830, 112, 180, 50));
        Bind(fields, "refreshButton", Button(browser, "RefreshRoomsButton", "새로고침", 1030, 112, 180, 50));
        Label(browser, "RoomHeader", "방 이름                          인원       주소", 90, 182, 1100, 38, 20);
        var content = Scroll(browser, "RoomList", 70, 228, 1140, 315);
        Bind(fields, "roomListContent", content);
        var rowRoot = Box(content, "RoomRowTemplate", 0, 0, 1120, 66, Surface);
        var row = rowRoot.gameObject.AddComponent<LanRoomRowUI>();
        var rowFields = new SerializedObject(row);
        Bind(rowFields, "roomTitleText", Label(rowRoot, "RoomTitle", "", 18, 8, 410, 50));
        Bind(rowFields, "occupancyText", Label(rowRoot, "Occupancy", "", 440, 8, 100, 50));
        Bind(rowFields, "addressText", Label(rowRoot, "Address", "", 560, 8, 330, 50, 18));
        Bind(rowFields, "joinButton", Button(rowRoot, "JoinButton", "참가", 930, 8, 150, 50));
        rowFields.ApplyModifiedPropertiesWithoutUndo();
        rowRoot.gameObject.SetActive(false);
        Bind(fields, "roomRowTemplate", row);
        Bind(fields, "browserBackButton", Button(browser, "BrowserBackButton", "처음으로", 70, 562, 180, 48));
        Label(browser, "LanHelp", "같은 네트워크의 공개 방만 표시됩니다. 인터넷 연결은 지원하지 않습니다.", 280, 565, 930, 42, 18);

        var create = Panel(canvas, "CreateRoomPanel", new Color(0, 0, 0, 0.82f));
        Bind(fields, "createRoomPanel", create.gameObject);
        var card = Box(create, "CreateCard", 310, 185, 660, 330, Surface);
        Label(card, "Title", "새 팀 만들기", 30, 22, 600, 55, 32);
        Bind(fields, "roomNameInput", Input(card, "RoomNameInput", "방 이름", 30, 100, 600, 55));
        Bind(fields, "createRoomConfirmButton", Button(card, "ConfirmCreateButton", "방 만들기", 30, 205, 285, 58));
        Bind(fields, "createRoomCancelButton", Button(card, "CancelCreateButton", "취소", 335, 205, 295, 58));

        var loading = Panel(canvas, "LoadingPanel", Background);
        Bind(fields, "loadingPanel", loading.gameObject);
        Label(loading, "LoadingTitle", "연결 및 준비 중", 210, 240, 860, 80, 38);
        Label(loading, "LoadingHint", "팀원의 동기화가 완료될 때까지 기다려 주세요.", 210, 340, 860, 55, 24);
        Bind(fields, "pendingCancelButton", Button(loading, "PendingCancelButton", "취소하고 나가기", 440, 435, 400, 60));
        Bind(fields, "leaveButton", Button(canvas, "OpenLeaveButton", "나가기 (Esc)", 1040, 24, 210, 46));
        var leave = Panel(canvas, "LeavePanel", new Color(0, 0, 0, 0.8f));
        Bind(fields, "leavePanel", leave.gameObject);
        var leaveCard = Box(leave, "LeaveCard", 330, 220, 620, 250, Surface);
        Label(leaveCard, "Title", "현재 세션에서 나갈까요?", 30, 24, 560, 60, 30);
        Bind(fields, "leaveConfirmButton", Button(leaveCard, "LeaveConfirmButton", "나가기", 30, 135, 265, 60));
        Bind(fields, "leaveCancelButton", Button(leaveCard, "LeaveCancelButton", "계속하기", 315, 135, 275, 60));
        Bind(fields, "statusText", Label(canvas, "Status", "", 70, 630, 1140, 30, 18));
        var errorLabel = Label(canvas, "Error", "", 70, 665, 1140, 38, 18);
        errorLabel.color = new Color32(239, 113, 102, 255);
        Bind(fields, "errorText", errorLabel);
        fields.ApplyModifiedPropertiesWithoutUndo();
        browser.gameObject.SetActive(false);
        create.gameObject.SetActive(false);
        loading.gameObject.SetActive(false);
        leave.gameObject.SetActive(false);
        EditorSceneManager.SaveScene(scene, EntryPath);
    }

    // 기존 로비 레이아웃 재생성; 실행 중·미저장 씬 보호
    [MenuItem("Tools/Networking/Rebuild Team Lobby Layout")]
    public static void RebuildLobby()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play mode before rebuilding the lobby.");
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty)
                throw new InvalidOperationException("Save loaded scenes before rebuilding the lobby.");
        font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Fonts/양진체v0.93 SDF.asset");
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try { CreateLobby(); }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
        Debug.Log("TEAM_LOBBY_LAYOUT_REBUILT");
    }

    // 비율 유지 초상화; 이미지 없으면 숨김
    private static Image Portrait(Transform parent, string name, Sprite sprite, float x, float y, float size)
    {
        var rect = Box(parent, name, x, y, size, size, Color.white);
        var image = rect.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.enabled = sprite != null;
        return image;
    }

    // 로비 씬: 복제 상태 오브젝트·2인 정보·챔피언 선택·준비 UI
    private static void CreateLobby()
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var networkObject = new GameObject("LobbyState", typeof(NetworkObject), typeof(NetworkLobbyState))
            .GetComponent<NetworkObject>();
        var canvas = Canvas("TeamLobbyCanvas", 10);
        var view = canvas.gameObject.AddComponent<TeamLobbyUI>();
        var fields = new SerializedObject(view);
        var panel = Panel(canvas, "LobbyPanel", new Color32(32, 28, 27, 255));
        Bind(fields, "lobbyPanel", panel.gameObject);
        var left = Box(panel, "TeamPanel", 55, 95, 715, 525, new Color32(72, 55, 44, 235));
        var right = Box(panel, "ChampionPanel", 815, 95, 410, 525, new Color32(72, 55, 44, 235));
        Bind(fields, "roomTitleText", Label(left, "RoomTitle", "팀 로비", 25, 14, 665, 45, 30));
        Bind(fields, "member0Portrait", Portrait(left, "HostPortrait", null, 60, 65, 220));
        Bind(fields, "member1Portrait", Portrait(left, "TeammatePortrait", null, 425, 65, 220));
        Bind(fields, "member0Text", Label(left, "HostMember", "", 25, 290, 330, 85, 20));
        Bind(fields, "member1Text", Label(left, "GuestMember", "", 380, 290, 310, 85, 20));
        Label(right, "ChampionLabel", "챔피언 선택", 22, 15, 245, 42, 25);
        string[] names = { "Sword", "Ninja", "Wizard" };
        string[] buttonFields = { "swordButton", "ninjaButton", "wizardButton" };
        var portraits = fields.FindProperty("championPortraits");
        portraits.arraySize = names.Length;
        for (int i = 0; i < names.Length; i++)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Images/CharacterPortraits/" + names[i] + "Idle.png");
            if (sprite == null) throw new InvalidOperationException("Missing champion portrait: " + names[i]);
            portraits.GetArrayElementAtIndex(i).objectReferenceValue = sprite;
            float y = 75 + i * 110;
            Portrait(right, names[i] + "Portrait", sprite, 22, y, 95);
            Bind(fields, buttonFields[i], Button(right, names[i] + "Button", names[i], 135, y + 15, 250, 65));
        }
        var notices = Scroll(left, "SystemNotices", 25, 390, 665, 110);
        var notice = Label(notices, "NoticeText", "", 0, 0, 635, 95, 18);
        notice.alignment = TextAlignmentOptions.TopLeft;
        notice.textWrappingMode = TextWrappingModes.Normal;
        var noticeSize = notice.gameObject.AddComponent<ContentSizeFitter>();
        noticeSize.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        Bind(fields, "noticeText", notice);
        Bind(fields, "readyButton", Button(right, "ReadyButton", "게임 준비", 22, 435, 365, 65));
        Bind(fields, "startButton", Button(right, "StartMatchButton", "게임 시작", 22, 435, 365, 65));
        var loading = Panel(canvas, "LobbyLoadingPanel", Background);
        Bind(fields, "loadingPanel", loading.gameObject);
        Label(loading, "LoadingTitle", "팀과 함께 전장으로 이동 중", 150, 265, 1000, 100, 36);
        Bind(fields, "leaveButton", Button(canvas, "LeaveButton", "나가기", 1110, 108, 95, 38));
        Bind(fields, "statusText", Label(canvas, "LobbyStatus", "", 70, 630, 1140, 55, 20));
        loading.gameObject.SetActive(false);
        fields.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.SaveScene(scene, LobbyPath);
        // 저장된 씬 기준 NGO 오브젝트 식별자 재검증
        var validate = typeof(NetworkObject).GetMethod("OnValidate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (validate == null) throw new InvalidOperationException("NGO scene identity validation is unavailable.");
        validate.Invoke(networkObject, null);
        EditorSceneManager.SaveScene(scene, LobbyPath);
    }

    // 오버레이 캔버스·1280×720 기준 화면 비례 배치
    private static RectTransform Canvas(string name, int order)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        return (RectTransform)go.transform;
    }

    // 부모 전체 영역 패널
    private static RectTransform Panel(Transform parent, string name, Color color)
    {
        var rect = Box(parent, name, 0, 0, 1280, 720, color);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return rect;
    }

    // 배경 이미지·사각 영역 생성
    private static RectTransform Box(Transform parent, string name, float x, float y, float width, float height, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        Place(rect, x, y, width, height);
        go.GetComponent<Image>().color = color;
        return rect;
    }

    // 공용 텍스트: 한글 폰트·리치 텍스트 차단·말줄임
    private static TMP_Text Label(Transform parent, string name, string value, float x, float y, float width, float height, float size = 24)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        Place(rect, x, y, width, height);
        var text = go.GetComponent<TextMeshProUGUI>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.color = new Color32(255, 241, 218, 255);
        text.richText = false;
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    // 강조색 버튼·중앙 정렬 레이블
    private static Button Button(Transform parent, string name, string caption, float x, float y, float width, float height)
    {
        var rect = Box(parent, name, x, y, width, height, Accent);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = rect.GetComponent<Image>();
        var label = Label(rect, "Label", caption, 12, 0, width - 24, height, 22);
        if (name == "GameStartButton")
        {
            rect.GetComponent<Image>().color = new Color32(241, 171, 99, 255);
            label.color = new Color32(32, 28, 27, 255);
        }
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }

    // 단일 행 입력창·마스킹 영역·안내 문구
    private static TMP_InputField Input(Transform parent, string name, string hint, float x, float y, float width, float height)
    {
        var rect = Box(parent, name, x, y, width, height, Surface);
        var input = rect.gameObject.AddComponent<TMP_InputField>();
        var viewport = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
        viewport.SetParent(rect, false);
        Place(viewport, 12, 4, width - 24, height - 8);
        var text = (TextMeshProUGUI)Label(viewport, "Text", "", 0, 0, width - 24, height - 8, 22);
        var placeholder = Label(viewport, "Placeholder", hint, 0, 0, width - 24, height - 8, 22);
        placeholder.color = new Color32(209, 185, 165, 255);
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.targetGraphic = rect.GetComponent<Image>();
        input.lineType = TMP_InputField.LineType.SingleLine;
        return input;
    }

    // 세로 스크롤·항목 높이 기반 콘텐츠 확장
    private static RectTransform Scroll(Transform parent, string name, float x, float y, float width, float height)
    {
        var root = Box(parent, name, x, y, width, height, Surface);
        var scroll = root.gameObject.AddComponent<ScrollRect>();
        var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
        viewport.SetParent(root, false);
        Place(viewport, 8, 8, width - 16, height - 16);
        var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter)).GetComponent<RectTransform>();
        content.SetParent(viewport, false);
        Place(content, 0, 0, width - 16, height - 16);
        var layout = content.GetComponent<VerticalLayoutGroup>();
        layout.childControlHeight = false;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;
        layout.spacing = 8;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        return content;
    }

    // 좌상단 기준 좌표·크기 설정
    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    // 직렬화 필드 존재 검사·씬 오브젝트 참조 연결
    private static void Bind(SerializedObject target, string field, Object value)
    {
        var property = target.FindProperty(field);
        if (property == null) throw new InvalidOperationException(target.targetObject.GetType().Name + " has no serialized field " + field);
        property.objectReferenceValue = value;
    }
}
