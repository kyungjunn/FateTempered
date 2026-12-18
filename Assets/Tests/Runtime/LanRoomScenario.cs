#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// 명시적 개발 빌드 실행 인자 전용 · 일반 시작 경로 제외
public sealed partial class LanRoomScenario : MonoBehaviour
{
    [Serializable]
    private sealed class Report
    {
        public string role;
        public bool passed;
        public string error;
        public int cycles;
        public string endpoint;
        public string discoveryScope;
        public List<string> events = new List<string>();
        public List<string> eventTimes = new List<string>();
    }

    private readonly Stack<IEnumerator> routines = new Stack<IEnumerator>();
    private Report report;
    private string directory;
    private bool host;
    private bool nonLoopback;
    private bool finished;
    private bool mapFaultInjected;
    private bool runProbes;
    private bool augmentUiOnly;
    private bool questTest;
    private NetworkTeamQuest ServerQuests => GetSerializedField<NetworkTeamQuest>(Session, "teamQuest");
    private string rejectionReason;
    private bool probeConnected;
    private NetworkGameSession Session => NetworkGameSession.Instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartRequestedScenario()
    {
        string[] args = Environment.GetCommandLineArgs();
        string role = Argument(args, "--lan-test-role");
        bool balance = Array.IndexOf(args, "--lan-test-balance") >= 0;
        if (role != "host" && role != "client" && role != "probe" && !(balance && role == "solo")) return;
        if (FindFirstObjectByType<LanRoomScenario>() != null) return;
        var runner = new GameObject("LanRoomScenario").AddComponent<LanRoomScenario>();
        DontDestroyOnLoad(runner.gameObject);
        runner.host = role == "host";
        runner.balanceTest = balance;
        runner.questTest = Array.IndexOf(args, "--lan-test-quests") >= 0;
        runner.crowdTest = Array.IndexOf(args, "--lan-test-crowd") >= 0;
        runner.runProbes = Array.IndexOf(args, "--lan-test-probes") >= 0;
        runner.augmentUiOnly = Array.IndexOf(args, "--lan-test-augment-ui") >= 0;
        runner.nonLoopback = Array.IndexOf(args, "--lan-test-nonloopback") >= 0;
        runner.directory = Argument(args, "--lan-test-dir");
        runner.report = new Report { role = role, discoveryScope = runner.nonLoopback ? "non-loopback directed-interface experiment" : "loopback permitted; not two-device LAN proof" };
        if (string.IsNullOrWhiteSpace(runner.directory))
        {
            runner.Finish(false, "--lan-test-dir is required.");
            return;
        }
        Directory.CreateDirectory(runner.directory);
        LocalPlayerProfile.UseScenarioProfile(role);
        Application.runInBackground = true;
        runner.routines.Push(role == "probe" ? runner.ProbeAdmissions() : runner.Run());
    }

    private static string Argument(string[] args, string flag)
    {
        int index = Array.IndexOf(args, flag);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private void Update()
    {
        if (finished || report == null) return;
        try
        {
            for (int budget = 0; budget < 32 && routines.Count > 0; budget++)
            {
                IEnumerator current = routines.Peek();
                if (!current.MoveNext()) { routines.Pop(); continue; }
                if (current.Current is IEnumerator nested) { routines.Push(nested); continue; }
                return;
            }
            if (routines.Count == 0) Finish(true, null);
        }
        catch (Exception exception) { Finish(false, exception.ToString()); }
    }

    private void VerifyGameplayRules()
    {
        var choices = new PlayerAugmentChoices();
        var card = Resources.Load<StatAugmentSO>("Augments/Data/Damage_Data");
        Require(card != null, "Damage card fixture exists.");
        choices.Grant(2, () => new List<AugmentSO> { card });
        int first = choices.Ticket;
        Require(!choices.TryApply(first, card, () => false) && choices.Ticket == first,
            "A failed application keeps the ticket available for retry.");
        Require(choices.TryApply(first, card, () => !choices.TryApply(first, card, () => true)),
            "Application rejects reentrant selection.");
        Require(choices.Ticket != first && !choices.TryApply(first, card, () => true),
            "An old selection cannot consume the queued offer.");
        Require(choices.TryApply(choices.Ticket, card, () => true) && choices.Ticket == 0,
            "Two earned choices are spent exactly once.");

        var admissions = new RoomAdmissions();
        Require(admissions.Reserve(2, "Guest", 1, 10, out _) && !admissions.Reserve(3, "Third", 1, 10, out _),
            "Uncommitted admission reserves capacity.");
        Require(admissions.MarkSynchronized(2) && !admissions.TryGetReadyName(2, out _) &&
            admissions.MarkConnected(2) && admissions.TryGetReadyName(2, out string name) && name == "Guest",
            "Synchronization and connection may arrive in reverse order.");
        Require(admissions.Expired(9) == null && admissions.Expired(10).Contains(2) &&
            admissions.Remove(2) && !admissions.MarkConnected(2), "Expired reservation releases its slot.");

        Require(SpawnDifficulty.Step(true, 59, 60) == 0 && SpawnDifficulty.Step(true, 60, 60) == 1 &&
            SpawnDifficulty.Step(false, 120, 60) == 0, "Difficulty changes at the step boundary.");
        Require(SpawnDifficulty.Count(3, 1, 3, 1) == 3 && SpawnDifficulty.Count(3, 1, 3, 0) == 2 &&
            SpawnDifficulty.Count(20, 2, 0, 0) == 2 &&
            SpawnDifficulty.Cap(true, 20, 14, 2, 28, 1.6f) == 45 &&
            Mathf.Approximately(SpawnDifficulty.Interval(true, 20, 4.5f, 0.4f, 2.2f, 0.75f), 1.65f),
            "Co-op count, interval and cap match the configured scaling.");
        var expiredQuest = new TeamQuestRun(1, 45);
        Require(!expiredQuest.Advance(1, 46) && expiredQuest.Expire(46) && !expiredQuest.Expire(47) &&
            expiredQuest.Phase == TeamQuestPhase.Failed && expiredQuest.Progress == 0,
            "Expired quests fail exactly once without late credit.");
        var quest = new TeamQuestRun(2, 45);
        Require(quest.Advance(1, 1) && !quest.Expire(45) && quest.Advance(8, 45) && !quest.Advance(1, 45) &&
            !quest.Expire(46) && quest.Phase == TeamQuestPhase.Succeeded && quest.Progress == 2,
            "Deadline hits are accepted once and progress is capped.");
    }

    private IEnumerator Run()
    {
        VerifyGameplayRules();
        yield return Wait(() => Session != null, "NetworkEntry session startup");
        if (balanceTest && report.role == "solo")
        {
            SceneManager.LoadScene("InGame", LoadSceneMode.Single);
            yield return Wait(() => GameManager.Instance != null && GameManager.Instance.IsActiveSession &&
                GameManager.Instance.CurrentPlayer != null, "offline balance startup", 100);
            yield return MeasureBalance(false);
            yield break;
        }
        Click("GameStartButton");
        yield return Wait(() => Session.State == NetworkGameSessionState.Browsing, "browser");
        int firstCycle = augmentUiOnly ? 3 : 1;
        int lastCycle = augmentUiOnly ? 3 : 6;
        for (int cycle = firstCycle; cycle <= lastCycle; cycle++)
        {
            string roomName = "LAN Test " + cycle;
            int chosen = host ? (cycle - 1) % 3 : cycle % 3;
            if (cycle == 4 || questTest) chosen = 0;
            if (cycle == 6) chosen = host ? (int)PlayerCharacterId.Wizard : (int)PlayerCharacterId.Ninja;
            if (host)
            {
                SetInput("ProfileNameInput", "TestHost");
                Click("SaveProfileButton");
                Click("CreateRoomButton");
                SetInput("RoomNameInput", roomName);
                Click("ConfirmCreateButton");
                yield return Wait(() => Session.State == NetworkGameSessionState.Lobby && Session.Lobby != null, "host lobby");
                Require(PlayerCount() == 0, "No player objects before match start.");
                Require(!Session.CanStart, "Unselected host cannot start.");
                Mark("host-lobby", cycle, Session.RoomInstanceId.ToString());
            }
            else
            {
                yield return Wait(() => MarkExists("host-lobby", cycle), "host advertising");
                SetInput("ProfileNameInput", "TestGuest");
                Click("SaveProfileButton");
                yield return Wait(() => JoinButton(roomName) != null, "LAN room discovery", 45);
                Click(JoinButton(roomName));
                yield return Wait(() => Session.State == NetworkGameSessionState.Lobby && Session.Lobby != null, "client lobby sync");
            }
            yield return Wait(() => Session.Lobby != null && Session.Lobby.Snapshot.MemberCount == 2, "two committed lobby members");
            Require(Session.Lobby.Snapshot.Member0.DisplayName == "TestHost" &&
                Session.Lobby.Snapshot.Member1.DisplayName == "TestGuest", "Distinct selected profiles replicate.");
            Require(PlayerCount() == 0, "Both peers have zero lobby PlayerObjects.");
            if (host)
            {
                Session.RequestStart();
                Require(Session.Lobby.Snapshot.Phase == NetworkLobbyPhase.Lobby,
                    "Unselected host cannot bypass the disabled Start button.");
            }
            Click(new[] { "SwordButton", "NinjaButton", "WizardButton" }[chosen]);
            yield return Wait(() => LocalMember().Champion == chosen, "champion replication");
            if (!host)
            {
                Click("ReadyButton");
                yield return Wait(() => LocalMember().Ready, "ready replication");
                Session.RequestStart();
                int alternate = (chosen + 1) % 3;
                Click(new[] { "SwordButton", "NinjaButton", "WizardButton" }[alternate]);
                yield return Wait(() => LocalMember().Champion == alternate && !LocalMember().Ready,
                    "champion change clears readiness");
                Require(Session.Lobby.Snapshot.Phase == NetworkLobbyPhase.Lobby,
                    "Guest cannot start even when ready.");
                Click(new[] { "SwordButton", "NinjaButton", "WizardButton" }[chosen]);
                yield return Wait(() => LocalMember().Champion == chosen, "champion reselection");
                Click("ReadyButton");
                yield return Wait(() => LocalMember().Ready, "readiness restored explicitly");
                Mark("guest-ready", cycle, "ready");
            }
            yield return Wait(() => Session.Lobby.Notices.Count > 0, "replicated join notice");
            yield return Screenshot(cycle, "lobby");
            Mark(host ? "host-lobby-captured" : "guest-lobby-captured", cycle, "captured");
            if (host)
            {
                yield return Wait(() => Session.CanStart && MarkExists("guest-lobby-captured", cycle), "all-ready start gate");
                if (runProbes && cycle == 1)
                {
                    Mark("probe-full-room", 1, Session.RoomInstanceId.ToString());
                    yield return Wait(() => MarkExists("probe-full-complete", 1), "stale protocol and capacity probes");
                }
                if (cycle == 5) SceneManager.sceneLoaded += InjectInvalidMap;
                Click("StartMatchButton");
            }
            if (cycle == 5)
            {
                yield return Wait(() => Session.State == NetworkGameSessionState.Browsing &&
                    !string.IsNullOrEmpty(Session.Error), "shared start failure returns visible error", 100);
                Require(!host || mapFaultInjected, "Failure injection actually reached the host Map.");
                Require(PlayerCount() == 0 && !NetworkGameSession.IsNetworkSessionActive &&
                    !SceneManager.GetSceneByName("Map").isLoaded &&
                    !SceneManager.GetSceneByName("InGame").isLoaded &&
                    !SceneManager.GetSceneByName("TeamLobby").isLoaded,
                    "Shared failed start drains every player and owned scene.");
                yield return Screenshot(cycle, "failed-start");
                // 의도한 스폰 실패의 개발 콘솔이 다음 회차의 버튼과 화면을 가리지 않게 한다.
                Debug.developerConsoleVisible = false;
                Mark(host ? "host-failure-drained" : "guest-failure-drained", cycle, "drained");
                yield return Wait(() => MarkExists(host ? "guest-failure-drained" : "host-failure-drained", cycle),
                    "both peers drained failed start");
                continue;
            }
            yield return Wait(() => Session.State == NetworkGameSessionState.Running && GameManager.Instance != null &&
                GameManager.Instance.CurrentPlayer != null && PlayerCount() == 2, "shared world and local owner", 100);
            Require(SceneManager.GetSceneByName("NetworkEntry").isLoaded, "Bootstrap survives scene synchronization.");
            Require(SceneManager.GetSceneByName("InGame").isLoaded && SceneManager.GetSceneByName("Map").isLoaded, "Both gameplay scenes loaded.");
            GameObject player = GameManager.Instance.CurrentPlayer;
            Require(player.GetComponent<PlayerCharacter>().CharacterId == (PlayerCharacterId)chosen, "Selected champion spawned.");
            Require(player.GetComponent<NetworkObject>().IsOwner, "HUD player is local owner.");
            Require(!GameManager.Instance.IsPaused && Time.timeScale == 1f, "Network combat is not globally paused.");
            Require(IsResultPanelHidden(), "The result panel starts inactive during network combat.");
            Require(FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length == 1, "Exactly one active EventSystem.");
            int listeners = 0;
            foreach (var listener in FindObjectsByType<AudioListener>(FindObjectsSortMode.None)) if (listener.enabled) listeners++;
            Require(listeners == 1, "Exactly one active audio listener.");
            if (balanceTest)
            {
                yield return MeasureBalance(true);
                yield break;
            }
            var level = player.GetComponent<PlayerLevelSystem>();
            if (host)
            {
                int xp = level.currentExp;
                level.AddExp(1);
                Require(level.currentExp == xp + 1 || level.level > 1, "Server applies authoritative XP.");
            }
            else
            {
                int xp = level.currentExp;
                level.AddExp(500);
                Require(level.currentExp == xp, "Client XP mutation rejected.");
            }
            // 양쪽이 초기 상태를 검사하기 전에는 증강 지급 등 전투 상태를 변경하지 않는다.
            Mark(host ? "host-world-ready" : "guest-world-ready", cycle, "ready");
            yield return Wait(() => MarkExists(host ? "guest-world-ready" : "host-world-ready", cycle),
                "both peers verified initial combat state");
            if (questTest)
            {
                yield return VerifyTeamQuests();
                report.cycles++;
                yield break;
            }
            if (cycle == 6)
            {
                if (host)
                {
                    // 스킬 시간 검사 중 주변 전투와 경험치 유입 차단
                    ServerQuests.Begin(TeamQuestObjective.Kills, 1000, TeamQuestReward.Experience, TeamQuestPenalty.Stat, 180);
                    SpawnManager.Instance.enabled = false;
                    foreach (var enemy in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None)) enemy.enabled = false;
                }
                yield return VerifySkillAugments(host);
                yield return VerifyWizardFieldAugments(host);
                yield return VerifyNinjaFlames(host);
                yield return VerifyCommonSkillCards(host);
            }
            if (crowdTest) yield return MeasureCrowd();
            else if (cycle == 1) yield return VerifyNetworkEnemies(host);
            if (cycle == 2)
            {
                yield return VerifyDownedRevive(host);
                yield return VerifyParallelShots(host);
            }
            if (cycle == 3)
            {
                yield return VerifyIndividualAugments(host, cycle);
                yield return VerifyParallelStackLimit(host);
            }
            if (cycle == 3 || cycle == 4)
            {
                yield return VerifyMatchEndReturnRestart(host, cycle, cycle == 4);
                player = GameManager.Instance.CurrentPlayer;
            }
            Click("OpenLeaveButton");
            Require(Time.timeScale == 1f && !GameManager.Instance.IsPaused, "Local menu does not pause server time.");
            Require(!player.GetComponent<PlayerInput>().enabled, "Menu blocks local input.");
            Click("LeaveCancelButton");
            Require(player.GetComponent<PlayerInput>().enabled, "Menu restores live owner input.");
            yield return Screenshot(cycle, "match");
            if (host && runProbes && cycle == 1)
            {
                Mark("probe-locked-room", 1, Session.RoomInstanceId.ToString());
                yield return Wait(() => MarkExists("probe-locked-complete", 1), "locked admission rejection");
            }
            Mark(host ? "host-match" : "guest-match", cycle, Session.RoomInstanceId.ToString());
            yield return Wait(() => MarkExists(host ? "guest-match" : "host-match", cycle), "peer world evidence");
            if (!host)
            {
                Click("OpenLeaveButton");
                Click("LeaveConfirmButton");
            }
            else
            {
                yield return Wait(() => PlayerCount() == 1 && Session.Lobby.Snapshot.MemberCount == 1, "teammate leave isolation");
                Require(Session.State == NetworkGameSessionState.Running && GameManager.Instance.CurrentPlayer == player,
                    "Teammate departure leaves host combat active.");
                Click("OpenLeaveButton");
                Click("LeaveConfirmButton");
            }
            yield return Wait(() => Session.State == NetworkGameSessionState.Browsing, "drained shutdown", 60);
            Require(!NetworkGameSession.IsNetworkSessionActive && PlayerCount() == 0, "No stale player or network mode after shutdown.");
            Require(!SceneManager.GetSceneByName("Map").isLoaded && !SceneManager.GetSceneByName("InGame").isLoaded &&
                !SceneManager.GetSceneByName("TeamLobby").isLoaded, "All owned scenes unloaded.");
            Mark(host ? "host-stopped" : "guest-stopped", cycle, "stopped");
            yield return Wait(() => MarkExists(host ? "guest-stopped" : "host-stopped", cycle), "both peers ready for restart");
            report.cycles++;
            Record("cycle " + cycle + " complete");
            if (crowdTest) yield break;
        }
        yield return HostLossAndSolo();
    }

    // 서버 적 스폰·복제, 마지막 공격자 어그로, 공동 처치 경험치를 검증한다.
    private IEnumerator VerifyNetworkEnemies(bool host)
    {
        yield return Wait(() => EnemyCount() > 0, "replicated network enemies", 30);
        foreach (EnemyAI ai in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
        {
            Require(ai.GetComponent<NetworkObject>().IsSpawned, "Every enemy is a spawned NetworkObject.");
            Require(ai.enabled == host, "Enemy AI runs only on the server.");
            var agent = ai.GetComponent<UnityEngine.AI.NavMeshAgent>();
            Require(agent.enabled == host || ai.GetComponent<EnemyHealth>().IsDead, "NavMeshAgent runs only on the server.");
        }
        var local = GameManager.Instance.CurrentPlayer.GetComponent<PlayerLevelSystem>();
        int startLevel = local.level;
        int startExp = local.currentExp;
        Mark(host ? "host-enemy-baseline" : "guest-enemy-baseline", 1, startLevel + ":" + startExp);

        var spawned = NetworkManager.Singleton.SpawnManager.SpawnedObjects;
        NetworkObject victim;
        ulong victimId;
        int maxHealth;
        GameObject prefab = null;
        if (host)
        {
            yield return Wait(() => MarkExists("guest-enemy-baseline", 1), "guest XP baseline");
            NetworkObject guestObject = null;
            foreach (NetworkObject candidate in FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
                if (candidate.IsPlayerObject && !candidate.IsOwner) guestObject = candidate;
            Require(guestObject != null, "Server sees the guest PlayerObject.");
            var hostDealer = GameManager.Instance.CurrentPlayer.GetComponent<PlayerDamageDealer>();
            var guestDealer = guestObject.GetComponent<PlayerDamageDealer>();
            Require(hostDealer != null && guestDealer != null, "Both players deal damage through PlayerDamageDealer.");
            var guestLevel = guestObject.GetComponent<PlayerLevelSystem>();
            int guestExp = guestLevel.currentExp, guestLvl = guestLevel.level;
            int hostExp = local.currentExp, hostLvl = local.level;

            EnemyHealth target = null;
            foreach (EnemyHealth candidate in FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None))
                if (candidate.CurrentHealth > 12 && candidate.GetComponent<EnemyHealthBar>() != null &&
                    candidate.GetComponent<EnemyAI>() != null && candidate.ExpReward > 0 &&
                    candidate.TryGetComponent<CombatPoolMember>(out _)) { target = candidate; break; }
            Require(target != null, "A living pooled hostile enemy exists.");
            var agent = target.GetComponent<UnityEngine.AI.NavMeshAgent>();
            Vector3 hostPos = GameManager.Instance.CurrentPlayer.transform.position;
            if (UnityEngine.AI.NavMesh.SamplePosition(hostPos + Vector3.right * 4f, out var hit, 6f, agent.areaMask))
                agent.Warp(hit.position);
            guestObject.transform.position = target.transform.position + Vector3.forward * 3f;

            victim = target.GetComponent<NetworkObject>();
            victimId = victim.NetworkObjectId;
            maxHealth = target.MaxHealth;
            foreach (var entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out NetworkObject source) &&
                    source.PrefabIdHash == victim.PrefabIdHash)
                {
                    prefab = entry.Prefab;
                    break;
                }
            Require(prefab != null, "The victim has a registered network prefab.");
            Mark("feedback-target", 1, victimId.ToString());
            yield return VerifyHitFeedback(target, hostDealer, guestDealer);
            var aggro = target.GetComponent<EnemyAggro>();
            Require(aggro.Contributors.Count == 2, "Both attackers recorded as contributors.");
            // 직전 타겟의 최소 유지 시간(0.5초)이 지나면 마지막 공격자로 전환돼야 한다.
            yield return Wait(() => aggro.SelectTarget(target.transform.position, 50f) == guestObject.transform,
                "last attacker becomes the aggro target", 3);
            int reward = target.ExpReward;
            hostDealer.DealDamage(target, target.CurrentHealth, PlayerDamageType.BasicAttack);
            Require(target.IsDead, "Shared enemy dies on the server.");
            Require(Gained(local, hostLvl, hostExp, reward) && Gained(guestLevel, guestLvl, guestExp, reward),
                "Both contributors receive the full reward on the server.");
            Mark("enemy-shared-kill", 1, reward.ToString());
        }
        else
        {
            yield return Wait(() => MarkExists("feedback-target", 1), "shared feedback target");
            victimId = ulong.Parse(File.ReadAllText(Path.Combine(directory, "feedback-target-1")));
            yield return Wait(() => spawned.ContainsKey(victimId), "feedback target replicated");
            victim = spawned[victimId];
            maxHealth = victim.GetComponent<EnemyHealth>().MaxHealth;
            yield return VerifyHitFeedback(victim.GetComponent<EnemyHealth>(), null, null);
            yield return Wait(() => MarkExists("enemy-shared-kill", 1), "server shared kill", 30);
            int reward = int.Parse(File.ReadAllText(Path.Combine(directory, "enemy-shared-kill-1")));
            yield return Wait(() => Gained(local, startLevel, startExp, reward), "client XP replicated from shared kill", 10);
        }
        // 풀에 반환된 객체는 남아 있고, 재대여되면 다른 스폰 ID를 가진다.
        yield return Wait(() => !spawned.ContainsKey(victimId), "shared enemy network ID removed", 10);
        Require(victim != null && victim.TryGetComponent<CombatPoolMember>(out _) &&
            (victim.IsSpawned ? victim.NetworkObjectId != victimId : !victim.gameObject.activeSelf),
            "Both peers retain the victim in the pool or reuse it under a new ID.");
        Mark(host ? "host-returned" : "guest-returned", 1, "returned");
        yield return Wait(() => MarkExists(host ? "guest-returned" : "host-returned", 1), "both peers saw despawn");
        if (host)
        {
            if (!victim.IsSpawned)
                Require(SpawnManager.Instance.SpawnReinforcement(prefab) == victim.gameObject,
                    "Server reuses the same enemy instance for a reinforcement.");
            Mark("respawn-id", 1, victim.NetworkObjectId.ToString());
        }
        yield return Wait(() => MarkExists("respawn-id", 1), "server assigned reinforcement ID");
        ulong nextId = ulong.Parse(File.ReadAllText(Path.Combine(directory, "respawn-id-1")));
        yield return Wait(() => spawned.ContainsKey(nextId), "reinforcement replicated", 10);
        Require(nextId != victimId && spawned[nextId] == victim && victim.IsSpawned && victim.gameObject.activeSelf,
            "Each peer reuses its original instance under the same new network ID.");
        var restored = victim.GetComponent<EnemyHealth>();
        var restoredAgent = victim.GetComponent<UnityEngine.AI.NavMeshAgent>();
        Require(!restored.IsDead && restored.CurrentHealth == maxHealth && restored.MaxHealth == maxHealth &&
            victim.GetComponent<Collider>().enabled && victim.GetComponent<EnemyAggro>().Contributors.Count == 0,
            "Reused enemy restores co-op HP, collision and empty damage history.");
        Require(victim.GetComponent<EnemyAI>().enabled == host && restoredAgent.enabled == host &&
            (!host || restoredAgent.isOnNavMesh), "Reused enemy keeps server-only navigation.");
        Record($"shared XP and enemy reuse verified: {victimId} -> {nextId}, HP {restored.CurrentHealth}/{maxHealth}");
    }

    private IEnumerator VerifyHitFeedback(EnemyHealth target, PlayerDamageDealer hostDealer, PlayerDamageDealer guestDealer)
    {
        bool host = hostDealer != null;
        Camera camera = Camera.main;
        var trail = target.GetComponentInChildren<HealthDamageTrail>(true).GetComponentInChildren<Image>(true);
        Quaternion original = camera.transform.localRotation;
        var shown = new HashSet<string>();
        bool sawTrail = false;
        try
        {
            camera.transform.LookAt(target.transform.position + Vector3.up * 1.1f);
            if (host)
            {
                yield return Wait(() => MarkExists("guest-feedback-ready", 1), "guest watches same enemy");
                var gauge = hostDealer.GetComponent<PlayerUltimateGauge>();
                float before = gauge.Current;
                int hostDamage = hostDealer.DealDamage(target, 2, PlayerDamageType.BasicAttack);
                int guestDamage = guestDealer.DealDamage(target, 5, PlayerDamageType.BasicAttack);
                Require(hostDamage > 0 && guestDamage > 0 && hostDamage != guestDamage, "Hits are distinguishable.");
                Require(Mathf.Approximately(gauge.Current, Mathf.Min(gauge.Max, before + hostDamage * 0.25f)),
                    "Ultimate gauge uses actual damage times 0.25.");
                Mark("feedback-values", 1, hostDamage + "," + guestDamage);
            }
            else Mark("guest-feedback-ready", 1, "ready");

            float deadline = Time.realtimeSinceStartup + 5f;
            float observedUntil = float.PositiveInfinity;
            do
            {
                camera.transform.LookAt(target.transform.position + Vector3.up * 1.1f);
                sawTrail |= trail.isActiveAndEnabled && trail.color == Color.white &&
                    trail.rectTransform.anchorMax.x > trail.rectTransform.anchorMin.x;
                foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                {
                    if (canvas.name != "CombatDamageNumbers") continue;
                    foreach (var label in canvas.GetComponentsInChildren<TextMeshProUGUI>())
                        if (label.name == "DamageNumber") shown.Add(label.text);
                }
                if (float.IsPositiveInfinity(observedUntil) && MarkExists("feedback-values", 1))
                    observedUntil = Time.realtimeSinceStartup + 1f;
                yield return null;
            } while (Time.realtimeSinceStartup < Mathf.Min(deadline, observedUntil));

            var values = File.ReadAllText(Path.Combine(directory, "feedback-values-1")).Split(',');
            Require(shown.Contains(values[host ? 0 : 1]) && !shown.Contains(values[host ? 1 : 0]),
                "Only own dealt damage appears in the local popup canvas. Observed " + string.Join(",", shown));
            Require(sawTrail, "Replicated enemy health loss creates a visible white trail.");
            Record("own damage number only and shared enemy health trail verified");
            Mark(host ? "host-feedback-done" : "guest-feedback-done", 1, "ok");
            yield return Wait(() => MarkExists(host ? "guest-feedback-done" : "host-feedback-done", 1), "both peers checked hit feedback");
        }
        finally { camera.transform.localRotation = original; }
    }

    // 병렬 투사체 수·원격 복제·프리팹 풀 재사용 검사
    private IEnumerator VerifyParallelShots(bool host)
    {
        Mark(host ? "host-revive-spent" : "guest-revive-spent", 2, "ready");
        yield return Wait(() => MarkExists(host ? "guest-revive-spent" : "host-revive-spent", 2), "both peers finished revive choice");
        var wizard = Array.Find(FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None),
            player => player.CharacterId == PlayerCharacterId.Wizard);
        var card = Resources.Load<PlayerCombatAugmentSO>("Augments/Data/ParallelProjectile_Data");
        var ninja = Array.Find(FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None),
            player => player.CharacterId == PlayerCharacterId.Ninja);
        var kunai = Resources.Load<PlayerCombatAugmentSO>("Augments/Data/NinjaKunai_Data");
        var pierce = Resources.Load<PlayerCombatAugmentSO>("Augments/Data/WizardBasicPierce_Data");
        Require(!pierce.IsAvailableFor(ninja.gameObject) && !kunai.IsAvailableFor(wizard.gameObject),
            "Character-specific cards exclude the other champion.");
        yield return GrantAndSelectSkillCard(host, ninja, kunai, 1);
        yield return GrantAndSelectSkillCard(host, ninja, card, 1);
        Mark(host ? "host-kunai" : "guest-kunai", 2, "ready");
        yield return Wait(() => MarkExists(host ? "guest-kunai" : "host-kunai", 2), "kunai volley ready");
        if (host) ninja.GetComponent<ProjectilePlayerAttack>().TryAttack();
        DamageProjectile[] kunais = null;
        yield return Wait(() => (kunais = FindObjectsByType<DamageProjectile>(FindObjectsSortMode.None)).Length == 3,
            "kunai and parallel produce three replicated projectiles");
        for (int i = 1; i < kunais.Length; i++)
            Require(Quaternion.Angle(kunais[0].transform.rotation, kunais[i].transform.rotation) < 1f &&
                Vector3.Distance(kunais[0].transform.position, kunais[i].transform.position) > 0.35f,
                "Kunais have parallel rotations and separate origins.");
        yield return Wait(() => FindObjectsByType<DamageProjectile>(FindObjectsSortMode.None).Length == 0,
            "kunai volley finished");

        yield return GrantAndSelectSkillCard(host, wizard, pierce, 1);
        yield return VerifyWizardPierce(host, wizard);
        yield return GrantAndSelectSkillCard(host, wizard, card, 1);
        var firstVolley = new System.Collections.Generic.HashSet<int>();
        for (int volley = 0; volley < 2; volley++)
        {
            Mark(host ? "host-volley" : "guest-volley", volley, "ready");
            yield return Wait(() => MarkExists(host ? "guest-volley" : "host-volley", volley), "volley barrier");
            if (!host) wizard.GetComponent<ProjectilePlayerAttack>().TryAttack();
            DamageProjectile[] shots = null;
            yield return Wait(() => (shots = FindObjectsByType<DamageProjectile>(FindObjectsSortMode.None)).Length == 2,
                "two replicated basic shots");
            Require(Vector3.Distance(shots[0].transform.position, shots[1].transform.position) >= 0.4f,
                "Parallel projectiles have distinct origins.");
            foreach (var shot in shots)
            {
                if (volley == 0) firstVolley.Add(shot.GetInstanceID());
                else Require(firstVolley.Contains(shot.GetInstanceID()), "Peer reuses pooled projectile instance.");
            }
            yield return Wait(() => FindObjectsByType<DamageProjectile>(FindObjectsSortMode.None).Length == 0,
                "volley returned to pool");
            float readyAt = Time.time + 1f / wizard.GetComponent<PlayerStats>().AttackSpeed;
            yield return Wait(() => Time.time >= readyAt, "wizard basic attack cooldown elapsed");
        }
        Record("parallel card, replicated double shot and prefab pool reuse verified");
    }

    // 게스트 실제 공격 1회 · 비행 경로상 서버 표적 3개
    private IEnumerator VerifyWizardPierce(bool host, PlayerCharacter wizard)
    {
        var targets = new List<EnemyHealth>();
        var hitCounts = new int[3];
        var dealer = wizard.GetComponent<PlayerDamageDealer>();
        var origin = GetSerializedField<Transform>(wizard.GetComponent<ProjectilePlayerAttack>(), "projectileOrigin");
        Vector3 previousOrigin = origin.localPosition;
        void CountHit(EnemyHealth enemy, Vector3 position, int damage, PlayerDamageType type)
        {
            int index = targets.IndexOf(enemy);
            if (index >= 0 && damage > 0 && type == PlayerDamageType.BasicAttack) hitCounts[index]++;
        }
        try
        {
            if (host)
            {
                Require(wizard.GetComponent<WizardCombat>().BasicAdditionalPierces == 1, "One stack enables one pierce on server.");
                // 다른 적의 사격 경로 진입 방지
                origin.position += Vector3.up * 100f;
                for (int i = 0; i < hitCounts.Length; i++)
                {
                    var target = new GameObject("Pierce test target " + i);
                    target.transform.SetPositionAndRotation(origin.position + origin.forward * (3 + i * 3), origin.rotation);
                    target.AddComponent<BoxCollider>().size = new Vector3(4, 4, 0.75f);
                    if (i == 0) target.AddComponent<BoxCollider>().center = Vector3.forward * 0.35f;
                    var health = target.AddComponent<EnemyHealth>();
                    health.ApplyHealthMultiplier(10f);
                    targets.Add(health);
                }
                Physics.SyncTransforms();
                dealer.OnTargetDamaged += CountHit;
                Mark("pierce-ready", 2, "ready");
            }
            else
            {
                yield return Wait(() => MarkExists("pierce-ready", 2), "pierce targets ready");
                wizard.GetComponent<ProjectilePlayerAttack>().TryAttack();
            }
            yield return Wait(() => FindObjectsByType<DamageProjectile>(FindObjectsSortMode.None).Length == 1, "one wizard shot");
            yield return Wait(() => FindObjectsByType<DamageProjectile>(FindObjectsSortMode.None).Length == 0, "piercing shot finished");
            if (host)
            {
                Require(hitCounts[0] == 1 && hitCounts[1] == 1 && hitCounts[2] == 0,
                    "One pierce hits two targets once each. Actual hits " + string.Join(",", hitCounts));
                Mark("pierce-verified", 2, string.Join(",", hitCounts));
            }
            yield return Wait(() => MarkExists("pierce-verified", 2), "piercing damage and compound collider deduplication");
            float readyAt = Time.time + 1f / wizard.GetComponent<PlayerStats>().AttackSpeed;
            yield return Wait(() => Time.time >= readyAt, "wizard basic attack cooldown elapsed");
        }
        finally
        {
            if (host) origin.localPosition = previousOrigin;
            dealer.OnTargetDamaged -= CountHit;
            foreach (var target in targets) Destroy(target.gameObject);
        }
    }

    private IEnumerator GrantAndSelectSkillCard(bool host, PlayerCharacter player, SkillAugmentSO card,
        int expectedStacks, bool verifyTeammateObservation = false)
    {
        var progress = player.GetComponent<NetworkPlayerProgress>();
        var augments = player.GetComponent<PlayerAugments>();
        if (host)
        {
            var choices = player.GetComponent<PlayerLevelSystem>().Choices;
            // 실제 획득 가능 목록에서 검사 카드가 포함된 선택지 발행
            var offer = progress.DrawChoicesForOwner();
            for (int i = 0; i < 1000 && !offer.Contains(card); i++) offer = progress.DrawChoicesForOwner();
            Require(offer.Contains(card), card.name + " in eligible draw pool");
            choices.Grant(1, () => offer);
        }
        string acknowledgement = $"choice-spent-{report.cycles}-{progress.OwnerClientId}-{card.name}";
        if (verifyTeammateObservation)
        {
            string observed = acknowledgement + "-observed";
            if (progress.IsOwner)
                yield return Wait(() => MarkExists(observed, expectedStacks), "teammate saw this offer");
            else
            {
                var panel = UIManager.Instance.augmentPanelUI;
                yield return Wait(() => IsObservingOffer(panel, progress), "client sees the host's read-only cards");
                VerifyObservedOfferIsReadOnly(panel, progress);
                Mark(observed, expectedStacks, "observed");
            }
        }
        if (progress.IsOwner)
        {
            int slot = -1;
            yield return Wait(() => (slot = Array.FindIndex(new[] { 0, 1, 2 },
                index => progress.GetChoice(index) == card)) >= 0, card.name + " offered to owner");
            progress.SelectChoice(slot);
        }
        yield return Wait(() => augments.GetSkillStackCount(card) >= expectedStacks, card.name + " stack replicates");
        if (progress.IsOwner)
        {
            yield return Wait(() => progress.GetChoice(0) == null, "spent offer cleared on owner");
            Mark(acknowledgement, expectedStacks, "consumed");
        }
        yield return Wait(() => MarkExists(acknowledgement, expectedStacks), "owner acknowledged consumed offer");
    }

    private static bool HasAcquired(GameObject player, AugmentSO card) => card is StatAugmentSO stat
        ? Mathf.Approximately(player.GetComponent<PlayerStats>().GetAugmentBonus(stat.type), stat.value)
        : player.GetComponent<PlayerAugments>().GetSkillStackCount((SkillAugmentSO)card) == 1;

    private IEnumerator VerifySkillAugments(bool host)
    {
        var players = FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None);
        var ninja = Array.Find(players, player => player.CharacterId == PlayerCharacterId.Ninja);
        var wizard = Array.Find(players, player => player.CharacterId == PlayerCharacterId.Wizard);
        var skills = ninja.GetComponent<NetworkPlayerSkills>();
        var controller = ninja.GetComponent<PlayerSkillController>();
        foreach (string name in new[] { "NinjaDashCharges", "NinjaHwaDunRange", "NinjaHwaDunDuration", "NinjaStormRange", "NinjaEndBurst" })
        {
            var card = Resources.Load<PlayerCombatAugmentSO>("Augments/Data/" + name + "_Data");
            Require(card.IsAvailableFor(ninja.gameObject) && !card.IsAvailableFor(wizard.gameObject), "Ninja-only " + name);
            yield return GrantAndSelectSkillCard(host, ninja, card, 1);
        }
        yield return Wait(() => skills.EMaxCharges == 2 && skills.ECharges == 2, "extra dash charge replenished on both peers");
        if (!host) skills.RequestSkill(NetworkSkillSlot.E);
        yield return Wait(() => skills.ECharges == 1 && skills.ERechargeRemaining > 0f, "guest dash spends one of two charges");
        yield return Wait(() => !skills.EChanneling && !skills.IsMovementLocked && !skills.BlocksBasicAttack, "dash completed");

        if (!host) skills.RequestSkill(NetworkSkillSlot.Q);
        yield return Wait(() => skills.QChanneling, "extended fire channel replicated");
        float started = Time.time;
        var firePrefab = GetSerializedField<GameObject>(controller.SkillQ, "flamethrowerPrefab");
        var fire = host ? ninja.GetComponentInChildren<NinjaHwaDunChannel>()?.transform :
            ninja.transform.Find(firePrefab.name + "(Clone)");
        yield return Wait(() =>
        {
            if (fire == null && !host) fire = ninja.transform.Find(firePrefab.name + "(Clone)");
            return fire != null;
        }, "fire effect exists on both peers");
        float baseWidth = firePrefab.transform.localScale.x * controller.SkillOrigin.lossyScale.x;
        Require(Mathf.Abs(fire.lossyScale.x - baseWidth * 1.15f) < 0.01f, "Fire effect scales with +15% range.");
        yield return Wait(() => !skills.QChanneling, "augmented fire channel ends");
        Require(Time.time - started > 2.25f, "Fire channel includes the extra half second.");

        var gauge = ninja.GetComponent<PlayerUltimateGauge>();
        if (host) gauge.Add(gauge.Max);
        yield return Wait(() => gauge.IsFull && !skills.BlocksBasicAttack && !controller.IsPlayerDead, "guest ultimate charged and able to cast");
        if (!host) skills.RequestSkill(NetworkSkillSlot.Ultimate);
        yield return Wait(() => skills.UltimateRecastReady, "guest ultimate ready state");
        if (host) Mark("server-ultimate-ready", 6, "ready");
        yield return Wait(() => MarkExists("server-ultimate-ready", 6) && !skills.BlocksBasicAttack, "recast available");
        if (!host) skills.RequestSkill(NetworkSkillSlot.Ultimate);
        yield return Wait(() => skills.IsUltimateDashing, "guest ultimate recast");
        var ultimate = ninja.GetComponent<NinjaUltimate>();
        var bolt = GetSerializedField<GameObject>(ultimate, "lightningPrefab");
        yield return Wait(() => Array.Exists(FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None), particle =>
            particle.transform.root.name.StartsWith(bolt.name, StringComparison.Ordinal) &&
            Mathf.Abs(particle.transform.root.lossyScale.x - 12f) < 0.05f), "expanded ultimate storm visual on both peers");
        Record("guest dash capacity, fire range and duration, ultimate recast and storm radius verified");
    }

    private IEnumerator VerifyNinjaFlames(bool host)
    {
        var ninja = Array.Find(FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None),
            player => player.CharacterId == PlayerCharacterId.Ninja);
        foreach (string name in new[] { "NinjaEmbers", "NinjaFlameCleave" })
            yield return GrantAndSelectSkillCard(host, ninja,
                Resources.Load<SkillAugmentSO>("Augments/Data/" + name + "_Data"), 1);
        var attack = ninja.GetComponent<ProjectilePlayerAttack>();
        var origin = GetSerializedField<Transform>(attack, "projectileOrigin");
        var initialOrigin = origin.localPosition;
        var owner = ninja.GetComponent<PlayerSkillController>();
        EnemyHealth target = null;
        GameObject second = null;
        try
        {
            if (host)
            {
                origin.position += Vector3.up * 100f;
                target = new GameObject("Low slime target").AddComponent<EnemyHealth>();
                target.ApplyHealthMultiplier(1000f);
                var shape = target.gameObject.AddComponent<CapsuleCollider>();
                foreach (var entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                    if (entry.Prefab != null && entry.Prefab.name == "SlimeEnemy")
                    {
                        var slime = entry.Prefab.GetComponent<CapsuleCollider>();
                        shape.radius = slime.radius;
                        shape.height = slime.height;
                        shape.center = slime.center;
                    }
                Require(shape.height >= 1.4f && shape.radius >= 0.5f, "Spawned slime prefab collider sizing");
                target.transform.position = origin.position + Vector3.ProjectOnPlane(origin.forward, Vector3.up).normalized
                    * 1.2f - Vector3.up * 2.4f;
                Physics.SyncTransforms();
                Mark("low-slime-ready", 6, "ready");
            }
            yield return Wait(() => MarkExists("low-slime-ready", 6), "low slime in kunai lane");
            if (!host) attack.TryAttack();
            if (host)
            {
                yield return Wait(() => target.CurrentHealth < target.MaxHealth, "guest kunai hits low slime");
                origin.localPosition = initialOrigin;
                target.transform.position = owner.SkillOrigin.position + owner.SkillOrigin.forward * 2f - Vector3.up * 0.6f;
                Physics.SyncTransforms();
                Require(owner.SkillQ.Cast(owner, PlayerDamageType.Skill), "Cast flame channel");
                yield return Wait(() => target.GetComponent<NinjaFlameMark>() != null, "Flame channel marks slime");
                yield return Wait(() => owner.GetComponentInChildren<NinjaHwaDunChannel>() == null ||
                    !owner.GetComponentInChildren<NinjaHwaDunChannel>().enabled, "Flame channel finished");

                second = new GameObject("Other ninja");
                second.AddComponent<PlayerCharacter>().SetCharacterId(PlayerCharacterId.Ninja);
                var other = second.AddComponent<PlayerSkillController>();
                Require(!NinjaFlameMark.Consume(target, other), "Other ninja cannot consume owner's mark");
                NinjaFlameMark.Refresh(target, other, 0, true);
                int cleaveDamage = 0;
                void OnHit(EnemyHealth enemy, Vector3 pos, int amount, PlayerDamageType type)
                {
                    if (enemy == target) cleaveDamage = Mathf.Max(cleaveDamage, amount);
                }
                owner.DamageDealer.OnTargetDamaged += OnHit;
                try
                {
                    Require(owner.SkillE.Cast(owner, PlayerDamageType.Skill), "Cast dash through marked slime");
                    int expected = Mathf.RoundToInt(owner.Stats.AttackDamage *
                        2f) + Mathf.RoundToInt(owner.Stats.AttackDamage);
                    yield return Wait(() => cleaveDamage == expected, "Dash receives only its own flame bonus");
                }
                finally { owner.DamageDealer.OnTargetDamaged -= OnHit; }
                Require(!NinjaFlameMark.Consume(target, owner) && NinjaFlameMark.Consume(target, other),
                    "Dash consumes precisely one caster's mark");
                int before = target.CurrentHealth;
                yield return Wait(() => target.CurrentHealth < before, "Burn continues after dash consumes mark");
                yield return Wait(() => target.GetComponent<NinjaFlameMark>() == null, "Burn and marks expire");
                Mark("flame-combo", 6, "passed");
            }
            yield return Wait(() => MarkExists("flame-combo", 6), "low slime, burn and personal dash mark verified");
        }
        finally
        {
            if (host) origin.localPosition = initialOrigin;
            if (target != null) Destroy(target.gameObject);
            if (second != null) { second.SetActive(false); Destroy(second); }
        }
    }

    private IEnumerator VerifyCommonSkillCards(bool host)
    {
        var players = FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None);
        var ninja = Array.Find(players, p => p.CharacterId == PlayerCharacterId.Ninja);
        var wizard = Array.Find(players, p => p.CharacterId == PlayerCharacterId.Wizard);
        var originalScale = ninja.transform.localScale;
        foreach (string name in new[] { "BasicAttackLifeSteal", "SkillLifeSteal", "Giant", "FireAura" })
        {
            var card = Resources.Load<SkillAugmentSO>("Augments/Data/" + name + "_Data");
            var owner = name == "SkillLifeSteal" ? wizard : ninja;
            yield return GrantAndSelectSkillCard(host, owner, card, 1);
            var other = owner == wizard ? ninja : wizard;
            Require(other.GetComponent<PlayerAugments>().GetSkillStackCount(card) == 0, name + " remains personal");
            if (host && (name == "BasicAttackLifeSteal" || name == "SkillLifeSteal"))
            {
                var target = new GameObject("Life steal target").AddComponent<EnemyHealth>();
                try
                {
                    target.ApplyHealthMultiplier(100f);
                    var hp = owner.GetComponent<PlayerHealth>();
                    hp.Heal(hp.MaxHealth);
                    hp.TakeDamage(hp.MaxHealth / 2);
                    int before = hp.CurrentHealth;
                    Require(before > 0 && before < hp.MaxHealth - 3, "Life steal target player is wounded");
                    var dealer = owner.GetComponent<PlayerDamageDealer>();
                    bool basic = name == "BasicAttackLifeSteal";
                    dealer.DealDamage(target, 100, basic ? PlayerDamageType.Skill : PlayerDamageType.BasicAttack);
                    Require(hp.CurrentHealth == before, "Wrong damage source gives no healing");
                    dealer.DealDamage(target, 100, basic ? PlayerDamageType.BasicAttack : PlayerDamageType.Skill);
                    Require(hp.CurrentHealth == before + 3, "100 eligible damage heals 3 HP");
                }
                finally { Destroy(target.gameObject); }
            }
            if (name == "Giant") Require(Vector3.Distance(ninja.transform.localScale, originalScale * 1.5f) < 0.001f,
                "Giant scales once on each peer");
            if (name == "FireAura")
            {
                yield return GrantAndSelectSkillCard(host, ninja, card, 2);
                var effects = ninja.GetComponentsInChildren<FireAuraHitbox>();
                Require(effects.Length == 2, "Two orbiting flames after stacking");
                foreach (var effect in effects)
                    Require(effect.GetComponent<Collider>().enabled == host, "Only server flame detects hits");
                if (host)
                {
                    var target = new GameObject("Flame contact target").AddComponent<EnemyHealth>();
                    try
                    {
                        target.transform.position = ninja.transform.position;
                        target.ApplyHealthMultiplier(100f);
                        // 궤도 전체를 덮되 중앙의 플레이어 Rigidbody를 밀어내지 않는다.
                        var contact = target.gameObject.AddComponent<SphereCollider>();
                        contact.isTrigger = true;
                        contact.radius = 6f;
                        int before = target.CurrentHealth;
                        var overlaps = new List<EnemyHealth>();
                        yield return Wait(() =>
                        {
                            foreach (var effect in effects)
                            {
                                effect.GetEnemies(overlaps);
                                if (!overlaps.Contains(target)) return false;
                            }
                            return true;
                        }, "both server flames overlap the target", 5);
                        yield return Wait(() => target.CurrentHealth < before, "Orbiting flame deals contact damage", 5);
                    }
                    finally { Destroy(target.gameObject); }
                    Mark("aura-contact", 6, "hit");
                }
                yield return Wait(() => MarkExists("aura-contact", 6), "server confirmed flame damage");
            }
        }
        var result = PlayerResult.Capture(ninja.gameObject, "Ninja", ninja.GetComponent<NetworkObject>().OwnerClientId);
        Require(Array.Exists(result.Augments, entry => entry.Kind == AugmentResultKind.Skill &&
            entry.SkillId.ToString() == "FireAura_Data" && entry.Stacks == 2), "Personal result includes both flames");
        Record("common skill choices, healing, giant scale and orbit stacks verified");
    }

    private IEnumerator VerifyWizardFieldAugments(bool host)
    {
        var wizard = Array.Find(FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None),
            player => player.CharacterId == PlayerCharacterId.Wizard);
        foreach (string name in new[] { "WizardExtraField", "WizardResonanceRadius", "WizardFieldCollapse" })
            yield return GrantAndSelectSkillCard(host, wizard,
                Resources.Load<PlayerCombatAugmentSO>("Augments/Data/" + name + "_Data"), 1);

        var skills = wizard.GetComponent<NetworkPlayerSkills>();
        var center = wizard.transform.position + Vector3.up * 20f;
        var fixture = new GameObject("Resonance test surface");
        try
        {
            if (host)
            {
                fixture.transform.position = center - Vector3.up * 0.5f;
                fixture.AddComponent<BoxCollider>().size = new Vector3(100f, 1f, 100f);
                Physics.SyncTransforms();
                skills.RequestSkill(NetworkSkillSlot.E, center, true);
            }
            int FieldCount() => Array.FindAll(FindObjectsByType<WizardSkillVisual>(FindObjectsSortMode.None),
                visual => visual.name == (host ? "WizardResonanceField" : "ResonanceField(Clone)")).Length;
            yield return Wait(() => FieldCount() == 1, "first wizard field visible");
            if (host)
            {
                var dealer = wizard.GetComponent<PlayerDamageDealer>();
                var direct = new GameObject("Direct resonance target").AddComponent<EnemyHealth>();
                direct.transform.SetParent(fixture.transform);
                direct.transform.position = center + Vector3.up * 0.2f;
                var edge = new GameObject("Augmented resonance edge").AddComponent<EnemyHealth>();
                edge.ApplyHealthMultiplier(100f);
                edge.transform.SetParent(fixture.transform);
                edge.transform.position = direct.transform.position + Vector3.right * 2.35f;
                edge.gameObject.AddComponent<SphereCollider>().radius = 0.05f;
                Physics.SyncTransforms();
                int before = edge.CurrentHealth;
                dealer.DealDamage(direct, 1, PlayerDamageType.BasicAttack);
                Require(edge.CurrentHealth < before, "Resonance reaches a target beyond the base two-metre radius.");
                yield return Wait(() => skills.ECharges > 0 && !skills.BlocksBasicAttack, "second field charge");
                var controller = wizard.GetComponent<PlayerSkillController>();
                // 재충전 4초 동안 시전자 이동 가능
                var next = wizard.transform.position + Vector3.forward * 4f;
                next.y = center.y;
                Require(!controller.IsPlayerDead && controller.ECharges == 1, "Caster alive and recharged before second field.");
                skills.RequestSkill(NetworkSkillSlot.E, next, true);
                Require(controller.ECharges == 0, "Second field accepted. Player " + wizard.transform.position + " target " + next);
                Require(FieldCount() == 2, "Both fields remain active immediately after second cast. Fields=" + FieldCount());
            }
            yield return Wait(() => FieldCount() == 2, "two simultaneous resonance fields on both peers");
            yield return Wait(() => FieldCount() == 0, "both resonance fields expire");
        }
        finally { Destroy(fixture); }
    }

    private IEnumerator VerifyParallelStackLimit(bool host)
    {
        var wizard = Array.Find(FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None),
            player => player.CharacterId == PlayerCharacterId.Wizard);
        var card = Resources.Load<PlayerCombatAugmentSO>("Augments/Data/ParallelProjectile_Data");
        Require(card.maxStacks == 2, "Parallel card defines two stacks.");
        for (int stack = 1; stack <= card.maxStacks; stack++)
            yield return GrantAndSelectSkillCard(host, wizard, card, stack, verifyTeammateObservation: stack == 1);
        Require(wizard.GetComponent<PlayerAugments>().IsAtMaxStacks(card), "Both peers see the stack limit.");
        if (host)
        {
            var progress = wizard.GetComponent<NetworkPlayerProgress>();
            for (int i = 0; i < 100; i++)
                Require(!progress.DrawChoicesForOwner().Contains(card), "A capped card is excluded from new offers.");
        }
        foreach (var player in FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None))
            if (player != wizard) Require(!player.GetComponent<PlayerAugments>().HasSkill(card), "Teammate has no parallel stacks.");
        Record("personal combat augment stack limit verified");
    }

    // 양쪽 모두 쓰러짐/부활을 체력 복제로 관찰한다. 판 종료(전원 쓰러짐)는 MatchFlowTests가 규칙을 덮는다.
    private IEnumerator VerifyDownedRevive(bool host)
    {
        Mark(host ? "host-revive-ready" : "guest-revive-ready", 2, "ready");
        yield return Wait(() => MarkExists(host ? "guest-revive-ready" : "host-revive-ready", 2), "revive barrier");
        NetworkObject guestObject = null;
        PlayerHealth guestHealth = null;
        Vector3 downedAt = Vector3.zero;
        GameObject local = GameManager.Instance.CurrentPlayer;
        var progress = local.GetComponent<NetworkPlayerProgress>();
        int savedSlot = 0;
        AugmentSO savedCard = null;
        var health = local.GetComponent<PlayerHealth>();
        var state = local.GetComponent<PlayerStateManager>();
        if (host)
        {
            Require(Session.MatchFlow != null && Session.MatchFlow.MemberCount == 2 && !Session.MatchFlow.Ended,
                "Server match flow tracks both players.");
            foreach (NetworkObject candidate in FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
                if (candidate.IsPlayerObject && !candidate.IsOwner) guestObject = candidate;
            Require(guestObject != null, "Server sees the guest for the revive check.");
            guestHealth = guestObject.GetComponent<PlayerHealth>();
            var hostHealth = GameManager.Instance.CurrentPlayer.GetComponent<PlayerHealth>();
            downedAt = guestObject.transform.position;
            guestObject.GetComponent<PlayerLevelSystem>().GrantChoices(1);
            guestHealth.TakeDamage(guestHealth.MaxHealth * 10);
            Require(guestHealth.IsDead, "Server downs the guest.");
            yield return Wait(() => Session.MatchFlow.TryGetReviveTime(guestObject.OwnerClientId, out _),
                "server schedules the guest revive", 3);
            Require(!Session.MatchFlow.Ended && !hostHealth.IsDead, "One downed player keeps the match running.");
            Mark("guest-downed", 2, "down");
        }
        else
        {
            yield return Wait(() => health.IsDead && state.CurrentState == PlayerState.Dead,
                "client observes its own downed state", 10);
            yield return Wait(() => progress.GetChoice(0) != null, "downed owner receives reserved offer");
            while (progress.GetChoice(savedSlot) is PlayerCombatAugmentSO combat &&
                (combat.Effect == PlayerCombatAugmentEffect.WizardBasicPierce || combat.Effect == PlayerCombatAugmentEffect.BasicProjectileParallelCount)) savedSlot++;
            savedCard = progress.GetChoice(savedSlot);
            Require(!progress.CanChoose, "Downed owner cannot spend a choice.");
            progress.SelectChoice(savedSlot);
            Require(GameManager.Instance.CurrentPlayer == local, "Downed client keeps its local player registration.");
        }

        var guestAnimator = (host ? guestObject.gameObject : local).GetComponentInChildren<Animator>();
        yield return Wait(() => guestAnimator.GetCurrentAnimatorStateInfo(0).IsTag("Death"),
            "wizard death animation plays on both peers", 3);
        yield return VerifyReplicatedReviveCountdown(host);
        if (host)
        {
            yield return Wait(() => !guestHealth.IsDead, "guest revives after the host survives the delay", 20);
            Require((guestObject.transform.position - downedAt).sqrMagnitude < 1f &&
                guestHealth.CurrentHealth > 0 && guestHealth.CurrentHealth < guestHealth.MaxHealth,
                "Guest revives in place with partial health.");
            Require(guestHealth.IsInvulnerable, "Revived guest is briefly invulnerable.");
            Mark("guest-revived", 2, "up");
        }
        else
        {
            yield return Wait(() => !health.IsDead && state.CurrentState != PlayerState.Dead,
                "client observes its own revive", 20);
            Require(GameManager.Instance.CurrentPlayer == local && local.GetComponent<PlayerInput>().enabled,
                "Revived client controls its player again.");
            Require(progress.GetChoice(savedSlot) == savedCard && progress.CanChoose, "Revived owner retains its offer.");
            progress.SelectChoice(savedSlot);
            yield return Wait(() => progress.GetChoice(0) == null &&
                HasAcquired(local, savedCard),
                "revived owner spends the preserved ticket");
            yield return Wait(() => MarkExists("guest-revived", 2), "server confirmed the revive", 10);
        }
        yield return Wait(() => !guestAnimator.GetCurrentAnimatorStateInfo(0).IsTag("Death"),
            "wizard leaves death animation after revive", 3);
        Record((host ? "host" : "guest") + " downed revive verified");
    }

    private IEnumerator VerifyIndividualAugments(bool host, int cycle)
    {
        if (host)
        {
            foreach (NetworkObject player in FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
            {
                if (!player.IsPlayerObject) continue;
                var level = player.GetComponent<PlayerLevelSystem>();
                level.AddExp(level.requiredExp - level.currentExp - 1);
            }
            ServerQuests.Begin(TeamQuestObjective.Kills, 8, TeamQuestReward.Experience, TeamQuestPenalty.Stat, 45);
            yield return Wait(() => Session.Lobby.TeamQuest.Goal > 0, "server starts team quest");
            int goal = Session.Lobby.TeamQuest.Goal;
            for (int i = 0; i < goal; i++)
            {
                EnemyHealth target = null;
                yield return Wait(() =>
                {
                    foreach (var enemy in FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None))
                        if (!enemy.IsDead && enemy.gameObject.scene.name == "Map")
                        {
                            target = enemy;
                            return true;
                        }
                    return false;
                }, "live quest target", 20);
                target.TakeDamage(target.CurrentHealth);
                Require(Session.Lobby.TeamQuest.Progress == i + 1, "Each death counts once.");
            }
        }
        yield return Wait(() => Session.Lobby.TeamQuest.Goal > 0 && Session.Lobby.TeamQuest.Phase == TeamQuestPhase.Succeeded,
            "team quest completion replicated", 90);
        GameObject owner = GameManager.Instance.CurrentPlayer;
        var levels = owner.GetComponent<PlayerLevelSystem>();
        yield return Wait(() => levels.level == 2 && levels.currentExp == Session.Lobby.TeamQuest.RewardAmount - 1,
            "each participant receives the exact team experience reward once");
        var progress = owner.GetComponent<NetworkPlayerProgress>();
        yield return Wait(() => progress.GetChoice(2) != null, "owner receives three choices");
        var panel = UIManager.Instance.augmentPanelUI;
        yield return Wait(() => panel.gameObject.activeInHierarchy &&
            panel.optionUIs.TrueForAll(option => option.gameObject.activeInHierarchy &&
                option.GetComponentInChildren<Button>().interactable) &&
            Mathf.Approximately(Time.timeScale, 0f), "full-screen cards open and combat pauses on each peer");
        var panelRect = (RectTransform)panel.transform;
        Require(panelRect.anchorMin == Vector2.zero && panelRect.anchorMax == Vector2.one &&
            panelRect.offsetMin == Vector2.zero && panelRect.offsetMax == Vector2.zero,
            "Augment panel fills the gameplay canvas.");
        if (augmentUiOnly) yield return Screenshot(cycle, "augment-cards");
        string hostCard = null;
        if (!host)
        {
            yield return Wait(() => MarkExists("host-card", cycle), "host chooses first and observes the guest's cards");
            hostCard = File.ReadAllText(Path.Combine(directory, "host-card-" + cycle));
        }
        int slot = Array.FindIndex(new[] { 0, 1, 2 }, index =>
            progress.GetChoice(index).name != hostCard && progress.GetChoice(index).name != "ParallelProjectile_Data");
        Require(slot >= 0, "Each participant can select a distinct card.");
        var chosen = progress.GetChoice(slot);
        Require(panel.optionUIs[slot].CurrentAugment == chosen, "Card panel shows the owner's replicated offer.");
        Click(panel.optionUIs[slot].GetComponentInChildren<Button>());
        progress.SelectChoice(slot);
        yield return Wait(() => HasAcquired(owner, chosen), "owner observes chosen augment");
        if (host)
        {
            var teammate = Array.Find(FindObjectsByType<NetworkPlayerProgress>(FindObjectsSortMode.None),
                candidate => candidate.IsSpawned && !candidate.IsOwner);
            Require(teammate != null, "Host can find the guest's player progress.");
            yield return Wait(() => IsObservingOffer(panel, teammate), "host sees the guest's read-only cards");
            VerifyObservedOfferIsReadOnly(panel, teammate);
            if (augmentUiOnly) yield return Screenshot(cycle, "augment-observe");
            double pausedAt = Session.Lobby.CombatTime;
            double checkAt = Time.realtimeSinceStartupAsDouble + 0.2d;
            yield return Wait(() => Time.realtimeSinceStartupAsDouble >= checkAt, "teammate is still choosing");
            Require(Time.timeScale == 0f && Session.Lobby.CombatTime == pausedAt,
                "Combat simulation and the quest/revival clock stay paused until the teammate chooses.");
        }
        Mark(host ? "host-card" : "client-card", cycle, chosen.name);
        yield return Wait(() => MarkExists(host ? "client-card" : "host-card", cycle), "both choices applied");
        yield return Wait(() => !panel.gameObject.activeSelf && Mathf.Approximately(Time.timeScale, 1f),
            "local augment panel closes and combat resumes");
        Mark(host ? "host-augment-resumed" : "client-augment-resumed", cycle, "resumed");
        yield return Wait(() => MarkExists(host ? "client-augment-resumed" : "host-augment-resumed", cycle),
            "both peers close the augment panel and resume combat");
    }

    private bool IsObservingOffer(AugmentPanelUI panel, NetworkPlayerProgress chooser)
    {
        if (!panel.gameObject.activeInHierarchy || chooser.GetChoice(0) == null) return false;
        var label = GetSerializedField<TMP_Text>(panel, "statusText");
        if (!Session.Lobby.TryGetMember(chooser.OwnerClientId, out var member) ||
            label == null || !label.gameObject.activeInHierarchy ||
            !label.text.StartsWith(member.DisplayName, StringComparison.Ordinal)) return false;

        for (int slot = 0; slot < panel.optionUIs.Count; slot++)
        {
            var option = panel.optionUIs[slot];
            AugmentSO offered = chooser.GetChoice(slot);
            if (option.gameObject.activeSelf != (offered != null) || option.CurrentAugment != offered ||
                (offered != null && option.GetComponentInChildren<Button>().interactable))
                return false;
        }
        return true;
    }

    // 다른 참가자의 증강 카드 선택 차단 확인
    private static void VerifyObservedOfferIsReadOnly(AugmentPanelUI panel, NetworkPlayerProgress chooser)
    {
        int revision = chooser.AvailableOfferRevision;
        AugmentSO firstCard = chooser.GetChoice(0);
        panel.optionUIs[0].GetComponentInChildren<Button>().onClick.Invoke();
        panel.Select(firstCard);
        panel.SkipCurrentTicket();
        Require(!chooser.TrySelectChoice(revision, 0) && !panel.IsBusy &&
            chooser.AvailableOfferRevision == revision && chooser.GetChoice(0) == firstCard,
            "A spectator cannot consume a teammate's offer.");
    }

    private IEnumerator VerifyMatchEndReturnRestart(bool host, int cycle, bool victory)
    {
        NetworkLobbySnapshot before = Session.Lobby.Snapshot;
        Guid roomInstanceId = before.RoomInstanceId;
        int localChampion = LocalMember().Champion;
        GameObject previousPlayer = GameManager.Instance.CurrentPlayer;
        MatchResult receivedResult = default;
        bool received = false;
        int resultEventCount = 0;
        Action<MatchResult> resultListener = result =>
        {
            receivedResult = result;
            received = true;
            resultEventCount++;
        };
        Session.MatchResultReceived += resultListener;

        Mark(report.role + "-end-ready", cycle, "ready");
        yield return Wait(() => MarkExists((host ? "client" : "host") + "-end-ready", cycle),
            "both peers ready for match end");

        if (victory)
            yield return VerifyBossKill(host, cycle);
        else if (host)
        {
            Require(Session.MatchFlow != null && Session.MatchFlow.MemberCount == 2 && !Session.MatchFlow.Ended,
                "Server match flow tracks both players before ending.");
            int downedPlayers = 0;
            foreach (NetworkObject candidate in FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
            {
                if (!candidate.IsSpawned || !candidate.IsPlayerObject) continue;
                PlayerHealth health = candidate.GetComponent<PlayerHealth>();
                Require(health != null, "Every PlayerObject has authoritative health.");
                health.TakeDamage(health.MaxHealth * 10);
                Require(health.IsDead, "Server downs every PlayerObject to end the match.");
                downedPlayers++;
            }
            Require(downedPlayers == 2, "Server downs both participants.");
        }

        yield return Wait(() => Session.State == NetworkGameSessionState.Ended && received &&
            Session.Lobby != null && Session.Lobby.Snapshot.Phase == NetworkLobbyPhase.Ended,
            "both peers receive the ended phase and authoritative result", 30);
        yield return null;
        Require(resultEventCount == 1, "Each peer receives the match result exactly once.");
        yield return Wait(() => Session.Lobby.TeamQuest.Round == 0, "quest state cleared on match end");
        Require(GameResult.Data.HasValue, "The received match result is available to consumers.");
        MatchResult result = receivedResult;
        Require(result.Players != null && result.Players.Length == 2, "Ended result includes both players.");
        Require(result.Outcome == (victory ? MatchOutcome.Victory : MatchOutcome.Defeat),
            "The authoritative outcome matches the actual end condition.");
        if (victory)
        {
            VerifyVictoryCleanup(previousPlayer);
            int bossHp = int.Parse(File.ReadAllText(Path.Combine(directory, "boss-health-" + cycle)));
            Require(result.Players[0].DamageDealt == bossHp - FinishingHp && result.Players[0].Kills == 0 &&
                result.Players[0].Level > 7 && result.Players[1].DamageDealt == FinishingHp &&
                result.Players[1].Kills == 1 && result.Players[1].Level > 1,
                "Both contributors receive boss XP and only the guest earns the finishing kill.");
        }
        bool hasHostResult = false;
        bool hasGuestResult = false;
        for (int index = 0; index < result.Players.Length; index++)
        {
            PlayerResult playerResult = result.Players[index];
            hasHostResult |= playerResult.ClientId == before.Member0.ClientId && playerResult.DisplayName.ToString() == "TestHost";
            hasGuestResult |= playerResult.ClientId == before.Member1.ClientId && playerResult.DisplayName.ToString() == "TestGuest";
            if (victory) continue;
            string cardMarker = playerResult.ClientId == before.Member0.ClientId ? "host-card-" : "client-card-";
            var chosen = Resources.Load<AugmentSO>("Augments/Data/" + File.ReadAllText(Path.Combine(directory, cardMarker + cycle)));
            bool isWizard = playerResult.Champion == PlayerCharacterId.Wizard;
            Require(playerResult.Level >= 2 && playerResult.Augments.Length == (isWizard ? 2 : 1) &&
                Array.Exists(playerResult.Augments, entry => chosen is StatAugmentSO stat
                    ? entry.Kind == AugmentResultKind.Stat && entry.StatType == stat.type && Mathf.Approximately(entry.Value, stat.value)
                    : entry.Kind == AugmentResultKind.Skill && entry.SkillId.ToString() == chosen.name && entry.Stacks == 1),
                "Each result contains its own earned card.");
            if (isWizard)
                Require(Array.Exists(playerResult.Augments, entry => entry.Kind == AugmentResultKind.Skill &&
                    entry.SkillId.ToString() == "ParallelProjectile_Data" && entry.Stacks == 2),
                    "The wizard result contains both parallel stacks.");
        }
        Require(hasHostResult && hasGuestResult, "Result identities match the frozen lobby roster.");

        string signature = MatchResultSignature(result);
        Require(signature == MatchResultSignature(GameResult.Data.Value), "Stored and notified result payloads match.");
        Mark(report.role + "-match-result", cycle, signature);
        string peerRole = host ? "client" : "host";
        yield return Wait(() => MarkExists(peerRole + "-match-result", cycle), "peer result payload");
        Require(File.ReadAllText(Path.Combine(directory, peerRole + "-match-result-" + cycle)) == signature,
            "Host and client receive identical match result data.");
        yield return Wait(IsResultPanelVisible, "network result panel becomes visible", 10);
        Button returnToLobbyButton = VerifyResultPanel(true, host, result,
            host ? "TestHost" : "TestGuest");
        yield return Screenshot(cycle, "results");
        Mark(report.role + "-results-visible", cycle, "ready");
        yield return Wait(() => MarkExists(peerRole + "-results-visible", cycle), "both result screens captured");

        if (host)
        {
            Require(Session.CanReturnToLobby, "Only the ended host can return to the room.");
            Click(returnToLobbyButton);
            Require(Session.State == NetworkGameSessionState.ReturningToLobby,
                "The visible result button begins the shared scene return without shutting down NGO.");
        }

        yield return Wait(() => Session.State == NetworkGameSessionState.Lobby && Session.Lobby != null &&
            Session.Lobby.Snapshot.Phase == NetworkLobbyPhase.Lobby, "same room returns to lobby", 90);
        Require(Session.RoomInstanceId == roomInstanceId && Session.NetworkManager.IsListening,
            "Return retains the same room identity and NGO connection.");
        Require(PlayerCount() == 0 && !SceneManager.GetSceneByName("Map").isLoaded &&
            !SceneManager.GetSceneByName("InGame").isLoaded && SceneManager.GetSceneByName("TeamLobby").isLoaded,
            "Return unloads Map then InGame while retaining TeamLobby.");
        NetworkLobbySnapshot returned = Session.Lobby.Snapshot;
        Require(returned.MemberCount == 2 && !returned.Member1.Ready,
            "The connected guest remains in the same room and must ready again.");
        Require(LocalMember().Champion == localChampion, "Champion selections survive the return.");
        Require(GameResult.Data.HasValue, "The result remains available until the next match starts.");
        Require(host ? !Session.CanStart : !returned.Member1.Ready,
            "The next match is gated on renewed guest readiness.");

        Mark(report.role + "-returned", cycle, "returned");
        yield return Wait(() => MarkExists(peerRole + "-returned", cycle), "peer confirmed room return");
        if (host)
        {
            yield return Wait(() => Session.CanStart, "guest readiness unlocks the same room");
            Session.RequestStart();
        }
        else
        {
            Session.SetReady(true);
            yield return Wait(() => LocalMember().Ready, "guest readies again after match end");
        }

        yield return Wait(() => Session.State == NetworkGameSessionState.Running &&
            GameManager.Instance != null && GameManager.Instance.CurrentPlayer != null && PlayerCount() == 2,
            "same room successfully starts a second match", 100);
        yield return null;
        Require(Session.RoomInstanceId == roomInstanceId &&
            Session.Lobby.Snapshot.StartRevision != before.StartRevision,
            "Restart increments the match revision without replacing the room.");
        yield return Wait(() => Session.Lobby.TeamQuest.Goal > 0 && Session.Lobby.TeamQuest.Progress == 0 && Session.Lobby.TeamQuest.Round == 1, "team quest resets in the new match");
        Require(!GameResult.Data.HasValue, "A new match clears the previous result on both peers.");
        Require(GameManager.Instance.CurrentPlayer.GetComponent<PlayerStats>().GetAugmentedStatTypes().Count == 0,
            "New match starts without previous augments.");
        Require(GameManager.Instance.CurrentPlayer.GetComponent<PlayerAugments>().OwnedSkills.Count == 0,
            "New match clears the previous combat augment stacks.");
        Require(!ReferenceEquals(previousPlayer, GameManager.Instance.CurrentPlayer),
            "Restart creates a fresh local PlayerObject.");

        Require(resultEventCount == 1 && GameManager.Instance.CurrentPlayer.GetComponent<PlayerLevelSystem>().level == 1 &&
            !SpawnManager.Instance.BossDefeated && FindFirstObjectByType<BossWeakPoint>() == null,
            "Restart clears boss progress and level without duplicate results.");
        Record(result.Outcome + " verified on both peers with fresh restart");
        Session.MatchResultReceived -= resultListener;
        Record(report.role + " ended, returned to, and restarted the same LAN room with identical results");
    }

    private static string MatchResultSignature(MatchResult result)
    {
        var signature = new StringBuilder();
        signature.Append(result.Outcome).Append(';');
        AppendResultFloat(signature, result.MatchSeconds);
        int playerCount = result.Players != null ? result.Players.Length : 0;
        signature.Append(playerCount).Append(';');
        for (int playerIndex = 0; playerIndex < playerCount; playerIndex++)
        {
            PlayerResult player = result.Players[playerIndex];
            signature.Append((int)player.Champion).Append(';');
            AppendResultText(signature, player.DisplayName.ToString());
            signature.Append(player.ClientId).Append(';').Append(player.DamageDealt).Append(';')
                .Append(player.Kills).Append(';').Append(player.Level).Append(';');
            AppendResultFloat(signature, player.AliveSeconds);
            AppendResultFloat(signature, player.AttackDamage);
            AppendResultFloat(signature, player.MaxHp);
            AppendResultFloat(signature, player.Defense);
            AppendResultFloat(signature, player.MoveSpeed);
            AppendResultFloat(signature, player.AttackSpeed);
            int augmentCount = player.Augments != null ? player.Augments.Length : 0;
            signature.Append(augmentCount).Append(';');
            for (int augmentIndex = 0; augmentIndex < augmentCount; augmentIndex++)
            {
                AugmentResult augment = player.Augments[augmentIndex];
                signature.Append((int)augment.Kind).Append(';').Append((int)augment.StatType).Append(';');
                AppendResultFloat(signature, augment.Value);
                AppendResultText(signature, augment.SkillId.ToString());
                signature.Append(augment.Stacks).Append(';');
            }
        }
        return signature.ToString();
    }

    private static void AppendResultFloat(StringBuilder builder, float value)
    {
        builder.Append(value.ToString("R", CultureInfo.InvariantCulture)).Append(';');
    }

    private static void AppendResultText(StringBuilder builder, string value)
    {
        value = value ?? string.Empty;
        builder.Append(value.Length).Append(':').Append(value).Append(';');
    }

    private static bool Gained(PlayerLevelSystem level, int startLevel, int startExp, int reward)
    {
        return level.level > startLevel || level.currentExp >= startExp + reward;
    }

    private int EnemyCount() => FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None).Length;

    private IEnumerator ProbeAdmissions()
    {
        yield return Wait(() => Session != null, "probe bootstrap");
        yield return Wait(() => MarkExists("probe-full-room", 1), "full room probe barrier", 100);
        Guid room = Guid.Parse(File.ReadAllText(Path.Combine(directory, "probe-full-room-1")));
        Require(RoomConnectionPayload.TryEncode(Guid.NewGuid(), "Probe", out byte[] stale, out _), "Encode stale probe.");
        yield return RejectProbe(stale, "stale");
        Require(RoomConnectionPayload.TryEncode(room, "Probe", out byte[] payload, out _), "Encode valid probe.");
        byte[] wrongVersion = (byte[])payload.Clone();
        wrongVersion[0]++;
        yield return RejectProbe(wrongVersion, "protocol");
        yield return RejectProbe(payload, "full");
        Mark("probe-full-complete", 1, "rejected");
        yield return Wait(() => MarkExists("probe-locked-room", 1), "locked room probe barrier", 100);
        yield return RejectProbe(payload, "not accepting");
        Mark("probe-locked-complete", 1, "rejected");
    }

    private IEnumerator RejectProbe(byte[] payload, string expectedReason)
    {
        NetworkManager manager = Session.NetworkManager;
        rejectionReason = null;
        probeConnected = false;
        manager.NetworkConfig.ConnectionData = payload;
        manager.NetworkConfig.PlayerPrefab = null;
        manager.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", 7777);
        manager.OnClientConnectedCallback += ProbeConnected;
        manager.OnClientDisconnectCallback += ProbeDisconnected;
        Require(manager.StartClient(), "Probe client starts real transport.");
        yield return Wait(() => rejectionReason != null || probeConnected, "server rejection: " + expectedReason);
        manager.OnClientConnectedCallback -= ProbeConnected;
        manager.OnClientDisconnectCallback -= ProbeDisconnected;
        Require(!probeConnected && rejectionReason.IndexOf(expectedReason, StringComparison.OrdinalIgnoreCase) >= 0,
            "Server rejects with expected reason " + expectedReason + "; actual: " + rejectionReason);
        Record("authoritative rejection: " + rejectionReason);
        if (manager.IsListening && !manager.ShutdownInProgress) manager.Shutdown();
        yield return Wait(() => !manager.IsListening && !manager.ShutdownInProgress, "probe transport drain");
        Require(PlayerCount() == 0, "Rejected probe never receives PlayerObjects.");
    }

    private void ProbeConnected(ulong clientId) { probeConnected = true; }
    private void ProbeDisconnected(ulong clientId) { rejectionReason = Session.NetworkManager.DisconnectReason ?? ""; }

    private void InjectInvalidMap(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Map") return;
        SceneManager.sceneLoaded -= InjectInvalidMap;
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.CompareTag("PlayerSpawnPoint"))
                {
                    child.gameObject.tag = "Untagged";
                    mapFaultInjected = true;
                    Record("injected missing authored spawn marker in runtime host scene only");
                    return;
                }
        throw new InvalidOperationException("Map fault injection found no authored spawn marker.");
    }

    private IEnumerator HostLossAndSolo()
    {
        const string roomName = "Host Loss Test";
        if (host)
        {
            SetInput("ProfileNameInput", "TestHost");
            Click("SaveProfileButton");
            Click("CreateRoomButton");
            SetInput("RoomNameInput", roomName);
            Click("ConfirmCreateButton");
            yield return Wait(() => Session.State == NetworkGameSessionState.Lobby, "host-loss room");
            Mark("host-loss-advertising", 4, "ready");
        }
        else
        {
            yield return Wait(() => MarkExists("host-loss-advertising", 4), "host-loss advertisement");
            SetInput("ProfileNameInput", "TestGuest");
            Click("SaveProfileButton");
            yield return Wait(() => JoinButton(roomName) != null, "host-loss room discovery");
            Click(JoinButton(roomName));
        }
        yield return Wait(() => Session.State == NetworkGameSessionState.Lobby && Session.Lobby != null &&
            Session.Lobby.Snapshot.MemberCount == 2, "host-loss committed roster");
        Mark(host ? "host-loss-host-synced" : "host-loss-guest-synced", 4, "ready");
        yield return Wait(() => MarkExists(host ? "host-loss-guest-synced" : "host-loss-host-synced", 4),
            "both peers synchronized before host departure");
        if (host) Click("LeaveButton");
        yield return Wait(() => Session.State == NetworkGameSessionState.Browsing, "host departure cleanup", 60);
        Require(PlayerCount() == 0 && !SceneManager.GetSceneByName("TeamLobby").isLoaded,
            "Host departure leaves no lobby or player objects.");
        if (!host)
        {
            Require(!string.IsNullOrEmpty(Session.Error), "Guest receives a visible host departure reason.");
            Mark("host-loss-guest-stopped", 4, "stopped");
            yield break;
        }
        yield return Wait(() => MarkExists("host-loss-guest-stopped", 4), "guest observed host departure");
        Click("CreateRoomButton");
        SetInput("RoomNameInput", "Solo Test");
        Click("ConfirmCreateButton");
        yield return Wait(() => Session.State == NetworkGameSessionState.Lobby, "solo lobby");
        yield return Wait(() => GameObject.Find("SwordButton") != null, "solo champion controls");
        Click("SwordButton");
        yield return Wait(() => Session.CanStart, "solo selected host eligible");
        Click("StartMatchButton");
        yield return Wait(() => Session.State == NetworkGameSessionState.Running &&
            GameManager.Instance != null && GameManager.Instance.CurrentPlayer != null, "solo combat");
        Require(PlayerCount() == 1, "Solo start spawns exactly one player.");
        Require(NetworkGameSession.IsCombatRunning && Quest.Round == 1 && Quest.Goal > 0 &&
            Quest.Objective != TeamQuestObjective.SharedKills, "Solo host starts with a playable quest.");
        Record("solo host quest ready on combat entry");
        yield return Screenshot(4, "solo");
        Click("OpenLeaveButton");
        Click("LeaveConfirmButton");
        yield return Wait(() => Session.State == NetworkGameSessionState.Browsing, "solo cleanup", 60);
        Require(PlayerCount() == 0 && !NetworkGameSession.IsNetworkSessionActive, "Solo cleanup drains network state.");
        Session.BackToStart();
        yield return Wait(() => Session.State == NetworkGameSessionState.Entry && Session.Discovery.IsFullyStopped,
            "discovery drained before offline transition");
        SceneManager.LoadScene("InGame", LoadSceneMode.Single);
        yield return Wait(() => GameManager.Instance != null && GameManager.Instance.IsActiveSession &&
            GameManager.Instance.CurrentPlayer != null, "offline startup after network session", 100);
        GameManager offline = GameManager.Instance;
        Require(!offline.IsNetworkCombatActive && !NetworkGameSession.IsNetworkSessionActive && PlayerCount() == 0,
            "Offline startup never spawns network PlayerObjects.");
        var level = offline.CurrentPlayer.GetComponent<PlayerLevelSystem>();
        yield return VerifyOfflineAugmentRetry(offline, level);
        int xp = level.currentExp;
        level.AddExp(1);
        Require(level.currentExp == xp + 1, "Offline XP mutation is restored after networking.");
        offline.PauseGame();
        Require(offline.IsPaused && Time.timeScale == 0f, "Offline pause is restored.");
        offline.ResumeGame();
        Require(!offline.IsPaused && Time.timeScale == 1f, "Offline resume is restored.");
        yield return Screenshot(6, "offline-after-network");

        Require(!GameResult.Data.HasValue, "Offline startup has no stale result before its first death.");
        Require(IsResultPanelHidden(), "The result panel starts inactive during offline combat.");
        GameObject previousOfflinePlayer = offline.CurrentPlayer;
        int previousOfflineSessionId = offline.SessionId;
        string offlinePlayerName = LocalPlayerProfile.LoadDisplayName();
        PlayerResult expectedOfflinePlayer = PlayerResult.Capture(previousOfflinePlayer, offlinePlayerName, 0);
        PlayerHealth offlineHealth = offline.CurrentPlayer.GetComponent<PlayerHealth>();
        Require(ReferenceEquals(previousOfflinePlayer, offline.CurrentPlayer) &&
            previousOfflinePlayer.GetComponent<PlayerHealth>() == offlineHealth,
            "Offline result expectations are captured from the active player before death.");

        int resultChangedCount = 0;
        MatchResult? publishedOfflineResult = null;
        Action resultChanged = () =>
        {
            resultChangedCount++;
            publishedOfflineResult = GameResult.Data;
        };
        GameResult.Changed += resultChanged;
        try
        {
            offlineHealth.TakeDamage(offlineHealth.MaxHealth * 10);
        }
        finally
        {
            GameResult.Changed -= resultChanged;
        }

        Require(offlineHealth.IsDead, "The offline player reaches the actual dead state before result capture.");
        Require(!offline.IsActiveSession && offline.CurrentPlayer == null,
            "Offline player death ends its combat session without a separate teardown call.");
        Require(resultChangedCount == 1 && publishedOfflineResult.HasValue && GameResult.Data.HasValue,
            "The real offline death publication raises the result change event exactly once.");

        MatchResult offlineDeathResult = publishedOfflineResult.Value;
        MatchResult storedOfflineResult = GameResult.Data.Value;
        Require(offlineDeathResult.MatchSeconds > 0f && !float.IsInfinity(offlineDeathResult.MatchSeconds) &&
            offlineDeathResult.MatchSeconds == storedOfflineResult.MatchSeconds,
            "The observed result contains the real positive match duration and matches the stored result.");
        Require(offlineDeathResult.Players != null && offlineDeathResult.Players.Length == 1 &&
            storedOfflineResult.Players != null && storedOfflineResult.Players.Length == 1,
            "The actual offline result contains the single player who died.");
        PlayerResult offlinePlayerResult = offlineDeathResult.Players[0];
        Require(offlinePlayerResult.DisplayName.ToString() == offlinePlayerName &&
            offlinePlayerResult.ClientId == expectedOfflinePlayer.ClientId &&
            offlinePlayerResult.Champion == expectedOfflinePlayer.Champion,
            "The actual result identifies the pre-death offline player using the local profile name.");
        Require(offlinePlayerResult.Level > 0 && offlinePlayerResult.Level == expectedOfflinePlayer.Level,
            "The actual result preserves the pre-death player level.");
        Require(offlinePlayerResult.AttackDamage > 0f &&
            Mathf.Approximately(offlinePlayerResult.AttackDamage, expectedOfflinePlayer.AttackDamage) &&
            offlinePlayerResult.MaxHp > 0f &&
            Mathf.Approximately(offlinePlayerResult.MaxHp, expectedOfflinePlayer.MaxHp) &&
            Mathf.Approximately(offlinePlayerResult.Defense, expectedOfflinePlayer.Defense) &&
            offlinePlayerResult.MoveSpeed > 0f &&
            Mathf.Approximately(offlinePlayerResult.MoveSpeed, expectedOfflinePlayer.MoveSpeed) &&
            offlinePlayerResult.AttackSpeed > 0f &&
            Mathf.Approximately(offlinePlayerResult.AttackSpeed, expectedOfflinePlayer.AttackSpeed),
            "The actual result preserves the pre-death player's nonzero combat stats.");
        yield return Wait(IsResultPanelVisible, "offline result panel becomes visible", 10);
        Require(offlineDeathResult.Outcome == MatchOutcome.Defeat, "Offline death is a defeat.");
        VerifyResultPanel(false, false, offlineDeathResult, offlinePlayerName);
        yield return Screenshot(6, "offline-results");

        Click("RestartOfflineButton");
        yield return Wait(() => GameManager.Instance != null && GameManager.Instance.IsActiveSession &&
            GameManager.Instance.SessionId != previousOfflineSessionId && GameManager.Instance.CurrentPlayer != null &&
            !GameResult.Data.HasValue, "offline result button restarts into a fresh session without stale data", 100);
        GameManager restartedOffline = GameManager.Instance;
        Require(!ReferenceEquals(previousOfflinePlayer, restartedOffline.CurrentPlayer) &&
            !restartedOffline.IsNetworkCombatActive && !NetworkGameSession.IsNetworkSessionActive && PlayerCount() == 0,
            "Offline restart spawns a fresh local player without network PlayerObjects.");
        yield return Wait(IsResultPanelHidden, "result panel hides after the restart clears its snapshot", 10);
        yield return VerifyOfflineVictory(restartedOffline, offlinePlayerName);
        restartedOffline = GameManager.Instance;
        restartedOffline.EndCombatSession(restartedOffline.SessionId);
        Require(!restartedOffline.IsActiveSession && restartedOffline.CurrentPlayer == null &&
            !GameResult.Data.HasValue, "Restarted offline session cleans up without restoring stale results.");
        Record("offline startup XP pause resume, death result, UI restart and cleanup verified");
    }

    private NetworkLobbyMemberSnapshot LocalMember()
    {
        var snapshot = Session.Lobby.Snapshot;
        return snapshot.Member0.ClientId == Session.NetworkManager.LocalClientId ? snapshot.Member0 : snapshot.Member1;
    }

    private IEnumerator VerifyReplicatedReviveCountdown(bool host)
    {
        yield return Wait(HasPendingGuestReviveSnapshot, "revive snapshot matches the running lobby revision", 5);

        NetworkLobbySnapshot roster = Session.Lobby.Snapshot;
        ReviveSnapshot revives = Session.Lobby.Revives;
        Require(roster.Phase == NetworkLobbyPhase.Running && revives.StartRevision == roster.StartRevision,
            "Revive snapshot is tagged with the current running lobby revision.");
        Require(revives.Member0.ClientId == roster.Member0.ClientId &&
            revives.Member1.ClientId == roster.Member1.ClientId,
            "Revive slot client IDs match the ordered lobby member slots on both peers.");
        Require(!revives.Member0.Pending && revives.Member0.ReviveAtServerTime == 0d,
            "The living host has no pending revive deadline.");
        Require(revives.Member1.Pending && !double.IsNaN(revives.Member1.ReviveAtServerTime) &&
            !double.IsInfinity(revives.Member1.ReviveAtServerTime),
            "The downed guest has a finite pending revive deadline.");

        double serverNow = Session.Lobby.CombatTime;
        double remaining = revives.Member1.ReviveAtServerTime - serverNow;
        Require(remaining > 0d, "The replicated revive deadline is still in the future on server time.");
        if (host)
        {
            Require(Session.MatchFlow.TryGetReviveTime(roster.Member1.ClientId, out double serverDeadline) &&
                Math.Abs(revives.Member1.ReviveAtServerTime - serverDeadline) < 0.001d,
                "Published countdown deadline matches the authoritative server MatchFlow deadline.");
        }

        string signature = ReviveSnapshotSignature(revives);
        string peerRole = host ? "client" : "host";
        Mark(report.role + "-revive-snapshot", 2, signature);
        yield return Wait(() => MarkExists(peerRole + "-revive-snapshot", 2), "peer revive snapshot");
        Require(File.ReadAllText(Path.Combine(directory, peerRole + "-revive-snapshot-2")) == signature,
            "Both peers observe identical revision, member slots and server-time deadline.");

        yield return Wait(() => RevivalCountdownShowsDeadline(revives.Member1.ClientId,
            revives.Member1.ReviveAtServerTime), "countdown UI renders the replicated server-time deadline", 5);
        Require(RevivalCountdownShowsDeadline(revives.Member1.ClientId, revives.Member1.ReviveAtServerTime),
            "Visible revival countdown text agrees with the authoritative server-time deadline.");
    }

    private bool HasPendingGuestReviveSnapshot()
    {
        if (Session == null || Session.Lobby == null || Session.NetworkManager == null)
            return false;
        NetworkLobbySnapshot roster = Session.Lobby.Snapshot;
        ReviveSnapshot revives = Session.Lobby.Revives;
        return roster.Phase == NetworkLobbyPhase.Running &&
               revives.StartRevision == roster.StartRevision &&
               revives.Member0.ClientId == roster.Member0.ClientId &&
               revives.Member1.ClientId == roster.Member1.ClientId &&
               !revives.Member0.Pending && revives.Member1.Pending;
    }

    private bool RevivalCountdownShowsDeadline(ulong clientId, double deadline)
    {
        RevivalCountdownUI countdown = FindFirstObjectByType<RevivalCountdownUI>();
        GameObject panel = GetSerializedField<GameObject>(countdown, "countdownPanel");
        TMP_Text label = GetSerializedField<TMP_Text>(countdown, "countdownText");
        if (panel == null || !panel.activeInHierarchy || label == null ||
            label.gameObject.name != "RevivalCountdownText" || Session == null || Session.NetworkManager == null)
            return false;

        NetworkLobbySnapshot roster = Session.Lobby.Snapshot;
        string memberName = roster.Member1.ClientId == clientId ? roster.Member1.DisplayName : null;
        string prefix = memberName + " 부활까지 ";
        string text = label.text;
        if (string.IsNullOrEmpty(memberName) || !text.StartsWith(prefix, StringComparison.Ordinal) ||
            !text.EndsWith("초", StringComparison.Ordinal))
            return false;

        string secondsText = text.Substring(prefix.Length, text.Length - prefix.Length - 1);
        if (!int.TryParse(secondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int displayedSeconds))
            return false;
        int expectedSeconds = (int)Math.Ceiling(Math.Max(0d, deadline - Session.Lobby.CombatTime));
        return Math.Abs(displayedSeconds - expectedSeconds) <= 1;
    }

    private bool IsResultPanelVisible()
    {
        ResultPanelUI view = FindFirstObjectByType<ResultPanelUI>();
        GameObject panel = GetSerializedField<GameObject>(view, "resultPanel");
        return view != null && panel != null && panel.activeInHierarchy;
    }

    private bool IsResultPanelHidden()
    {
        ResultPanelUI view = FindFirstObjectByType<ResultPanelUI>();
        GameObject panel = GetSerializedField<GameObject>(view, "resultPanel");
        return view != null && panel != null && !panel.activeSelf;
    }

    private Button VerifyResultPanel(bool networkMatch, bool host, MatchResult result, string expectedPlayerName)
    {
        ResultPanelUI view = FindFirstObjectByType<ResultPanelUI>();
        GameObject mainCanvas = GameObject.Find("MainCanvas");
        Require(view != null && mainCanvas != null && view.gameObject == mainCanvas,
            "ResultPanelUI is attached to MainCanvas.");
        GameObject panel = GetSerializedField<GameObject>(view, "resultPanel");
        Require(panel != null && panel.name == "ResultPanel" && panel.transform.IsChildOf(mainCanvas.transform) &&
            panel.activeInHierarchy, "The result panel is a visible MainCanvas child.");

        TMP_Text title = GetSerializedField<TMP_Text>(view, "resultTitleText");
        Require(title != null && title.gameObject.activeInHierarchy &&
            title.text == (result.Outcome == MatchOutcome.Victory ? "승리 · 보스 처치" : "패배 · 전원 쓰러짐"),
            "Visible title matches the outcome.");
        TMP_Text durationText = GetSerializedField<TMP_Text>(view, "matchDurationText");
        Require(durationText != null && durationText.text == FormatResultDuration(result.MatchSeconds),
            "Visible result duration text matches the captured result.");
        PlayerResultUI[] columns = GetSerializedField<PlayerResultUI[]>(view, "playerColumns");
        Require(columns != null && columns.Length > 0 && columns[0] != null,
            "Result UI has a populated player column.");
        TMP_Text nameText = GetSerializedField<TMP_Text>(columns[0], "playerNameText");
        Require(nameText != null && nameText.text == "이름: " + expectedPlayerName,
            "Visible player result text matches the local result identity.");

        if (networkMatch)
        {
            Require(columns.Length >= 2, "Both result columns are present.");
            foreach (PlayerResultUI column in columns)
            {
                if (result.Outcome == MatchOutcome.Victory)
                {
                    Require(GetSerializedField<TMP_Text>(column, "noAugmentsText").gameObject.activeInHierarchy,
                        "An empty build displays the no-augment message.");
                    continue;
                }
                RectTransform content = GetSerializedField<RectTransform>(column, "augmentListContent");
                Require(content != null && content.GetComponentsInChildren<TMP_Text>().Length > 0,
                    "Each result column displays an earned augment.");
            }
            Button returnButton = GetSerializedField<Button>(view, "returnToLobbyButton");
            Button leaveButton = GetSerializedField<Button>(view, "leaveNetworkButton");
            Require(returnButton != null && returnButton.gameObject.name == "ReturnToLobbyButton" &&
                returnButton.gameObject.activeInHierarchy == host && returnButton.interactable == host,
                "Only the ended host has an actionable ReturnToLobbyButton.");
            Require(leaveButton != null && leaveButton.gameObject.name == "LeaveResultButton" &&
                leaveButton.gameObject.activeInHierarchy,
                "The ended network result view exposes its LeaveResultButton.");
            return host ? returnButton : null;
        }

        Button restartButton = GetSerializedField<Button>(view, "restartOfflineButton");
        Button menuButton = GetSerializedField<Button>(view, "returnOfflineToMenuButton");
        Require(restartButton != null && restartButton.gameObject.name == "RestartOfflineButton" &&
            restartButton.gameObject.activeInHierarchy && restartButton.interactable,
            "Offline results expose an actionable RestartOfflineButton.");
        Require(menuButton != null && menuButton.gameObject.name == "ReturnOfflineMenuButton" &&
            menuButton.gameObject.activeInHierarchy && menuButton.interactable,
            "Offline results expose their menu navigation button.");
        return null;
    }

    private IEnumerator VerifyOfflineAugmentRetry(GameManager session, PlayerLevelSystem level)
    {
        var manager = AugmentManager.Instance;
        var panel = UIManager.Instance.augmentPanelUI;
        var broken = ScriptableObject.CreateInstance<SkillAugmentSO>(); // deliberately missing prefab path
        var valid = Resources.Load<StatAugmentSO>("Augments/Data/Damage_Data");
        int count = manager.optionCount;
        try
        {
            level.Choices.Grant(1, () => new List<AugmentSO> { broken, valid });
            int ticket = level.Choices.Ticket;
            panel.Select(broken);
            yield return Wait(() => !level.Choices.Options.Contains(broken), "failed card is replaced");
            Require(level.Choices.Ticket == ticket && level.Choices.Options.Contains(valid) &&
                !manager.SkipExhausted(session.SessionId, ticket), "Retry preserves the ticket and other eligible cards.");
            yield return Wait(() => panel.optionUIs.Exists(option => option.CurrentAugment == valid &&
                option.GetComponentInChildren<Button>().interactable), "retry choices become available");
            panel.Select(valid);
            yield return Wait(() => level.Choices.Ticket == 0, "successful retry consumes the original ticket");

            manager.optionCount = 0;
            level.Choices.Grant(1, () => new List<AugmentSO> { broken });
            ticket = level.Choices.Ticket;
            panel.Select(broken);
            yield return Wait(() => level.Choices.Options.Count == 0, "exhausted offer is displayed");
            Require(!manager.SkipExhausted(session.SessionId, ticket - 1), "A stale skip cannot consume the offer.");
            panel.SkipCurrentTicket();
            Require(level.Choices.Ticket == 0 && !session.IsPaused, "Skipping the exhausted offer resumes play.");
        }
        finally
        {
            manager.optionCount = count;
            Destroy(broken);
        }
    }

    private static string FormatResultDuration(float seconds)
    {
        long totalSeconds = Math.Max(0L, (long)Math.Floor(seconds));
        return "경기 시간: " + (totalSeconds / 60L).ToString("00", CultureInfo.InvariantCulture) + ":" +
               (totalSeconds % 60L).ToString("00", CultureInfo.InvariantCulture);
    }

    private static string ReviveSnapshotSignature(ReviveSnapshot snapshot)
    {
        return snapshot.StartRevision.ToString(CultureInfo.InvariantCulture) + ";" +
               ReviveSlotSignature(snapshot.Member0) + ";" + ReviveSlotSignature(snapshot.Member1);
    }

    private static string ReviveSlotSignature(ReviveSnapshotSlot slot)
    {
        return slot.ClientId.ToString(CultureInfo.InvariantCulture) + "," + slot.Pending + "," +
               slot.ReviveAtServerTime.ToString("R", CultureInfo.InvariantCulture);
    }

    private static T GetSerializedField<T>(object target, string fieldName) where T : class
    {
        if (target == null)
            return null;
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
        return field != null ? field.GetValue(target) as T : null;
    }

    private Button JoinButton(string roomName)
    {
        foreach (var row in FindObjectsByType<LanRoomRowUI>(FindObjectsSortMode.None))
        {
            var room = (LanDiscoveredRoom)typeof(LanRoomRowUI).GetField("room", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(row);
            if (room == null || room.RoomName != roomName || !room.IsJoinable || (nonLoopback && IPAddress.IsLoopback(room.Address))) continue;
            var button = row.GetComponentInChildren<Button>();
            if (button == null || !button.interactable) continue;
            report.endpoint = room.Endpoint.ToString();
            return button;
        }
        return null;
    }

    private int PlayerCount()
    {
        int count = 0;
        foreach (var value in FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
            if (value.IsSpawned && value.IsPlayerObject) count++;
        return count;
    }

    private IEnumerator Wait(Func<bool> predicate, string description, float seconds = 40)
    {
        double deadline = Time.realtimeSinceStartupAsDouble + seconds;
        while (!predicate())
        {
            if (Time.realtimeSinceStartupAsDouble > deadline)
                throw new TimeoutException(description + ": " + (Session != null ? Session.State + " / " + Session.Status + " / " + Session.Error : "no session"));
            yield return null;
        }
        Record("observed " + description);
    }

    private IEnumerator Screenshot(int cycle, string phase)
    {
        string path = Path.Combine(directory, report.role + "-" + cycle + "-" + phase + ".png");
        yield return null;
        ScreenCapture.CaptureScreenshot(path);
        yield return Wait(() => File.Exists(path) && new FileInfo(path).Length > 1024, "screenshot " + phase, 15);
    }

    private void Click(string name)
    {
        var found = GameObject.Find(name);
        Require(found != null, "Visible button exists: " + name);
        Click(found.GetComponent<Button>());
    }

    private void Click(Button button)
    {
        Require(button != null && button.gameObject.activeInHierarchy && button.interactable, "Button is actionable.");
        Record("click " + button.name);
        button.onClick.Invoke();
    }

    private void SetInput(string name, string value)
    {
        var found = GameObject.Find(name);
        Require(found != null, "Visible input exists: " + name);
        found.GetComponent<TMP_InputField>().text = value;
        Record("input " + name + " = " + value);
    }

    // 프로세스 간 완료 신호 · 임시 파일 저장 후 원자적 교체
    private void Mark(string name, int cycle, string value)
    {
        string path = Path.Combine(directory, name + "-" + cycle);
        string pending = path + ".tmp";
        File.WriteAllText(pending, value);
        if (File.Exists(path)) File.Replace(pending, path, null);
        else File.Move(pending, path);
    }
    private bool MarkExists(string name, int cycle) => File.Exists(Path.Combine(directory, name + "-" + cycle));
    private void Record(string value)
    {
        report.events.Add(value);
        report.eventTimes.Add(DateTime.UtcNow.ToString("o"));
        Debug.Log("LAN_SCENARIO " + report.role + ": " + value);
    }
    private static void Require(bool value, string description) { if (!value) throw new InvalidOperationException(description); }
    private void Finish(bool passed, string error)
    {
        SceneManager.sceneLoaded -= InjectInvalidMap;
        finished = true;
        report.passed = passed;
        report.error = error;
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, report.role + ".json"), JsonUtility.ToJson(report, true));
        }
        Debug.Log("LAN_SCENARIO_RESULT " + JsonUtility.ToJson(report));
        Application.Quit(passed ? 0 : 1);
    }
}
#endif
