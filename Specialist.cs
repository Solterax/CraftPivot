namespace CraftPivot;

readonly record struct Specialist(int Stock, bool Reroll, bool Heart, bool Quick, int Observations = 3)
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
            ? new Plan([Move.CarefulObservation], s, SimulationBatch.Active != null ? null : $"Reroll estimate {expected:F0} quality")
            : result;
    }
}
