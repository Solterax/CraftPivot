
using static CraftPivot.Move;
using static CraftPivot.Condition;
namespace CraftPivot;

// Specialization for the 7,182 progress breakpoint. All quality moves leave a Basic Synthesis finish.
static class Resin
{
    // Only allocate tables after the first matching synthesis.
    static Resin() { }
    public static bool Matches(RecipeStats r) => r is { Level: 100, BaseP: 315, BaseQ: 305, Goal: 7200, Target: 24100, Durability: 80, MaxCp: 776, EnhancedGood: true };
    // Index CP, durability rounded up to five, IQ, Innovation, Great Strides and combo.
    // Remaining gains are independent of current quality and progress at this breakpoint.
    static readonly ushort[] values = new ushort[800 * 16 * 11 * 7 * 6 * 3];
    static readonly Move[] moves = [Touch, Standard, Advanced, Refined, Precise, Prep, Prudent, Finesse, Blessing, Innovation, Strides, FullMend, Mend, Observe, Delicate];
    static int Estimate(State s, RecipeStats r)
    {
        if (s.P >= r.Goal || s.Cp < 18) return 0;
        int idx = (((((s.Cp * 16 + (s.D - 1) / 5) * 11 + s.IQ) * 7 + s.Inn) * 6 + s.GS) * 3 + (s.Combo == Touch ? 1 : s.Combo is Standard or Observe ? 2 : 0));
        int v = values[idx];
        if (v != 0) return v - 1;
        s.Condition = Normal; s.Q = 0; s.D = (s.D + 4) / 5 * 5;
        int best = 0;
        foreach (var m in moves)
        {
            if (m == Precise || m == Observe || m == Refined && s.Combo != Touch || m == Standard && s.Combo != Touch ||
                m == Advanced && s.Combo is not (Standard or Observe) || m == Strides && s.IQ < 6 ||
                m == FullMend && s.D > 25 || m == Mend && s.D > 15 || m == Innovation && s.Inn > 0) continue;
            if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) continue;
            int score = n.Q + (m == Blessing ? 0 : Estimate(n, r));
            best = Math.Max(score, best);
        }
        values[idx] = (ushort)(best + 1);
        return best;
    }
    static readonly float[] ev = new float[300 * 16 * 11 * 7 * 6 * 3];
    // Approximate expected quality using normal condition odds. Re-evaluate the actual condition every step.
    static double Expected(State s, RecipeStats r, double[]? live = null)
    {
        if (s.P >= r.Goal || s.Cp < 18) return 0;
        int idx = (((((s.Cp * 16 + (s.D - 1) / 5) * 11 + s.IQ) * 7 + s.Inn) * 6 + s.GS) * 3 + (s.Combo == Touch ? 1 : s.Combo is Standard or Observe ? 2 : 0));
        float v = live == null ? ev[idx] : 0;
        if (v != 0) return v - 1;
        s.Q = 0; s.D = (s.D + 4) / 5 * 5;
        double normal = 0, good = 0, excellent = 0;
        s.Condition = Good;
        foreach (var m in moves)
        {
            if (m == Refined && s.Combo != Touch || m == Strides && s.IQ < 5 || m == FullMend && s.D > 30 || m == Mend && s.D > 15 || m == Innovation && s.Inn > 0) continue;
            if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) continue;
            double cont = m == Blessing ? 0 : Expected(n, r);
            if (m != Precise) normal = Math.Max(normal, n.Q / 1.75 + cont);
            good = Math.Max(good, n.Q + cont);
            excellent = Math.Max(excellent, n.Q * 4 / 1.75 + cont);
        }
        // Never put live weights into the shared table. Only the next roll has a known source.
        if (live != null)
        {
            double total = 0;
            foreach (var c in ConditionBook.All)
            {
                double probability = live[(int)c];
                if (probability <= 0) continue;
                double value = c switch { Normal => normal, Good => good, Excellent => excellent, _ => 0 };
                if (c is not (Normal or Good or Excellent))
                {
                    s.Condition = c;
                    foreach (var action in moves)
                    {
                        if (!Solver.Advance(r, s, Solver.Skills[(int)action - 1], out var n)) continue;
                        value = Math.Max(value, n.Q + (action == Blessing ? 0 : Expected(n, r)));
                    }
                }
                total += probability * value;
            }
            return total;
        }
        double best = .71 * normal + .25 * good + .04 * excellent;
        ev[idx] = (float)(best + 1);
        return best;
    }
    public static Plan? Project(RecipeStats r, State s, CancellationToken token = default, double[]? live = null)
    {
        if (!Matches(r)) return null;
        List<Move> path = new();
        for (int i = 0; i < 60; i++)
        {
            token.ThrowIfCancellationRequested();
            var m = Next(s, r, i == 0 ? live : null);
            if (m == None) return null;
            path.Add(m);
            if (m == Miracle) return new(path.ToArray(), s);
            if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) return null;
            if (n.P >= r.Goal) return new(path.ToArray(), n);
            s = n;
        }
        return null;
    }

    public static Move Next(State s, RecipeStats r, double[]? live = null)
    {
        if (!Matches(r) || s.D is < 1 or > 80 || s.Cp is < 0 or > 776 || s.IQ is < 0 or > 10 ||
           s.Inn is < 0 or > 6 || s.GS is < 0 or > 5 || s.Manip > 0 || s.Waste > 0 || s.Appraisal > 0 ||
           s.Heart || s.Charges > 0 || s.Steady > 0) return None;
        if (s.Step == 1 && s.CanFree && s.Miracles == 1 && s.P == 0 && s.Cp == 776 && s.D == 80) return Muscle;
        bool favorable = s.Condition is Good or Excellent;
        if (s.P == 945 && s.MM > 0 && s.Miracles == 1 && s.D == 70)
        {
            if (favorable && s.MM >= 3 && s.Ven == 0 && s.Cp < r.MaxCp) return Tricks;
            if (s.Ven == 4 && favorable && s.MM >= 2) return Tricks;
            if (s.CanFree) return Perfection;
            if (!s.Free) return None;
            if (s.Ven == 0) return s.MM > 1 ? Veneration : None;
            return Groundwork;
        }
        if (s.P is 3780 or 5481 && s.Miracles == 1 && s.D >= 50)
        {
            int required = s.P == 3780 ? 2 : 1;
            if (s.Ven < required) return None;
            if (favorable && s.Ven > required) return Tricks;
            return Groundwork;
        }
        if (s.P != 7182 || s.Free || s.MM > 0) return None;
        if (s.Q >= r.Target) return Basic;
        if (s.Miracles == 1 && !s.MiracleActive && s.Step >= 8 && (!favorable || s.Step >= 11)) return Miracle;
        if (s.Condition == Good && s.Cp <= r.MaxCp - 20 && s.GS == 0 && (s.Inn == 0 || s.IQ < 5)) return Tricks;
        double best = 0;
        Move chosen = Basic;
        foreach (var m in moves)
        {
            if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) continue;
            if (n.Q >= r.Target) return m;
            var remaining = m == Blessing ? 0 : Estimate(n, r);
            var floor = n.Q + remaining;
            double score = floor - s.Q;
            if (n.P < r.Goal && m != Blessing)
            {
                score += n.IQ * 36 + n.Cp * 1.6 + n.Inn * 40 + n.GS * 35;
                if (m == Observe && s.Condition != Poor) score -= 400;
                score += n.IQ * 60 + n.Cp * 4 + n.D * 4;
                if (m == Strides && s.IQ < 9) score -= 700;
            }
            if (s.Cp < 300)
            {
                double future = m == Blessing ? 0 : Expected(n, r, live);
                if (s.MiracleActive) future = .55 * future + .45 * remaining;
                score = n.Q - s.Q + future;
                if (s.GS > 1 && s.IQ == 10 && m == Observe && s.Condition == Normal && s.Inn > 1 && s.Cp >= 31) score += 500;
                if (!s.MiracleActive && floor < r.Target) score = score * .75 + (floor - s.Q) * .25;
            }
            if (floor >= r.Target) score += 50000;
            if (score > best) { best = score; chosen = m; }
        }
        return chosen;
    }
}
