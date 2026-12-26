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
        if (reserve is not { Moves: [Reflect], Recheck: true })
            throw new Exception("Demanding expert setup missed the Reflect opener");
        var shortcutStart = new State(40, 11249, 28000, 25, 150, Condition.Good, IQ: 10);
        var shortcut = Expert.PlanStep(hard, shortcutStart, 31500, odds, odds, [Innovation, Strides, Blessing, Basic], 0);
        if (shortcut is not { Moves: [Blessing, Basic] } || shortcut.End.Q < 31500 || shortcut.End.P < hard.Goal)
            throw new Exception("Good should shorten a known finish without losing the mandatory quality");
        var limited = hard with { Durability = 40, Goal = 19 * hard.BaseP, Target = 54 * hard.BaseQ };
        if (!ExpertRisk.Demanding(limited, limited.Target) ||
            ExpertRisk.Demanding(limited, limited.Target, opener with { Charges = 1 }) ||
            !ExpertRisk.Demanding(hard with { Goal = 1700, Target = 29700 }, 29700))
            throw new Exception("Incorrect expert routing on short or quality-heavy recipes");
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
        if (risk.Allowed(hard, center with { D = 10 }, Rapid) || risk.Allowed(hard, center with { Steady = 1 }, Rapid) ||
            risk.Allowed(hard, center with { Heart = true }, Rapid) || new ExpertRisk(0).Allowed(hard, center, Rapid))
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
        Plan? Demanding(State state, int cp = 791, int target = 31520) =>
            Expert.PlanStep(hard with { MaxCp = cp, Target = target }, state, 31500, odds, repairRoll, null, 0,
                tuning: ExpertRisk.Classic);
        var stacked = center with { IQ = 10, P = 11249 };
        if (Demanding(stacked) is not { Moves: [Hasty], Recheck: true } ||
            Demanding(stacked with { Expedience = true }, target: 31500)?.Moves is not [Daring] ||
            Demanding(stacked with { Condition = Condition.Pliant, D = 10 })?.Moves is not [FullMend] ||
            Demanding(near with { IQ = 10 })?.Moves is not [FinalAppraisal] ||
            Demanding(last with { Q = 31500 })?.Moves is not [Basic])
            throw new Exception("Demanding expert setup or finish changed");
        var setup = stacked with { Condition = Condition.Normal, Cp = 400, D = 30, Manip = 0, IQ = 5 };
        if (Demanding(setup with { Condition = Condition.Good })?.Moves is not [Tricks] ||
            Demanding(setup with { Condition = Condition.Good, IQ = 8 })?.Moves is not [Precise] ||
            Demanding(setup with { Step = 2, P = 0, Inn = 0 })?.Moves is not [Veneration] ||
            Demanding(setup with { Combo = Observe }) is not { Moves: [Hasty], Recheck: true } ||
            Demanding(setup with { D = 10, Manip = 2, IQ = 10 })?.Moves is not [Observe])
            throw new Exception("Demanding expert setup lost its CP or durability priorities");

        var strained = setup with { D = 10, Cp = 210, CanFree = false, Special = new(1, true, false, false) };
        var noDiscount = Expert.PlanStep(hard, strained, 31500, odds, odds, null, 0,
            tuning: ExpertRisk.Classic);
        if (noDiscount?.Moves is not [FullMend])
            throw new Exception("Do not spend a delineation rerolling for an unavailable repair discount");
        if (Demanding(strained) is not { Moves: [CarefulObservation], Recheck: true, End.Special.Stock: 0 } ||
            Demanding(strained with { Special = default })?.Moves is not [FullMend] ||
            Demanding(strained with { Cp = 700 })?.Moves is not [FullMend] ||
            Demanding(strained with { Heart = true }) is not { Moves: [Tricks], Recheck: true, End.Cp: 230 })
            throw new Exception("Demanding expert recovery ignored the CP budget or specialist availability");

        var recovery = stacked with { Step = 58, Q = 25000, Cp = 80, D = 30, Condition = Condition.Normal };
        if (Demanding(recovery) is not { Moves: [Hasty], Recheck: true } ||
            Demanding(recovery with { Expedience = true })?.Moves is not [Daring] ||
            Demanding(recovery with { Inn = 0 })?.Moves is not [Innovation] ||
            Demanding(recovery with { Cp = 0, IQ = 0, D = 15, Manip = 0, CanFree = false })?.Moves is not [Hasty] ||
            Demanding(last) != null)
            throw new Exception("Demanding expert recovery failed to use spare durability or guard the minimum");
        var cosmic = opener with { Step = 2, IQ = 2, Charges = 1, D = 50 };
        if (Demanding(cosmic, cp: 790)?.Moves is not [Veneration] ||
            Demanding(cosmic with { Ven = 4 })?.Moves is not [Steady] ||
            Demanding(cosmic with { Charges = 0, Ven = 3, Steady = 3 })?.Moves is not [Rapid] ||
            Demanding(cosmic with { Charges = 0, Miracles = 1 })?.Moves is not [Miracle] ||
            ExpertRisk.Chance(cosmic with { Steady = 2 }, Rapid) != 1 ||
            !risk.Allowed(hard, center with { MiracleActive = true }, Rapid) ||
            risk.Allowed(hard, center with { MiracleActive = true, D = 5 }, Rapid))
            throw new Exception("Duty setup or failure safety changed");
        var other = hard with { BaseP = 350, BaseQ = 360, Durability = 70, MaxCp = 804, EnhancedGood = false, Goal = 12500, Target = 33500 };
        if (Expert.PlanStep(other, opener, 33500, odds, odds, null, 0)?.Moves is not [Reflect] ||
            ExpertRisk.Demanding(other, 0) || ExpertRisk.Demanding(other with { Level = 90 }, 33500))
            throw new Exception("Expert difficulty routing ignored stats or mandatory quality");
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
        var optional = new RecipeStats(100, 332, 346, 9800, 27900, 50, 791, true, true);
        if (!ExpertRisk.Collectable(optional, 0) || ExpertRisk.Collectable(optional, 5000) ||
            ExpertRisk.Collectable(optional with { Level = 97 }, 0) ||
            ExpertRisk.Collectable(optional with { Target = 10000 }, 0) ||
            ExpertRisk.Objective(optional, 0) != optional.Target ||
            ExpertRisk.Objective(optional, 21000) != 21000)
            throw new Exception("Planning target escaped its expert profile");
        var book = new ConditionBook([]);
        var scrap = book.Find(37527, "Oizys Scrap Wood", 1459, true, true);
        var native = ConditionBook.All.Select(c => book.Read(scrap, 0, (int)c).Used).ToArray();
        Move Optional(State x, double[]? rates = null) =>
            Expert.PlanStep(optional, x, 0, rates ?? native[(int)x.Condition], odds, null, 0,
                transitions: native, tuning: ExpertRisk.Classic)?.Moves[0] ?? None;
        var turn = new State(3, 0, 1000, 40, 740, IQ: 2, Ven: 4, CanFree: true, Charges: 1);
        if (Optional(turn) != Steady || Optional(turn with { Charges = 0 }) == Steady)
            throw new Exception("Optional quality ignored the available duty budget");
        var windowStep = turn with { Steady = 2, Charges = 0, DutyUsed = true };
        if (Optional(windowStep) != Rapid ||
            Optional(windowStep with { P = 9000, Condition = Condition.Good }) != Precise)
            throw new Exception("Guaranteed Rapid should pivot when it would finish early");
        var timedStep = turn with { Miracles = 1, Charges = 0 };
        if (Optional(timedStep, repairRoll) != Miracle || Optional(timedStep) == Miracle ||
            Optional(timedStep with { Cp = 480 }) != Miracle ||
            Optional(timedStep with { Cp = 480, MiracleActive = true }) == Miracle)
            throw new Exception("Material Miracle timing ignored the condition set or buff");
        var exhausted = new State(50, 9700, 14000, 1, 0);
        if (Optional(exhausted) != Basic || !Completion.Allowed(optional, exhausted with { P = optional.Goal }, 0))
            throw new Exception("Optional quality prevented a legal completion");
        var sample = new SimulationInput(new(37527, scrap.Name, optional, 0, 100, true, 5953, 5605, 0),
            optional.Target, 0, 1459, [native, native, native, native, native], null, false, false, 0, 0, 1, 0, 0, 16, 61400000);
        TrialTotals batch = new();
        Simulation.Run(sample, t => batch = t, default);
        if (batch.Success != sample.Count || batch.Steady != sample.Count || batch.Items != 0 || batch.Miracles != 0)
            throw new Exception("Collectable batch lost completion or exceeded the resource budget");
        var steady = s with { Steady = 1, Cp = 0 };
        var duty = Solver.Replay(r, steady, [Hasty, Basic])!;
        if (Expert.Choose(r, steady, duty, 200, odds, odds) != duty)
            throw new Exception("Expert discarded a guaranteed Stellar Steady Hand action");
    }
}
