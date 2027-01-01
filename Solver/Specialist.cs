namespace CraftPivot;

public readonly record struct Specialist(int Stock, bool Reroll, bool Heart, bool Quick, int Observations = 3, bool Enabled = false)
{
    public static bool CostsItem(Move m) => m is Move.CarefulObservation or Move.HeartAndSoul or Move.QuickInnovation;
    public bool Can(Move m) => Stock > 0 && (m switch
    {
        Move.CarefulObservation => Reroll && Observations > 0,
        Move.HeartAndSoul => Heart,
        Move.QuickInnovation => Quick,
        _ => false
    });

    // Specialist actions preserve the step and buffs but interrupt combos.
    // Re-solve after activation. Never place paid moves in the ordinary search tree.
    public static Plan? Improve(RecipeStats r, State s, Plan? plan, double[] odds, int required)
    {
        var option = s.Special;
        if (option.Stock <= 0 || s.Step <= 1 || plan?.Moves.Contains(Move.Miracle) == true) return plan;
        if (plan == null)
        {
            if (option.Can(Move.HeartAndSoul) && !s.Heart && s.Condition is not (Condition.Good or Condition.Excellent)
                && Solver.Advance(r, s with { Heart = true }, Solver.Skills[(int)Move.Intensive - 1], out var end)
                && end.P >= r.Goal && end.Q >= required)
                return new([Move.HeartAndSoul, Move.Intensive], end);
            return null;
        }
        if (plan.End.Q >= r.Target) return plan;
        // An already favorable roll can make the one-turn buff worth using now.
        if (r.HqCap > 0 && s.Condition is Condition.Excellent or Condition.Good &&
            s.Inn == 0 && s.IQ >= 4 && option.Can(Move.QuickInnovation) &&
            plan.Moves[0] is Move.Precise or Move.Blessing or Move.Prep &&
            Solver.Replay(r, s with { Inn = 1, Combo = Move.None }, plan.Moves) is { } burst &&
            HqChance.Percent(burst.End.Q, r.HqCap) >= HqChance.Percent(plan.End.Q, r.HqCap) + 3)
            return new([Move.QuickInnovation, .. burst.Moves], burst.End);
        // Replace a costly Groundwork while Veneration still applies.
        if (r.HqCap > 0 && s.Ven > 0 && s.MM == 0 && !s.Free && s.Condition == Condition.Normal &&
            !s.Heart && option.Can(Move.HeartAndSoul) && plan.Moves[0] == Move.Groundwork &&
            r.Goal - s.P > 6 * r.BaseP && HqChance.Percent(plan.End.Q, r.HqCap) < 70 &&
            Solver.Replay(r, s with { Combo = Move.None, Heart = true },
                [Move.Intensive, .. plan.Moves[1..]]) is { } boosted && boosted.End.Q >= plan.End.Q)
            return new([Move.HeartAndSoul, .. boosted.Moves], boosted.End);
        // Confirm that Heart and Soul can pay for Tricks without losing the finish.
        if (r.HqCap > 0 && s.Cp <= 245 && s.Cp >= 65 && s.GS == 0 && s.Inn == 0 &&
            s.Condition == Condition.Normal && s.Combo == Move.None && s.IQ >= 6 &&
            HqChance.Percent(plan.End.Q, r.HqCap) < 91 && option.Can(Move.HeartAndSoul) &&
            !s.Heart && Solver.Replay(r, s with { Heart = true }, [Move.Tricks, .. plan.Moves]) is { } paid &&
            paid.End.Q >= plan.End.Q)
            return new([Move.HeartAndSoul, .. paid.Moves], paid.End);
        if (r.HqCap > 0 && (s.IQ < 9 || s.Cp > 230 || (s.Condition is Condition.Good or Condition.Excellent) && s.GS == 0))
            return plan;
        var clean = s with { Combo = Move.None };
        double best = plan.End.Q;
        Plan result = plan;
        void Consider(Move special, State start, Move[] moves)
        {
            var route = Solver.Replay(r, start, moves);
            if (route == null || route.End.Q < required || Math.Min(route.End.Q, r.Target) <= best) return;
            best = Math.Min(route.End.Q, r.Target);
            result = new([special, .. route.Moves], route.End);
        }
        var path = plan.Moves;
        if (option.Can(Move.QuickInnovation) && s.Inn == 0)
        {
            var buffed = clean with { Inn = 1 };
            Consider(Move.QuickInnovation, buffed, path);
            if (path[0] == Move.Innovation) Consider(Move.QuickInnovation, buffed, path[1..]);
        }
        if (option.Can(Move.HeartAndSoul) && !s.Heart && s.Condition is not (Condition.Good or Condition.Excellent))
        {
            var heart = clean with { Heart = true };
            Consider(Move.HeartAndSoul, heart, [Move.Precise, .. path[1..]]);
            Consider(Move.HeartAndSoul, heart, [Move.Intensive, .. path[1..]]);
            if (s.Cp + 20 <= r.MaxCp)
                foreach (var touch in new[] { Move.Finesse, Move.Touch, Move.Blessing })
                    Consider(Move.HeartAndSoul, heart, [Move.Tricks, touch, .. path]);
        }
        if (!option.Can(Move.CarefulObservation) || best >= r.Target ||
           s.Condition is Condition.Excellent or Condition.Good || s.IQ < 6 && s.Condition != Condition.Poor) return result;
        if (r.HqCap > 0 && (path[0] != Move.Blessing ||
            HqChance.Percent(plan.End.Q, r.HqCap) >= 98)) return result;
        var tail = path[0] == Move.Observe ? path[1..] : path;
        if (tail.Length == 0 || Solver.Skills[(int)tail[0] - 1].Quality == 0) return result;
        double expected = 0;
        foreach (var c in ConditionBook.All)
        {
            if (odds[(int)c] == 0) continue;
            var route = Solver.Replay(r, clean with { Condition = c }, tail);
            if (route == null || route.End.Q < required) return result;
            expected += odds[(int)c] * Math.Min(r.Target, route.End.Q);
        }
        return expected > best + .25 * r.BaseQ
            ? new Plan([Move.CarefulObservation], s, SolverCache.Current != null ? null : $"Reroll estimate {expected:F0} quality")
            : result;
    }
}
