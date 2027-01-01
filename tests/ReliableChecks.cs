using CraftPivot;
using static CraftPivot.Move;

static class ReliableChecks
{
    internal static void Run(Action<bool, string> check)
    {
        CheckRewards(check);
        RewardModes(check);
        RecipeStats r = new(100, 100, 100, 120, 500, 70, 710, false, true);
        State first = new(1, 0, 0, 70, 710, CanFree: true);
        Raphael macro = new(new(3, "Test", r, 770, 100, false, 5900, 5500, 0), [Reflect, Innovation, Blessing, Basic]);
        Plan? Pick(RecipeStats stats, State s) => ReliableRotation.Check(macro, 3, stats, s, 15, false);
        check(macro.Replay(r, first).End.Q == 500 && Pick(r, first) == null, "reject Normal cap lost to Excellent then Poor");
        check(Pick(r with { Target = 426 }, first) is { FromRaphael: true, End.Q: 426 }, "exact worst-case quality accepted");
        check(Pick(r with { Target = 427 }, first) == null, "one point below target rejected");
        check(Pick(r, first with { Q = 74 })?.Moves[0] == Reflect, "live starting quality closes gap");
        check(Pick(r, first with { Q = 74, Cp = 20 }) == null, "insufficient CP");
        check(Pick(r, first with { Q = 74, D = 20 }) == null, "insufficient durability");
        check(Pick(r, first with { Q = 74, MiracleActive = true }) == null, "unmodeled miracle");
        check(ReliableRotation.Check(macro, 4, r, first with { Q = 74 }, 15, false) == null, "wrong recipe");
        State live = new(3, 0, 300, 20, 24, Condition.Normal, IQ: 2, Inn: 4);
        check(Pick(r, live)?.Moves.SequenceEqual(new[] { Blessing, Basic }) == true, "safe late suffix");
        check(Pick(r, live with { Condition = Condition.Poor }) == null, "reject unsafe live suffix");
        check(Pick(r, live with { IQ = 0 }) == null, "manual action invalidated suffix");
        var expert = macro with { Moves = [Observe, Basic, Touch, Basic] };
        var e = r with { Goal = 180, Target = 100 };
        check(ReliableRotation.Check(expert, 3, e, first, 19, true) != null, "verified expert route");
        check(ReliableRotation.Check(expert, 3, e, first, 131, true) == null, "early Malleable progress would lose quality");
        check(ReliableRotation.Check(macro with { Moves = [Rapid] }, 3, r, first with { Q = 500, Steady = 3 }, 15, false) == null, "no uncertain moves");
        check(ReliableRotation.Check(macro with { Moves = [Basic, Basic] }, 3, r, first with { Q = 500 }, 15, false)?.Moves.Length == 1, "stop on finish");
        var capped = first with { Q = 500 };
        Plan? Choose(RecipeStats stats, State state, Raphael rotation, bool hard = false) =>
            ReliableRotation.Choose(rotation, 3, stats, state, hard ? 1459 : 15, hard);
        check(Choose(r, capped, macro) is { Moves: [Basic], FromRaphael: false }, "skip quality opener at cap");
        check(Choose(r, live with { Q = 500 }, macro) is { Moves: [Basic] }, "skip capped Byregot");
        check(Choose(r, first with { Q = 74 }, macro) is { FromRaphael: true, Moves: [Reflect, ..] },
            "keep useful guaranteed quality steps");
        check(Choose(r, live with { Q = 499, Cp = 32 }, macro) is { Moves: [Delicate] },
            "finish both bars together when possible");
        check(Choose(r, first with { Q = 400, Cp = 20 }, macro) == null, "never trade away missing quality");
        check(Choose(r with { Target = 300 }, live, macro) is { FromRaphael: true },
            "lower user target is not the recipe cap");
        check(Choose(r, capped with { MiracleActive = true }, macro) == null, "leave timed effects to live solver");
        check(Choose(r, capped with { Cp = 0, D = 1 }, macro) is { Moves: [Basic] },
            "finish at cap even when old macro is unaffordable");
        check(Choose(r with { Goal = 400 }, capped with { Condition = Condition.Good, Step = 2 }, macro)
            is { Moves: [Intensive] }, "take guaranteed Good progress shortcut");
        var longer = r with { Goal = 720 };
        var setup = macro with { Moves = [Innovation, Strides, Touch, Veneration, Groundwork, Groundwork] };
        foreach (bool hard in new[] { false, true })
        {
            var progress = Choose(longer, capped with { Charges = 1 }, setup, hard);
            check(progress is { Moves.Length: 2, End.Charges: 1, FromRaphael: false } &&
                progress.End.P >= longer.Goal && progress.Moves.All(m => Solver.Skills[(int)m - 1].Progress > 0),
                "replace quality setup with verified multi-step progress without duty charges");
        }
        check(macro.Replay(r, capped).Steps == 4 && macro.Moves[0] == Reflect,
            "comparison still replays original macro");
        var rates = ConditionBook.All.Select(_ => new double[] { 1 }).ToArray();
        var input = new SimulationInput(macro.Input with { Initial = 500 }, 500, 0, 15,
            [rates, rates, rates, rates, rates], macro, false, false, 0, 0, 0, 0, 0, 1, 21);
        check(Simulation.Attempt(input, 21) is { Outcome: TrialOutcome.Success, Quality: 500, Steps: 1 },
            "simulation uses the adaptive finish");
        var midway = input with { Recipe = macro.Input with { Initial = 200 } };
        check(Simulation.Attempt(midway, 21) is { Outcome: TrialOutcome.Success, Quality: 500, Steps: 2 },
            "recheck after Reflect caps quality and skip Innovation and Byregot");
    }

    internal static void Cli()
    {
        RecipeStats r = new(100, 315, 305, 1800, 3400, 60, 776, true, true);
        MacroInput input = new(1, "Test", r, 770, 100, false, 5933, 5585, 0);
        State first = new(1, 0, 0, 60, 776, CanFree: true);
        var exe = Raphael.Locate(AppContext.BaseDirectory);
        foreach (bool prefer in new[] { false, true })
        {
            var dir = Directory.CreateTempSubdirectory("CraftPivot-cli-");
            Raphael m;
            try
            {
                var original = new RaphaelCache(dir.FullName).Resolve(input, prefer, false,
                    () => Raphael.Generate(exe, input, default, prefer), default, Console.WriteLine).GetAwaiter().GetResult();
                m = new RaphaelCache(dir.FullName).Resolve(input, prefer, false,
                    () => throw new Exception("Cache miss on second request"), default, Console.WriteLine).GetAwaiter().GetResult();
                if (!m.Cached || !original.Moves.SequenceEqual(m.Moves)) throw new Exception("Rotation mismatch");
            }
            finally { dir.Delete(true); }
            var plan = ReliableRotation.Check(m, 1, r, first, 15, false);
            Console.WriteLine($"{string.Join(' ', m.Moves)} guaranteed={plan != null}");
            if (prefer && plan == null) throw new Exception("No reliable CLI result");
        }
    }

    private static void CheckRewards(Action<bool, string> check)
    {
        Restoration table = new(900, 1300, 3000, 90527, 177985, 359521);
        RecipeStats r = new(41, 39, 100, 138, 3500, 60, 316, false, false);
        State s = new(2, 100, 1140, 60, 316);
        double[] rolls = [.76, .2, .04, 0];
        foreach (var (threshold, before, at) in new[] { (900, 0, 90527), (1300, 90527, 177985), (3000, 177985, 359521) })
            check(table.Experience(threshold - 1) == before && table.Experience(threshold) == at, "exact reward boundary");
        Move[] route = [Innovation, Touch, Basic];
        var estimate = table.Estimate(r, s, route, rolls, default);
        check(estimate.Safe && Math.Abs(estimate.Xp - (.76 * 90527 + .24 * 177985)) < .001, "weighted reward");
        check(table.Estimate(r, s with { Q = 1200, Condition = Condition.Excellent }, route, rolls, default).Xp == 90527,
            "Excellent forces Poor");
        check(!table.Estimate(r, s with { Q = 740 }, route, rolls, default).Safe, "unsafe hand-in");
        check(table.Choose(r, s with { Q = 3000 }, 1, null, null, rolls, default) is { Moves: [Basic] }, "stop at top tier");
        check(table.Choose(r with { Target = 0 }, s, 1, null, null, rolls, default) == null, "respect progress only");
        check(table.Choose(r with { HqCap = 3500 }, s, 1, null, null, rolls, default) == null, "exclude ordinary HQ");
    }

    private static void RewardModes(Action<bool, string> check)
    {
        RewardTable shop = new("Appraiser", 110, 150, 190, new(45, 49, 54), new(455, 500, 546), 50, 50);
        Restoration? Pick(RewardGoal mode, int tier = 1) => shop.Select(50, 2000, false, mode, tier);
        check(Pick(RewardGoal.Minimum)?.FixedTarget == 1100, "low hand-in");
        check(Pick(RewardGoal.Minimum, 2)?.FixedTarget == 1500, "middle hand-in");
        check(Pick(RewardGoal.Maximum)?.FixedTarget == 1900, "top hand-in");
        check(Pick(RewardGoal.Scrips)?.Experience(1500) == 49, "use scrip tier");
        check(Pick(RewardGoal.Experience)?.Experience(1500) == 500, "relative EXP weighting");
        check(shop.Select(51, 2000, false, RewardGoal.Experience, 1)?.FixedTarget == 1900, "no out-of-range EXP");
        check(shop.Select(50, 1800, false, RewardGoal.Minimum, 1) == null, "reject impossible data");
        check((shop with { Mid = 0 }).Select(50, 2000, false, RewardGoal.Automatic, 1) == null, "reject missing tier");
        check(shop.Select(50, 2000, true, RewardGoal.Scrips, 1)?.FixedTarget == 1900, "expert maintains top aim");
        var quest = RewardTable.Quest("Studium", 110, 220, 100, 150, 437416, 150, 80);
        check(quest.Select(80, 2760, false, RewardGoal.Experience, 1)?.Experience(2200) == 656124, "quest XP multiplier");
        check(quest.Select(80, 2760, false, RewardGoal.Minimum, 2)?.FixedTarget == 2200, "second of two tiers");
        var cosmic = new RewardTable("Cosmic", 50, 60, 85, default).Select(100, 26300, true, RewardGoal.Mission, 1)!;
        check(cosmic is { Low: 13150, Mid: 15780, High: 22350, FixedTarget: 26300 }, "Cosmic floor and score tail");
        check(cosmic.ForRemainingScore(300).FixedTarget == 15780, "reach gold via middle tier");
        check(cosmic.ForRemainingScore(301).FixedTarget == 22350, "middle insufficient");
        check(cosmic.ForRemainingScore(900).FixedTarget == 23670, "earn extra score above breakpoint");
        check(cosmic.ForRemainingScore(1200).FixedTarget == 26300, "need multiple items");
        var input = new SimulationInput(new(1, "Test", new(100, 39, 100, 138, 26300, 60, 316, false, true),
            770, 100, true, 5000, 5000, 0), 26300, 0, 15, [], null, false, false, 0, 0, 0, 0, 0, 2, 1, false, cosmic);
        var trial = new Trial(TrialOutcome.Success, 15780, 1, 0, 0, 0, 0, 0);
        var counted = new TrialTotals().Add(trial, input).Merge(new TrialTotals().Add(trial with { Outcome = TrialOutcome.Stalled }, input));
        check(counted is { Done: 2, Eligible: 1, Middle: 1, Top: 0 }, "exclude stalled hand-ins");
    }
}
