namespace CraftPivot;

// The user target ranks finishes. Only the recipe minimum can disqualify one.
static class Completion
{
    internal static bool Allowed(RecipeStats r, State next, int minimum) =>
        next.P < r.Goal || next.Q >= minimum;

    internal static Plan? Immediate(RecipeStats r, State s, int minimum, Func<Move, bool>? usable = null)
    {
        Plan? best = null;
        foreach (var skill in Solver.Skills)
        {
            if (skill.Progress == 0 || !Solver.Advance(r, s, skill, out var end) ||
                end.P < r.Goal || !Allowed(r, end, minimum)) continue;
            if (best != null)
            {
                int gain = Math.Min(r.Target, end.Q) - Math.Min(r.Target, best.End.Q);
                if (gain < 0 || gain == 0 && end.Cp <= best.End.Cp) continue;
            }
            if (usable != null && !usable(skill.Id)) continue;
            best = new([skill.Id], end);
        }
        return best;
    }

    internal static Plan? Ensure(RecipeStats r, State s, Plan? plan, int minimum, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        // Miracle and specialist rerolls intentionally end the forecast at the next roll.
        if (plan is { Moves.Length: > 0 } && (plan.Moves[^1] is Move.Miracle or Move.CarefulObservation ||
            plan.End.P >= r.Goal && plan.End.Q >= minimum))
        {
            if (plan.End.P < r.Goal || plan.End.Q > s.Q || plan.Moves.Length == 1) return plan;
            return Immediate(r, s, minimum) ?? plan;
        }
        var finish = Immediate(r, s, minimum);
        if (finish != null) return finish;
        if (s.D <= 0 || s.P >= r.Goal) return null;
        // A fresh progress-oriented search keeps setup, repair and synthesis paths
        // that may have been discarded by the quality-oriented beam.
        var rescue = Solver.ProgressRoute(r, s, minimum, token);
        if (rescue != null) return rescue;
        // Keep a chance to improve a mandatory threshold on a future condition.
        return plan is { Moves.Length: > 1 } && plan.End.P >= r.Goal ? plan : null;
    }
}
