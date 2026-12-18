using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

// 스킬 테스트 씬 전용 조작 · 실제 스폰과 시전 규칙 유지
public sealed class SkillTestSceneController : MonoBehaviour
{
    [SerializeField] private GameObject[] characterPrefabs;
    [SerializeField] private Transform spawnPoint;
    [SerializeField] private GameObject hudRoot;
    [SerializeField] private TMP_Text instructions;

    private GameObject currentPlayer;
    private int selectedIndex;

    public GameObject CurrentPlayer => currentPlayer;

    private void Start()
    {
        SpawnCharacter(0);
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.f1Key.wasPressedThisFrame) SpawnCharacter(0);
        else if (keyboard.f2Key.wasPressedThisFrame) SpawnCharacter(1);
        else if (keyboard.f3Key.wasPressedThisFrame) SpawnCharacter(2);
        else if (keyboard.f5Key.wasPressedThisFrame) SpawnCharacter(selectedIndex);
        if (keyboard.f4Key.wasPressedThisFrame) FillUltimate();
    }

    // 테스트 캐릭터 전환 · 선택한 프리팹 생성
    public void SpawnCharacter(int index)
    {
        if (index < 0 || index >= characterPrefabs.Length || characterPrefabs[index] == null)
            return;

        hudRoot.SetActive(false);
        if (currentPlayer != null)
        {
            currentPlayer.SetActive(false);
            Destroy(currentPlayer);
        }

        selectedIndex = index;
        currentPlayer = Instantiate(characterPrefabs[index], spawnPoint.position, spawnPoint.rotation);
        currentPlayer.name = characterPrefabs[index].name;
        FillUltimate();
        // 활성 플레이어 한 명에 기존 HUD 재연결
        hudRoot.SetActive(true);
        instructions.SetText("SKILL TEST  |  " + currentPlayer.name +
            "\nF1 Wizard   F2 Ninja   F3 Knight\nF4 Fill R   F5 Respawn / Reset\nWASD Move   Mouse Aim   LMB Attack   Q / E / R Skills   Tab Stats");
    }

    public void FillUltimate()
    {
        if (currentPlayer != null && currentPlayer.TryGetComponent(out PlayerUltimateGauge gauge))
            gauge.Add(float.MaxValue);
    }
}
