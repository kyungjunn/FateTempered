using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

// 오프라인 플레이어·적 스폰 및 네트워크 플레이어 생성 준비.
public class SpawnManager : MonoBehaviour
{
    public static SpawnManager Instance;

    private EnemyHealth victoryBoss;
    public bool BossActive => victoryBoss != null && !BossDefeated;
    public bool BossDefeated { get; private set; }

    // 마지막 공격의 피해량까지 기록한 뒤 판정하도록 사망 사실만 보관한다.
    private void HandleEnemyKilled(EnemyHealth killed)
    {
        if (!sessionEnded && killed == victoryBoss) BossDefeated = true;
    }

    [Header("Prefabs")]
    [SerializeField] private GameObject playerPrefab;
    [SerializeField] private GameObject enemyPrefab;
    [SerializeField] private List<EnemySpawnEntry> enemySpawnEntries = new List<EnemySpawnEntry>();

    [Header("Initial Enemy Spawn")]
    [SerializeField] private bool spawnEnemiesOnStart = true;
    [SerializeField] private bool spawnAllEnemyPointsOnStart = true;
    [SerializeField] private int initialEnemyCount;

    [Header("Enemy Auto Spawn")]
    [SerializeField] private bool enableEnemyAutoSpawn = true;
    [SerializeField] private float enemySpawnInterval = 5f;
    [SerializeField] private int enemiesPerSpawn = 2;
    [SerializeField] private int maxAliveEnemies = 16;

    [Header("Dynamic Difficulty")]
    [SerializeField] private bool enableDynamicDifficulty = true;
    [SerializeField] private float difficultyStepDuration = 60f;
    [SerializeField] private float spawnIntervalDecreasePerStep = 0.4f;
    [SerializeField] private float minimumSpawnInterval = 2.5f;
    [Tooltip("0이면 단계별 생성 수 증가 없이 간격과 생존 상한만 조절합니다.")]
    [SerializeField] private int extraEnemyEverySteps = 3;
    [SerializeField] private int maxEnemiesIncreasePerStep = 2;
    [SerializeField] private int maximumAliveEnemies = 24;

    [Header("Co-op Scaling (2 players)")]
    // 협동 전투의 적 수·주기·동시 생성·체력 배율
    [SerializeField] private float coopMaxAliveMultiplier = 1f;
    [SerializeField] private float coopSpawnIntervalMultiplier = 1f;
    [SerializeField] private int coopExtraEnemiesPerSpawn = 0;
    [SerializeField] private float coopEnemyHealthMultiplier = 1.4f;
    [SerializeField, Min(1f)] private float coopBossHealthMultiplier = 1.9f;

    [Header("Spawn Distance")]
    [SerializeField] private float minSpawnDistanceFromPlayer = 8f;
    [SerializeField] private float maxSpawnDistanceFromPlayer = 60f;
    [SerializeField] private int spawnPointPickAttempts = 12;

    private readonly List<GameObject> activeEnemies = new List<GameObject>();
    private readonly List<Transform> enemySpawnPoints = new List<Transform>();
    private readonly Dictionary<GameObject, GameObject> activeEnemyPrefabs = new Dictionary<GameObject, GameObject>();

    private EnemySpawnLayout spawnLayout;
    private GameObject spawnedPlayer;
    private PlayerLevelSystem playerLevelSystem;
    private Coroutine enemySpawnRoutine;
    private float spawnStartTime;
    private bool sessionEnded;
    // 서버 적 생성 활성 상태·생성 대상 네트워크 맵
    private bool networkEnemySpawning;
    private Scene networkMapScene;
    // 경기 시작 인원·협동 배율 적용 상한 조건
    private int matchPlayerCount = 1;

    public int AliveEnemyCount
    {
        get
        {
            if (CanRunEnemySpawning) RemoveInactiveEnemies();
            return activeEnemies.Count;
        }
    }

    // 네트워크 세션의 로컬 플레이어 중복 생성 차단
    private bool CanRunOfflineSpawning => !sessionEnded && !NetworkGameSession.IsNetworkSessionActive;

    // 오프라인 또는 네트워크 서버의 진행 중 전투.
    private bool CanRunEnemySpawning => !sessionEnded && (!NetworkGameSession.IsNetworkSessionActive ||
        (networkEnemySpawning && IsNetworkServer() && networkMapScene.IsValid() && networkMapScene.isLoaded));

    // 리스닝 중 서버의 생성 권한
    private static bool IsNetworkServer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null && manager.IsListening && manager.IsServer;
    }

    // 현재 접속 중인 전투 인원. 팀원이 나가면 스폰 배율만 낮아진다.
    private bool IsCoop => NetworkGameSession.IsNetworkSessionActive && CountLivePlayers() >= 2 && matchPlayerCount >= 2;

    // 타깃 레지스트리의 활성 참가자 수
    private static int CountLivePlayers()
    {
        int count = 0;
        IReadOnlyList<PlayerHealth> players = EnemyTargetRegistry.Players;
        for (int i = 0; i < players.Count; i++)
            if (players[i] != null && players[i].isActiveAndEnabled) count++;
        return count;
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            EnemyHealth.OnEnemyKilled += HandleEnemyKilled;
        }
        else
        {
            // 중복 거부
            enabled = false;
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        EnemyHealth.OnEnemyKilled -= HandleEnemyKilled;
        Instance = null;
        // 소유 플레이어 소실
        GameManager.Instance?.NotifyPlayerUnavailable(spawnedPlayer);
        spawnedPlayer = null;
    }

    private void OnDisable()
    {
        StopEnemyAutoSpawn();
        UnbindPlayerLevelSystem();
    }

    public void EndSession()
    {
        if (sessionEnded) return;
        sessionEnded = true;
        networkEnemySpawning = false;
        networkMapScene = default;
        StopEnemyAutoSpawn();
        UnbindPlayerLevelSystem();
        ResetEnemyUnlockSpawns();
        enemySpawnPoints.Clear();
    }

    public void SpawnAll()
    {
        if (!CanRunOfflineSpawning) return;
        // 맵 씬 로드가 끝난 뒤 플레이어와 적 스폰을 한 번에 초기화
        spawnStartTime = Time.time;
        ResetEnemyUnlockSpawns();
        if (!SpawnPlayer() || !CanRunOfflineSpawning) return;
        CacheEnemySpawnPoints();
        SpawnInitialEnemies();
        if (!CanRunOfflineSpawning) return;
        StartEnemyAutoSpawn();
        TrySpawnUnlockEnemies();
    }

    private bool SpawnPlayer()
    {
        if (!CanRunOfflineSpawning) return false;
        if (spawnedPlayer != null) return true;

        if (playerPrefab == null || !playerPrefab.TryGetComponent(out PlayerCharacter character)
            || !Enum.IsDefined(typeof(PlayerCharacterId), character.CharacterId))
        {
            Debug.LogError("Player Prefab must be assigned and have a valid PlayerCharacter.", this);
            return false;
        }

        GameObject[] spawnPoints = GameObject.FindGameObjectsWithTag("PlayerSpawnPoint");

        if (spawnPoints == null || spawnPoints.Length == 0)
        {
            Debug.LogError("PlayerSpawnPoint tag could not be found.");
            return false;
        }

        int randomIndex = UnityEngine.Random.Range(0, spawnPoints.Length);
        Transform selectedSpawn = spawnPoints[randomIndex].transform;

        spawnedPlayer = Instantiate(playerPrefab, selectedSpawn.position, selectedSpawn.rotation);
        BindPlayerLevelSystem(spawnedPlayer);
        if (GameManager.Instance == null || !GameManager.Instance.RegisterLocalPlayer(spawnedPlayer))
        {
            Debug.LogError("The offline player could not be registered with GameManager.", this);
            UnbindPlayerLevelSystem();
            Destroy(spawnedPlayer);
            spawnedPlayer = null;
            return false;
        }
        return true;
    }

    // 로드된 네트워크 맵의 2인 스폰 지점 수집·계층 순서 정렬
    public bool TryGetNetworkSpawnPoints(Scene map, out Transform[] points)
    {
        points = Array.Empty<Transform>();
        if (!NetworkGameSession.IsNetworkSessionActive || sessionEnded ||
            !map.IsValid() || !map.isLoaded || map.name != "Map")
        {
            Debug.LogError("Network spawn points require an active network session and a loaded Map scene.", this);
            return false;
        }

        List<Transform> found = new List<Transform>(2);
        foreach (GameObject root in map.GetRootGameObjects())
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
            {
                if (candidate.CompareTag("PlayerSpawnPoint"))
                    found.Add(candidate);
            }
        }

        found.Sort(CompareSceneHierarchy);
        if (found.Count != 2)
        {
            Debug.LogError($"Map must contain exactly two PlayerSpawnPoint transforms; found {found.Count}.", this);
            return false;
        }

        points = found.ToArray();
        return true;
    }

    // 서버 전용 플레이어 인스턴스 준비·NGO 스폰 전 맵 배치
    public GameObject SpawnNetworkPlayer(GameObject prefab, Vector3 position, Quaternion rotation, Scene scene)
    {
        NetworkManager networkManager = NetworkManager.Singleton;
        if (!NetworkGameSession.IsNetworkSessionActive || sessionEnded || networkManager == null ||
            !networkManager.IsListening || !networkManager.IsServer)
        {
            Debug.LogError("Network player spawning is server-only and requires an active network session.", this);
            return null;
        }
        if (!scene.IsValid() || !scene.isLoaded || scene.name != "Map")
        {
            Debug.LogError("Network players can only be spawned into a loaded Map scene.", this);
            return null;
        }
        // NGO 등록 프리팹·캐릭터 식별자·유효한 생성 자세 검증
        if (prefab == null || prefab.scene.IsValid() ||
            !prefab.TryGetComponent(out NetworkObject networkPrefab) || networkPrefab.IsSpawned ||
            !prefab.TryGetComponent(out PlayerCharacter character) ||
            !Enum.IsDefined(typeof(PlayerCharacterId), character.CharacterId) ||
            !networkManager.NetworkConfig.Prefabs.Contains(prefab) ||
            !IsFinite(position) || !IsFinite(rotation) || Quaternion.Dot(rotation, rotation) < 0.0001f)
        {
            Debug.LogError("Network player prefab must be registered with NGO and have a valid NetworkObject and PlayerCharacter; pose must be finite.", this);
            return null;
        }

        GameObject player = null;
        try
        {
            player = Instantiate(prefab, position, rotation);
            SceneManager.MoveGameObjectToScene(player, scene);
            return player;
        }
        catch (Exception exception)
        {
            Debug.LogError("Failed to instantiate or move the network player into Map: " + exception.Message, this);
            if (player != null) Destroy(player);
            return null;
        }
    }

    // 네트워크 생성 위치·회전의 비정상 수치 차단
    private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

    private static bool IsFinite(Quaternion value) => IsFinite(value.x) && IsFinite(value.y) &&
        IsFinite(value.z) && IsFinite(value.w);

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    // 참가자 스폰 지점의 결정적 계층 순서 비교
    private static int CompareSceneHierarchy(Transform left, Transform right)
    {
        List<int> leftIndices = GetHierarchyIndices(left);
        List<int> rightIndices = GetHierarchyIndices(right);
        int sharedDepth = Mathf.Min(leftIndices.Count, rightIndices.Count);
        for (int i = 0; i < sharedDepth; i++)
        {
            int comparison = leftIndices[i].CompareTo(rightIndices[i]);
            if (comparison != 0) return comparison;
        }
        return leftIndices.Count.CompareTo(rightIndices.Count);
    }

    // 루트부터 대상까지의 형제 인덱스 경로
    private static List<int> GetHierarchyIndices(Transform target)
    {
        List<int> indices = new List<int>();
        for (Transform current = target; current != null; current = current.parent)
            indices.Add(current.GetSiblingIndex());
        indices.Reverse();
        return indices;
    }

    // 서버: 모든 참가자의 PlayerObject가 Spawn되고 Running이 공개된 뒤 호출한다.
    public bool BeginNetworkEnemySpawning(Scene map, int playerCount)
    {
        if (!NetworkGameSession.IsNetworkSessionActive || sessionEnded || networkEnemySpawning ||
            !IsNetworkServer() || !map.IsValid() || !map.isLoaded || map.name != "Map")
        {
            Debug.LogError("Network enemy spawning requires the server, an active session, and a loaded Map.", this);
            return false;
        }
        if (!ValidateNetworkEnemyPrefabs(out string error))
        {
            Debug.LogError(error, this);
            return false;
        }

        networkEnemySpawning = true;
        networkMapScene = map;
        matchPlayerCount = Mathf.Max(1, playerCount);
        spawnStartTime = Time.time;
        ResetEnemyUnlockSpawns();
        BindNetworkLevelSystems();
        CacheEnemySpawnPoints();
        SpawnInitialEnemies();
        if (!CanRunEnemySpawning) return false;
        StartEnemyAutoSpawn();
        TrySpawnUnlockEnemies();
        return true;
    }

    // 모든 적 프리팹의 NetworkObject·NGO 등록 여부 검증
    private bool ValidateNetworkEnemyPrefabs(out string error)
    {
        error = null;
        NetworkManager manager = NetworkManager.Singleton;
        var prefabs = new List<GameObject>();
        if (enemyPrefab != null) prefabs.Add(enemyPrefab);
        if (enemySpawnEntries != null)
            foreach (EnemySpawnEntry entry in enemySpawnEntries)
                if (entry != null && entry.Prefab != null) prefabs.Add(entry.Prefab);

        foreach (GameObject prefab in prefabs)
        {
            if (!prefab.TryGetComponent(out NetworkObject _) || !manager.NetworkConfig.Prefabs.Contains(prefab))
            {
                error = $"Enemy prefab '{prefab.name}' must have a NetworkObject and be registered with NGO.";
                return false;
            }
        }
        return true;
    }

    private void CacheEnemySpawnPoints()
    {
        if (!CanRunEnemySpawning) return;
        enemySpawnPoints.Clear();
        spawnLayout = null;

        if (NetworkGameSession.IsNetworkSessionActive)
        {
            // 네트워크: 세션이 소유한 Map 씬 안에서만 찾는다.
            foreach (GameObject root in networkMapScene.GetRootGameObjects())
                foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                    if (candidate.CompareTag("EnemySpawnPoint"))
                    {
                        enemySpawnPoints.Add(candidate);
                        if (spawnLayout == null) spawnLayout = candidate.GetComponentInParent<EnemySpawnLayout>();
                    }
            return;
        }

        // Map 씬에 배치된 EnemySpawnPoint 태그 오브젝트를 캐싱
        GameObject[] points = GameObject.FindGameObjectsWithTag("EnemySpawnPoint");

        if (points == null)
        {
            return;
        }

        foreach (GameObject point in points)
        {
            if (point != null)
            {
                enemySpawnPoints.Add(point.transform);
                if (spawnLayout == null) spawnLayout = point.GetComponentInParent<EnemySpawnLayout>();
            }
        }
    }

    // 일반 스폰 목록과 별도로 퀘스트 몬스터를 NavMesh 위에 배치
    public bool TrySpawnQuestEnemy(GameObject prefab, out GameObject enemy)
    {
        enemy = null;
        if (!CanRunOfflineSpawning || prefab == null) return false;
        if (enemySpawnPoints.Count == 0) CacheEnemySpawnPoints();
        if (enemySpawnPoints.Count == 0) return false;

        if (spawnLayout != null)
        {
            enemy = SpawnReinforcement(prefab);
            return enemy != null;
        }

        int start = UnityEngine.Random.Range(0, enemySpawnPoints.Count);
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < enemySpawnPoints.Count; i++)
            {
                Transform point = enemySpawnPoints[(start + i) % enemySpawnPoints.Count];
                if (point == null || (pass == 0 && !IsValidEnemySpawnPoint(point))) continue;
                if (!NavMesh.SamplePosition(point.position, out NavMeshHit hit, 2f, NavMesh.AllAreas)) continue;
                enemy = SpawnEnemyAt(point, prefab, hit.position);
                return enemy != null;
            }
        }
        return false;
    }

    private void SpawnInitialEnemies()
    {
        if (!CanRunEnemySpawning || !spawnEnemiesOnStart || !HasAnyEnemyPrefab() || enemySpawnPoints.Count == 0)
        {
            return;
        }

        if (spawnAllEnemyPointsOnStart)
        {
            foreach (Transform spawnPoint in enemySpawnPoints)
            {
                if (AliveEnemyCount >= GetCurrentMaxAliveEnemies())
                {
                    break;
                }

                SpawnEnemyAt(spawnPoint, PickEnemyPrefab(true));
            }

            return;
        }

        for (int i = 0; i < initialEnemyCount; i++)
        {
            if (AliveEnemyCount >= GetCurrentMaxAliveEnemies())
            {
                break;
            }

            Transform spawnPoint = PickEnemySpawnPoint();

            if (spawnPoint == null)
            {
                break;
            }

            SpawnEnemyAt(spawnPoint, PickEnemyPrefab(true));
        }
    }

    private void StartEnemyAutoSpawn()
    {
        if (!CanRunEnemySpawning || !enableEnemyAutoSpawn || !HasAnyEnemyPrefab() || enemySpawnPoints.Count == 0)
        {
            return;
        }

        StopEnemyAutoSpawn();
        enemySpawnRoutine = StartCoroutine(EnemySpawnRoutine());
    }

    private void StopEnemyAutoSpawn()
    {
        if (enemySpawnRoutine == null)
        {
            return;
        }

        StopCoroutine(enemySpawnRoutine);
        enemySpawnRoutine = null;
    }

    private IEnumerator EnemySpawnRoutine()
    {
        while (CanRunEnemySpawning)
        {
            yield return new WaitForSeconds(GetCurrentSpawnInterval());
            if (!CanRunEnemySpawning) yield break;

            if (GameManager.Instance != null && GameManager.Instance.IsPaused)
            {
                continue;
            }

            // 생존 수 제한으로 미뤄진 레벨 해금 스폰을 일반 스폰보다 먼저 재시도
            TrySpawnUnlockEnemies();
            // 보스전은 남아 있는 적만 유지하고 일반 증원을 중단한다.
            if (victoryBoss != null) yield break;

            for (int i = 0; i < GetCurrentEnemiesPerSpawn(); i++)
            {
                if (!TrySpawnRandomEnemy())
                {
                    break;
                }
            }
        }
    }

    private bool TrySpawnRandomEnemy()
    {
        if (!CanRunEnemySpawning) return false;
        RemoveInactiveEnemies();

        if (!HasAnyEnemyPrefab() || enemySpawnPoints.Count == 0 || activeEnemies.Count >= GetCurrentMaxAliveEnemies())
        {
            return false;
        }

        return SpawnReinforcement(PickEnemyPrefab(false)) != null;
    }

    internal GameObject SpawnReinforcement(GameObject prefab)
    {
        if (!CanRunEnemySpawning || prefab == null || enemySpawnPoints.Count == 0) return null;
        if (spawnLayout == null) return SpawnEnemyAt(PickEnemySpawnPoint(), prefab);
        if (!spawnLayout.TryFindPosition(enemySpawnPoints, activeEnemies, prefab,
            minSpawnDistanceFromPlayer, maxSpawnDistanceFromPlayer, spawnPointPickAttempts, out Vector3 point))
            return null;
        return SpawnEnemyAt(spawnLayout.transform, prefab, point);
    }

    private Transform PickEnemySpawnPoint()
    {
        if (enemySpawnPoints.Count == 0)
        {
            return null;
        }

        for (int i = 0; i < spawnPointPickAttempts; i++)
        {
            Transform candidate = enemySpawnPoints[UnityEngine.Random.Range(0, enemySpawnPoints.Count)];

            // 플레이어와 너무 가깝거나 너무 먼 스폰 지점은 피함
            if (IsValidEnemySpawnPoint(candidate))
            {
                return candidate;
            }
        }

        return FindFallbackEnemySpawnPoint();
    }

    // 모든 플레이어에게서 가장 먼 지점(가장 가까운 플레이어까지 거리가 최대인 지점).
    private Transform FindFallbackEnemySpawnPoint()
    {
        Transform fallback = null;
        float farthestDistance = float.MinValue;

        foreach (Transform spawnPoint in enemySpawnPoints)
        {
            if (spawnPoint == null)
            {
                continue;
            }

            if (!EnemyTargetRegistry.TryGetClosestSqrDistance(spawnPoint.position, out float sqrDistance))
            {
                return enemySpawnPoints[UnityEngine.Random.Range(0, enemySpawnPoints.Count)];
            }

            if (sqrDistance > farthestDistance)
            {
                farthestDistance = sqrDistance;
                fallback = spawnPoint;
            }
        }

        return fallback;
    }

    private bool IsValidEnemySpawnPoint(Transform spawnPoint)
    {
        if (spawnPoint == null)
        {
            return false;
        }

        if (!EnemyTargetRegistry.TryGetClosestSqrDistance(spawnPoint.position, out float sqrDistance))
        {
            return true;
        }

        float minSqrDistance = minSpawnDistanceFromPlayer * minSpawnDistanceFromPlayer;

        if (sqrDistance < minSqrDistance)
        {
            return false;
        }

        if (maxSpawnDistanceFromPlayer <= 0f)
        {
            return true;
        }

        float maxSqrDistance = maxSpawnDistanceFromPlayer * maxSpawnDistanceFromPlayer;
        return sqrDistance <= maxSqrDistance;
    }

    internal GameObject SpawnEnemyAt(Transform spawnPoint, GameObject prefab, Vector3? position = null)
    {
        if (!CanRunEnemySpawning || spawnPoint == null || prefab == null)
        {
            return null;
        }

        // 사망 객체가 같은 프레임에 다시 대여되기 전에 기존 생존 목록에서 제거한다.
        RemoveInactiveEnemies();
        Vector3 spawnPosition = position ?? spawnPoint.position;
        if (NetworkGameSession.IsNetworkSessionActive)
        {
            return SpawnNetworkEnemy(prefab, spawnPosition, spawnPoint.rotation);
        }

        GameObject enemy = CombatSpawnPool.For(gameObject).Rent(prefab, spawnPosition, spawnPoint.rotation);
        activeEnemies.Add(enemy);
        activeEnemyPrefabs[enemy] = prefab;
        return enemy;
    }

    // 서버 적 생성·협동 체력 적용 후 NGO 동기화
    private GameObject SpawnNetworkEnemy(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        GameObject enemy = null;
        try
        {
            enemy = CombatSpawnPool.For(NetworkManager.Singleton.gameObject).Rent(prefab, position, rotation);
            SceneManager.MoveGameObjectToScene(enemy, networkMapScene);
            if (IsCoop && enemy.TryGetComponent(out EnemyHealth health))
                health.ApplyHealthMultiplier(enemy.TryGetComponent<BossEnemyAttack>(out _)
                    ? coopBossHealthMultiplier : coopEnemyHealthMultiplier);
            // 맵 씬 제거 시 함께 소멸하는 네트워크 적
            enemy.GetComponent<NetworkObject>().Spawn(true);
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to spawn network enemy '{prefab.name}': {exception.Message}", this);
            if (enemy != null) Destroy(enemy);
            return null;
        }

        activeEnemies.Add(enemy);
        activeEnemyPrefabs[enemy] = prefab;
        return enemy;
    }

    // 네트워크 참가자 레벨 이벤트 구독 목록
    private readonly List<PlayerLevelSystem> boundLevelSystems = new List<PlayerLevelSystem>(2);

    private void BindPlayerLevelSystem(GameObject playerObject)
    {
        UnbindPlayerLevelSystem();

        if (playerObject != null && playerObject.TryGetComponent(out playerLevelSystem))
        {
            playerLevelSystem.onLevelUp += HandlePlayerLevelUp;
        }
    }

    // 서버 적 해금 판정용 참가자별 레벨 이벤트 연결
    private void BindNetworkLevelSystems()
    {
        UnbindPlayerLevelSystem();
        IReadOnlyList<PlayerHealth> players = EnemyTargetRegistry.Players;
        for (int i = 0; i < players.Count; i++)
        {
            if (players[i] == null || !players[i].TryGetComponent(out PlayerLevelSystem levelSystem)) continue;
            levelSystem.onLevelUp += HandlePlayerLevelUp;
            boundLevelSystems.Add(levelSystem);
        }
    }

    private void UnbindPlayerLevelSystem()
    {
        if (playerLevelSystem != null)
        {
            playerLevelSystem.onLevelUp -= HandlePlayerLevelUp;
            playerLevelSystem = null;
        }

        for (int i = 0; i < boundLevelSystems.Count; i++)
            if (boundLevelSystems[i] != null) boundLevelSystems[i].onLevelUp -= HandlePlayerLevelUp;
        boundLevelSystems.Clear();
    }

    private void HandlePlayerLevelUp()
    {
        if (!CanRunEnemySpawning) return;
        // 특정 레벨에 도달했을 때 Giant 같은 해금 적을 즉시 한 번 스폰
        TrySpawnUnlockEnemies();
    }

    private void TrySpawnUnlockEnemies()
    {
        if (!CanRunEnemySpawning || enemySpawnEntries == null)
        {
            return;
        }

        if (enemySpawnPoints.Count == 0)
        {
            Debug.LogWarning("Enemy spawn points not found. Check objects tagged EnemySpawnPoint.");
            return;
        }

        RemoveInactiveEnemies();
        int playerLevel = GetPlayerLevel();

        foreach (EnemySpawnEntry entry in enemySpawnEntries)
        {
            if (!CanRunEnemySpawning) return;
            if (!CanForceSpawnUnlockEnemy(entry, playerLevel))
            {
                continue;
            }

            GameObject spawnedEnemy = SpawnReinforcement(entry.Prefab);
            if (spawnedEnemy == null || !CanRunEnemySpawning) return;
            if (entry.IsVictoryBoss) victoryBoss = spawnedEnemy.GetComponent<EnemyHealth>();
            entry.MarkUnlockSpawned();
            Debug.Log($"Unlocked enemy spawned: {entry.Prefab.name} at player level {playerLevel}");
        }
    }

    private bool CanForceSpawnUnlockEnemy(EnemySpawnEntry entry, int playerLevel)
    {
        if (entry == null || !entry.ForceSpawnOnUnlock || entry.UnlockSpawned || entry.Prefab == null)
        {
            return false;
        }

        if (activeEnemies.Count >= GetCurrentMaxAliveEnemies() || playerLevel < entry.MinPlayerLevel)
        {
            return false;
        }

        return entry.MaxAliveCount <= 0 || CountAliveEnemiesForPrefab(entry.Prefab) < entry.MaxAliveCount;
    }

    private GameObject PickEnemyPrefab(bool isInitialSpawn)
    {
        if (enemySpawnEntries == null || enemySpawnEntries.Count == 0)
        {
            return enemyPrefab;
        }

        int playerLevel = GetPlayerLevel();
        int totalWeight = 0;

        // 현재 플레이어 레벨에 맞는 적만 가중치 후보로 사용
        foreach (EnemySpawnEntry entry in enemySpawnEntries)
        {
            if (IsEligibleEnemyEntry(entry, playerLevel, isInitialSpawn))
            {
                totalWeight += entry.GetSpawnWeight(playerLevel);
            }
        }

        if (totalWeight <= 0)
        {
            return enemyPrefab;
        }

        int randomWeight = UnityEngine.Random.Range(0, totalWeight);

        foreach (EnemySpawnEntry entry in enemySpawnEntries)
        {
            if (!IsEligibleEnemyEntry(entry, playerLevel, isInitialSpawn))
            {
                continue;
            }

            int currentWeight = entry.GetSpawnWeight(playerLevel);

            if (randomWeight < currentWeight)
            {
                return entry.Prefab;
            }

            randomWeight -= currentWeight;
        }

        return enemyPrefab;
    }

    private bool IsEligibleEnemyEntry(EnemySpawnEntry entry, int playerLevel, bool isInitialSpawn)
    {
        if (entry == null || entry.Prefab == null || entry.GetSpawnWeight(playerLevel) <= 0)
        {
            return false;
        }

        if (isInitialSpawn && !entry.AllowInitialSpawn)
        {
            return false;
        }

        if (playerLevel < entry.MinPlayerLevel)
        {
            return false;
        }

        return entry.MaxAliveCount <= 0 || CountAliveEnemiesForPrefab(entry.Prefab) < entry.MaxAliveCount;
    }

    // 적 종류 해금 기준: 플레이어 중 가장 높은 레벨.
    private int GetPlayerLevel()
    {
        if (boundLevelSystems.Count > 0)
        {
            int highest = 1;
            for (int i = 0; i < boundLevelSystems.Count; i++)
                if (boundLevelSystems[i] != null) highest = Mathf.Max(highest, boundLevelSystems[i].level);
            return highest;
        }

        if (playerLevelSystem != null)
        {
            return playerLevelSystem.level;
        }

        if (spawnedPlayer != null && spawnedPlayer.TryGetComponent(out PlayerLevelSystem levelSystem))
        {
            return levelSystem.level;
        }

        return 1;
    }

    // 시간은 스폰 빈도와 수에만 반영하고, 적 종류의 해금은 기존 레벨 조건을 사용
    private int DifficultyStep => SpawnDifficulty.Step(enableDynamicDifficulty, Time.time - spawnStartTime, difficultyStepDuration);

    private float GetCurrentSpawnInterval() => SpawnDifficulty.Interval(enableDynamicDifficulty, DifficultyStep,
        enemySpawnInterval, spawnIntervalDecreasePerStep, minimumSpawnInterval, IsCoop ? coopSpawnIntervalMultiplier : 1f);

    private int GetCurrentEnemiesPerSpawn() => SpawnDifficulty.Count(DifficultyStep, enemiesPerSpawn,
        extraEnemyEverySteps, IsCoop ? coopExtraEnemiesPerSpawn : 0);

    private int GetCurrentMaxAliveEnemies() => SpawnDifficulty.Cap(enableDynamicDifficulty, DifficultyStep,
        maxAliveEnemies, maxEnemiesIncreasePerStep, maximumAliveEnemies, IsCoop ? coopMaxAliveMultiplier : 1f);

    private bool HasAnyEnemyPrefab()
    {
        if (enemyPrefab != null)
        {
            return true;
        }

        if (enemySpawnEntries == null)
        {
            return false;
        }

        foreach (EnemySpawnEntry entry in enemySpawnEntries)
        {
            if (entry != null && entry.Prefab != null)
            {
                return true;
            }
        }

        return false;
    }

    private int CountAliveEnemiesForPrefab(GameObject prefab)
    {
        if (prefab == null)
        {
            return 0;
        }

        int count = 0;

        foreach (GameObject enemyPrefabValue in activeEnemyPrefabs.Values)
        {
            if (enemyPrefabValue == prefab)
            {
                count++;
            }
        }

        return count;
    }

    // 풀 재대여 전 사망·비활성 개체와 원본 매핑 정리
    private void RemoveInactiveEnemies()
    {
        // Destroy 되었거나 사망 처리된 적은 생존 카운트에서 제거
        for (int i = activeEnemies.Count - 1; i >= 0; i--)
        {
            GameObject enemy = activeEnemies[i];

            if (enemy == null || !enemy.activeInHierarchy)
            {
                RemoveTrackedEnemyAt(i, enemy);
                continue;
            }

            if (enemy.TryGetComponent(out EnemyHealth enemyHealth) && enemyHealth.IsDead)
            {
                RemoveTrackedEnemyAt(i, enemy);
            }
        }
    }

    private void RemoveTrackedEnemyAt(int index, GameObject enemy)
    {
        if (!ReferenceEquals(enemy, null))
        {
            activeEnemyPrefabs.Remove(enemy);
        }

        activeEnemies.RemoveAt(index);
    }

    private void OnValidate()
    {
        initialEnemyCount = Mathf.Max(0, initialEnemyCount);
        enemySpawnInterval = Mathf.Max(0.1f, enemySpawnInterval);
        enemiesPerSpawn = Mathf.Max(1, enemiesPerSpawn);
        maxAliveEnemies = Mathf.Max(1, maxAliveEnemies);
        difficultyStepDuration = Mathf.Max(1f, difficultyStepDuration);
        spawnIntervalDecreasePerStep = Mathf.Max(0f, spawnIntervalDecreasePerStep);
        minimumSpawnInterval = Mathf.Clamp(minimumSpawnInterval, 0.1f, enemySpawnInterval);
        extraEnemyEverySteps = Mathf.Max(0, extraEnemyEverySteps);
        maxEnemiesIncreasePerStep = Mathf.Max(0, maxEnemiesIncreasePerStep);
        maximumAliveEnemies = Mathf.Max(maxAliveEnemies, maximumAliveEnemies);
        minSpawnDistanceFromPlayer = Mathf.Max(0f, minSpawnDistanceFromPlayer);
        maxSpawnDistanceFromPlayer = Mathf.Max(0f, maxSpawnDistanceFromPlayer);
        spawnPointPickAttempts = Mathf.Max(1, spawnPointPickAttempts);
        coopMaxAliveMultiplier = Mathf.Max(1f, coopMaxAliveMultiplier);
        coopSpawnIntervalMultiplier = Mathf.Clamp(coopSpawnIntervalMultiplier, 0.1f, 1f);
        coopExtraEnemiesPerSpawn = Mathf.Max(0, coopExtraEnemiesPerSpawn);
        coopEnemyHealthMultiplier = Mathf.Max(1f, coopEnemyHealthMultiplier);

        if (enemySpawnEntries == null)
        {
            return;
        }

        foreach (EnemySpawnEntry entry in enemySpawnEntries)
        {
            if (entry != null)
            {
                entry.Validate();
            }
        }
    }

    private void ResetEnemyUnlockSpawns()
    {
        if (enemySpawnEntries == null)
        {
            return;
        }

        foreach (EnemySpawnEntry entry in enemySpawnEntries)
        {
            if (entry != null)
            {
                entry.ResetUnlockSpawned();
            }
        }
    }

    [Serializable]
    private class EnemySpawnEntry
    {
        [SerializeField] private GameObject prefab;
        [SerializeField] private int minPlayerLevel = 1;
        [SerializeField] private int spawnWeight = 1;
        [SerializeField] private bool allowInitialSpawn = true;
        [SerializeField] private int maxAliveCount;
        [SerializeField] private int additionalWeightPerLevel;
        [SerializeField] private int maxSpawnWeight;
        [SerializeField] private bool forceSpawnOnUnlock;
        [SerializeField] private bool isVictoryBoss;

        [NonSerialized] private bool unlockSpawned;

        public GameObject Prefab => prefab;
        public int MinPlayerLevel => minPlayerLevel;
        public bool AllowInitialSpawn => allowInitialSpawn;
        public int MaxAliveCount => maxAliveCount;
        public bool ForceSpawnOnUnlock => forceSpawnOnUnlock;
        public bool IsVictoryBoss => isVictoryBoss;
        public bool UnlockSpawned => unlockSpawned;

        public int GetSpawnWeight(int playerLevel)
        {
            int levelBonus = Mathf.Max(0, playerLevel - minPlayerLevel) * additionalWeightPerLevel;
            int currentWeight = spawnWeight + levelBonus;

            if (maxSpawnWeight > 0)
            {
                currentWeight = Mathf.Min(currentWeight, maxSpawnWeight);
            }

            return Mathf.Max(0, currentWeight);
        }

        public void Validate()
        {
            minPlayerLevel = Mathf.Max(1, minPlayerLevel);
            spawnWeight = Mathf.Max(0, spawnWeight);
            maxAliveCount = Mathf.Max(0, maxAliveCount);
            additionalWeightPerLevel = Mathf.Max(0, additionalWeightPerLevel);
            maxSpawnWeight = Mathf.Max(0, maxSpawnWeight);
        }

        public void MarkUnlockSpawned()
        {
            unlockSpawned = true;
        }

        public void ResetUnlockSpawned()
        {
            unlockSpawned = false;
        }
    }
}
