namespace CraftPivot;

// Check the remaining fixed actions from the live snapshot. Never infer a guarantee
// from a single Normal replay, a sample rate or a prior step's successful check.
static class ReliableRotation
{
    internal static Plan? Check(Raphael? macro, uint recipe, RecipeStats r, State start, int flags,
        bool expert, CancellationToken token = default)
    {
        if (macro == null || macro.Input.Id != recipe || start.MiracleActive || start.Step < 1 ||
            start.Step > macro.Moves.Length || start.P >= r.Goal || start.D <= 0 ||
            !expert && (flags & ~15) != 0 ||
            expert && (flags <= 0 || (flags & ~2047) != 0)) return null;

        // A single counterexample rules out the macro before enumerating branches.
        if (expert)
        {
            var probe = start;
            for (int i = start.Step - 1; i < macro.Moves.Length && probe.P < r.Goal; i++)
            {
                token.ThrowIfCancellationRequested();
                var m = macro.Moves[i];
                if (m == Move.None || !Solver.Advance(r, probe, Solver.Skills[(int)m - 1], out var nextProbe, replay: true)) return null;
                probe = nextProbe;
            }
            if (probe.P < r.Goal || probe.Q < r.Target) return null;
        }
        var possible = new Dictionary<State, int> { [start with { Q = 0 }] = start.Q };
        var next = new Dictionary<State, int>();
        int budget = 25000;
        State worst = default;
        int offset = start.Step - 1;
        for (int i = offset; i < macro.Moves.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var move = macro.Moves[i];
            if (move is Move.None or Move.Hasty or Move.Rapid or Move.Daring or Move.Steady or Move.Miracle
                or Move.Tricks or Move.Intensive or Move.Precise or Move.HeartAndSoul or Move.QuickInnovation
                or Move.CarefulObservation) return null;
            var skill = Solver.Skills[(int)move - 1];
            next.Clear();
            foreach (var (key, quality) in possible)
            {
                if (--budget < 0 || !Solver.Advance(r, key with { Q = quality }, skill, out var n, replay: true)) return null;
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
                return new Plan(macro.Moves[offset..(i + 1)], worst, FromRaphael: true);
            (possible, next) = (next, possible);
        }
        return null;
    }
}
