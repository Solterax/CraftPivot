using static CraftPivot.Move;
using static CraftPivot.Condition;

namespace CraftPivot;

// Enumerate the final quality window when one reliable synthesis will finish.
// The search can choose a different response for each observed condition.
// A zero estimate means this limited set of sequences found no winning route.
sealed class ExpertClose(RecipeStats r, int minimum, double[][] odds, double[][] rerolls, CancellationToken token)
{
    internal readonly record struct Choice(Move Move, double Pass, double Cap, double Items, double Actions)
    {
        public bool Beats(Choice b)
        {
            if (Math.Abs(Pass - b.Pass) > 1e-9) return Pass > b.Pass;
            if (Math.Abs(Cap - b.Cap) > 1e-9) return Cap > b.Cap;
            if (Math.Abs(Items - b.Items) > 1e-9) return Items < b.Items;
            return Actions < b.Actions;
        }
    }

    [ThreadStatic] private static Dictionary<State, Choice>? spare;
    private Dictionary<State, Choice> memo = null!;
    private static readonly Move[] Extras = [Precise, Prep, Advanced, Prudent, Touch, Finesse, Tricks, HeartAndSoul];
    private static readonly Move[] Buffs = [Perfection, Strides, Innovation, QuickInnovation, Observe, CarefulObservation];

    internal Choice Find(State s, int waits)
    {
        memo = spare ?? new();
        spare = null;
        try { return Search(s, waits); }
        finally { memo.Clear(); spare = memo; }
    }

    private Choice Search(State s, int waits)
    {
        if (s.IQ < 7 || s.Cp > 150 || s.Q >= minimum || s.Appraisal > 0 ||
            ExpertRisk.FinishCost(r, s).Move == None) return default;
        var best = Window(s, waits);
        if (best.Pass >= 1 - 1e-9 && best.Cap >= 1 - 1e-9 && best.Items == 0) return best;
        // A final touch or a CP recovery can change which Blessing sequence wins.
        foreach (var m in Extras)
        {
            token.ThrowIfCancellationRequested();
            State n;
            if (m == HeartAndSoul)
            {
                if (s.Condition is Good or Excellent || !ExpertRisk.Activate(s, m, out var heart) ||
                    !Solver.Advance(r, heart, Solver.Skills[(int)Tricks - 1], out n)) continue;
            }
            else if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out n)) continue;
            if (n.Q >= minimum && Finish(n) is { } done)
            {
                var win = new Choice(m, 1, done.Q >= r.Target ? 1 : 0, 0, 2);
                if (win.Beats(best)) best = win;
                continue;
            }
            if (n.Cp < 12 || n.IQ == 0) continue;
            var alt = Average(m, n, odds[(int)s.Condition], 0);
            if (m == HeartAndSoul) alt = alt with { Actions = alt.Actions + 1 };
            if (alt.Beats(best)) best = alt;
        }
        return best;
    }

    private State? Finish(State s)
    {
        // Require an affordable synthesis even on Normal. Never count an
        // unconfirmed Good or a successful Rapid as a certain completion.
        var m = ExpertRisk.FinishCost(r, s).Move;
        return m != None && Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var end) &&
            end.P >= r.Goal ? end : null;
    }

    private Choice Average(Move m, State n, double[] rates, int waits)
    {
        double pass = 0, cap = 0, items = Specialist.CostsItem(m) ? 1 : 0, actions = 1;
        foreach (var c in ConditionBook.All)
        {
            double p = rates[(int)c];
            if (p <= 0) continue;
            n.Condition = c;
            var value = Window(n, waits);
            pass += p * value.Pass;
            cap += p * value.Cap;
            items += p * value.Items;
            actions += p * value.Actions;
        }
        return new(m, pass, cap, items, actions);
    }

    private Choice Window(State s, int waits)
    {
        if (s.Cp < 12 || s.D <= 0) return default;
        // Step does not affect these moves. Canonicalize it to merge paths.
        var key = s with { Step = waits, Combo = None };
        if (memo.TryGetValue(key, out var cached)) return cached;
        if (memo.Count >= 4096) return default;
        token.ThrowIfCancellationRequested();
        Choice best = default;
        if (Solver.Advance(r, s, Solver.Skills[(int)Blessing - 1], out var after) &&
            after.Q >= minimum && Finish(after) is { } end)
        {
            best = new(Blessing, 1, end.Q >= r.Target ? 1 : 0, 0, 2);
            if (best.Cap == 1) return memo[key] = best;
        }
        foreach (var m in Buffs)
        {
            if (m switch
            {
                Perfection => s.D > 10 || !s.CanFree,
                Strides => s.GS != 0,
                Innovation or QuickInnovation => s.Inn != 0,
                Observe => waits >= 4 || s.GS == 1 || s.Inn == 1 || s.Cp < 19 ||
                    s.Condition is Good or Excellent || (s.GS == 0 && s.Inn == 0 && s.D > 10),
                CarefulObservation => s.Condition is Good or Excellent or GoodOmen || !s.Special.Can(m),
                _ => false
            }) continue;
            Choice candidate;
            if (Specialist.CostsItem(m))
            {
                if (!ExpertRisk.Activate(s, m, out var activated)) continue;
                if (m == CarefulObservation) candidate = Average(m, activated, rerolls[(int)s.Condition], waits);
                else
                {
                    var q = Window(activated, waits);
                    candidate = q with { Move = m, Items = q.Items + 1, Actions = q.Actions + 1 };
                }
            }
            else
            {
                if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) continue;
                candidate = Average(m, n, odds[(int)s.Condition], m == Observe ? waits + 1 : 0);
            }
            if (candidate.Beats(best)) best = candidate;
        }
        return memo[key] = best;
    }
}
