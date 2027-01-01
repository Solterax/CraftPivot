namespace CraftPivot;

// Compare the same finishing route with and without a condition reroll.
// The main search still supplies a complete fallback for an ordinary step.
static class Lookahead
{
    internal static Plan? Choose(RecipeStats r, State s, Plan? plan, double[] odds, int required = 0)
    {
        if (plan == null || plan.Moves.Length < 2 || s.Step <= 1 || s.Q >= r.Target ||
            plan.Moves.Contains(Move.Miracle) || s.Condition is Condition.Excellent or Condition.Good or Condition.GoodOmen)
            return plan;
        bool waiting = plan.Moves[0] == Move.Observe;
        Move[] now = waiting ? plan.Moves[1..] : plan.Moves;
        if (now.Length == 0 || Solver.Skills[(int)now[0] - 1].Quality <= 0) return plan;
        if (r.HqCap > 0 && !waiting && now[0] != Move.Blessing && s.Condition == Condition.Normal) return plan;
        Move[] wait = [Move.Observe, .. now];
        var direct = Solver.Replay(r, s, now);
        var delayed = Solver.Replay(r, s, wait);
        if (direct == null || delayed == null || direct.End.Q < required || delayed.End.Q < required) return plan;
        // Never gamble away a projected cap or a required finish.
        if (direct.End.Q >= r.Target) return direct;
        if (delayed.End.Q >= r.Target) return delayed;
        double immediate = Expected(now), later = Expected(wait);
        if (!double.IsFinite(immediate) || !double.IsFinite(later)) return plan;
        // Charge a small margin for time and CP. Recheck after the actual roll.
        var pick = later > immediate + (r.HqCap > 0 ? .25 : r.BaseQ * .05) ? delayed : direct;
        if (r.HqCap > 0) return pick;
        if (SolverCache.Current != null) return pick;
        return pick with { Alternative = $"Estimated quality    Act {immediate:F0}    Observe {later:F0}" };

        double Reward(int q) => r.HqCap > 0 ? HqChance.Percent(q, r.HqCap) : Math.Min(q, r.Target);

        double Expected(Move[] path)
        {
            if (!Solver.Advance(r, s, Solver.Skills[(int)path[0] - 1], out var first)) return double.NaN;
            if (first.P >= r.Goal) return Reward(first.Q);
            double result = 0;
            var tail = path[1..];
            foreach (var c in ConditionBook.All)
            {
                double probability = odds[(int)c];
                if (probability == 0) continue;
                var after = first with { Condition = c };
                var end = Solver.Replay(r, after, tail);
                if (end == null) return double.NaN;
                int q = end.End.Q;
                // A favorable roll may justify replacing the planned touch.
                if (c is Condition.Good or Condition.Excellent && tail.Length > 0 &&
                   Solver.Skills[(int)tail[0] - 1].Quality > 0)
                {
                    foreach (var choice in new[] { Move.Precise, Move.Blessing })
                    {
                        var alt = Solver.Replay(r, after, [choice, .. tail[1..]]);
                        if (alt != null) q = Math.Max(q, alt.End.Q);
                    }
                }
                result += probability * Reward(q);
            }
            return result;
        }
    }
}
