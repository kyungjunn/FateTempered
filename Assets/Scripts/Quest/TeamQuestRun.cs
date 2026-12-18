using System;

public enum TeamQuestObjective : byte { Kills, Damage, SharedKills }
public enum TeamQuestReward : byte { Experience, Heal, Augment }
public enum TeamQuestPenalty : byte { Stat, Skill }
public enum TeamQuestPhase : byte { Active, Succeeded, Failed }

// 서버 전투 시각 사용. 마감 시각까지 유효하고 한 번 확정된 결과는 바뀌지 않는다.
internal sealed class TeamQuestRun
{
    internal int Goal { get; }
    internal int Progress { get; private set; }
    internal double Deadline { get; }
    internal TeamQuestPhase Phase { get; private set; }

    internal TeamQuestRun(int goal, double deadline)
    {
        Goal = Math.Max(1, goal);
        Deadline = deadline;
    }

    internal bool Advance(int amount, double now)
    {
        if (Phase != TeamQuestPhase.Active || now > Deadline || amount <= 0) return false;
        Progress += Math.Min(amount, Goal - Progress);
        if (Progress == Goal) Phase = TeamQuestPhase.Succeeded;
        return true;
    }

    internal bool Expire(double now)
    {
        if (Phase != TeamQuestPhase.Active || now <= Deadline) return false;
        Phase = TeamQuestPhase.Failed;
        return true;
    }
}
