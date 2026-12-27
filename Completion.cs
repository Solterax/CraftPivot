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

    // Only a missing route can relax the mandatory threshold. An action delay,
    // a solver exception or a temporary game lock must never trigger this.
    internal static Plan? OnStall(RecipeStats r, State s, Plan? plan, bool enabled, CancellationToken token = default)
    {
        if (!enabled || plan is { Moves.Length: > 0 } || s.D <= 0 || s.P >= r.Goal) return plan;
        token.ThrowIfCancellationRequested();
        // Keep the remaining duty charges and delineations. Prefer a legal finish in one step.
        var finish = Immediate(r, s, 0) ?? Solver.ProgressRoute(r, s with { Charges = 0 }, 0, token);
        if (finish == null) return null;
        return finish with { FinishStall = true, End = finish.End with { Charges = s.Charges } };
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

// Display only. Never feed an assumed successful action back into the live solver.
internal readonly record struct FinishForecast(int Quality, int Actions)
{
    internal static bool Complete(RecipeStats r, Plan plan) =>
        !plan.ProgressReserve && plan.End.P >= r.Goal;

    internal static FinishForecast? Estimate(RecipeStats r, State start, Plan plan, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Complete(r, plan)) return new(plan.End.Q, plan.Moves.Length);
        var after = plan.End;
        int prefix = plan.Moves.Length;
        if (plan.ProgressReserve)
        {
            // The rest of the reserve only proves progress, ignoring quality.
            if (!Solver.Advance(r, start, Solver.Skills[(int)plan.Moves[0] - 1], out after)) return null;
            prefix = 1;
        }
        else if (plan.Moves[^1] == Move.Miracle)
            after = after with { Condition = Condition.Normal, Combo = Move.None, MiracleActive = true,
                DutyUsed = true, Miracles = Math.Max(0, after.Miracles - 1) };
        else if (plan.Moves[^1] == Move.CarefulObservation)
            after = after with { Condition = Condition.Normal, Combo = Move.None };

        if (after.P >= r.Goal) return new(after.Q, prefix);
        if (after.D <= 0) return null;
        var tail = Solver.Forecast(r, after, token) ?? Solver.ProgressRoute(r, after, 0, token);
        return tail != null && tail.End.P >= r.Goal ? new(tail.End.Q, prefix + tail.Moves.Length) : null;
    }
}
