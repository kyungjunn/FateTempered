#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// --lan-test-quests. 목표 추첨은 서버에서 실행하고 효과별 검사는 동일한 전투 안에서 조건을 고정한다.
public sealed partial class LanRoomScenario
{
    private NetworkLobbyState.TeamQuestSnapshot Quest => Session?.Lobby != null
        ? Session.Lobby.TeamQuest : throw new InvalidOperationException("Quest lobby disconnected.");

    private IEnumerator CompareQuest(string step, int round, TeamQuestPhase phase, int progress)
    {
        yield return Wait(() => Quest.Round == round && Quest.Phase == phase && Quest.Progress == progress,
            "quest " + step, 12);
        double end = phase == TeamQuestPhase.Active ? Quest.Deadline : Quest.NextAt;
        Require(Quest.PhaseDuration > 0 && Quest.RemainingSeconds(end - Quest.PhaseDuration - 0.1) ==
            Mathf.CeilToInt(Quest.PhaseDuration) && Quest.RemainingSeconds(end - 0.1) == 1 &&
            Quest.RemainingSeconds(end) == 0, "HUD respects both countdown bounds on " + step);
        string signature = JsonUtility.ToJson(Quest);
        // 시간 필드는 원본 JSON끼리 비교한다. 역직렬화한 double은 마지막 자리에서 달라질 수 있다.
        var decoded = JsonUtility.FromJson<NetworkLobbyState.TeamQuestSnapshot>(signature);
        Require(decoded.HostEffect.Equals(Quest.HostEffect) && decoded.GuestEffect.Equals(Quest.GuestEffect),
            "Quest comparison includes both personal effects.");
        string marker = "-quest-" + step;
        Mark(report.role + marker, round, signature);
        string peer = (host ? "client" : "host") + marker;
        yield return Wait(() => MarkExists(peer, round), "peer quest " + step, 12);
        Require(File.ReadAllText(Path.Combine(directory, peer + "-" + round)) == signature,
            "Both peers agree on objective, deadlines and personal effects: " + step);
    }

    private IEnumerator QuestBarrier(string step)
    {
        Mark(report.role + "-checked-" + step, 1, "ok");
        yield return Wait(() => MarkExists((host ? "client" : "host") + "-checked-" + step, 1),
            "both checked " + step, 12);
    }

    private IEnumerator VerifyTeamQuests()
    {
        var members = FindObjectsByType<NetworkPlayerProgress>(FindObjectsSortMode.None);
        var leader = Array.Find(members, p => p.IsOwnedByServer);
        var guest = Array.Find(members, p => !p.IsOwnedByServer);
        var local = host ? leader : guest;
        var hud = local.GetComponent<NetworkGrowthHUD>();
        var first = leader.GetComponent<PlayerDamageDealer>();
        var second = guest.GetComponent<PlayerDamageDealer>();
        var leaderHp = leader.GetComponent<PlayerHealth>();
        var guestHp = guest.GetComponent<PlayerHealth>();
        var leaderStats = leader.GetComponent<PlayerStats>();
        var guestStats = guest.GetComponent<PlayerStats>();
        var enemies = FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None);
        if (host)
        {
            SpawnManager.Instance.enabled = false;
            foreach (var enemy in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None)) enemy.enabled = false;
            Require(enemies.Length >= 4, "Four live quest targets");
        }

        yield return CompareQuest("random", 1, TeamQuestPhase.Active, 0);
        yield return Wait(() => !UIManager.Instance.loadingPanelUI.gameObject.activeInHierarchy &&
            hud.Caption != null && hud.Caption.Contains("실패"), "visible randomized objective");
        yield return Screenshot(1, "quest-random");
        yield return QuestBarrier("initial");
        if (host)
        {
            ServerQuests.Begin(TeamQuestObjective.Kills, 1, TeamQuestReward.Heal, TeamQuestPenalty.Skill, 15);
            leaderHp.TakeDamage(25);
            guestHp.TakeDamage(10);
        }
        yield return Wait(() => leaderHp.CurrentHealth == leaderHp.MaxHealth - 25 &&
            guestHp.CurrentHealth == guestHp.MaxHealth - 10, "injuries replicated");
        yield return CompareQuest("heal-start", 2, TeamQuestPhase.Active, 0);
        if (host) enemies[0].TakeDamage(enemies[0].CurrentHealth);
        yield return CompareQuest("heal", 2, TeamQuestPhase.Succeeded, 1);
        yield return Wait(() => leaderHp.CurrentHealth == leaderHp.MaxHealth - 5 &&
            guestHp.CurrentHealth == guestHp.MaxHealth && hud.Caption.Contains(host ? "체력 +20" : "체력 +10"),
            "individual capped healing on both peers");
        yield return Screenshot(2, "quest-heal");
        yield return QuestBarrier("healing");

        if (host)
        {
            ServerQuests.Begin(TeamQuestObjective.SharedKills, 1, TeamQuestReward.Experience, TeamQuestPenalty.Skill, 15);
            first.DealDamage(enemies[1], enemies[1].CurrentHealth, PlayerDamageType.BasicAttack);
            enemies[2].GetComponent<UnityEngine.AI.NavMeshAgent>().enabled = false;
            enemies[2].transform.position = guest.transform.position + guest.transform.forward * 1.8f;
            first.DealDamage(enemies[2], enemies[2].CurrentHealth - 10, PlayerDamageType.BasicAttack);
        }
        yield return CompareQuest("single-kill-ignored", 3, TeamQuestPhase.Active, 0);
        yield return Wait(() => hud.Caption.Contains("협공 처치") && Array.Exists(enemies, enemy =>
            enemy != null && enemy.CurrentHealth == 10 &&
            Vector3.Distance(enemy.transform.position, guest.transform.position) < 2.4f), "shared target in sword range");
        yield return Screenshot(3, "quest-shared");
        yield return QuestBarrier("shared");
        if (!host)
        {
            guest.GetComponent<MeleePlayerAttack>().TryAttack();
            Record("guest requested the shared kill through its basic attack");
        }
        yield return CompareQuest("xp", 3, TeamQuestPhase.Succeeded, 1);
        // 호스트는 첫 검사 XP 1과 단독 처치 50을 더 받는다.
        yield return Wait(() => leader.GetComponent<PlayerLevelSystem>().currentExp == 101 + Quest.RewardAmount &&
            guest.GetComponent<PlayerLevelSystem>().currentExp == 50 + Quest.RewardAmount, "shared kill and exact quest XP");
        Require(Quest.HostEffect.Amount == Quest.RewardAmount && Quest.GuestEffect.Amount == Quest.RewardAmount,
            "XP reward amount matches on both participants.");
        yield return QuestBarrier("xp");

        if (host)
        {
            ServerQuests.Begin(TeamQuestObjective.Kills, 2, TeamQuestReward.Heal, TeamQuestPenalty.Stat, 2);
            var defense = Resources.Load<StatAugmentSO>("Augments/Data/Defense_Data");
            var attack = Resources.Load<StatAugmentSO>("Augments/Data/Damage_Data");
            leader.GetComponent<PlayerLevelSystem>().Choices.Grant(1, () => new List<AugmentSO> { defense });
            guest.GetComponent<PlayerLevelSystem>().Choices.Grant(1, () => new List<AugmentSO> { attack });
        }
        yield return CompareQuest("stat-start", 4, TeamQuestPhase.Active, 0);
        yield return Wait(() => Session.Lobby.IsAugmentPaused && local.CanChoose, "stat offers and paused quest");
        double frozen = Session.Lobby.CombatTime;
        double resume = Time.realtimeSinceStartupAsDouble + 2.2;
        while (Time.realtimeSinceStartupAsDouble < resume) yield return null;
        Require(Quest.Phase == TeamQuestPhase.Active && Math.Abs(Session.Lobby.CombatTime - frozen) < 0.001,
            "Card selection longer than the quest duration preserves the deadline.");
        local.SelectChoice(0);
        yield return Wait(() => !Session.Lobby.IsAugmentPaused && leaderStats.GetAugmentBonus(AugmentType.Defense) == 20 &&
            guestStats.GetAugmentBonus(AugmentType.AttackDamage) == 5, "both original stat bonuses");
        yield return CompareQuest("stat-loss", 4, TeamQuestPhase.Failed, 0);
        yield return Wait(() => leaderStats.GetAugmentBonus(AugmentType.Defense) == 15 &&
            guestStats.GetAugmentBonus(AugmentType.AttackDamage) == 3.75f &&
            hud.Caption.Contains(host ? "방어력 -5" : "공격력 -1.25"), "different replicated stat penalties");
        Require(Quest.HostEffect.Amount == 5 && Quest.GuestEffect.Amount == 1.25f,
            "Stat loss report contains each player's actual loss.");
        yield return Screenshot(4, "quest-stat-loss");
        yield return QuestBarrier("stat");

        var skill = Resources.Load<SkillAugmentSO>("Augments/Data/BasicAttackLifeSteal_Data");
        yield return GrantAndSelectSkillCard(host, leader.GetComponent<PlayerCharacter>(), skill, 1);
        yield return GrantAndSelectSkillCard(host, leader.GetComponent<PlayerCharacter>(), skill, 2);
        yield return GrantAndSelectSkillCard(host, guest.GetComponent<PlayerCharacter>(), skill, 1);
        for (int round = 5; round <= 6; round++)
        {
            if (host) ServerQuests.Begin(TeamQuestObjective.Kills, 1, TeamQuestReward.Experience, TeamQuestPenalty.Skill, 1.5f);
            yield return CompareQuest("skill-start", round, TeamQuestPhase.Active, 0);
            yield return CompareQuest("skill-loss", round, TeamQuestPhase.Failed, 0);
            yield return Wait(() => leader.GetComponent<PlayerAugments>().GetSkillStackCount(skill) == 6 - round &&
                guest.GetComponent<PlayerAugments>().GetSkillStackCount(skill) == 0 &&
                hud.Caption.Contains(!host && round == 6 ? "손실 없음" : "-1중첩"), "stack, release and no eligible skill");
            Require(leaderStats.GetAugmentBonus(AugmentType.Defense) == 15 &&
                guestStats.GetAugmentBonus(AugmentType.AttackDamage) == 3.75f, "Skill loss cannot reduce stats.");
            yield return Screenshot(round, "quest-skill-loss");
            yield return QuestBarrier("skill" + round);
        }

        if (host)
        {
            ServerQuests.Begin(TeamQuestObjective.Damage, 12, TeamQuestReward.Augment, TeamQuestPenalty.Stat, 15, 3);
            first.DealDamage(enemies[3], 5, PlayerDamageType.BasicAttack);
        }
        yield return CompareQuest("damage", 7, TeamQuestPhase.Active, 5);
        if (host) second.DealDamage(enemies[3], 9, PlayerDamageType.Skill);
        yield return CompareQuest("choice", 7, TeamQuestPhase.Succeeded, 12);
        yield return Wait(() => local.CanChoose && local.GetChoice(0) != null && Session.Lobby.IsAugmentPaused,
            "one earned choice per player");
        AugmentSO selected = local.GetChoice(0);
        local.SelectChoice(0);
        yield return Wait(() => !Session.Lobby.IsAugmentPaused && Array.TrueForAll(members, m => m.GetChoice(0) == null)
            && (selected is StatAugmentSO stat ? local.GetComponent<PlayerStats>().GetAugmentBonus(stat.type) >= stat.value :
                local.GetComponent<PlayerAugments>().HasSkill((SkillAugmentSO)selected)), "both earned choices applied once");
        yield return Wait(() => hud.Caption.Contains("증강 선택권 +1"), "choice result visible");
        yield return Screenshot(7, "quest-choice");
        yield return CompareQuest("reroll", 8, TeamQuestPhase.Active, 0);
        Require(Quest.Objective != TeamQuestObjective.Damage, "Next draw excludes the last objective.");
        yield return QuestBarrier("redraw");

        if (host) ServerQuests.Begin(TeamQuestObjective.SharedKills, 1, TeamQuestReward.Heal, TeamQuestPenalty.Stat, 10);
        yield return CompareQuest("departure", 9, TeamQuestPhase.Active, 0);
        if (host)
            yield return Wait(() => PlayerCount() == 1 && Quest.Round == 10 &&
                Quest.Objective != TeamQuestObjective.SharedKills, "departure replaces impossible shared goal");
        Click("OpenLeaveButton");
        Click("LeaveConfirmButton");
        yield return Wait(() => Session.State == NetworkGameSessionState.Browsing, "quest session cleanup", 60);
    }
}
#endif
