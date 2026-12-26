namespace CraftPivot;

// Check the remaining fixed actions from the live snapshot. Never infer a guarantee
// from a single Normal replay, a sample rate or a prior step's successful check.
static class ReliableRotation
{
    // Execution can depart from the macro. Generation and comparison must still
    // evaluate exactly what Raphael produced.
    internal static Plan? Choose(Raphael? macro, uint recipe, RecipeStats r, State start, int flags,
        bool expert, CancellationToken token = default)
    {
        if (macro == null || macro.Input.Id != recipe || !Supported(r, start, flags, expert)) return null;
        token.ThrowIfCancellationRequested();
        // Macro inputs carry the recipe cap even when the user selected a lower target.
        int cap = Math.Max(r.Target, macro.Input.Stats.Target);
        var full = r with { Target = cap };
        if (start.Q < cap)
        {
            // Delicate can fill both bars at once without sacrificing quality.
            if (start.Step <= macro.Moves.Length && macro.Moves[start.Step - 1] != Move.Delicate &&
                Solver.Advance(full, start, Solver.Skills[(int)Move.Delicate - 1], out var end) &&
                end.P >= r.Goal && end.Q >= cap)
                return new([Move.Delicate], end);
            return Check(macro, recipe, r, start, flags, expert, token);
        }

        if (Completion.Immediate(full, start, cap) is { } finish)
        {
            if (start.Step <= macro.Moves.Length && macro.Moves[start.Step - 1] == finish.Moves[0])
                return Check(macro, recipe, r, start, flags, expert, token) ?? finish;
            return finish;
        }

        var original = Check(macro, recipe, r, start, flags, expert, token);
        static bool QualityStep(Move m) => Solver.Skills[(int)m - 1].Quality > 0 ||
            m is Move.Strides or Move.Innovation or Move.Eye;
        // Keep duty charges in reserve. Recheck the replacement against the same
        // condition branches, including expert durability and buff durations.
        var route = Solver.ProgressRoute(full, start with { Charges = 0 }, cap, token);
        if (route != null && (original == null || route.Moves.Length < original.Moves.Length ||
            original.Moves.Any(QualityStep)))
        {
            var verified = Verify(route.Moves, 0, full, start, flags, expert, token, false);
            if (verified != null) return verified;
        }
        // Keep a useful first step or hand off to the live solver.
        return original != null && !QualityStep(original.Moves[0]) ? original : null;
    }

    private static bool Supported(RecipeStats r, State start, int flags, bool expert) =>
        !start.MiracleActive && start.Step >= 1 && start.P < r.Goal && start.D > 0 &&
        (expert ? flags > 0 && (flags & ~2047) == 0 : (flags & ~15) == 0);

    internal static Plan? Check(Raphael? macro, uint recipe, RecipeStats r, State start, int flags,
        bool expert, CancellationToken token = default)
    {
        if (macro == null || macro.Input.Id != recipe || start.Step > macro.Moves.Length ||
            !Supported(r, start, flags, expert)) return null;
        return Verify(macro.Moves, start.Step - 1, r, start, flags, expert, token, true);
    }

    private static Plan? Verify(Move[] moves, int offset, RecipeStats r, State start, int flags,
        bool expert, CancellationToken token, bool fromRaphael)
    {
        // A single counterexample rules out the macro before enumerating branches.
        if (expert)
        {
            var probe = start;
            for (int i = offset; i < moves.Length && probe.P < r.Goal; i++)
            {
                token.ThrowIfCancellationRequested();
                var m = moves[i];
                if (m == Move.None || !Solver.Advance(r, probe, Solver.Skills[(int)m - 1], out var nextProbe, replay: fromRaphael)) return null;
                probe = nextProbe;
            }
            if (probe.P < r.Goal || probe.Q < r.Target) return null;
        }
        var possible = new Dictionary<State, int> { [start with { Q = 0 }] = start.Q };
        var next = new Dictionary<State, int>();
        int budget = 25000;
        State worst = default;
        for (int i = offset; i < moves.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var move = moves[i];
            if (move is Move.None or Move.Hasty or Move.Rapid or Move.Daring or Move.Steady or Move.Miracle
                or Move.Precise or Move.HeartAndSoul or Move.QuickInnovation
                or Move.CarefulObservation || fromRaphael && move is (Move.Tricks or Move.Intensive)) return null;
            var skill = Solver.Skills[(int)move - 1];
            next.Clear();
            foreach (var (key, quality) in possible)
            {
                if (--budget < 0 || !Solver.Advance(r, key with { Q = quality }, skill, out var n, replay: fromRaphael)) return null;
                if (n.P >= r.Goal)
                {
                    if (n.Q < r.Target) return null;
                    if (worst.P == 0 || n.Q < worst.Q) worst = n;
                    continue;
                }
                // Compare equal action states at their lowest quality. Future gains
                // do not depend on accumulated quality for this fixed action set.
                void Include(Condition c)
                {
                    var k = n with { Condition = c, Q = 0 };
                    if (!next.TryGetValue(k, out int q) || n.Q < q) next[k] = n.Q;
                }
                if (key.Condition is Condition.Excellent or Condition.GoodOmen or Condition.Robust)
                    Include(n.Condition);
                else if (!expert)
                {
                    Include(Condition.Normal);
                    if (key.Condition == Condition.Normal)
                    {
                        Include(Condition.Good);
                        Include(Condition.Excellent);
                    }
                }
                else
                {
                    // Good, Centered and Pliant cannot hurt a deterministic rotation.
                    // Normal bounds them from below. Keep durability and progress
                    // branches because early completion can lose quality.
                    Include(Condition.Normal);
                    foreach (var c in ConditionBook.All)
                        if ((flags & (1 << (int)c)) != 0 &&
                            c is Condition.Sturdy or Condition.Primed or Condition.Malleable or Condition.Excellent or Condition.Poor)
                            Include(c);
                    if ((flags & (1 << (int)Condition.Robust)) != 0) Include(Condition.Sturdy);
                }
            }
            if (next.Count == 0)
                return new Plan(moves[offset..(i + 1)], worst, FromRaphael: fromRaphael);
            (possible, next) = (next, possible);
        }
        return null;
    }
}
