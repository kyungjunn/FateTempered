using System;

// 팀 처치 목표 · 마감 시간과 완료 상태 관리
internal sealed class TeamQuestRun
{
    internal int Goal { get; }
    internal int Kills { get; private set; }
    internal bool Completed => Kills >= Goal;

    internal double Deadline { get; }

    internal TeamQuestRun(int goal, double deadline)
    {
        Goal = Math.Max(1, goal);
        Deadline = deadline;
    }

    // 마감 시각 이내 처치만 집계 · 완료 후 집계 종료
    internal bool RecordKill(double now)
    {
        if (Completed || now > Deadline) return false;
        Kills++;
        return Completed;
    }
}
