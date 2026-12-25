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

        var risk = new ExpertRisk(31500);
        var center = opener with { Step = 12, Condition = Condition.Centered, D = 20, Inn = 3, IQ = 4, Manip = 2 };
        if (!risk.Apply(hard, center, Hasty, .9, out var miss, out _) || miss.Q != 0 || miss.IQ != 4 ||
            miss.Expedience || miss.D != 15 || miss.Inn != 2 || miss.Step != 13)
            throw new Exception("Miss failed to consume resources and advance the step");
        if (!risk.Apply(hard, center, Hasty, .84, out var hit, out _) || !hit.Expedience || hit.IQ != 5 ||
            !risk.Allowed(hard, hit, Daring) || risk.Allowed(hard, miss, Daring))
            throw new Exception("Incorrect Hasty or Daring eligibility");
        if (risk.Allowed(hard, center with { D = 10 }, Rapid) || risk.Allowed(hard, center with { Charges = 1 }, Rapid) ||
            risk.Allowed(hard, center with { Miracles = 1 }, Rapid) || new ExpertRisk(0).Allowed(hard, center, Rapid))
            throw new Exception("Risk action escaped eligibility checks");
        var near = center with { P = 10000 };
        if (risk.Allowed(hard, near, Rapid) || !risk.Allowed(hard, near, FinalAppraisal) ||
            risk.Allowed(hard, near with { Cp = 0 }, FinalAppraisal) ||
            !risk.Allowed(hard, near with { Appraisal = 5 }, Rapid) ||
            !risk.Apply(hard, near, Rapid, .74, out var guarded, out var needsBuff) ||
            !needsBuff || guarded.P != hard.Goal - 1 || guarded.Cp != near.Cp - 1)
            throw new Exception("Rapid could complete before mandatory quality");
        var gate = new AutoGate();
        gate.Start(near.Step, 0);
        gate.Sent(FinalAppraisal, 1);
        if (gate.Ready(near, 100) || !gate.Ready(near with { Appraisal = 5 }, 200))
            throw new Exception("Auto did not confirm the same-step buff");
        var transitions = ConditionBook.All.Select(_ => odds).ToArray();
        if (Expert.PlanStep(hard, opener, 31500, odds, odds, null, 0, transitions: transitions)?.Moves is not [Reflect])
            throw new Exception("Hard expert recipe missed Reflect opener");
        if (Expert.PlanStep(hard, last with { Q = 31500 }, 31500, odds, odds, [Basic], 0, transitions: transitions)?.Moves is not [Basic])
            throw new Exception("Risk displaced a passing finish");
        var repairRoll = (double[])odds.Clone();
        repairRoll[(int)Condition.Normal] = .85;
        repairRoll[(int)Condition.Pliant] = .15;
        Plan? Aqueduct(State state, uint id = 38252, bool enabled = true, int cp = 791, int target = 31520) =>
            Expert.PlanStep(hard with { MaxCp = cp, Target = target }, state, 31500, odds, repairRoll, null, 0,
                tuning: ExpertRisk.Classic, recipeId: id, specialistEnabled: enabled);
        var stacked = center with { IQ = 10, P = 11249 };
        if (Aqueduct(stacked) is not { Moves: [Hasty], Recheck: true } ||
            Aqueduct(stacked with { Expedience = true }, target: 31500)?.Moves is not [Daring] ||
            Aqueduct(stacked with { Condition = Condition.Pliant, D = 10 })?.Moves is not [FullMend] ||
            Aqueduct(near with { IQ = 10 })?.Moves is not [FinalAppraisal] ||
            Aqueduct(last with { Q = 31500 })?.Moves is not [Basic])
            throw new Exception("Aqueduct setup or finish changed");
        var setup = stacked with { Condition = Condition.Normal, Cp = 400, D = 30, Manip = 0, IQ = 5 };
        if (Aqueduct(setup with { Condition = Condition.Good })?.Moves is not [Tricks] ||
            Aqueduct(setup with { Condition = Condition.Good, IQ = 8 })?.Moves is not [Precise] ||
            Aqueduct(setup with { Step = 2, P = 0, Inn = 0 })?.Moves is not [Veneration] ||
            Aqueduct(setup with { Combo = Observe }) is not { Moves: [Hasty], Recheck: true } ||
            Aqueduct(setup with { D = 10, Manip = 2, IQ = 10 })?.Moves is not [Observe])
            throw new Exception("Aqueduct setup lost its CP or durability priorities");

        var strained = setup with { D = 10, Cp = 210, CanFree = false, Special = new(1, true, false, false) };
        var noDiscount = Expert.PlanStep(hard, strained, 31500, odds, odds, null, 0,
            tuning: ExpertRisk.Classic, recipeId: 38252, specialistEnabled: true);
        if (noDiscount?.Moves is not [FullMend])
            throw new Exception("Do not spend a delineation rerolling for an unavailable repair discount");
        if (Aqueduct(strained) is not { Moves: [CarefulObservation], Recheck: true, End.Special.Stock: 0 } ||
            Aqueduct(strained with { Special = default })?.Moves is not [FullMend] ||
            Aqueduct(strained with { Cp = 700 })?.Moves is not [FullMend] ||
            Aqueduct(strained with { Heart = true }) is not { Moves: [Tricks], Recheck: true, End.Cp: 230 })
            throw new Exception("Aqueduct recovery ignored the CP budget or specialist availability");

        var recovery = stacked with { Step = 58, Q = 25000, Cp = 80, D = 30, Condition = Condition.Normal };
        if (Aqueduct(recovery) is not { Moves: [Hasty], Recheck: true } ||
            Aqueduct(recovery with { Expedience = true })?.Moves is not [Daring] ||
            Aqueduct(recovery with { Inn = 0 })?.Moves is not [Innovation] ||
            Aqueduct(recovery with { Cp = 0, IQ = 0, D = 15, Manip = 0, CanFree = false })?.Moves is not [Hasty] ||
            Aqueduct(last) != null)
            throw new Exception("Aqueduct recovery failed to use spare durability or guard the minimum");
        foreach (var fallback in new[] { Aqueduct(opener, id: 1), Aqueduct(opener, enabled: false), Aqueduct(opener, cp: 790) })
            if (fallback is not { ProgressReserve: true })
                throw new Exception("Aqueduct setup escaped its profile");
        var option = center with { Special = new(5, true, true, true), Inn = 0, Combo = Touch, Condition = Condition.Primed };
        if (!ExpertRisk.Activate(option, QuickInnovation, out var qi) || qi.Inn != 3 || qi.Special.Stock != 4 ||
            qi.Combo != None || qi.Step != option.Step || ExpertRisk.Activate(qi, QuickInnovation, out _))
            throw new Exception("Invalid Quick Innovation simulation");
        if (!ExpertRisk.Activate(qi, HeartAndSoul, out var hs) || !hs.Heart || hs.Special.Stock != 3 ||
            ExpertRisk.Activate(hs, HeartAndSoul, out _))
            throw new Exception("Heart and Soul repeated");
        var roll = option;
        for (int i = 0; i < 3; i++)
        {
            if (!ExpertRisk.Activate(roll, CarefulObservation, out var changed) || changed.Step != roll.Step)
                throw new Exception("Observation used a step");
            roll = changed;
        }
        if (roll.Special.Stock != 2 || ExpertRisk.Activate(roll, CarefulObservation, out _) ||
            ExpertRisk.Activate(option with { Special = new(0, true, true, true) }, QuickInnovation, out _))
            throw new Exception("Specialist budget exceeded");
        if (ExpertRisk.FinishCost(hard, near with { P = 11249 }) != (Basic, 0) ||
            ExpertRisk.FinishCost(hard, near with { P = 10750 }) != (Careful, 7))
            throw new Exception("Incorrect remaining synthesis reserve");
        var endgame = option with { P = 11249, IQ = 10, GS = 2, Cp = 24, Condition = Condition.Good, Q = 23100 };
        var without = Solver.Replay(hard, endgame, [Blessing, Basic])!;
        var boosted = risk.Improve(hard, endgame, without, transitions, transitions, 0, default);
        if (boosted?.Moves[0] != QuickInnovation)
            throw new Exception("Missed a guaranteed boosted Good Blessing");
        var free = endgame with { Q = 25000 };
        var pass = Solver.Replay(hard, free, [Blessing, Basic])!;
        if (risk.Improve(hard, free, pass, transitions, transitions, 0, default) != pass)
            throw new Exception("Displaced a guaranteed free finish");

        var classic = risk.Improve(hard, endgame, without, transitions, transitions, 0, default, ExpertRisk.Classic);
        if (classic?.Moves[0] != QuickInnovation)
            throw new Exception("Classic solver missed the boosted finish");
        var half = ConditionBook.All.Select(_ => new double[ConditionBook.All.Length]).ToArray();
        foreach (var row in half) { row[(int)Condition.Good] = .5; row[(int)Condition.Normal] = .5; }
        var fish = endgame with { Condition = Condition.Normal, Inn = 1, GS = 1, Special = new(2, true, false, false, 2) };
        var window = new ExpertClose(hard, 31500, transitions, half, default).Find(fish, 0);
        if (window.Move != CarefulObservation || Math.Abs(window.Pass - .75) > 1e-8 ||
            Math.Abs(window.Items - 1.5) > 1e-8)
            throw new Exception("Incorrect probabilities for two independent Good rerolls");
        var blocked = new ExpertClose(hard, 31500, transitions, half, default).Find(fish with { Special = default }, 0);
        if (blocked.Pass != 0) throw new Exception("Exhausted stock gave free rerolls");
        var goodFinish = new ExpertClose(hard, 31500, transitions, half, default).Find(fish with { Condition = Condition.Good }, 0);
        if (goodFinish.Move != Blessing || goodFinish.Pass != 1 || goodFinish.Items != 0)
            throw new Exception("Unnecessary reroll displaced a finishing Good");
        var steady = s with { Steady = 1, Cp = 0 };
        var duty = Solver.Replay(r, steady, [Hasty, Basic])!;
        if (Expert.Choose(r, steady, duty, 200, odds, odds) != duty)
            throw new Exception("Expert discarded a guaranteed Stellar Steady Hand action");
    }
}
