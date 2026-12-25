using CraftPivot;
using static CraftPivot.Move;

static class ExpertChecks
{
    internal static void Run()
    {
        var r = new RecipeStats(100, 100, 100, 120, 5000, 60, 700, true, true);
        var odds = new double[ConditionBook.All.Length];
        odds[(int)Condition.Normal] = 1;
        var s = new State(12, 0, 0, 20, 18, Condition.Centered);
        Plan Choose(State state, int minimum)
        {
            var route = Solver.Replay(r, state, [Touch, Basic])!;
            return Expert.Choose(r, state, route, minimum, odds, odds)
                ?? throw new Exception("Expert discarded a legal route");
        }

        var passing = Choose(s with { Cp = 300 }, 100);
        if (passing.Moves is not [Touch, Basic] || passing.End.Q != 100)
            throw new Exception("Expert displaced a known minimum-quality finish");

        var paid = s with { Special = new(1, false, false, true), Miracles = 1 };
        var timed = new Plan([Miracle], paid);
        if (Expert.Choose(r, paid, timed, 200, odds, odds) != timed)
            throw new Exception("Expert displaced Material Miracle");

        foreach (var stock in new[] { new Specialist(0, true, true, true), new Specialist(1, false, false, false) })
        {
            var state = s with { Special = stock };
            var plan = Choose(state, 200);
            if (plan.Moves.Any(Specialist.CostsItem) || Solver.Replay(r, state, plan.Moves) == null)
                throw new Exception("Expert spent an unavailable delineation or gambled on Centered");
        }

        var improved = Choose(paid with { Miracles = 0 }, 150);
        if (improved.Moves is not [QuickInnovation, Touch, Basic] || improved.End.Q != 150)
            throw new Exception("Expert overlooked a guaranteed Quick Innovation finish");

        var hard = new RecipeStats(100, 332, 346, 11250, 31520, 60, 791, true, true);
        var opener = new State(1, 0, 0, 60, 791, CanFree: true);
        var reserve = Expert.PlanStep(hard, opener, 31500, odds, odds, null, 0);
        if (reserve is not { ProgressReserve: true } || Solver.Replay(hard, opener, reserve.Moves)?.End != reserve.End)
            throw new Exception("Expert setup lacks a playable progress reserve");
        var last = new State(40, 11249, 31499, 5, 0);
        if (Expert.PlanStep(hard, last, 31500, odds, odds, null, 0) != null)
            throw new Exception("Expert allowed a below-minimum finish");
        var safe = Expert.PlanStep(hard, last with { Q = 31500 }, 31500, odds, odds, [Basic], 0);
        if (safe?.Moves is not [Basic]) throw new Exception("Expert skipped a safe finish below cap");
        if (Expert.CountWaits(s with { Condition = Condition.Pliant }, s with { Step = 13, Cp = 14, Combo = Standard }, 3) != 4 ||
            Expert.CountWaits(s, s with { Step = 13, Cp = 11, P = 100 }, 3) != 0)
            throw new Exception("Expert confused Observe and Careful Synthesis");

        var steady = s with { Steady = 1, Cp = 0 };
        var duty = Solver.Replay(r, steady, [Hasty, Basic])!;
        if (Expert.Choose(r, steady, duty, 200, odds, odds) != duty)
            throw new Exception("Expert discarded a guaranteed Stellar Steady Hand action");
    }
}
