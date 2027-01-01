using static CraftPivot.Move;
using static CraftPivot.Condition;
namespace CraftPivot;

readonly struct ExpertRisk(int minimum)
{
    internal static bool Risk(Move m) => m is Rapid or Hasty or Daring;
    internal static double Chance(State s, Move m) => !Risk(m) || s.Steady > 0 ? 1 :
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

    // Each policy proposes a first action and supplies follow-up decisions in
    // the same share of every candidate's paired trials.
    internal const int Classic = -1;
    private enum Strategy { Progress, Stacks, Durability, Conditions, SaveSpecialist, Classic }

    private static Move Propose(RecipeStats r, State s, Strategy policy, int waits, bool canDiscount)
    {
        if (s.Cp < 115 || s.GS != 0 || s.Q >= r.Target - 22 * r.BaseQ) return None;
        bool sturdy = s.Condition is Sturdy or Robust;
        bool good = s.Condition is Good or Excellent;
        bool touch = s.Free || s.D > (sturdy ? 5 : 10);
        bool progress = r.Goal - s.P > r.BaseP * 180 / 100;
        if (s.Condition == Pliant && s.D <= 30) return Rules(r, s);
        switch (policy)
        {
            case Strategy.Progress when progress && touch:
                if (good && r.Goal - s.P > 4 * r.BaseP) return Intensive;
                if (s.Ven == 0 && r.Goal - s.P > 10 * r.BaseP && s.Condition is Normal or Primed) return Veneration;
                if (!good && !s.Free && (s.Ven > 0 || s.Condition is Malleable or Centered || sturdy)) return Rapid;
                break;
            case Strategy.Stacks when s.IQ < 10 && touch:
                if (good) return Precise;
                if (s.Combo == Touch && s.IQ <= 8) return Refined;
                if (s.Condition == Centered) return s.Expedience ? Daring : Hasty;
                if (sturdy && s.D > 10 && s.Inn > 0) return Prep;
                if (s.IQ < 7 && s.D > 20 && s.Condition == Normal) return Touch;
                break;
            case Strategy.Durability:
                if (s.Condition == Primed && s.D <= 35 && s.Manip == 0 && s.Cp > 190) return Manipulation;
                if (canDiscount && s.D <= 15 && s.Manip == 0 && s.Condition == Normal && waits < 3 && s.Cp > 145) return Observe;
                if (s.D <= 20 && s.IQ == 10 && s.Inn > 0) return Finesse;
                if (s.D <= 20 && s.Waste == 0 && s.D > 5 && !good && s.Inn > 0) return Prudent;
                break;
            case Strategy.Conditions:
                if (s.Condition == Primed && s.Inn == 0) return Innovation;
                if (good && s.IQ >= 8 && s.Inn == 0 && s.Cp <= r.MaxCp - 20) return Tricks;
                if (good && touch) return Precise;
                if (sturdy && touch && s.Inn > 0 && s.D > 10) return Prep;
                if (progress && touch && s.Condition is Malleable or Centered) return Rapid;
                break;
            case Strategy.SaveSpecialist:
                if (good && s.Cp <= r.MaxCp - 20 && s.Inn == 0) return Tricks;
                if (s.Inn == 0 && s.IQ >= 5 && s.D > 15 && !good) return Innovation;
                if (s.Combo is Standard or Observe && touch) return Advanced;
                break;
        }
        return None;
    }

    private static bool ValuableRoll(RecipeStats r, State s, double[] rates, int minimum)
    {
        if (!s.Special.Can(CarefulObservation) || s.Condition is Good or Excellent or GoodOmen) return false;
        int gap = minimum - s.Q;
        // A Good Blessing is worth a reroll only if it can change the outcome.
        if (s.IQ >= 7 && s.Cp >= 24 && gap <= 27 * r.BaseQ && rates[(int)Good] + rates[(int)Excellent] > 0)
        {
            var ready = s with { Condition = Good };
            if (ready.Inn == 0 && s.Special.Can(QuickInnovation)) ready.Inn = 1;
            if (Solver.Advance(r, ready, Solver.Skills[(int)Blessing - 1], out var n) && n.Q >= minimum) return true;
        }
        if (s.D <= 10 && !s.Free && s.Condition is not (Sturdy or Robust) &&
            rates[(int)Sturdy] + rates[(int)Robust] > 0 && s.D > 5) return true;
        return s.Condition != Pliant && rates[(int)Pliant] > 0 &&
            (s.D <= 20 && s.Manip == 0 && s.Cp is >= 44 and < 112 || s.Cp is >= 12 and < 24 && gap <= 15 * r.BaseQ);
    }

    // This policy is only used inside a sample. The live solver compares
    // alternatives again after every action, including same-step buffs.
    private Move Follow(RecipeStats r, State s, int waits, Strategy policy, double[] chances, bool canDiscount)
    {
        var (finish, reserve) = FinishCost(r, s);
        bool good = s.Condition is Good or Excellent;
        int left = r.Goal - s.P;
        int cost = s.Free ? 0 : s.Condition is Sturdy or Robust ? 5 : 10;
        if (s.Waste > 0) cost = (cost + 1) / 2;
        bool canTouch = s.D > cost;
        bool heart = s.Special.Can(HeartAndSoul);
        bool quick = s.Special.Can(QuickInnovation);
        bool reroll = policy == Strategy.Classic ? s.Special.Can(CarefulObservation) : s.Cp <= 155 && ValuableRoll(r, s, chances, minimum);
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
        var proposal = policy == Strategy.Classic ? None : Propose(r, s, policy, waits, canDiscount);
        if (proposal != None) return proposal;
        var forced = Rules(r, s);
        if (forced != None) return forced;
        if (!canTouch)
        {
            if (good && s.Cp <= r.MaxCp - 20) return Tricks;
            if (s.Manip > 0 || canDiscount && waits < 4 && s.Cp >= 135) return Observe;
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
    // Each nominee has at most two distinct first transitions across all policies.
    private struct Transition
    {
        internal State Next;
        internal bool Ready, Valid, Appraisal;
    }

    private Result Sim(RecipeStats r, State start, Move first, double[][] odds, double[][] rerolls,
        ReadOnlySpan<double> rolls, int waits, Strategy policy, Span<Transition> openings,
        ConditionSampler[]? normal, ConditionSampler[]? extra)
    {
        State s = start;
        int count = 0, step = 0, changes = 0;
        while (step < 60 && count < 68)
        {
            var action = count == 0 ? first : Follow(r, s, waits, policy, rerolls[(int)s.Condition], odds[(int)Normal][(int)Pliant] > 0);
            if (action == None) break;
            count++;
            if (Specialist.CostsItem(action))
            {
                if (!Activate(s, action, out var paid)) break;
                if (action == CarefulObservation)
                {
                    double roll = rolls[120 + changes++];
                    paid.Condition = extra?[(int)s.Condition].Draw(roll) ?? Draw(rerolls[(int)s.Condition], roll);
                }
                s = paid;
                continue;
            }
            State n;
            bool appraisal;
            if (count == 1)
            {
                ref var opening = ref openings[(int)first * 2 + (rolls[0] < Chance(s, first) ? 0 : 1)];
                if (!opening.Ready)
                {
                    opening.Valid = Apply(r, s, action, rolls[0], out opening.Next, out opening.Appraisal);
                    opening.Ready = true;
                }
                if (!opening.Valid) break;
                n = opening.Next;
                appraisal = opening.Appraisal;
            }
            else if (!Apply(r, s, action, rolls[2 * step], out n, out appraisal)) break;
            if (appraisal) count++;
            n.Condition = normal?[(int)s.Condition].Draw(rolls[2 * step + 1]) ?? Draw(odds[(int)s.Condition], rolls[2 * step + 1]);
            s = n;
            if (s.P >= r.Goal) break;
            step++;
            waits = action == Observe ? waits + 1 : 0;
        }
        bool pass = s.P >= r.Goal && s.Q >= minimum;
        return new(pass, pass && s.Q >= r.Target, start.Special.Stock - s.Special.Stock, count, Math.Min(minimum, s.Q));
    }

    // A small progress requirement can still leave a long mandatory quality phase.
    internal static bool QualityHeavy(RecipeStats r, int required) =>
        r.Goal <= 6 * r.BaseP && required >= 80 * r.BaseQ && r.Durability >= 60;

    internal static bool Collectable(RecipeStats r, int required) =>
        required == 0 && r.Target > 0 && Demanding(r, r.Target) &&
        // Shorter progress bars can use a direct rotation without speculative repair loops.
        // Medium durability and moderate progress leave room for a direct finish.
        (r.Goal >= 24 * r.BaseP || r.Target >= 80 * r.BaseQ || r.Durability <= 40 ||
         (r.Durability >= 50 || r.MaxCp < 750) && (r.Goal >= 23 * r.BaseP || r.Target >= 77 * r.BaseQ));

    internal static int Objective(RecipeStats r, int required) => Collectable(r, required) ? r.Target : required;

    internal static bool Demanding(RecipeStats r, int required, State s = default) =>
        required > 0 && required >= .9 * r.Target &&
        (LimitedDurability(r, s) && required >= 54 * r.BaseQ && r.Goal >= 19 * r.BaseP ||
         required >= 66 * r.BaseQ && r.Goal >= 20 * r.BaseP || QualityHeavy(r, required)) &&
        r.Level >= 98 && r.BaseP > 0 && r.BaseQ > 0;

    // A short durability bar makes repeated repairs expensive when no duty aid is usable.
    internal static bool LimitedDurability(RecipeStats r, State s) =>
        r.Durability <= 40 && !s.DutyUsed && s.Charges == 0 && s.Steady == 0 && s.Miracles == 0 && !s.MiracleActive;

    // The rollout model has no timed duty actions. Use it after the last effect ends.
    internal static bool Eligible(RecipeStats r, State s, int required) =>
        Demanding(r, Objective(r, required), s) && s.Charges == 0 && s.Steady == 0 && s.Miracles == 0 && !s.MiracleActive && !s.Heart;

    internal bool Allowed(RecipeStats r, State s, Move m, bool evaluated = false)
    {
        if (evaluated && s.Steady == 0)
        {
            if (m == FinalAppraisal) return s.Cp >= 1 && s.Appraisal == 0 && Solver.Unlocked(m, r.Level);
            return Risk(m) && Apply(r, s, m, 0, out var success, out var needsBuff) && !needsBuff
                && Completion.Allowed(r, success, minimum);
        }
        if (r.HqCap > 0 && minimum == 0 && m is Hasty or Daring)
            return s.D > 10 && s.Steady == 0 && s.Q < r.Target && s.GS == 0 &&
                Apply(r, s, m, 1, out var miss, out _) && miss.D > 0;
        // Timed setup actions are rechecked individually rather than rolled out.
        if (!Demanding(r, minimum, s) || s.Heart || s.Steady > 0 || s.Q >= minimum) return false;
        if (m == FinalAppraisal)
            return s.Appraisal == 0 && Apply(r, s, Rapid, 0, out _, out var needed) && needed;
        return Risk(m) && Apply(r, s, m, 0, out var hit, out var requiresBuff) && !requiresBuff &&
            Completion.Allowed(r, hit, minimum);
    }

    private struct Candidate(Move move)
    {
        public readonly Move Move = move;
        public int Wins, Caps, Items, Length, Quality;
        private UInt128 a, b, c, d;
        public readonly int Changes(Candidate other) => (int)(UInt128.PopCount(a ^ other.a) + UInt128.PopCount(b ^ other.b) + UInt128.PopCount(c ^ other.c) + UInt128.PopCount(d ^ other.d));

        public void Add(Result result, int sample)
        {
            if (result.Pass) { Wins++; var bit = (UInt128)1 << (sample % 128); switch (sample / 128) { case 0: a |= bit; break; case 1: b |= bit; break; case 2: c |= bit; break; default: d |= bit; break; } }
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

    internal Plan? Improve(RecipeStats r, State s, Plan? safe, double[][] odds, double[][] rerolls, int waits, CancellationToken token, int tuning = 0)
    {
        if (safe?.End.Q >= minimum || s.Q >= minimum || s.Step >= 95) return safe;
        var original = safe?.Moves[0] ?? None;
        if (s.Step == 1)
            return Apply(r, s, Reflect, 0, out var open, out _) ? new([Reflect], open, Recheck: true) : safe;

        // The rollout pool depends on the incumbent move, not its later suffix.
        // Reapply the cached choice against this attempt's actual fallback plan.
        var memo = SolverCache.Current?.ExpertPicks;
        var key = (r, s, minimum, waits, original, tuning, odds, rerolls);
        if (memo == null || !memo.Claim(key, token, out var choice))
        {
            try { choice = Evaluate(r, s, original, odds, rerolls, waits, token, tuning); }
            catch { memo?.Abort(key); throw; }
            memo?.Store(key, choice);
        }
        if (choice == None) return safe;
        if (choice == null)
            return Solver.Forecast(r, s, token) is { Moves.Length: > 1 } backup ? backup : null;
        return Select(r, s, safe, choice.Value);
    }

    private Move? Evaluate(RecipeStats r, State s, Move original, double[][] odds, double[][] rerolls,
        int waits, CancellationToken token, int tuning)
    {
        var rule = Rules(r, s);
        bool expanded = tuning != Classic;
        bool close = s.Cp <= (expanded ? 150 : 155) || s.Q >= minimum - 26 * r.BaseQ;
        var ending = expanded && close && s.IQ >= 7 && s.Q >= minimum - 34 * r.BaseQ
            ? new ExpertClose(r, minimum, odds, rerolls, token).Find(s, waits) : default;
        if (ending.Pass >= 1 - 1e-9)
            return ending.Move;

        // Three offline-tunable profiles adjust evidence thresholds and the
        // value of holding a paid reroll for a more useful condition.
        var (early, late, hold) = tuning switch
        {
            Classic => (2.35, 1.25, 0.0),
            1 => (1.45, 0.85, 0.015),
            2 => (2.65, 1.55, 0.045),
            _ => (2.05, 1.10, 0.025)
        };
        bool valuable = !expanded || ValuableRoll(r, s, rerolls[(int)s.Condition], minimum);
        var anchor = original != None && rule != None && !Specialist.CostsItem(original) && WorthTrying(r, s, rule, waits) ? rule : original;
        if (anchor == CarefulObservation && !valuable && ending.Move != CarefulObservation)
            anchor = ending.Move != None ? ending.Move : rule != None && WorthTrying(r, s, rule, waits) ? rule : None;
        Span<Candidate> pool = stackalloc Candidate[Solver.Skills.Length + 1];
        pool[0] = new(anchor);
        int size = 1;
        Span<Move> proposals = stackalloc Move[5];
        for (int i = 0; i < proposals.Length; i++) proposals[i] = expanded ? Propose(r, s, (Strategy)i, waits, odds[(int)Normal][(int)Pliant] > 0) : None;
        foreach (var skill in Solver.Skills)
        {
            var m = skill.Id;
            if (m == anchor) continue;
            if (m == CarefulObservation && !valuable && ending.Move != m) continue;
            if (m == original || expanded && (m == ending.Move || m == CarefulObservation && valuable) || WorthTrying(r, s, m, waits))
                pool[size++] = new(m);
        }

        // Every nominee sees 24 shared trials. Keep the incumbent, closing
        // plan and strongest policy nominees, then fill the remaining slots.
        int samples = expanded ? (close ? 512 : 128) : (close ? 128 : 64);
        var rng = new Random(unchecked(s.Step * 314159 + s.P * 31 + s.Q * 7 + s.Cp * 17 + s.D));
        Span<double> rolls = stackalloc double[123];
        Span<Transition> openings = stackalloc Transition[2 * (Solver.Skills.Length + 1)];
        openings.Clear();
        var normal = SolverCache.Current?.Table(odds);
        var extra = SolverCache.Current?.Table(rerolls);
        for (int j = 0; j < samples; j++)
        {
            token.ThrowIfCancellationRequested();
            if (j == (expanded ? 24 : 8))
            {
                int used = size;
                size = Math.Min(size, expanded ? 8 : 5);
                for (int k = 1; k < size; k++)
                {
                    int best = k;
                    for (int i = k + 1; i < used; i++)
                    {
                        bool force = pool[i].Move == ending.Move && ending.Pass > 0;
                        bool protect = pool[best].Move == ending.Move && ending.Pass > 0;
                        if (force || !protect && (pool[i].Better(pool[best]) ||
                            pool[i].Wins == pool[best].Wins && proposals.IndexOf(pool[i].Move) >= 0 && proposals.IndexOf(pool[best].Move) < 0)) best = i;
                    }
                    var tmp = pool[k]; pool[k] = pool[best]; pool[best] = tmp;
                }
            }
            for (int i = 0; i < rolls.Length; i++) rolls[i] = rng.NextDouble();
            var policy = expanded ? (Strategy)(j % 5) : Strategy.Classic;
            for (int k = 0; k < size; k++)
                pool[k].Add(Sim(r, s, pool[k].Move, odds, rerolls, rolls, waits, policy, openings, normal, extra), j);
        }
        var winner = pool[0];
        for (int k = 1; k < size; k++)
        {
            var c = pool[k];
            if (!c.Better(winner) || c.Wins == 0) continue;
            int changed = c.Changes(pool[0]);
            double gain = c.Wins - pool[0].Wins;
            if (changed > 0 && gain < (close ? late : early) * Math.Sqrt(changed)) continue;
            if (c.Move == CarefulObservation && ending.Move != c.Move && gain < hold * samples) continue;
            winner = c;
        }
        // The enumerated window can outperform the simplified rollout policy.
        var pick = ending.Pass > 0 && ending.Pass >= winner.Wins / (double)samples ? ending.Move : winner.Move;
        return pick == None && original == CarefulObservation && !valuable ? null : pick;
    }

    private Plan? Select(RecipeStats r, State s, Plan? safe, Move pick)
    {
        if (pick == safe?.Moves[0]) return safe;
        if (Specialist.CostsItem(pick))
            return Activate(s, pick, out var paid) ? new([pick], paid, Recheck: true) : safe;
        if (!Apply(r, s, pick, 0, out var hit, out bool appraisal)) return safe;
        if (appraisal) return new([FinalAppraisal], WithAppraisal(s), Recheck: true);
        return new([pick], hit, Recheck: true);
    }
}
