using CraftPivot;
using static CraftPivot.Move;
static class CompletionChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var r = new RecipeStats(100, 315, 305, 7200, 24100, 80, 776, true, true);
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
        check(Completion.OnStall(ordinary, stalled with { P = 0 }, null, true) == null, "no invalid progress finish");
        check(Completion.OnStall(ordinary, stalled with { P = 160, D = 15 }, null, true) is { Moves: [Basic, Basic] },
            "progress-only route can take multiple steps");
        check(Completion.OnStall(ordinary, stalled, stall, true) == stall, "preserve an existing plan");
        var state = last with { P = 250, Q = 320, Cp = 7 };
        check(Completion.Ensure(ordinary, state, Solver.Solve(ordinary, state), 0) is { Moves: [Careful] }, "ordinary craft finishes below target");
        check(Completion.Ensure(ordinary, state with { Cp = 6, Condition = Condition.Good }, null, 0) is { Moves: [Intensive] }, "condition finisher");
    }
}
