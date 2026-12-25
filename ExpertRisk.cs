using static CraftPivot.Move;
using static CraftPivot.Condition;
namespace CraftPivot;

readonly struct ExpertRisk(int minimum)
{
    internal static bool Risk(Move m) => m is Rapid or Hasty or Daring;
    internal static double Chance(State s, Move m) => !Risk(m) ? 1 :
        (m == Rapid ? .5 : .6) + (s.Condition == Centered ? .25 : 0);
    // A failed action still consumes durability and ticks active effects.
    private static readonly Skill Miss = new(None, "Miss", 1, 0, 10);

    internal bool Apply(RecipeStats r, State s, Move m, double roll, out State n, out bool appraisal)
    {
        appraisal = false;
        n = s;
        if (m == None) return false;
        var skill = Solver.Skills[(int)m - 1];
        if (!Risk(m) || s.Steady > 0) return Solver.Advance(r, s, skill, out n);
        // Evaluate both outcomes. Final Appraisal is a separate, same-step action in game.
        if (!Solver.Advance(r, s with { Steady = 1 }, skill, out var hit)) return false;
        if (hit.P >= r.Goal && s.Q < minimum)
        {
            if (s.Cp < 1) return false;
            appraisal = true;
            s = WithAppraisal(s);
            if (!Solver.Advance(r, s with { Steady = 1 }, skill, out hit)) return false;
        }
        if (!Solver.Advance(r, s, Miss, out var miss)) return false;
        n = roll < Chance(s, m) ? hit : miss;
        return true;
    }

    internal static State WithAppraisal(State s) =>
        s with { Cp = s.Cp - 1, Appraisal = s.Condition == Primed ? 7 : 5, Combo = None };

    private static Move Rules(RecipeStats r, State s)
    {
        bool sturdy = s.Condition is Sturdy or Robust;
        bool favorable = sturdy || s.Condition == Centered;
        int left = r.Goal - s.P;
        if (s.Step == 1) return Reflect;
        if (s.Cp < 105 || s.GS > 0 || s.Q >= r.Target - 21 * r.BaseQ) return None;
        if (s.Condition == Pliant && s.D <= 35)
        {
            if (s.D + (s.Manip > 0 ? 5 : 0) <= 15) return FullMend;
            if (s.Manip == 0) return Manipulation;
            if (s.D <= 25) return Mend;
        }
        if (!s.Free && s.D <= (sturdy ? 5 : 10)) return None;
        if (left > (r.BaseP * 180 / 100) && (favorable || s.Condition == Malleable || s.Ven > 0 && s.Condition == Normal)) return Rapid;
        if (s.IQ < 10 && s.Expedience && favorable) return Daring;
        if (s.IQ < 10 && favorable && !s.Free) return sturdy && s.Inn > 0 && s.D > 10 ? Prep : Hasty;
        if (left > 10 * r.BaseP && s.Condition == Primed && s.Ven == 0 && s.Inn == 0) return Veneration;
        return None;
    }

    private static Condition Draw(double[] rates, double x)
    {
        for (int i = 0; i < rates.Length; i++) if ((x -= rates[i]) < 0) return (Condition)i;
        return Normal;
    }

    // Lightweight follow-up policy for paired random futures. Actual decisions
    // use the full Craft Pivot search again after observing each step.
    private Move Follow(RecipeStats r, State s, int waits)
    {
        int left = r.Goal - s.P;
        int reserve = left > (r.BaseP * 120 / 100) ? 7 : 0;
        bool good = s.Condition == Good;
        if (s.Q >= minimum) return left <= (r.BaseP * 120 / 100) ? Basic : left <= (r.BaseP * 180 / 100) ? Careful : Rapid;
        if (s.IQ > 0 && s.Q + (26 * r.BaseQ) >= minimum && good && s.Cp >= 24 + reserve &&
           Apply(r, s, Blessing, 0, out var spend, out _) && spend.Q >= minimum) return Blessing;
        var forced = Rules(r, s);
        if (forced != None) return forced;
        if (s.D <= 10 && !s.Free)
        {
            if (s.CanFree) return Perfection;
            if (good && s.Cp <= r.MaxCp - 20) return Tricks;
            if (s.Manip > 0 || (waits < 3 && s.Cp >= 140)) return Observe;
            if (s.Cp >= 112) return FullMend;
            return s.IQ == 10 ? Finesse : None;
        }
        if (left > (r.BaseP * 180 / 100) && (s.Cp <= 135 || s.IQ == 10 && s.Inn == 0 && s.GS == 0))
            return good && left > (4 * r.BaseP) ? Intensive : Rapid;
        if (s.IQ >= 8 && (s.Cp <= 112 + reserve || s.Q >= r.Target - (16 * r.BaseQ)))
        {
            if (s.GS == 0 && s.Cp >= 56 + reserve) return Strides;
            if (s.Inn == 0 && s.Cp >= 42 + reserve) return Innovation;
            if (!good && s.Inn >= 2 && s.GS >= 2 && s.Cp >= 31 + reserve) return Observe;
            return Blessing;
        }
        if (s.Cp < 18) return None;
        if (good) return s.IQ < 10 || s.Inn > 0 ? Precise : Tricks;
        if (s.CanFree && s.D <= 20 && s.Inn > 0) return Perfection;
        if (s.Free) return Prep;
        if (s.Inn == 0 && s.IQ >= 2) return Innovation;
        if (s.Condition == Primed && s.Manip == 0 && s.D <= 35 && s.Cp > 190) return Manipulation;
        if (s.Combo == Touch) return s.IQ < 8 ? Refined : Standard;
        if (s.Combo is Standard or Observe) return Advanced;
        if (s.D <= 15 && s.IQ == 10) return Finesse;
        if (s.D <= 20) return Prudent;
        return Touch;
    }

    private double Sim(RecipeStats r, State start, Move first, double[][] odds, ReadOnlySpan<double> rolls)
    {
        var s = start;
        int waits = 0;
        for (int i = 0; i < rolls.Length; i += 2)
        {
            var action = i == 0 ? first : Follow(r, s, waits);
            if (!Apply(r, s, action, rolls[i], out var n, out _)) break;
            if (n.P >= r.Goal && n.Q >= minimum) return 2.0 - i * .0001;
            if (n.P >= r.Goal) break;
            n.Condition = Draw(odds[(int)s.Condition], rolls[i + 1]);
            s = n;
            waits = action == Observe ? waits + 1 : 0;
        }
        return .8 * Math.Min(s.Q, minimum) / minimum + .2 * Math.Min(s.P, r.Goal) / r.Goal;
    }

    internal static bool Eligible(RecipeStats r, State s, int required) =>
        required > 0 && required >= 70 * r.BaseQ && required >= .9 * r.Target && r.Goal >= 20 * r.BaseP &&
        r.Level >= 98 && s.Charges == 0 && s.Steady == 0 && s.Miracles == 0 && !s.MiracleActive && !s.Heart;

    internal bool Allowed(RecipeStats r, State s, Move m)
    {
        if (!Eligible(r, s, minimum) || s.Q >= minimum) return false;
        if (m == FinalAppraisal)
            return s.Appraisal == 0 && Apply(r, s, Rapid, 0, out _, out var needed) && needed;
        return Risk(m) && Apply(r, s, m, 0, out var hit, out var requiresBuff) && !requiresBuff &&
            Completion.Allowed(r, hit, minimum);
    }

    internal Plan? Improve(RecipeStats r, State s, Plan? safe, double[][] odds, CancellationToken token)
    {
        if (safe == null || safe.End.Q >= minimum || s.Q >= minimum || Specialist.CostsItem(safe.Moves[0])) return safe;
        var rule = Rules(r, s);
        var original = safe.Moves[0];
        if (rule == None || rule == original || !Apply(r, s, rule, 0, out var hit, out bool appraisal)) return safe;
        if (s.Step > 1)
        {
            // Use identical random rolls for each pair. Require a meaningful gain
            // over the rule and account for the uncertainty in 32 samples.
            var rng = new Random(unchecked(s.Step * 314159 + s.P * 31 + s.Q * 7 + s.Cp * 17 + s.D));
            Span<double> rolls = stackalloc double[120];
            double sum = 0, squares = 0;
            const int samples = 32;
            for (int j = 0; j < samples; j++)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < rolls.Length; i++) rolls[i] = rng.NextDouble();
                var diff = Sim(r, s, original, odds, rolls) - Sim(r, s, rule, odds, rolls);
                sum += diff; squares += diff * diff;
            }
            double mean = sum / samples;
            if (mean > .002 && mean > 2.5 * Math.Sqrt(Math.Max(0, squares - sum * mean) / ((samples - 1) * samples))) return safe;
        }
        if (appraisal) return new([FinalAppraisal], WithAppraisal(s), Recheck: true);
        return new([rule], hit, Recheck: true);
    }
}
