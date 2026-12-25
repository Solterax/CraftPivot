using static CraftPivot.Move;
using static CraftPivot.Condition;

namespace CraftPivot;

// On hard expert crafts the strongest all-Normal forecast often misses the
// minimum. Compare the best response to each next condition before committing
// the current CP and durability. Keep a separate legal route to full progress.
static class Expert
{
    // The game highlights Advanced Touch after either Standard Touch or Observe.
    internal static int CountWaits(State? previous, State current, int waits) =>
        previous is { } last && last.Step + 1 == current.Step && last.P == current.P && last.Q == current.Q &&
        last.Cp - current.Cp == (last.Condition == Pliant ? 4 : 7) ? waits + 1 : 0;

    private static readonly Move[] Setup = [Touch, Standard, Advanced, Refined, Prudent, Prep, Finesse,
        Delicate, Precise, Tricks, Observe, Innovation, Strides, Manipulation, FullMend, Perfection,
        Groundwork, PrudentSynth, Intensive, Careful, Veneration];

    // Heuristic values in CP equivalents. Credit only part of future Manipulation
    // ticks, and only value Veneration while there is progress left to make.
    private static double Value(RecipeStats r, State s)
    {
        double left = Math.Max(0, (r.Goal - s.P) / (double)r.BaseP - 1.2);
        double durability = s.D + 3.72 * s.Manip + Math.Min(5 * s.Waste, 25) + (s.Free || s.CanFree ? 14.25 : 0);
        double progress = -left * 8.78 + Math.Min(1, left / 4) * (s.MM > 0 ? 21.42 + s.MM * 2 : 0)
            + Math.Min(s.Ven * 2.21, left * 2.11);
        double potential = s.IQ * 11.54 + s.Inn * (4.20 - .01 * s.IQ) + (s.GS > 0 ? 18.79 : 0)
            + (s.Combo switch { Touch => 3.98, Standard => 9.10, Observe => .26, _ => 0 });
        return s.Cp + durability * 1.75 + progress + potential + 9.15 * Math.Min(s.Q, r.Target) / r.BaseQ;
    }

    private static Move SetupMove(RecipeStats r, State s, double[] odds, CancellationToken token, int waits)
    {
        // Leave the close to the full search, including CP for the remaining synthesis moves.
        double reserve = 150 + Math.Max(0, (r.Goal - s.P) / (double)r.BaseP - 5) * 7;
        if (s.Step <= 1 || s.Cp < reserve || s.Q >= r.Target - 27 * r.BaseQ || s.Step >= 80 ||
            s.Steady > 0 || s.Charges > 0 || s.MiracleActive || s.Heart) return None;

        double best = double.NegativeInfinity;
        Move pick = None;
        foreach (var m in Setup)
        {
            token.ThrowIfCancellationRequested();
            if (m == Observe && waits >= 4) continue;
            var skill = Solver.Skills[(int)m - 1];
            if (s.MM == 1 && skill.Progress == 0) continue;
            if (!Solver.Advance(r, s, skill, out var n) || n.P >= r.Goal) continue;
            double expected = 0;
            foreach (var c in ConditionBook.All)
            {
                double probability = odds[(int)c];
                if (probability <= 0) continue;
                n.Condition = c;
                double response = double.NegativeInfinity;
                foreach (var action in Setup)
                {
                    if (Solver.Advance(r, n, Solver.Skills[(int)action - 1], out var t) && t.P < r.Goal)
                        response = Math.Max(response, Value(r, t));
                }
                expected += probability * response;
            }
            // Small credit for preserving materials while rolling a new condition.
            expected = .11 * Value(r, n) + .89 * expected;
            expected += m switch { Tricks => 8.35, Observe => 2.53, _ => 0 };
            if (expected > best) { best = expected; pick = m; }
        }
        return pick;
    }

    // Construct a conservative progress reserve. A miss falls back to the full solver.
    private static Plan? Reserve(RecipeStats r, State s, Move first)
    {
        if (!Solver.Advance(r, s, Solver.Skills[(int)first - 1], out var n) || n.P >= r.Goal) return null;
        List<Move> route = [first];
        while (route.Count < 24)
        {
            if (Completion.Immediate(r, n, 0) is { } finish)
                return new([.. route, .. finish.Moves], finish.End);
            Move m = n.Ven == 0 && r.Goal - n.P > 4 * r.BaseP ? Veneration :
                n.Free || n.D > 20 ? Groundwork : n.CanFree ? Perfection :
                n.D <= 10 ? FullMend : PrudentSynth;
            if (!Solver.Advance(r, n, Solver.Skills[(int)m - 1], out var after)) return null;
            route.Add(m);
            n = after;
        }
        return null;
    }

    internal static Plan? PlanStep(RecipeStats r, State s, int minimum, double[] odds, double[] rerollOdds,
        Move[]? previous, int waits, CancellationToken token = default, bool resin = false, double[][]? transitions = null, double[][]? rerolls = null, int tuning = 0)
    {
        token.ThrowIfCancellationRequested();
        // Very high mandatory quality demands multiple favorable conditions.
        // Save the wider search for the close or when a reserve cannot be proven.
        if (!resin && ExpertRisk.Eligible(r, s, minimum))
        {
            var safe = PlanHardRecipe();
            return transitions == null ? safe : new ExpertRisk(minimum).Improve(r, s, safe, transitions, rerolls ?? transitions, waits, token, tuning);
        }

        Plan? PlanHardRecipe()
        {
            var known = Solver.Replay(r, s, previous);
            if (known != null && known.End.Q >= minimum) return known;
            if (s.Q >= minimum && Completion.Immediate(r, s, minimum) is { } win) return win;
            var move = s.Step == 1 ? Muscle : SetupMove(r, s, odds, token, waits);
            if (move != None && Reserve(r, s, move) is { } reserve) return reserve with { ProgressReserve = true };
            var close = Solver.Forecast(r, s, token);
            if (known != null && (close == null || known.End.Q > close.End.Q)) close = known;
            close = Solver.PreserveStacks(r, s, close, token);
            close = Choose(r, s, close, minimum, odds, rerollOdds, token, waits, false);

            return Completion.Ensure(r, s, close, minimum, token);
        }

        var plan = (resin ? Resin.Project(r, s, token, odds) : null) ?? Solver.Solve(r, s, token, previous);
        plan = Lookahead.Choose(r, s, plan, odds, minimum);
        plan = Solver.PreserveStacks(r, s, plan, token);
        plan = Choose(r, s, plan, minimum, odds, rerollOdds, token, waits);
        return Completion.Ensure(r, s, plan, minimum, token);
    }

    internal static Plan? Choose(RecipeStats r, State s, Plan? plan, int minimum, double[] odds,
        double[] rerollOdds, CancellationToken token = default, int waits = 0, bool setup = true)
    {
        // A projected pass takes precedence over any speculative improvement.
        int threshold = minimum > 0 ? minimum : r.Target;
        if (plan == null || plan.End.P < r.Goal || plan.End.Q >= threshold || plan.Moves.Contains(Miracle))
            return Specialist.Improve(r, s, plan, rerollOdds, minimum);

        var pick = setup ? SetupMove(r, s, odds, token, waits) : None;
        if (pick != None)
        {
            if (pick == plan.Moves[0]) return plan;
            Solver.Advance(r, s, Solver.Skills[(int)pick - 1], out var after);
            var tail = Solver.Forecast(r, after, token);
            if (tail != null && (minimum > 0 || tail.End.Q >= plan.End.Q - 2 * r.BaseQ))
                return new([pick, .. tail.Moves], tail.End);
        }

        // Accept intermediate specialist gains even if a single action cannot
        // close the entire gap. Completion still enforces the real minimum.
        var improved = Specialist.Improve(r, s, plan, rerollOdds, 0);
        if (improved != null && Specialist.CostsItem(improved.Moves[0])) return improved;
        if (waits < 4 && ExpertFinish.Improve(r, s, plan, threshold, odds, token) is { } improvedFinish) return improvedFinish;
        if (s.Condition is Good or Excellent || s.IQ < 9 || s.Step >= 90) return plan;
        if (plan.Moves[0] == Blessing && s.GS >= 2 && s.Inn == 0)
        {
            var buff = Solver.Replay(r, s, [Innovation, .. plan.Moves]);
            if (buff != null && buff.End.Q >= plan.End.Q) return buff;
        }
        bool window = plan.Moves[0] == Blessing && s.GS >= 2 && s.Inn >= 2;
        bool spare = s.Condition != Pliant && s.Cp <= 180 && s.Inn == 0 && s.GS == 0 &&
            s.Manip == 0 && s.Waste == 0 && s.Ven == 0 && plan.End.Cp >= 7;
        if (waits < 4 && (window || spare))
        {
            var wait = Solver.Replay(r, s, [Observe, .. plan.Moves]);
            if (wait != null && wait.End.Q >= plan.End.Q) return wait;
        }
        return plan;
    }
}
