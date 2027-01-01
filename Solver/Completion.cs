namespace CraftPivot;

// The user target ranks finishes. Only the recipe minimum can disqualify one.
static class Completion
{
    internal static bool Allowed(RecipeStats r, State next, int minimum) =>
        next.P < r.Goal || next.Q >= minimum;

    private static readonly Skill[] Synthesis = Solver.Skills.Where(a => a.Progress > 0).ToArray();

    internal static Plan? Immediate(RecipeStats r, State s, int minimum, Func<Move, bool>? usable = null)
    {
        Plan? best = null;
        foreach (ref readonly var skill in Synthesis.AsSpan())
        {
            if (!Solver.Advance(r, s, skill, out var end) ||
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
    internal static Plan? OnStall(RecipeStats r, State s, Plan? plan, bool enabled, CancellationToken token = default, int minimum = 0)
    {
        if (s.D <= 0 || s.P >= r.Goal) return plan;
        if (plan is { Moves.Length: > 0 })
        {
            if (enabled && minimum == 0 && s.Manip > 1 && s.D <= 10 && s.Cp < 70 &&
                s.Condition is Condition.Good or Condition.Excellent && plan.Moves[0] == Move.Veneration &&
                r.Goal - s.P > 7 * r.BaseP && Solver.Advance(r, s, Solver.Skills[(int)Move.Tricks - 1], out var refill))
                return new([Move.Tricks], refill, Recheck: true);
            // A one-step advisor can also propose a repair that cannot tick.
            if (!enabled || s.D > 10 || plan.Moves[0] != Move.Manipulation ||
                !Advance(r, s, Move.Manipulation, out var paid) || CanContinue(r, paid) ||
                !Advance(r, s, Move.Mend, out var restored)) return plan;
            return new([Move.Mend], restored, Recheck: true);
        }
        token.ThrowIfCancellationRequested();
        if (Solver.Recover(r, s, minimum, token) is { } recovered) return recovered;
        if (!enabled) return plan;
        // Keep the remaining duty charges and delineations. Prefer a legal finish in one step.
        var finish = Immediate(r, s, 0) ?? Solver.ProgressRoute(r, s with { Charges = 0 }, 0, token);
        if (finish == null)
        {
            // A weak synthesis can consume the durability required for two hits.
            if (s.Manip == 0 && !s.Free && !s.CanFree && s.D <= 20 && s.Cp < 88 &&
                s.Condition is not (Condition.Pliant or Condition.Good or Condition.Excellent) &&
                s.Ven > 0 && LastChance(r, s, minimum, out var first) &&
                (first.P >= r.Goal || s.D > 10))
                return new([Move.Rapid], first, Recheck: true, FinishStall: true);
            if (TryNextStep(r, s, minimum) is { } next) return next;
            if (LastChance(r, s, minimum, out var hit))
                return new([Move.Rapid], hit, Recheck: true, FinishStall: true);
            return null;
        }
        return finish with { FinishStall = true, End = finish.End with { Charges = s.Charges } };
    }

    // The full-route search assumes future Normal conditions. On long, low-durability
    // crafts a discount or a stronger synthesis can make a previously missed route viable.
    // Offer only one legal step and run the full search again on the observed state.
    private static Plan? TryNextStep(RecipeStats r, State s, int minimum)
    {
        if (s.P >= r.Goal || s.D <= 0) return null;
        Plan? Try(Move move) =>
            Advance(r, s, move, out var next) && CanContinue(r, next)
                ? new Plan([move], next, Recheck: true) : null;

        if (s.Condition == Condition.Centered && TryRescueRapid(r, s, minimum, out var centered))
            return new([Move.Rapid], centered, Recheck: true, FinishStall: true);
        if (s.Step == 1 && Try(Move.Muscle) is { } opener) return opener;
        if (s.Manip > 0 && !s.Free && s.D <= 10 && (s.Cp < 36 || s.Manip > 1 && s.Cp < 70 && r.Goal - s.P > 7 * r.BaseP) &&
            s.Condition is Condition.Good or Condition.Excellent && Try(Move.Tricks) is { } refill)
            return refill;
        if (s.Condition is Condition.Good or Condition.Excellent &&
            Try(Move.Intensive) is { } intensive) return intensive;
        if (s.Miracles > 0 && !s.MiracleActive && s.Condition == Condition.Normal &&
            r.Level >= Solver.Skills[(int)Move.Miracle - 1].Level && (s.D > 5 || s.Free || s.Cp >= 44))
            return new([Move.Miracle], s with { Miracles = s.Miracles - 1, MiracleActive = true,
                DutyUsed = true, Combo = Move.None }, Recheck: true);

        if (s.Manip == 0 && (s.Condition is Condition.Pliant or Condition.Primed || s.D <= 15) &&
            Try(Move.Manipulation) is { } repair) return repair;
        if (s.Ven == 0 && s.MM > 0 && Try(Move.Veneration) is { } buff) return buff;
        if (!s.Free && s.CanFree && Try(Move.Perfection) is { } protect) return protect;
        // Once the guaranteed search has failed, spend a remaining Manipulation
        // tick on a buff or Observe before draining the CP needed to survive.
        if (s.Manip > 0 && !s.Free && s.D <= 15 && s.Cp < 88)
        {
            if (s.Ven == 0 && s.Cp >= 25 && s.Manip > 1 && Try(Move.Veneration) is { } ven) return ven;
            if (s.D <= 10 && s.Waste == 0 && s.Condition is not (Condition.Sturdy or Condition.Robust) &&
                Try(Move.Observe) is { } tick) return tick;
        }
        // A roll is a last resort. Require a legal continuation even on a miss.
        if (s.Q >= minimum && s.Manip > 0 && s.Cp < 88 && !s.Free &&
            TryRescueRapid(r, s, minimum, out var hit))
            return new([Move.Rapid], hit, Recheck: true, FinishStall: true);
        if ((s.Free || s.Condition is Condition.Sturdy or Condition.Robust) &&
            Try(Move.Groundwork) is { } heavy) return heavy;
        if (s.D <= 10 && r.Durability > s.D && Try(Move.Mend) is { } mend) return mend;
        return Try(Move.PrudentSynth) ?? Try(Move.Careful) ?? Try(Move.Basic);
    }

    private static bool Advance(RecipeStats r, State s, Move move, out State next) =>
        Solver.Advance(r, s, Solver.Skills[(int)move - 1], out next);

    // Durability must survive the cost before Manipulation restores five.
    // Use the simulator's actual costs, including discounts and free actions.
    private static bool CanContinue(RecipeStats r, State s)
    {
        if (s.P >= r.Goal || s.D > 10 || s.Free) return true;
        if (Advance(r, s, Move.Perfection, out _) || Advance(r, s, Move.Mend, out _) ||
            Advance(r, s, Move.Tricks, out _)) return true;
        foreach (var skill in Synthesis)
            if (Solver.Advance(r, s, skill, out _)) return true;
        // Observe can be needed twice when starting at five durability.
        while (s.Manip > 0 && Advance(r, s, Move.Observe, out var tick))
        {
            if (tick.D > 10) return true;
            s = tick;
        }
        return false;
    }

    // Only after both a safe finish and a safe next action were exhausted.
    internal static bool LastChance(RecipeStats r, State s, int minimum, out State hit)
    {
        hit = default;
        if (s.Q < minimum || s.Steady > 0 || !Advance(r, s with { Steady = 1 }, Move.Rapid, out hit))
            return false;
        return hit.P >= r.Goal || Immediate(r, hit, minimum) != null ||
            Advance(r, hit with { Steady = 1 }, Move.Rapid, out var end) && end.P >= r.Goal;
    }

    internal static bool TryRescueRapid(RecipeStats r, State s, int minimum, out State hit)
    {
        hit = default;
        var risk = new ExpertRisk(minimum);
        return s.Q >= minimum && s.Steady == 0 && s.Manip > 0 && !s.Free &&
            (s.Cp < 88 || s.Condition == Condition.Centered && s.D > 10 && r.Goal - s.P > 5 * r.BaseP) &&
            risk.Apply(r, s, Move.Rapid, 1, out var miss, out var appraisal) && !appraisal &&
            CanContinue(r, miss) && risk.Apply(r, s, Move.Rapid, 0, out hit, out _);
    }

    // Spend only spare durability. Keep a complete suffix after either roll,
    // including the buff tick and combo break on a miss.
    internal static Plan? SpareTouch(RecipeStats r, State s, Plan plan)
    {
        if (r.HqCap <= 0 || s.Q >= r.Target || plan.End.Q >= r.Target ||
            s.D <= 10 || s.Free || s.Step >= 90 || s.GS > 0 || s.MM > 0 ||
            s.Condition is Condition.Good or Condition.Excellent || s.Step <= 1 ||
            plan.FromRaphael || plan.Recheck || plan.End.P < r.Goal) return null;
        var move = s.Expedience ? Move.Daring : Move.Hasty;
        var risk = new ExpertRisk(0);
        if (!risk.Allowed(r, s, move) ||
            !risk.Apply(r, s, move, 1, out var miss, out _) ||
            Solver.Replay(r, miss, plan.Moves) is not { } safe || safe.End.Q < plan.End.Q ||
            !risk.Apply(r, s, move, 0, out var hit, out _) ||
            Solver.Replay(r, hit, plan.Moves) is not { } better || better.End.Q <= plan.End.Q)
            return null;
        return new([move, .. plan.Moves], safe.End, Recheck: true);
    }

    internal static Plan? BeforeDeadline(RecipeStats r, State s, Plan? plan, int minimum, int left, CancellationToken token)
    {
        if (r.HqCap > 0 && minimum == 0 && plan != null && left > plan.Moves.Length &&
            SpareTouch(r, s, plan) is { } extra) return extra;
        // A free first touch can build quality before committing to progress.
        // Only pivot if the current projected route misses a mandatory floor.
        if (left > EstimateLimit(r, s) && minimum > 0 && plan is { Moves.Length: > 1 } && plan.End.Q < minimum && s is { Step: 3, IQ: 2, Free: true,
            Inn: 0, Ven: 0, Condition: Condition.Normal } && plan.Moves[0] == Move.Veneration &&
            r.Durability >= 60 && minimum >= 65 * r.BaseQ && r.Goal >= 20 * r.BaseP &&
            Solver.Advance(r, s, Solver.Skills[(int)Move.Innovation - 1], out var opening))
            return new([Move.Innovation], opening, Recheck: true);
        if (r.HqCap > 0 && minimum == 0 && plan is { Moves.Length: > 1, FromRaphael: false } &&
            plan.End.P >= r.Goal && plan.End.Q < r.Target && s.Q > 0 &&
            HqChance.Percent(s.Q, r.HqCap) == HqChance.Percent(plan.End.Q, r.HqCap) &&
            Immediate(r, s, 0) is { } sameChance) return sameChance;
        if (left == int.MaxValue || plan == null || plan.Moves.Length <= left && !plan.Moves.Contains(Move.Miracle))
            return plan;
        if (left <= 1 && Immediate(r, s, minimum) is { } immediate) return immediate;
        if (left > EstimateLimit(r, s) && plan.Moves.Contains(Move.Miracle)) return plan;
        var fast = Solver.ProgressRoute(r, s, minimum, token);
        return fast != null && (fast.Moves.Length < plan.Moves.Length || plan.Moves.Contains(Move.Miracle))
            ? fast : plan;

        static int EstimateLimit(RecipeStats recipe, State state) => Expert.EstimateActions(recipe, state) + 5;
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
