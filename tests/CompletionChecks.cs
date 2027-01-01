using CraftPivot;
using static CraftPivot.Move;
static class CompletionChecks
{
    private static void CheckFinishGuard(Action<bool, string> check)
    {
        var wood = new RecipeStats(100, 315, 317, 9800, 27900, 50, 710, false, true);
        var fragile = new State(36, 3937, 11931, 5, 253, Condition.Sturdy, IQ: 10, Inn: 1,
            Expedience: true, DutyUsed: true);
        var touch = new Plan([Prudent], fragile, Recheck: true, Evaluated: true);
        var repair = FinishGuard.Protect(wood, fragile, touch, 0, null, true, default);
        check(repair != null && Solver.Replay(wood, fragile, repair.Moves)?.End.P >= wood.Goal,
            "a cheap touch must not strand the remaining progress at two durability");

        var wheel = new RecipeStats(100, 300, 280, 9700, 11600, 55, 710, false, true);
        var gamble = new State(21, 2835, 6678, 35, 191, Condition.Malleable, IQ: 10, Inn: 1, Ven: 4);
        var roll = new Plan([Rapid], gamble, Recheck: true, Evaluated: true);
        var safe = FinishGuard.Protect(wheel, gamble, roll, 0, null, true, default);
        check(safe != null && safe.Moves[0] != Rapid && Solver.Replay(wheel, gamble, safe.Moves)?.End.P >= wheel.Goal,
            "a Malleable hit cannot justify losing the finishing route on a miss");

        var fiber = new RecipeStats(100, 324, 323, 1700, 29700, 60, 776, false, true);
        var good = new State(40, 0, 24111, 15, 113, Condition.Good, IQ: 10, Inn: 3, CanFree: true);
        Move[] saved = [Finesse, Strides, Blessing, Perfection, Groundwork, Careful];
        var held = FinishGuard.Protect(fiber, good, null, fiber.Target, saved, true, default);
        check(held is { End.Q: >= 29700, End.P: >= 1700 }, "recover the viable mandatory-quality suffix");
        check(FinishGuard.Protect(fiber, good with { Cp = 0 }, null, fiber.Target, saved, true, default) == null,
            "discard a saved route when the actual resources have changed");
        var free = good with { D = 5, Cp = 70, Q = 20000, CanFree = false, Free = true };
        var proposed = new Plan([Prep], free, Recheck: true);
        check(FinishGuard.Protect(fiber, free, proposed, fiber.Target, null, false, default) == proposed,
            "disabled progress fallback cannot force a below-minimum finish");
        var protectedRoute = FinishGuard.Protect(fiber, free, proposed, fiber.Target, null, true, default);
        check(protectedRoute is { FinishStall: true, End.P: >= 1700 } && protectedRoute.Moves[0] != Prep,
            "protect free durability when only a progress route remains");
    }

    private static void CheckRepairReserve(Action<bool, string> check)
    {
        var supplies = new RecipeStats(100, 315, 317, 6500, 19200, 35, 710, false, true);
        var low = new State(43, 4724, 10291, 10, 100, IQ: 10, Appraisal: 4);
        var badRepair = new Plan([Manipulation], low with { Cp = 4, Manip = 8 }, Recheck: true);
        foreach (var existing in new Plan?[] { null, badRepair })
            check(Completion.OnStall(supplies, low, existing, true, minimum: 19200) is
                { Moves: [Mend], End.D: 35, End.Cp: 12 }, "Supplies restores durability immediately at 100 CP");
        check(Completion.OnStall(supplies, low, badRepair, false, minimum: 19200) == badRepair,
            "The disabled fallback leaves advisor choices alone");
        check(Completion.OnStall(supplies, low with { Condition = Condition.Pliant }, badRepair, true,
            minimum: 19200) == badRepair, "Pliant leaves enough CP to activate the repair");

        var resin = new RecipeStats(100, 300, 280, 19800, 1100, 25, 710, false, true);
        var almostEmpty = new State(27, 16800, 0, 10, 19, Manip: 6);
        check(Completion.OnStall(resin, almostEmpty, null, true) is
            { Moves: [Observe], End.D: 15, End.Cp: 12 }, "Resin uses a repair tick instead of spending its last 18 CP");
        check(Completion.OnStall(resin, almostEmpty with { Cp = 9, P = 16410 }, null, true) is
            { Moves: [Observe], End.D: 15 }, "Resin uses Observe when 9 CP remain");
        check(Completion.OnStall(resin, almostEmpty with { Condition = Condition.Good }, null, true) is
            { Moves: [Tricks], End.D: 15, End.Cp: 39 }, "Good restores CP and durability together");
        var oil = supplies with { Goal = 9500, Durability = 60, Target = 26800 };
        var primed = new State(64, 6487, 11454, 15, 9, Condition.Primed, IQ: 10, Manip: 7);
        check(CraftSolver.Default.Next(supplies, low, new SolverOptions(true, 19200, 435)) is
            { Moves: [Mend] }, "Classic avoids the recorded Supplies repair trap");
        check(NeuralAssist.Solver.Next(oil, primed, new SolverOptions(true, 0, 435)) is
            { Moves: [Rapid] }, "Neural Assist keeps a recovery tick for Oil");
        foreach (var planner in new[] { CraftSolver.Default, NeuralAssist.Solver })
        {
            check(planner.Next(resin, almostEmpty) is { Moves: [Observe] }, "Resin keeps a tick at 19 CP");
            check(planner.Next(resin, new State(26, 15870, 0, 15, 16, Manip: 5)) is
                { Moves: [Rapid] }, "Resin preserves CP before reaching ten durability");
        }
        check(Completion.OnStall(oil, primed, null, true) is
            { Moves: [Rapid], FinishStall: true, Recheck: true }, "Oil keeps CP for a repair after either roll");
        check(Completion.TryRescueRapid(oil, primed, 0, out _) &&
            new ExpertRisk(0).Apply(oil, primed, Rapid, 1, out var miss, out _) &&
            Completion.OnStall(oil, miss, null, true) is { Moves: [Observe] }, "A miss has an affordable follow-up");
        check(!Completion.TryRescueRapid(oil, primed with { Cp = 6 }, 0, out _) &&
            !Completion.TryRescueRapid(oil, primed, 19200, out _) &&
            !Completion.TryRescueRapid(oil, primed with { D = 10 }, 0, out _),
            "Reject unaffordable, below-minimum and fatal rescue rolls");
        check(Completion.OnStall(oil, primed with { P = 9300 }, null, true) is
            { Moves: [Basic] }, "Prefer a guaranteed finish to any repair or roll");
    }

    internal static void Run(Action<bool, string> check)
    {
        CheckUnavailable(check);
        CheckRepairReserve(check);
        CheckFinishGuard(check);
        foreach (var (gain, baseQuality, cp) in new[] { (300, 280, 710), (301, 281, 725) })
        {
            var resin = new RecipeStats(100, gain, baseQuality, 19800, 1100, 25, cp, false, true);
            var open = new State(1, 0, 0, 25, cp, CanFree: true, Miracles: 1);
            var planB = CraftSolver.Default.Next(resin, open);
            check(planB is { Moves: [Muscle], Recheck: true, FinishStall: false },
                "Budget resin takes a legal opener when the Normal route misses");
            check(Completion.OnStall(resin, open, null, false) == null, "Respect disabled fallback");
            var after = planB!.End;
            check(Completion.OnStall(resin, after, null, true) is
                { Moves: [Miracle], Recheck: true, End.Miracles: 0 }, "Use available Miracle after the opener");
            check(Completion.OnStall(resin, after with { Miracles = 0 }, null, true) is not
                { Moves: [Miracle] }, "Never spend a reserved Miracle");
            check(Completion.OnStall(resin, after with { MiracleActive = true, Condition = Condition.Pliant },
                null, true) is { End.P: >= 19800 }, "Resume a full route on a favorable condition");
        }
        var r = new RecipeStats(100, 315, 305, 7200, 24100, 80, 776, true, true);
        var hq = r with { HqCap = r.Target };
        var lumber = new RecipeStats(100, 309, 286, 5622, 14204, 35, 776, false, true) { HqCap = 14204 };
        var draught = new RecipeStats(100, 300, 280, 10040, 21200, 70, 710, false, true) { HqCap = 21200 };
        var budget = lumber with { BaseP = 300, BaseQ = 280, MaxCp = 710 };
        var initial = new State(1, 0, 0, 35, budget.MaxCp, CanFree: true);
        var budgetOpener = Solver.Solve(budget, initial)!;
        check(budgetOpener.Moves[0] == Reflect && budgetOpener.Moves[1] == Manipulation, "protect low durability with limited CP");
        Solver.Advance(budget, initial, Solver.Skills[(int)Reflect - 1], out var reflected);
        foreach (var roll in new[] { Condition.Good, Condition.Excellent })
        {
            var favorable = reflected with { Condition = roll };
            var updated = Solver.Solve(budget, favorable, previous: budgetOpener.Moves[1..]);
            check(updated != null && updated.Moves[0] == Precise && updated.End.P >= budget.Goal &&
                Solver.Replay(budget, favorable, updated.Moves)?.End == updated.End,
                "early condition breaks the opening for a legal Precise Touch route");
        }
        foreach (var recipe in new[] { budget, budget with { Manip = false }, lumber, draught, lumber with { Manip = false }, lumber with { Level = 90 } })
        {
            var entry = new State(1, 0, 0, recipe.Durability, recipe.MaxCp, CanFree: recipe.Level >= 100);
            var result = Solver.Solve(recipe, entry);
            check(result != null && Solver.Replay(recipe, entry, result.Moves)?.End == result.End &&
                result.End.P >= recipe.Goal && !result.Moves.Any(Specialist.CostsItem),
                "ordinary HQ opener respects unlocks and has a replayable finish");
        }
        foreach (var build in new[] { lumber, lumber with { BaseP = 315, BaseQ = 305, EnhancedGood = true } })
        {
            var entry = new State(1, 0, 0, 35, build.MaxCp, CanFree: true);
            var path = Solver.Solve(build, entry)!;
            check(path.Moves.Length <= 21 && path.End.Q >= build.Target && path.End.P >= build.Goal,
                "short craft meets both caps on normal conditions");
            for (int step = 0; step < path.Moves.Length; step++)
            {
                if (entry.IQ >= 6)
                {
                    var favorableState = entry with { Condition = Condition.Good };
                    var tailMoves = path.Moves[step..];
                    var faster = Solver.Solve(build, favorableState, previous: tailMoves);
                    check(faster != null && faster.Moves.Length <= tailMoves.Length &&
                        Solver.Replay(build, favorableState, faster.Moves)?.End == faster.End &&
                        faster.End.Q >= build.Target && faster.End.P >= build.Goal,
                        "favorable roll preserves legal capped finish");
                }
                check(Solver.Advance(build, entry, Solver.Skills[(int)path.Moves[step] - 1], out var next),
                    "legal short route");
                entry = next;
            }
        }
        var near = new State(15, 5200, 14204, 10, 7);
        var quick = Solver.Solve(lumber, near, previous: [Veneration, Basic]);
        check(quick is { Moves: [Careful] }, "at cap, finish now if durability and CP allow");
        var burst = new State(12, 5300, 13500, 20, 90, Condition.Good, IQ: 8);
        var shortened = Solver.Solve(lumber, burst, previous: [Innovation, Strides, Blessing, Basic]);
        check(shortened != null && shortened.Moves.Length < 4 &&
            Solver.Replay(lumber, burst, shortened.Moves)?.End.Q >= lumber.Target,
            "shortcuts retain maximum quality and a legal synthesis");
        var spare = new State(30, 7100, 17000, 15, 0, IQ: 6);
        var tail = Solver.Replay(hq, spare, [Basic])!;
        var extra = Completion.BeforeDeadline(hq, spare, tail, 0, 2, default);
        check(extra is { Moves: [Hasty, Basic], Recheck: true } && extra.End.Q == spare.Q,
            "spare durability can buy a free HQ attempt with a conservative projection");
        foreach (var roll in new[] { 0d, 1d })
            check(new ExpertRisk(0).Apply(hq, spare, Hasty, roll, out var next, out _) &&
                Solver.Replay(hq, next, [Basic]) is { End.P: >= 7200 },
                "both outcomes retain a finishing route");
        check(Completion.SpareTouch(hq, spare with { D = 10 }, tail) == null &&
            Completion.SpareTouch(r, spare, tail) == null &&
            Completion.SpareTouch(hq, spare, tail with { FromRaphael = true }) == null &&
            Completion.BeforeDeadline(hq, spare, tail, 0, 1, default) == tail,
            "preserve final durability, non-HQ policy, macros and deadlines");
        check(Completion.SpareTouch(hq, spare with { Expedience = true }, tail) is { Moves: [Daring, Basic] },
            "use an available Daring Touch when the miss is safe");
        check(Completion.SpareTouch(hq, spare with { P = 6800 }, Solver.Replay(hq, spare with { P = 6800 }, [Basic, Basic])!) == null,
            "an extra touch cannot consume the durability reserved for a second synthesis");
        var progress = Solver.ProgressRoute(r, new State(1, 0, 0, 80, 776, CanFree: true), 0, default);
        check(progress is { End.P: >= 7200, End.Q: 0 } && progress.Moves.All(m =>
            Solver.Skills[(int)m - 1].Quality == 0 && m is not (Innovation or Strides or Eye or Miracle)),
            "progress route skips touches, quality buffs and combined quality actions");
        var late = new State(16, 7100, 50, 5, 245, Condition.Good, IQ: 10, GS: 2, Inn: 3);
        check(Solver.ProgressRoute(r, late, 0, default) is { Moves: [Basic], End.Q: 50 },
            "finish immediately even on a favorable quality window");
        var last = new State(36, 7182, 19723, 5, 0);
        var rescue = Completion.Ensure(r, last, null, 0);
        check(rescue is { Moves: [Basic] } && rescue.End.P >= 7200 && rescue.End.Q == 19723, "finish resin with 5 durability and no CP");
        check(Completion.Allowed(r, rescue!.End, 0) && !Completion.Allowed(r, rescue.End, 20000), "only mandatory quality blocks completion");
        check(Completion.Ensure(r, last, null, 20000) == null, "no action forcing recipe failure");
        var dual = Completion.Ensure(r, last with { Cp = 32 }, null, 20000);
        check(dual is { Moves: [Delicate] } && dual.End.Q >= 20000, "combined quality and progress finisher");
        var two = last with { P = 6500, D = 15 };
        var route = Completion.Ensure(r, two, null, 0);
        check(route is { Moves: [Basic, Basic] } && route.End.P >= r.Goal, "multi-step rescue below target");
        check(Completion.Ensure(r, two with { D = 5 }, null, 0) == null, "no unsupported gamble");
        var choices = last with { Cp = 50 };
        check(Completion.Immediate(r, choices, 0, m => m == Careful) is { Moves: [Careful] }, "use a ready alternative");
        check(Completion.Immediate(r, choices, 0, _ => false) == null, "wait when no game-ready finisher");
        check(Completion.Immediate(r, last with { Appraisal = 1 }, 0) == null, "Final Appraisal prevents early finish");
        var quality = last with { D = 15, Cp = 24, IQ = 10 };
        var planned = Solver.Replay(r, quality, [Blessing, Basic]);
        check(planned != null && Completion.Ensure(r, quality, planned, 0) == planned, "preserve quality when finish reserved");
        var stall = Solver.Replay(r, quality, [Observe, Basic]);
        check(Completion.Ensure(r, quality, stall, 0) is { Moves: [Basic] }, "skip pointless wait");
        var plan = Resin.Project(r, last);
        check(Completion.Ensure(r, last, plan, 0) is { Moves: [Basic] }, "end-to-end specialist resin finish");
        var ordinary = r with { Goal = 400, BaseP = 100, Target = 5000 };
        var stalled = new State(30, 300, 500, 5, 0);
        check(Completion.OnStall(ordinary, stalled, null, false) == null, "stall override disabled");
        check(Completion.OnStall(ordinary, stalled, null, true) is { FinishStall: true, Moves: [Basic], End.P: >= 400 },
            "end an otherwise stalled craft below minimum");
        var lastRoll = stalled with { P = 0 };
        check(Completion.OnStall(ordinary, lastRoll, null, true) is
            { Moves: [Rapid], FinishStall: true, Recheck: true, End.P: >= 400 },
            "a legal last roll can complete 400 progress with 500 potency");
        check(Completion.OnStall(ordinary with { Goal = 501 }, lastRoll, null, true) == null,
            "no invalid progress finish beyond a successful Rapid");
        check(Completion.OnStall(ordinary, lastRoll, null, false) == null &&
            Completion.OnStall(ordinary, lastRoll, null, true, minimum: 501) == null,
            "last roll requires opt-in and mandatory quality");
        check(Completion.OnStall(ordinary, stalled with { P = 160, D = 15 }, null, true) is { Moves: [Basic, Basic] },
            "progress-only route can take multiple steps");
        check(Completion.OnStall(ordinary, stalled, stall, true) == stall, "preserve an existing plan");
        check(Completion.OnStall(r, quality, null, true, minimum: 20000) is
            { FinishStall: false, End.Q: >= 20000, End.P: >= 7200 }, "retry quality before the progress fallback");
        check(Completion.OnStall(r, last, null, false, minimum: 20000) == null, "respect disabled stall finish");
        check(Completion.OnStall(r, last, null, true, minimum: 20000) is { FinishStall: true },
            "unrecoverable minimum still respects user choice");
        var suit = new RecipeStats(100, 331, 325, 7800, 25100, 60, 676, true, true);
        check(ExpertRisk.Collectable(suit, 0) && ExpertRisk.Collectable(suit with { BaseQ = 326 }, 0)
            && ExpertRisk.Collectable(suit with { BaseQ = 345, MaxCp = 776 }, 0), "avoid Survey Crew Suit control cliff");
        check(Timing.ActionsLeft(32, 0, 0) == 12 && Timing.ActionsLeft(32, 2, 0) == 10 &&
            Timing.ActionsLeft(32, 1, 5000) == 6 && Timing.ActionsLeft(0, 0, 0) == 0, "deadline includes action pacing");
        var rates = new double[11]; rates[0] = 1;
        check(HqChance.Percent(0, 100) == 1 && HqChance.Percent(750, 1000) == 47 &&
            HqChance.Percent(999, 1000) == 98 && HqChance.Percent(1000, 1000) == 100 &&
            HqChance.Percent(1000, 0) == 0, "HQ lookup uses per-craft floored quality");
        var jewel = new RecipeStats(100, 300, 280, 7800, 19600, 75, 710, false, true);
        var opener = new State(3, 0, 840, 65, 704, IQ: 2, Free: true);
        var shortPlan = new Plan([Veneration, Groundwork], opener with { P = 7800, Q = 17500 });
        check(Completion.BeforeDeadline(jewel, opener, shortPlan, 19600, int.MaxValue, default)
            is { Moves: [Innovation], Recheck: true }, "replan an under-target opener with free durability");
        var pass = shortPlan with { End = shortPlan.End with { Q = 19600 } };
        check(Completion.BeforeDeadline(jewel, opener, pass, 19600, int.MaxValue, default) == pass,
            "preserve a qualifying opener");
        var supplies = new RecipeStats(100, 315, 317, 8900, 23000, 40, 710, false, true);
        var good = new State(3, 0, 951, 30, 686, Condition.Good, IQ: 2, Ven: 4);
        check(Expert.PlanStep(supplies, good, 23000, rates, rates, null, 0) is { Moves: [Tricks] },
            "reserve CP for costly repairs when Pliant cannot occur");
        var safe = new State(53, 8899, 17433, 25, 86, Condition.Primed, IQ: 10, Inn: 3, Expedience: true);
        var close = Expert.PlanStep(supplies, safe, 23000, rates, rates, null, 0, conditionMask: 1459);
        check(close is { End.P: >= 8900, End.Q: >= 23000 } && !close.Moves.Any(ExpertRisk.Risk),
            "take a four-action finish ahead of Daring Touch");
        var urgent = Expert.PlanStep(suit, new State(12, 7750, 0, 60, 500), 0, rates, rates, null, 0, actionsLeft: 1);
        check(urgent is { Moves.Length: 1, End.P: >= 7800 }, "finish optional quality before the timer expires");
        var state = last with { P = 250, Q = 320, Cp = 7 };
        check(Completion.Ensure(ordinary, state, Solver.Solve(ordinary, state), 0) is { Moves: [Careful] }, "ordinary craft finishes below target");
        check(Completion.Ensure(ordinary, state with { Cp = 6, Condition = Condition.Good }, null, 0) is { Moves: [Intensive] }, "condition finisher");
    }

    private static void CheckUnavailable(Action<bool, string> check)
    {
        static ulong Mask(Move move) => 1UL << (int)move;
        var gate = new AutoGate();
        gate.Start(2, 0, true);
        check(!gate.Reject(Basic, 3000, "Manual", true) && gate.Excluded == 0, "manual never substitutes");
        gate.Start(2, 0);
        check(!gate.Reject(Basic, 2000, "Busy") && !gate.Reject(Basic, 3499, "Busy") &&
            gate.Reject(Basic, 3500, "Busy"), "grace begins at first unavailable status");
        check(gate.Reject(Touch, 3600, "Rejected", true) && gate.Excluded == (Mask(Basic) | Mask(Touch)),
            "accumulate exclusions without resending");
        var state = new State(2, 0, 0, 60, 310);
        check(!gate.Ready(state, 5099) && gate.Ready(state, 5100), "allow client to settle after rejection");
        gate.Sent(Innovation, 5100, state);
        check(!gate.Reject(Innovation, 7000, "Late", true) && gate.Excluded == 0 && gate.Waiting,
            "a sent action must be confirmed");
        gate.Start(2, 0);
        gate.Reject(Manipulation, 100, "Unavailable", true);
        gate.ResetAvailability();
        check(gate.Excluded == 0, "clear exclusions on a changed snapshot");
        var r = new RecipeStats(21, 25, 50, 74, 1198, 60, 310, false, false);
        var route = Solver.Alternative(r, state, Mask(Basic), 0);
        check(route != null && route.Moves[0] != Basic && route.Moves.Contains(Basic) &&
            route.Moves.All(m => Solver.Unlocked(m, 21)) && Solver.Replay(r, state, route.Moves)?.End == route.End,
            "an early crafter can use Basic Synthesis on a later step");
        check(Solver.Alternative(r, state with { Cp = 0, D = 5, P = 60 }, Mask(Basic), 0) == null,
            "no legal replacement stops cleanly");
        check(Solver.Alternative(r, state with { Cp = 0, D = 5, P = 60 }, Mask(Touch), 100) == null,
            "no fallback under mandatory quality");
        var high = r with { Level = 91, Goal = 250, MaxCp = 500 };
        var without = Solver.Alternative(high, state, Mask(Touch) | Mask(Precise) | Mask(Innovation), 0);
        check(without != null && !without.Moves.Contains(Manipulation) &&
            without.Moves[0] is not (Touch or Precise or Innovation), "missing quest and multiple game rejections");
        var progress = Solver.Alternative(high with { Target = 0 }, state, Mask(Groundwork), 0);
        check(progress != null && progress.End.P >= high.Goal && progress.End.Q == 0 &&
            progress.Moves[0] != Groundwork, "progress only replacement");
        var paid = state with { Charges = 1, Miracles = 1, Special = new(3, true, true, true) };
        var free = Solver.Alternative(high, paid, Mask(HeartAndSoul), 0);
        check(free != null && !free.Moves.Any(Specialist.CostsItem) && free.End.Charges == 1 &&
            free.End.Miracles == 1, "preserve specialist and duty budgets");
    }
}
