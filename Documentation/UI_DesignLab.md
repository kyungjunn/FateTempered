# FateTempered UI 디자인 랩

[테스트 씬](../Assets/Scenes/UI/UI_DesignLab.unity)을 열면 편집 모드에서 일반 · 에픽 · 전설 카드가 보인다. 별도 접속이나 게임 시작 절차는 없다. 게임 빌드의 씬 목록에는 추가하지 않았다.

![증강 선택 화면](ui/UI_DesignLab.png)

## 테스트 방법

Play Mode에서는 하단 메뉴로 화면을 전환한다. 편집 모드에서는 Hierarchy의 `Design Lab` 아래에서 보고 싶은 화면 하나만 활성화한다. `Views`는 공통 메뉴다.

| 메뉴 | 확인할 동작 |
| --- | --- |
| 증강 선택 | 카드에 포인터를 올리면 커지고 테두리가 빛난다. 선택 시 체크가 표시되고 나머지 카드가 흐려진다. 팀원 관전을 거쳐 HUD로 전환한다. 같은 메뉴를 다시 누르면 처음부터 재생한다. |
| 전투 HUD | 피해 받기와 회복으로 체력 변화를 확인한다. 스킬 슬롯을 클릭하면 마나가 줄고 3~6초 동안 쿨다운이 표시된다. 경험치 획득을 누르면 첫 회에 레벨 8이 된다. 키 표시는 슬롯 예시다. |
| 보관함 | 유물 슬롯을 클릭해 툴팁을 열거나 닫는다. 첫 슬롯을 끄면 선택할 수 없다. 오른쪽에 샘플 스탯이 보인다. |
| 컴포넌트 | 아이템 카드와 개별 Sprite를 비교한다. 팝업 열기 버튼의 활성 상태를 전환하고 팝업을 열어 닫는다. |

`UIDesignLab.samples`에 다른 AugmentSO를 최대 세 개 지정하면 Play Mode에서 같은 카드로 확인할 수 있다. 편집 모드의 예시 문구는 씬에 저장된 프리뷰다. 랩의 예시 증강은 Resources 외부에 두었으며 획득 효과를 실행하지 않는다. 실제 게임의 마나 소비나 리롤 규칙을 추가하지 않았다.

## 디자인 수정

- [Nightfall](../Assets/UI/Fate/Nightfall.asset)에서 배경, 패널, 프레임, 등급, 체력·마나·경험치, 제목·본문 폰트, 버튼 색 전환을 편집한다. 초기 폰트는 기존 양진체 SDF다.
- 각 Graphic의 UIThemeBinding에서 Tone, Opacity, Title을 정한다. 개별 색과 폰트를 직접 지정하려면 해당 바인딩을 끈다. 카드의 등급 테두리와 본문 수치 강조는 바인딩 시 증강 등급을 사용한다. 아이콘은 AugmentSO의 원본을 우선한다.
- 카드 레이아웃은 PF_UI_Card, 카드 간격과 정렬은 PF_UI_Offer의 Choices에서 수정한다. 프레임과 장식은 독립적인 Image다. Panel과 Button 등의 프레임 및 배경은 9-slice로 확장한다.
- 랩의 Canvas는 Overlay, 1920×1080, Match 0.5다. 기존 MainCanvas의 기준 해상도는 1280×720이므로 AugmentPanel 아래 Offer 인스턴스에 2/3 배율을 적용했다.
- 게임의 제안 생성, 선택권, 능력치 반영, RPC는 기존 흐름을 사용한다. UIManager가 이미 동기화된 팀원 선택권을 확인해 상태가 바뀔 때만 문구를 바꾼다. 관전 중에는 즉시 카드를 표시하고 입력을 막는다. 테두리, 확대, 체크는 로컬 표현이다.

## 파일 목록과 적용 범위

| 경로 | 내용 |
| --- | --- |
| Assets/Scenes/UI/UI_DesignLab.unity | Canvas, EventSystem, 4개 화면, 샘플 데이터 및 이벤트 참조 |
| Assets/UI/Fate/Lab | UIDesignLab.cs, AugmentAegis.asset, AugmentOrbit.asset, AugmentCrown.asset |
| Assets/UI/Fate/Prefabs | PF_UI_Card → AugmentCard, ItemCard / PF_UI_Panel → Tooltip, Modal / PF_UI_ItemSlot → SkillSlot / PF_UI_Button, PF_UI_ProgressBar, PF_UI_PlayerPortrait, PF_UI_Offer. 모두 PF_UI_ 접두어를 사용하며 화살표는 Variant 관계다. |
| Assets/UI/Fate/Sprites | 독립 RGBA PNG 28개. 아래 목록 참고 |
| Assets/UI/Fate/Nightfall.asset, Fate.spriteatlasv2 | 테마와 폴더 기반 Atlas. 회전 및 Tight Packing 해제 |
| ProjectSettings/EditorSettings.asset | 프로젝트의 Sprite Packer를 Sprite Atlas V2 빌드 시 패킹 모드로 변경 |
| Assets/Scripts/UI/Fate | UIThemeSO.cs, UIThemeBinding.cs, CardPresentation.cs |
| Assets/Scripts/Augment/UI | AugmentOptionUI.cs, AugmentPanelUI.cs. 데이터 바인딩, 선택과 관전 상태, 상태 문구와 건너뛰기 버튼의 직렬화 참조 |
| Assets/Scripts/Managers/UIManager.cs | 선택 중인 팀원 정보 표시 |
| Assets/Prefabs/UI | AugmentPanel.prefab, MainCanvas.prefab, CharacterInfoPanel.prefab, SkillSlotsUI.prefab. 증강 화면과 HP·XP, 스킬, 스탯, 인벤토리의 표시를 변경 |
| Assets/Tests/Editor/FateUIValidation.cs | 씬 설정, 샘플, 슬롯, 테마, 두 패널의 Inspector 연결 및 클릭 이벤트 검사 |
| Documentation/UI_DesignLab.md, Documentation/ui | 사용법과 실제 캡처 3장 |

Unity 리소스의 신규 .meta 파일을 함께 유지한다. 기존 InGame 씬은 프리팹 참조를 통해 변경을 받는다. 팀 로비, 로딩, 결과 화면과 서버 로직은 기존 구성을 유지한다. 샘플 팝업, 툴팁, 마나 바는 랩에만 배치했다. 기존 멀티플레이 인벤토리 숨김 규칙도 유지했다.

### Sprite 목록

- 카드와 장식 — CardFrame, CardBackground, DescriptionBackground, CornerDecoration, TopDecoration, Divider
- 공통 — PanelFrame, PanelBackground, ButtonFrame, ButtonBackground, SlotFrame, SlotBackground, PortraitFrame
- 게이지 — ProgressBarFrame, ProgressBarTrack, ProgressBarFill
- 효과와 배경 — SelectionGlow, RarityEffect, Aura, Firmament
- 아이콘 — AugmentAegis, AugmentOrbit, AugmentCrown, SkillBolt, SkillFlame, StatHeart, SystemCheck, PortraitHood

## 검증 기록

Unity 6000.3.10f1에서 Unity MCP로 씬을 작성하고 Scene View, Inspector 참조 및 Game View를 확인했다. Tools → Validation → Check Fate UI가 성공하면 Console에 FATE_UI_PASS가 표시된다.

- 증강 선택 Game View의 1280×720, 1920×1080, 2560×1440, 1920×1200, 3440×1440 캡처에서 카드와 메뉴 배치를 확인했다. 기존 증강 29개의 제목과 설명도 TMP 잘림 여부를 검사했다.
- 같은 Mac에서 개발 플레이어 두 개로 기존 LAN 시나리오의 `--lan-test-augment-ui` 경로를 실행했다. 호스트와 클라이언트 모두 통과했다. 각자 선택, 읽기 전용 관전, 둘 다 선택한 뒤 전투 재개, 중첩 제한, 결과 화면과 복귀, 호스트 이탈 및 오프라인 재시작이 포함된다. 별도 장비 사이의 LAN 검증은 포함하지 않았다.
- 회귀 실행용 빌드에서는 프로필 저장 키를 임시 분리했고 실행 후 원본과 동일함을 확인했다. 일반 개발 빌드에서 기존 LAN 테스트를 직접 실행하면 로컬 프로필 이름이 바뀔 수 있다.
- macOS 개발 빌드는 성공했다. Unity Cloud Diagnostics의 네이티브 심볼 업로드는 인증 정보가 없어 실패했다.

[실제 게임 선택 화면](ui/InGame.png) · [팀원 관전 화면](ui/Observe.png)
