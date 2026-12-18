using System;
using UnityEditor;
using UnityEngine;

// 쓰러짐·부활·종료 규칙 (MatchFlow) 순수 로직. 시간은 직접 넣는다.
// 전투 진행 규칙 회귀 검증
public static class MatchFlowTests
{
    private sealed class FakeMember : MatchFlow.IMember
    {
        public bool IsDead { get; set; }
        public int Revives;
        public float LastRatio;

        public bool Revive(float healthRatio, float invulnerableSeconds)
        {
            if (!IsDead) return false;
            IsDead = false;
            Revives++;
            LastRatio = healthRatio;
            return true;
        }
    }

    // 쓰러짐·부활·전멸 시점별 경기 상태 검증
    [MenuItem("Tools/Validation/Match Flow Rules")]
    public static void Run()
    {
        int checks = 0;
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("MATCH_FLOW_FAIL: " + message);
            checks++;
        }

        // 1인: 쓰러지면 즉시 종료.
        {
            var solo = new FakeMember();
            var flow = new MatchFlow(10f, 0.5f, 2f);
            int ended = 0;
            flow.MatchEnded += () => ended++;
            flow.Add(0, solo);
            flow.Tick(0);
            Require(!flow.Ended, "solo alive keeps the match running");
            solo.IsDead = true;
            flow.Tick(1);
            Require(flow.Ended && ended == 1 && flow.EndedAt == 1, "solo down ends the match at once");
            flow.Tick(20);
            Require(solo.Revives == 0 && ended == 1, "no revive or second end after the match ended");
        }

        // 2인: 한 명 쓰러짐 → 팀원이 10초 버티면 부활.
        {
            var a = new FakeMember();
            var b = new FakeMember();
            var flow = new MatchFlow(10f, 0.5f, 2f);
            int downed = 0, revived = 0;
            flow.Downed += _ => downed++;
            flow.Revived += _ => revived++;
            flow.Add(0, a);
            flow.Add(1, b);
            b.IsDead = true;
            flow.Tick(5);
            Require(!flow.Ended && downed == 1, "one down keeps the match running");
            Require(flow.TryGetReviveTime(1, out double at) && Math.Abs(at - 15) < 1e-9,
                "revive is scheduled reviveDelay after going down");
            flow.Tick(14.9);
            Require(b.IsDead && revived == 0, "no revive before the delay");
            flow.Tick(15);
            Require(!b.IsDead && b.Revives == 1 && revived == 1 && Mathf.Approximately(b.LastRatio, 0.5f),
                "teammate survived the delay so the downed player revives at 50%");
            Require(!flow.TryGetReviveTime(1, out _), "revived player has no pending revive");

            // 부활 후 다시 쓰러지면 같은 규칙 반복.
            b.IsDead = true;
            flow.Tick(20);
            flow.Tick(30);
            Require(b.Revives == 2 && !flow.Ended, "revive repeats with no limit");
        }

        // 2인: 대기 중 팀원도 쓰러지면 종료.
        {
            var a = new FakeMember();
            var b = new FakeMember();
            var flow = new MatchFlow(10f, 0.5f, 2f);
            flow.Add(0, a);
            flow.Add(1, b);
            a.IsDead = true;
            flow.Tick(0);
            b.IsDead = true;
            flow.Tick(9);
            Require(flow.Ended && flow.EndedAt == 9, "both down within the delay ends the match");
            flow.Tick(30);
            Require(a.Revives == 0 && b.Revives == 0, "nobody revives after the match ended");
        }

        // 같은 틱에 둘 다 쓰러짐.
        {
            var a = new FakeMember { IsDead = true };
            var b = new FakeMember { IsDead = true };
            var flow = new MatchFlow(10f, 0.5f, 2f);
            flow.Add(0, a);
            flow.Add(1, b);
            flow.Tick(3);
            Require(flow.Ended, "simultaneous downs end the match");
        }

        // 이탈: 살아 있는 사람이 나가고 남은 사람이 쓰러져 있으면 종료.
        {
            var a = new FakeMember();
            var b = new FakeMember();
            var flow = new MatchFlow(10f, 0.5f, 2f);
            flow.Add(0, a);
            flow.Add(1, b);
            b.IsDead = true;
            flow.Tick(0);
            flow.Remove(0, 2);
            Require(flow.Ended && flow.EndedAt == 2, "alive teammate leaving with the other downed ends the match");
        }

        // 이탈: 쓰러진 사람이 나가면 남은 사람으로 계속 (1인 규칙).
        {
            var a = new FakeMember();
            var b = new FakeMember();
            var flow = new MatchFlow(10f, 0.5f, 2f);
            flow.Add(0, a);
            flow.Add(1, b);
            b.IsDead = true;
            flow.Tick(0);
            flow.Remove(1, 1);
            Require(!flow.Ended && flow.MemberCount == 1, "downed teammate leaving keeps the survivor playing");
            a.IsDead = true;
            flow.Tick(2);
            Require(flow.Ended, "the remaining player going down ends the match");
        }

        // 부활 예정 시각에 보스를 처치하면 팀 전원이 승리하고 부활은 취소된다.
        {
            var flow = new MatchFlow(10f, 0.5f, 2f);
            int ended = 0;
            flow.MatchEnded += () => ended++;
            flow.Tick(0, true);
            Require(!flow.Ended, "an empty roster cannot win");
            var survivor = new FakeMember();
            var down = new FakeMember { IsDead = true };
            flow.Add(0, survivor);
            flow.Add(1, down);
            flow.Tick(1);
            flow.Tick(11, true);
            Require(flow.Ended && flow.Outcome == MatchOutcome.Victory && flow.EndedAt == 11,
                "one survivor wins for the whole team");
            survivor.IsDead = true;
            flow.Tick(12, true);
            flow.Remove(0, 13);
            Require(ended == 1 && flow.Outcome == MatchOutcome.Victory && down.Revives == 0 &&
                !flow.TryGetReviveTime(1, out _), "victory is final and cancels pending revives");
        }

        {
            var flow = new MatchFlow(10f, 0.5f, 2f);
            flow.Add(0, new FakeMember { IsDead = true });
            flow.Tick(1, true);
            Require(flow.Ended && flow.Outcome == MatchOutcome.Defeat, "a simultaneous wipe takes priority");
        }

        // 중복 등록 무시.
        {
            var a = new FakeMember();
            var flow = new MatchFlow(10f, 0.5f, 2f);
            flow.Add(0, a);
            flow.Add(0, new FakeMember());
            Require(flow.MemberCount == 1, "duplicate client id is ignored");
        }

        Debug.Log("MATCH_FLOW_PASS checks=" + checks);
    }
}
