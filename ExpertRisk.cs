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

    // Include the cheapest reliable synthesis and its durability cost in the
    // budget. The last synthesis can use the final point of durability.
    internal static (Move Move, int Cp) FinishCost(RecipeStats r, State s)
    {
        int left = r.Goal - s.P;
        if (left <= r.BaseP * 120 / 100) return (Basic, 0);
        if (left <= r.BaseP * 180 / 100) return (Careful, 7);
        if (left <= r.BaseP * 360 / 100 && (s.D >= 20 || s.Free)) return (Groundwork, 18);
        return (None, 0);
    }

    // Rollouts track the items and uses left after each hypothetical activation.
    // In game every recommendation is checked against the live action status.
    internal static bool Activate(State s, Move m, out State n)
    {
        n = s;
        var a = s.Special;
        if (!a.Can(m) || m == QuickInnovation && s.Inn > 0 || m == HeartAndSoul && s.Heart) return false;
        n.Combo = None;
        n.Special = a with
        {
            Stock = a.Stock - 1,
            Observations = a.Observations - (m == CarefulObservation ? 1 : 0),
            Heart = a.Heart && m != HeartAndSoul,
            Quick = a.Quick && m != QuickInnovation
        };
        if (m == HeartAndSoul) n.Heart = true;
        if (m == QuickInnovation) n.Inn = s.Condition == Primed ? 3 : 1;
        return true;
    }

    // This policy is only used inside a sample. The live solver compares
    // alternatives again after every action, including same-step buffs.
    private Move Follow(RecipeStats r, State s, int waits)
    {
        var (finish, reserve) = FinishCost(r, s);
        bool good = s.Condition is Good or Excellent;
        int left = r.Goal - s.P;
        int cost = s.Free ? 0 : s.Condition is Sturdy or Robust ? 5 : 10;
        if (s.Waste > 0) cost = (cost + 1) / 2;
        bool canTouch = s.D > cost;
        bool heart = s.Special.Can(HeartAndSoul);
        bool quick = s.Special.Can(QuickInnovation);
        bool reroll = s.Special.Can(CarefulObservation);
        if (s.Q >= minimum)
        {
            if (finish != None && s.Cp >= reserve) return finish;
            if ((good || s.Heart) && s.Cp >= 6) return Intensive;
            if (heart && s.Cp >= 6 && left <= r.BaseP * 4) return HeartAndSoul;
            return Rapid;
        }
        if (s.Heart && !good && s.Cp <= r.MaxCp - 20 && s.GS == 0) return Tricks;
        if (s.IQ >= 7 && finish != None)
        {
            int cp = s.Cp - reserve;
            int buffCost = (s.GS > 0 ? 0 : 32) + (s.Inn > 0 || quick ? 0 : 18);
            if (cp <= 130 || s.Q + 27 * r.BaseQ >= minimum)
            {
                if (canTouch && cp >= 24 && Apply(r, s, Blessing, 0, out var spent, out _) && spent.Q >= minimum)
                    return Blessing;
                if (good && canTouch && s.Inn == 0 && quick && cp >= 24 &&
                    Apply(r, s with { Inn = 1 }, Blessing, 0, out var boosted, out _) && boosted.Q >= minimum)
                    return QuickInnovation;
                if (cp < 24 + buffCost && !good && heart && s.GS == 0) return HeartAndSoul;
                if (!canTouch && s.CanFree) return Perfection;
                if (!canTouch && s.Manip == 0 && !good && reroll && s.D > 5 && cp >= 24) return CarefulObservation;
                if (canTouch && (cp < 24 + buffCost + 25 || s.D <= cost + 10 && !s.CanFree && s.Manip == 0 ||
                    s.GS > 0 || s.Q + 15 * r.BaseQ >= minimum))
                {
                    if (s.GS == 0 && cp >= 56) return Strides;
                    if (s.Inn == 0 && quick && cp < 60) return QuickInnovation;
                    if (s.Inn == 0 && cp >= 42) return Innovation;
                    if (s.Inn == 0 && quick) return QuickInnovation;
                    if (!good && s.GS > 1 && s.Inn > 1 && cp >= 31 && waits < 4) return Observe;
                    if (!good && reroll && cp >= 24) return CarefulObservation;
                    if (cp >= 24) return Blessing;
                }
                if (s.GS == 0 && s.IQ == 10 && cp >= 56 + buffCost && s.D <= cost + 10 && !s.CanFree) return Finesse;
            }
        }
        var forced = Rules(r, s);
        if (forced != None) return forced;
        if (!canTouch)
        {
            if (good && s.Cp <= r.MaxCp - 20) return Tricks;
            if (s.Manip > 0 || waits < 4 && s.Cp >= 135) return Observe;
            if (s.CanFree) return Perfection;
            if (s.Cp >= 112) return FullMend;
            if (s.Cp >= 88) return Mend;
            if (heart) return HeartAndSoul;
            return s.IQ == 10 ? Finesse : None;
        }
        if (left > r.BaseP * 180 / 100 && (s.Cp <= 135 || s.IQ == 10 && s.Inn == 0 && s.GS == 0))
            return good && left > 4 * r.BaseP ? Intensive : Rapid;
        if (good) return s.Cp >= 18 && (s.IQ < 10 || s.Inn > 0) ? Precise : Tricks;
        if (s.Cp < 18) return heart ? HeartAndSoul : None;
        if (s.CanFree && s.D <= 20 && s.Inn > 0) return Perfection;
        if (s.Free) return Prep;
        if (s.Condition == Primed && s.Manip == 0 && s.D <= 35 && s.Cp > 190) return Manipulation;
        if (s.Inn == 0 && s.IQ >= 2) return Innovation;
        if (s.Combo == Touch) return s.IQ < 8 ? Refined : Standard;
        if (s.Combo is Standard or Observe) return Advanced;
        if (s.D <= 15 && s.IQ == 10) return Finesse;
        if (s.D <= 20) return Prudent;
        return Touch;
    }

    private readonly record struct Result(bool Pass, bool Cap, int Items, int Actions, int Quality);
    private Result Sim(RecipeStats r, State start, Move first, double[][] odds, double[][] rerolls,
        ReadOnlySpan<double> rolls, int waits)
    {
        State s = start;
        int count = 0, step = 0, changes = 0;
        while (step < 60 && count < 68)
        {
            var action = count == 0 ? first : Follow(r, s, waits);
            if (action == None) break;
            count++;
            if (Specialist.CostsItem(action))
            {
                if (!Activate(s, action, out var paid)) break;
                if (action == CarefulObservation)
                    paid.Condition = Draw(rerolls[(int)s.Condition], rolls[120 + changes++]);
                s = paid;
                continue;
            }
            if (!Apply(r, s, action, rolls[2 * step], out var n, out var appraisal)) break;
            if (appraisal) count++;
            n.Condition = Draw(odds[(int)s.Condition], rolls[2 * step + 1]);
            s = n;
            if (s.P >= r.Goal) break;
            step++;
            waits = action == Observe ? waits + 1 : 0;
        }
        bool pass = s.P >= r.Goal && s.Q >= minimum;
        return new(pass, pass && s.Q >= r.Target, start.Special.Stock - s.Special.Stock, count, Math.Min(minimum, s.Q));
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

    private struct Candidate(Move move)
    {
        public readonly Move Move = move;
        public int Wins, Caps, Items, Length, Quality;
        public UInt128 Passing;

        public void Add(Result result, int sample)
        {
            if (result.Pass) { Wins++; Passing |= (UInt128)1 << sample; }
            if (result.Cap) Caps++;
            Items += result.Items;
            Length += result.Actions;
            Quality += result.Quality;
        }

        // Failed samples use quality only as a last-resort direction when
        // the search cannot demonstrate any route to the required minimum.
        public readonly bool Better(Candidate other)
        {
            if (Wins != other.Wins) return Wins > other.Wins;
            if (Caps != other.Caps) return Caps > other.Caps;
            if (Wins == 0 && Quality != other.Quality) return Quality > other.Quality;
            if (Items != other.Items) return Items < other.Items;
            return Length < other.Length;
        }
    }

    private bool WorthTrying(RecipeStats r, State s, Move m, int waits)
    {
        if (Specialist.CostsItem(m))
            return s.Special.Can(m) && m switch
            {
                QuickInnovation => s.Inn == 0 && (s.IQ >= 5 || s.Condition is Primed or Good),
                HeartAndSoul => !s.Heart && s.Condition is not (Good or Excellent) && s.Cp <= r.MaxCp - 20,
                CarefulObservation => s.Condition is not (Good or Excellent or GoodOmen) && s.IQ >= 7,
                _ => false
            };
        if (m switch
        {
            Observe => waits >= 4,
            Blessing => s.IQ < 7,
            Basic or Careful or Groundwork or PrudentSynth or Rapid or Veneration => r.Goal - s.P <= r.BaseP * 120 / 100,
            Mend or FullMend => s.D > r.Durability - 20,
            Manipulation => s.D >= r.Durability || s.Manip > 1,
            Waste or WasteII => s.Waste > 0 || s.Cp < 140,
            Standard => s.Combo != Touch,
            Advanced => s.Combo is not (Standard or Observe),
            Refined => s.Combo != Touch,
            Hasty => s.Condition is not (Centered or Sturdy or Robust) && s.Cp >= 100,
            Tricks => s.Cp > r.MaxCp - 20,
            Steady or Miracle or Eye or Reflect or Muscle or FinalAppraisal => true,
            _ => false
        }) return false;
        return Apply(r, s, m, 0, out var n, out _) && Completion.Allowed(r, n, minimum);
    }

    internal Plan? Improve(RecipeStats r, State s, Plan? safe, double[][] odds, double[][] rerolls, int waits, CancellationToken token)
    {
        if (safe?.End.Q >= minimum || s.Q >= minimum || s.Step >= 95) return safe;
        var original = safe?.Moves[0] ?? None;
        var rule = Rules(r, s);
        if (s.Step == 1)
            return Apply(r, s, Reflect, 0, out var open, out _) ? new([Reflect], open, Recheck: true) : safe;

        // Always carry the incumbent into the final comparison. Use the same
        // action, condition and reroll streams even if a branch spends an item.
        var anchor = safe != null && rule != None && !Specialist.CostsItem(original) && WorthTrying(r, s, rule, waits) ? rule : original;
        Span<Candidate> pool = stackalloc Candidate[Solver.Skills.Length + 1];
        pool[0] = new(anchor);
        int size = 1;
        foreach (var skill in Solver.Skills)
        {
            if (skill.Id != anchor && (skill.Id == original || WorthTrying(r, s, skill.Id, waits)))
                pool[size++] = new(skill.Id);
        }
        bool close = s.Cp <= 155 || s.Q >= minimum - 26 * r.BaseQ;
        int samples = close ? 128 : 64;
        var rng = new Random(unchecked(s.Step * 314159 + s.P * 31 + s.Q * 7 + s.Cp * 17 + s.D));
        Span<double> rolls = stackalloc double[123];
        for (int j = 0; j < samples; j++)
        {
            token.ThrowIfCancellationRequested();
            if (j == 8)
            {
                int used = size;
                size = Math.Min(size, 5);
                for (int k = 1; k < size; k++)
                {
                    int best = k;
                    for (int i = k + 1; i < used; i++)
                        if (pool[i].Better(pool[best])) best = i;
                    var tmp = pool[k]; pool[k] = pool[best]; pool[best] = tmp;
                }
            }
            for (int i = 0; i < rolls.Length; i++) rolls[i] = rng.NextDouble();
            for (int k = 0; k < size; k++)
                pool[k].Add(Sim(r, s, pool[k].Move, odds, rerolls, rolls, waits), j);
        }
        var winner = pool[0];
        for (int k = 1; k < size; k++)
        {
            var c = pool[k];
            if (!c.Better(winner) || c.Wins == 0) continue;
            // Do not chase sampling noise while a craft is still far from its
            // finish. Count only paired trials whose success changed.
            int changed = (int)UInt128.PopCount(c.Passing ^ pool[0].Passing);
            if (changed > 0 && c.Wins - pool[0].Wins < (close ? 1.25 : 2.35) * Math.Sqrt(changed)) continue;
            winner = c;
        }
        var pick = winner.Move;
        if (pick == original || winner.Wins == 0 && safe == null) return safe;
        if (Specialist.CostsItem(pick))
            return Activate(s, pick, out var paid) ? new([pick], paid, Recheck: true) : safe;
        if (!Apply(r, s, pick, 0, out var hit, out bool appraisal)) return safe;
        if (appraisal) return new([FinalAppraisal], WithAppraisal(s), Recheck: true);
        return new([pick], hit, Recheck: true);
    }
}
