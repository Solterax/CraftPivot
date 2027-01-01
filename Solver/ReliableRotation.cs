namespace CraftPivot;

// Check the remaining fixed actions from the live snapshot. Never infer a guarantee
// from a single Normal replay, a sample rate or a prior step's successful check.
static class ReliableRotation
{
    // Execution can depart from the macro. Generation and comparison must still
    // evaluate exactly what Raphael produced.
    internal static Plan? Choose(Rotation? macro, uint recipe, RecipeStats r, State start, int flags,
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

    internal static Plan? Check(Rotation? macro, uint recipe, RecipeStats r, State start, int flags,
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

internal enum RewardGoal { Automatic, Experience, Scrips, Maximum, Mission, Minimum }
internal readonly record struct Payout(int Low, int Mid, int High)
{
    internal bool Valid => Low > 0 && Mid >= Low && High >= Mid;
}
internal sealed record RewardTable(string Kind, int Low, int Mid, int High, Payout Base, Payout Exp = default,
    int MinLevel = 0, int MaxLevel = 0, int Currency = 0)
{
    internal static RewardTable Quest(string name, int low, int high, int scrip, int sm, int xp, int xm, int level) =>
        new(name, low, low, high, new(scrip, scrip, scrip * sm / 100), new(xp, xp, (int)((long)xp * xm / 100)), level, int.MaxValue);

    internal Restoration? Select(int level, int cap, bool expert, RewardGoal mode, int tier)
    {
        bool cosmic = Kind == "Cosmic";
        int Scale(int value) => (cosmic ? (int)((long)cap * value / 1000) : value) * 10;
        int a = Scale(Low), b = Scale(Mid), c = Scale(High);
        if (a < 0 || !cosmic && a == 0 || a > b || b >= c || c > cap || !Enum.IsDefined(mode)) return null;
        bool xp = level >= MinLevel && level <= MaxLevel && Exp.Valid && Exp.Low < Exp.High;
        bool timed = mode == RewardGoal.Automatic || mode == RewardGoal.Experience && xp ||
            mode == RewardGoal.Scrips && Kind != "Exchange";
        // Custom deliveries are limited. Preserve the highest tier by default.
        if (mode == RewardGoal.Automatic && Kind == "Custom delivery") timed = false;
        var payout = xp && (mode == RewardGoal.Experience || mode == RewardGoal.Automatic && Kind == "Firmament")
            ? Exp : Base;
        if (!cosmic && !payout.Valid) return null;
        int goal = mode == RewardGoal.Minimum ? Math.Clamp(tier, 1, 3) switch
        {
            1 => a == 0 ? b : a, 2 => a == b ? c : b, _ => c
        } : cosmic ? cap : c;
        // The last Cosmic band still awards points up to full quality.
        return new(a, b, c, payout.Low, payout.Mid, payout.High)
        {
            FixedTarget = expert || cosmic || !timed ? goal : 0,
            Mission = cosmic && mode is RewardGoal.Automatic or RewardGoal.Mission
        };
    }
}


// Collectable hand-ins use collectability (quality / 10, rounded down).
// Keep the full quality cap in the live state, including when a lower tier wins.
internal sealed record Restoration(int Low, int Mid, int High, int LowXp, int MidXp, int HighXp)
{
    internal int FixedTarget { get; init; }
    internal bool Mission { get; init; }

    internal Restoration ForRemainingScore(long points)
    {
        if (!Mission || points <= 0 || points >= 1000 || Low <= 0) return this;
        int target = points <= 100 ? Low : points <= 300 ? Mid :
            Math.Max(High, (int)((FixedTarget / 10 * points + 999) / 1000) * 10);
        return this with { FixedTarget = Math.Min(FixedTarget, target) };
    }

    internal int Experience(int q) => q >= High ? HighXp : q >= Mid ? MidXp : q >= Low ? LowXp : 0;

    internal Plan? Choose(RecipeStats r, State s, uint id, Rotation? macro, Move[]? previous,
        double[] normal, CancellationToken token)
    {
        // A cached full-cap macro must not spend further touches after a chosen tier.
        if (FixedTarget > 0)
            return macro != null && !Mission && s.Q >= FixedTarget && FixedTarget < macro.Input.Stats.Target &&
                macro.Input.Id == id && s.Charges == 0 && s.Miracles == 0 && !s.MiracleActive && !macro.Input.Expert
                ? Solver.ProgressRoute(r, s, 0, token) : null;
        if (r.Target < High || r.HqCap != 0 || s.MiracleActive || s.Charges > 0 || s.Miracles > 0 ||
            s.Condition > Condition.Poor || normal.Length < 4) return null;
        if (s.Q >= High) return Solver.ProgressRoute(r, s, 0, token);

        Plan? best = null;
        double rate = 0;
        bool secured = false;
        // The elapsed component is shared by every candidate at this step.
        // Estimate it from prior actions so late improvements pay only their marginal cost.
        double elapsed = (s.Step - 1) * 2.7;
        void Consider(Plan? route, bool raphael = false)
        {
            if (route == null || route.End.P < r.Goal || route.Moves.Length == 0) return;
            if (best != null && best.Moves.AsSpan().SequenceEqual(route.Moves)) return;
            var (xp, safe) = Estimate(r, s, route.Moves, normal, token);
            if (xp <= 0 || secured && !safe) return;
            double candidate = xp / (elapsed + route.Moves.Sum(m => m == Move.None ? 3 : Solver.Skills[(int)m - 1].Seconds));
            if (safe && !secured || candidate > rate)
            {
                best = raphael ? route with { FromRaphael = true } : route;
                rate = candidate;
                secured = safe;
            }
        }

        if (macro != null && macro.Input.Id == id && s.Step <= macro.Moves.Length)
            Consider(Solver.Replay(r, s, macro.Moves[(s.Step - 1)..]), true);
        Consider(Solver.Replay(r, s, previous));
        if (s.Q >= Low) Consider(Solver.ProgressRoute(r, s, 0, token));
        foreach (int target in new[] { High, Mid, Low })
        {
            if (s.Q >= target) continue;
            var goal = r with { Target = target };
            Consider(Solver.Forecast(goal, s, token));
        }
        // Try buying two stacks now instead of waiting for a later touch.
        if (s.Condition is Condition.Good or Condition.Excellent &&
            Solver.Advance(r, s, Solver.Skills[(int)Move.Precise - 1], out var next))
        {
            var tail = Solver.Forecast(r with { Target = High }, next, token);
            if (tail != null) Consider(new([Move.Precise, .. tail.Moves], tail.End));
        }
        return best;
    }

    // Only quality varies with normal-recipe conditions. Replay the fixed path
    // using the real action math, propagating each distinct quality and condition.
    internal (double Xp, bool Safe) Estimate(RecipeStats r, State s, Move[] moves, double[] normal, CancellationToken token)
    {
        var current = new Dictionary<(int Quality, Condition Roll), double> { [(s.Q, s.Condition)] = 1 };
        var next = new Dictionary<(int Quality, Condition Roll), double>();
        double xp = 0;
        bool safe = true;
        // Bound condition branching on long rotations. Never score a partial distribution.
        int budget = 32768;
        Span<int> gains = stackalloc int[4];
        foreach (var m in moves)
        {
            token.ThrowIfCancellationRequested();
            var skill = Solver.Skills[(int)m - 1];
            if (!Solver.Advance(r, s, skill, out var end)) return default;
            budget -= current.Count;
            if (budget < 0) return default;
            gains.Fill(-1);
            next.Clear();
            foreach (var ((q, roll), weight) in current)
            {
                if (gains[(int)roll] < 0)
                {
                    if (!Solver.Advance(r, s with { Condition = roll }, skill, out var branch)) return default;
                    gains[(int)roll] = branch.Q - s.Q;
                }
                int quality = q + gains[(int)roll];
                if (quality >= High || end.P >= r.Goal)
                {
                    xp += weight * Experience(quality);
                    if (quality < Low) safe = false;
                    continue;
                }
                if (roll == Condition.Normal)
                {
                    for (int j = 0; j <= (int)Condition.Excellent; j++)
                    {
                        if (normal[j] <= 0) continue;
                        var key = (quality, (Condition)j);
                        next[key] = next.GetValueOrDefault(key) + weight * normal[j];
                    }
                }
                else
                {
                    var key = (quality, roll == Condition.Excellent ? Condition.Poor : Condition.Normal);
                    next[key] = next.GetValueOrDefault(key) + weight;
                }
            }
            if (end.P >= r.Goal) return (xp, safe);
            s = end;
            (current, next) = (next, current);
        }
        return default;
    }
}
