using static CraftPivot.Move;
namespace CraftPivot;

// Validate only exposed decisions. A verified suffix travels with Plan, never across crafts.
static class FinishGuard
{
    internal static Plan? Protect(RecipeStats r, State s, Plan? plan, int minimum,
        Move[]? previous, bool finishStalls, CancellationToken token)
    {
        if (s.Step <= 1 || s.P >= r.Goal || s.D <= 0) return plan;
        if (plan is { Recheck: false, Moves.Length: > 0 } && plan.End.P >= r.Goal && plan.End.Q >= minimum) return plan;
        if (s.Cp > 300 && !s.Free && plan is { Moves.Length: > 0 }) return plan;
        Plan? known = previous is { Length: > 0 } ? Solver.Replay(r, s, previous) : null;
        if (known?.End.Q < minimum) known = null;
        if (plan is not { Moves.Length: > 0 }) return known;
        var move = plan.Moves[0];
        if (move is Miracle or FinalAppraisal || Specialist.CostsItem(move)) return plan;

        bool roll = ExpertRisk.Risk(move) && s.Steady == 0;
        var risk = new ExpertRisk(minimum);
        State hit;
        if (roll)
        {
            if (!risk.Apply(r, s, move, 0, out hit, out var appraisal) || appraisal) return plan;
        }
        else if (!Solver.Advance(r, s, Solver.Skills[(int)move - 1], out hit, replay: plan.Evaluated)) return plan;
        State miss = hit;
        if (roll && !risk.Apply(r, s, move, 1, out miss, out _)) return known ?? plan;
        if (miss.P >= r.Goal) return plan;
        bool freeTouch = s.Free && !hit.Free && hit.P == s.P;
        bool floor = s.Q < minimum;
        // A cheap estimate selects when to search. Only a legal replay can replace a decision.
        int work = (r.Goal - miss.P + r.BaseP - 1) / Math.Max(1, r.BaseP);
        int stock = miss.D + 5 * Math.Min(miss.Manip, 6) + (miss.Free || miss.CanFree ? 20 : 0)
            + 5 * Math.Min(miss.Waste, 4) + 5 * Math.Min(miss.Ven, 4) + 10 * miss.Steady;
        bool exposed = miss.Cp < 88 && (miss.D <= 15 || stock <= 10 + work * 5) ||
            work >= 6 && stock < 6 * work + 10 && miss.Cp < 85 + work * 11;
        bool tightQuality = floor && s.IQ == 10 && s.D <= 25 && s.Cp <= 175 &&
            move is Precise or Prep or Blessing && minimum - s.Q <= 40 * r.BaseQ;
        if (!exposed && !tightQuality && !(freeTouch && miss.D <= 15 && miss.Cp < 120)) return plan;
        token.ThrowIfCancellationRequested();

        Plan? Progress(State n) => Completion.Immediate(r, n, 0) ?? Solver.ProgressRoute(r, n, 0, token);
        if (floor && (tightQuality || freeTouch || known != null))
        {
            var secure = known ?? Solver.Recover(r, s, minimum, token);
            // At ten stacks, Finesse preserves the durability needed for the finisher.
            if (secure == null && tightQuality && Solver.Advance(r, s, Solver.Skills[(int)Finesse - 1], out var after))
            {
                var rest = Solver.Recover(r, after, minimum, token) ?? Solver.Solve(r, after, token);
                if (rest != null && rest.End.Q >= minimum)
                    secure = Solver.Replay(r, s, [Finesse, .. rest.Moves]);
            }
            if (secure != null && secure.End.Q >= minimum) return secure;
        }
        if (floor && !tightQuality && !freeTouch && (miss.Cp >= 88 || miss.D > 15 || miss.Free || miss.CanFree)) return plan;
        if (known?.Moves[0] == move && !roll) return known;
        if (Progress(miss) is { } suffix)
        {
            if (roll && hit.P < r.Goal && Solver.Replay(r, hit, suffix.Moves) == null && Progress(hit) == null)
                return known ?? plan;
            if (miss.Q >= minimum && plan.Moves.Length == 1 && suffix.Moves.Length <= 12)
                return plan with { Moves = [move, .. suffix.Moves], End = suffix.End, Recheck = true };
            return plan;
        }
        if (known != null) return known;
        if (!floor && Progress(s) is { } safe) return safe;
        // Do not discard a chance of meeting a mandatory floor just to finish early.
        if (floor && finishStalls && (miss.Cp < 88 || freeTouch && work > 7 && minimum - hit.Q > 30 * r.BaseQ) && miss.D <= 15 && !miss.Free && !miss.CanFree &&
            (miss.Manip == 0 || miss.Cp < 7) && hit.Q < minimum)
        {
            if (Solver.Recover(r, s, minimum, token) is { } recovered) return recovered;
            if (Progress(s) is { } last) return last with { FinishStall = true };
        }
        return plan;
    }
}
