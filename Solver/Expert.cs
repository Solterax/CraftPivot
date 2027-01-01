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

        // Below the cost of a Prudent Touch, waiting for a repair discount
        // cannot help on sets such as Oizys Essentials. Keep an active
        // Manipulation ticking, and let the finishing search keep known wins.
        // Robust and Good Omen force a useful next step even when Pliant is impossible.
        bool usefulWait = odds[(int)Pliant] > 0 || s.Condition is Robust or GoodOmen;
        if (!usefulWait && s.D <= 5 && s.Manip == 0 && !s.Free && s.Waste == 0 &&
            s.Condition is not (Good or Excellent or Pliant or Sturdy) &&
            r.Durability - s.D >= 20)
        {
            var repair = r.Durability - s.D <= 35 || r.Level < Solver.Skills[(int)FullMend - 1].Level
                ? Mend : FullMend;
            if (Solver.Advance(r, s, Solver.Skills[(int)repair - 1], out _)) return repair;
        }

        double best = double.NegativeInfinity;
        Move pick = None;
        foreach (var m in Setup)
        {
            token.ThrowIfCancellationRequested();
            if (m == Observe && (waits >= 4 || !usefulWait && s.D <= 10 && s.Manip == 0 && !s.Free)) continue;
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

    // Use base progress and quality to judge the remaining work across jobs.
    // None hands the current decision back to the full planner.
    private static Move DemandingSetup(RecipeStats r, State s, int minimum, double[] odds, int waits, bool allowWaiting)
    {
        // On long unaided crafts, allow more time to find discounted repairs.
        // Robust forces Sturdy, so keep the setup policy but never wait for Pliant on that step.
        bool longCraft = !s.DutyUsed && s.Charges == 0 && s.Miracles == 0 && !s.MiracleActive && s.Steady == 0 &&
            r.Durability >= 60 && minimum >= 80 * r.BaseQ && r.Goal >= 30 * r.BaseP &&
            (odds[(int)Pliant] >= .14 || s.Condition == Robust);
        if (s.Heart || s.GS > 0 || s.Step >= (longCraft ? 96 : 84) || s.Q >= minimum) return None;
        if (s.Step == 1) return Reflect;
        int left = r.Goal - s.P;
        bool qualityHeavy = ExpertRisk.QualityHeavy(r, minimum);
        bool progress = left > r.BaseP * 180 / 100;
        bool urgent = progress && (s.Cp <= 180 || minimum - s.Q < 25 * r.BaseQ);
        if (s.Cp < 86 || !urgent && (s.Cp < 148 || minimum - s.Q <= (qualityHeavy ? 27 : 23) * r.BaseQ)) return None;

        var c = s.Condition;
        bool sturdy = c is Sturdy or Robust;
        int cost = s.Free ? 0 : sturdy ? 5 : 10;
        if (s.Waste > 0) cost = (cost + 1) / 2;
        bool canTouch = s.D > cost;
        bool boosted = s.Inn > 0;
        bool shortBar = ExpertRisk.LimitedDurability(r, s);
        // On a long duty-assisted craft, take a little more time to find a
        // repair discount. Recheck the CP reserve after each actual Observe.
        bool assisted = r.Durability >= 60 && s.DutyUsed && odds[(int)Pliant] >= .14;
        bool seekPliant = allowWaiting && waits < (longCraft ? 13 : qualityHeavy ? 15 : assisted ? 10 : 4) && odds[(int)Pliant] >= .10 && s.Cp > (assisted ? 125 : 155);

        // Set up three reliable Rapids with Veneration. If progress is close,
        // preserve the remaining Steady Hand steps for touches instead.
        if (s.Steady > 0 && canTouch)
        {
            if (progress && left > r.BaseP * 5 * (s.Ven > 0 ? 3 : 2) * (c == Malleable ? 3 : 2) / 4)
                return Rapid;
            return s.Expedience ? Daring : Hasty;
        }
        if (s.Charges > 0 && s.Steady == 0 && left > 10 * r.BaseP && s.D >= 35)
            return s.Ven == 0 ? Veneration : Steady;

        // Preserve Veneration during progress on tight, high-quality crafts
        // where there is no chance of a discounted repair.
        bool tight = shortBar && odds[(int)Pliant] == 0 && minimum >= 60 * r.BaseQ;
        if (tight && progress && canTouch && !s.Free && s.Ven == 0 && left > 6 * r.BaseP &&
            c is Normal or Primed && !boosted && s.Cp >= 215) return Veneration;

        // On a short bar, Primed Manipulation can restore more than a full repair.
        // Leave Centered and Sturdy for progress if a miss is still affordable.
        if (shortBar && s.D < 5 && s.Manip == 0 && !s.Free && s.Cp >= 88 && c != Good) return Mend;
        // Spend a Manipulation tick on guaranteed quality when a touch would drain the short bar.
        if (shortBar && r.Durability <= 30 && !progress && s.IQ == 10 && boosted &&
            s.Manip > 0 && s.D <= 15 && !s.Free && c == Normal) return Finesse;
        // For short unaided crafts without Pliant, avoid gambling when Careful
        // Synthesis can leave progress within one more synthesis.
        bool conserve = shortBar && odds[(int)Pliant] == 0 && c != GoodOmen;
        // Set up a free Preparatory Touch with time to build two stacks.
        if (tight && !progress && !s.Free && s.CanFree && s.IQ <= 8 && s.Inn >= 2 &&
            c is Normal or Malleable) return Perfection;
        if (conserve && canTouch && c is not (Good or Excellent))
        {
            if (progress && c != Malleable && left > r.BaseP * (s.Ven > 0 ? 2.7 : 1.8) &&
                left <= r.BaseP * (s.Ven > 0 ? 3.9 : 3.0)) return Careful;
            if (!progress && s.Combo == Observe && boosted && s.Cp > 160 && c != Centered)
                return Advanced;
        }
        if (shortBar && r.Manip && s.Cp >= 185)
        {
            if (c == Primed && s.Manip == 1 && s.D <= 20 && s.Cp >= 190) return Manipulation;
            if (s.Manip == 0 && s.D <= 25 && c is not (Good or Excellent) &&
                (c == Primed || c == Normal && s.Cp >= 215 && !s.Free || s.D <= 10 || s.D <= 15 && !sturdy && c != Centered)) return Manipulation;
        }

        if (longCraft && c == Primed && s.Inn <= 1 && s.IQ >= 5 && !progress && canTouch) return Innovation;
        if (c == Pliant)
        {
            if (longCraft && s.D <= 30 && s.Manip is 1 or 2) return s.D <= 15 ? FullMend : Mend;
            int room = r.Durability - s.D - (s.Manip > 0 ? 5 : 0);
            if (room >= 45) return FullMend;
            if (s.Manip == 0 && r.Manip && s.D <= r.Durability - 10) return Manipulation;
            if (room >= 30) return Mend;
            if (s.Manip == 1 && r.Manip && room >= 15) return Manipulation;
        }

        // On short bars without Pliant a touch also spends a share of the next repair.
        // Bank a full Tricks refund while progress and stack building still compete for CP.
        if (tight && c == Good && !boosted && !s.Free && s.IQ <= 6 && progress &&
            s.Cp <= r.MaxCp - 20 && minimum - s.Q > 45 * r.BaseQ &&
            (minimum - s.Q) * 10 / r.BaseQ + left * 5 / r.BaseP >
                s.Cp + 2 * s.D + 8 * s.Manip + (s.CanFree ? 32 : 0)) return Tricks;
        if (c is Good or Excellent)
            return canTouch && ((shortBar || qualityHeavy ? boosted || s.IQ <= 6 : boosted && s.IQ >= 8) || c == Excellent || s.Cp > r.MaxCp - 20) ? Precise : Tricks;

        if (!canTouch)
        {
            // Recover immediately while the remaining CP can still fund a finisher.
            if (qualityHeavy && s.Manip == 0 && seekPliant && c != GoodOmen) return Observe;
            if (qualityHeavy && s.Manip == 0 && !s.CanFree && s.Cp >= 205) return FullMend;
            if (s.Manip > 0)
            {
                if (shortBar && !boosted && !progress) return Innovation;
                if (shortBar && boosted && s.CanFree) return Perfection;
                if (waits < 4) return Observe;
                if (!boosted && s.D + 5 > cost) return Innovation;
                if (s.IQ == 10 && boosted && s.Cp >= 195) return Finesse;
            }
            if (s.CanFree && boosted && s.D >= 5) return Perfection;
            if (seekPliant) return Observe;
            if (s.Cp >= 200 && s.D <= 15) return shortBar ? Mend : FullMend;
            return None;
        }

        if (qualityHeavy)
        {
            if (c == GoodOmen && s.Inn > 1 && s.Cp > 180) return Observe;
            if (boosted && s.Combo != Observe && c is Normal or Primed or Malleable && !s.Free) return Observe;
            if (boosted && s.Combo == Observe) return Advanced;
            if (c == GoodOmen && s.Inn <= 1) return Innovation;
        }
        // Keep the last synthesis reliable when Careful puts a Basic within reach.
        if (assisted && progress && left <= r.BaseP * 3 && c != Malleable && !s.Free) return Careful;
        if (progress && left > 6 * r.BaseP && s.Ven == 0 && s.Cp > 160 && !s.Expedience &&
            (c is Primed or Pliant || s.Step == 2 || left > 12 * r.BaseP && c == Normal))
            return Veneration;
        if (s.Free) return boosted ? Prep : Innovation;
        // Taller bars can afford an Observe between Innovation touches.
        if (shortBar && r.Durability > 35 && !progress && boosted && s.Combo != Observe &&
            c is Normal or Malleable or Primed) return Observe;
        if (shortBar && progress && (c == Centered || sturdy || c == Malleable)) return Rapid;
        if (shortBar && !progress && !boosted && !s.Expedience) return Innovation;
        // On a short bar, turn a Manipulation tick into quality and preserve durability
        // for the finisher. Spend the final Innovation step before it expires.
        if (shortBar && r.Durability > 35 &&
            !progress && boosted && s.Cp > 160)
        {
            if (s.Combo == Observe && c != Centered) return Advanced;
            if (s.IQ == 10 && s.D <= 15 && s.Manip > 0 && c != Centered) return Finesse;
            if (s.Inn == 1 && s.Manip > 0 && !s.Expedience && c is Normal or Primed) return Prudent;
        }
        // Set up discounted Advanced Touch from an unproductive condition.
        if (conserve && !progress && boosted && s.Combo != Observe && waits < 3 &&
            s.Step < 72 && !s.Expedience && c is Normal or Primed or Malleable) return Observe;
        if (urgent && (c == Centered || sturdy || c == Malleable || !boosted)) return Rapid;
        if (progress && left > 10 * r.BaseP && s.Ven == 0 && !boosted && !sturdy && c != Centered && c != Malleable)
            return Veneration;
        if (progress && (c == Malleable || s.Ven > 0) && !s.Expedience) return Rapid;
        // Zero-CP touches still earn quality at ten stacks of Inner Quiet.
        if (s.Expedience && (boosted || sturdy || c == Centered)) return Daring;
        if (progress && (sturdy || c == Centered) && (!boosted || s.IQ >= 9 || left > r.BaseP * 15)) return Rapid;
        if (sturdy || c == Centered) return Hasty;

        if (assisted && boosted && s.Combo == Observe && s.Cp > 160) return Advanced;
        if (c == Primed && s.Manip == 0 && s.D <= 25 && r.Manip && s.Cp >= 230) return Manipulation;
        if (c == Primed && progress && left > 10 * r.BaseP && s.Ven == 0 && boosted && s.Inn < 3 && s.D >= 25) return Veneration;
        if (s.D <= (assisted ? 20 : 15) && s.Manip == 0 && seekPliant && !s.CanFree) return Observe;
        if (!boosted) return Innovation;
        if (s.CanFree && s.D <= 20 && s.Manip == 0 && s.Inn >= 2) return Perfection;
        if (shortBar && s.Combo == Observe && s.Cp >= 200) return Advanced;
        if (s.D >= (shortBar ? 15 : 20)) return Hasty;
        if (s.Combo is Standard or Observe) return Advanced;
        if (s.D <= 15 && s.Manip == 0) return s.IQ == 10 ? Finesse : Prudent;
        if (s.Combo == Touch) return s.IQ <= 8 ? Refined : Standard;
        if (c == Pliant || s.Inn == 1 || s.D <= 20 && s.Manip == 0) return Prudent;
        return Observe;
    }

    // Before committing Inner Quiet, spend surplus durability if even a
    // normal Innovation + Great Strides + Blessing would fall short.
    private static Move DemandingRecovery(RecipeStats r, State s, int minimum)
    {
        if (s.IQ != 10 || s.Heart || s.GS > 0 || s.Free || s.Step >= 92 || s.Cp > 155 ||
            minimum - s.Q <= 15 * r.BaseQ || r.Goal - s.P > r.BaseP * 180 / 100) return None;

        int cp = s.Cp - (r.Goal - s.P <= r.BaseP * 120 / 100 ? 0 : 7);
        int cost = s.Condition is Sturdy or Robust ? 5 : 10;
        if (s.Waste > 0) cost = (cost + 1) / 2;
        if (cp < 24 || s.D <= cost || s.D - cost + (s.Manip > 0 ? 5 : 0) <= (s.CanFree ? 0 : 10)) return None;
        if (s.Condition is Good or Excellent) return cp >= 74 && s.Inn > 0 ? Precise : Tricks;
        if (s.Inn == 0 && cp >= 74 && s.D >= 25 && !s.Expedience) return Innovation;
        if (s.Condition == Pliant && cp < 74) return None;
        return s.Expedience ? Daring : Hasty;
    }

    internal static Plan? PlanStep(RecipeStats r, State s, int minimum, double[] odds, double[] rerollOdds,
        Move[]? previous, int waits, CancellationToken token = default, bool resin = false, double[][]? transitions = null,
        double[][]? rerolls = null, int tuning = 0, int actionsLeft = int.MaxValue, int conditionMask = 15)
    {
        var plan = Decide(r, s, minimum, odds, rerollOdds, previous, waits, token, resin, transitions, rerolls, tuning, actionsLeft);
        // On optional objectives, compare the cost of the next touch with a real
        // legal progress route. Recompute after each action and condition change.
        if (minimum == 0 && plan is { Moves.Length: > 0, Recheck: true } && s.Q > 0 &&
            s.Cp <= 96 && s.D <= 20 && s.GS == 0 && s.Manip == 0 &&
            plan.Moves[0] is Hasty or Daring or Observe or Tricks or Innovation &&
            ExpertRisk.FinishCost(r, s).Move != None &&
            Completion.Immediate(r, s, 0) is { } finish)
        {
            if (actionsLeft <= 1 || finish.End.Q >= r.Target) return finish;
            var risk = new ExpertRisk(r.Target);
            var move = plan.Moves[0];
            if (risk.Apply(r, s, move, 1, out var miss, out var buff) && !buff &&
                Completion.Immediate(r, miss, 0) == null &&
                Solver.ProgressRoute(r, miss, 0, token) == null) return finish;
        }
        // Keep a short proven finish ahead of an unnecessary gamble.
        if (plan is { Moves.Length: > 0 } && s.Steady == 0 &&
            plan.Moves[0] is Hasty or Daring or Rapid && s.Q < r.Target &&
            r.Target - s.Q <= 47 * r.BaseQ && r.Goal - s.P <= 8 * r.BaseP)
            return SecureFinish(r, s, actionsLeft, conditionMask, token) ?? plan;
        return plan;
    }

    private static Plan? SecureFinish(RecipeStats r, State start, int left, int mask, CancellationToken token)
    {
        Span<Move> route = stackalloc Move[4];
        for (int length = 1; length <= Math.Min(left, 4); length++)
            if (Find(start, route[..length], out var end)) return new(route[..length].ToArray(), end);
        return null;

        bool Find(State s, Span<Move> path, out State end)
        {
            token.ThrowIfCancellationRequested();
            end = default;
            ReadOnlySpan<Move> finish = [Basic, Careful, Groundwork, PrudentSynth, Intensive, Delicate];
            ReadOnlySpan<Move> setup = [Strides, Blessing, Prudent, Precise, Prep, Advanced, Finesse,
                Touch, Standard, Refined, Innovation, Perfection, Tricks, Observe];
            foreach (var m in path.Length == 1 ? finish : setup)
            {
                // Avoid relying on the disputed standalone Standard discount.
                if (m == Advanced && s.Combo == Standard || m == Standard && s.Combo != Touch ||
                    m == Strides && s.GS > 0 || m == Innovation && s.Inn > 0) continue;
                if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n, true)) continue;
                path[0] = m;
                if (path.Length == 1)
                {
                    if (n.P < r.Goal || n.Q < r.Target) continue;
                    end = n;
                    return true;
                }
                if (n.D <= 0 || n.P >= r.Goal) continue;
                // Price unknown future touches at the lowest available multiplier.
                if (n.Condition == Normal && (mask & 8) != 0) n.Condition = Poor;
                if (Find(n, path[1..], out end)) return true;
            }
            return false;
        }
    }

    private static Plan? Decide(RecipeStats r, State s, int minimum, double[] odds, double[] rerollOdds,
        Move[]? previous, int waits, CancellationToken token, bool resin, double[][]? transitions,
        double[][]? rerolls, int tuning, int actionsLeft)
    {
        // Compare a complete short route with the condition-driven strategy.
        // On a tight clock spend the remaining turns on the mandatory floor first.
        bool optional = !resin && ExpertRisk.Collectable(r, minimum);
        bool timed = actionsLeft != int.MaxValue;
        int work = EstimateActions(r, s);
        bool tight = timed && actionsLeft <= work + 5;
        Plan? direct = null;
        if (tight || optional && (s.Step == 1 || previous is { Length: > 0 } || s.Q >= r.Target))
        {
            direct = Solver.Replay(r, s, previous);
            if (direct == null || direct.End.Q < r.Target || tight && direct.Moves.Length > actionsLeft)
                direct = Solver.Forecast(r, s, token) ?? direct;
            if (direct != null && direct.Moves.Length <= actionsLeft &&
                (direct.End.Q >= r.Target || optional && s.Miracles == 0 && s.Charges == 0 &&
                 direct.End.Q >= minimum && r.Target - direct.End.Q <= r.BaseQ / 2 &&
                 direct.Moves.Length <= work + 3))
                return direct;
            if (tight)
            {
                if (direct != null && direct.End.Q >= minimum && direct.Moves.Length <= actionsLeft)
                    return direct;
                var fast = Solver.ProgressRoute(r, s, minimum, token);
                if (fast != null && (fast.Moves.Length <= actionsLeft || direct == null ||
                    direct.End.Q < minimum || fast.Moves.Length < direct.Moves.Length)) return fast;
            }
        }
        if (!optional)
            return PlanCore(r, s, minimum, odds, rerollOdds, previous, waits, token, resin, transitions, rerolls, tuning, allowWaiting: !tight);

        // A capped quality bar is desirable, but never required to finish a collectable.
        // The live hotbar shows the same Advanced Touch discount after Standard and Observe.
        if (s.Combo == Standard && waits > 0) s.Combo = Observe;
        var plan = PlanCore(r, s, r.Target, odds, rerollOdds, previous, waits, token, false, transitions, rerolls, tuning, optional: true, allowWaiting: !tight);
        plan = CollectableFinish(r, s, plan, waits, token, transitions, rerolls, tuning);
        if (direct != null && (plan == null || plan.End.P >= r.Goal &&
            (direct.End.Q > plan.End.Q || direct.End.Q == plan.End.Q && direct.Moves.Length < plan.Moves.Length)))
            return direct;
        // When an optional gamble could strand the craft, prefer a route that pays
        // for synthesis after either outcome. Never spend the last durability on a miss.
        if (plan is { Moves.Length: > 0 } && KeepsFinish(r, s, plan.Moves[0], token)) return plan;
        return Completion.Ensure(r, s, Solver.Forecast(r, s, token), minimum, token);
    }

    // Estimate touches, synthesis actions and setup from the remaining work.
    internal static int EstimateActions(RecipeStats r, State s) =>
        (int)Math.Ceiling(Math.Max(0, r.Goal - s.P) / (2.8 * r.BaseP) +
            Math.Max(0, r.Target - s.Q) / (3.4 * r.BaseQ)) + (s.IQ < 8 && s.Q < r.Target ? 5 : 1);

    private static bool KeepsFinish(RecipeStats r, State s, Move m, CancellationToken token)
    {
        if (Specialist.CostsItem(m))
            return ExpertRisk.Activate(s, m, out var paid) && CanFinish(paid);
        if (m == Miracle) return CanFinish(s);
        var risk = new ExpertRisk(r.Target);
        if (m == FinalAppraisal) return risk.Allowed(r, s, m) && CanFinish(ExpertRisk.WithAppraisal(s));
        if (ExpertRisk.Risk(m) && s.Steady == 0 && !risk.Allowed(r, s, m)) return false;
        if (!risk.Apply(r, s, m, 0, out var hit, out var appraisal) || appraisal || !CanFinish(hit)) return false;
        return !ExpertRisk.Risk(m) || s.Steady > 0 ||
            risk.Apply(r, s, m, 1, out var miss, out _) && CanFinish(miss);

        bool CanFinish(State n)
        {
            if (n.P >= r.Goal) return true;
            // Do not assume a favorable condition on the next step.
            n.Condition = Normal;
            if (Completion.Immediate(r, n, 0) != null) return true;
            var first = n.Ven == 0 && r.Goal - n.P > 4 * r.BaseP ? Veneration : Groundwork;
            return Reserve(r, n, first) != null || Solver.ProgressRoute(r, n, 0, token) != null;
        }
    }

    private static Plan? PlanCore(RecipeStats r, State s, int minimum, double[] odds, double[] rerollOdds,
        Move[]? previous, int waits, CancellationToken token, bool resin, double[][]? transitions,
        double[][]? rerolls, int tuning, bool optional = false, bool allowWaiting = true)
    {
        token.ThrowIfCancellationRequested();
        bool demanding = !resin && ExpertRisk.Demanding(r, minimum, s);
        if (demanding)
        {
            if (s.Q >= minimum && Completion.Immediate(r, s, minimum) is { } finish) return finish;
            if (previous is { Length: > 0 } && Solver.Replay(r, s, previous) is { } known && known.End.Q >= minimum)
            {
                // A stronger condition may let us skip several planned actions.
                // Keep the existing route unless a shorter legal finish reaches the same goal.
                if (known.Moves.Length > 2 && s.Condition is Good or Excellent or Pliant or Robust or Sturdy &&
                    Solver.Forecast(r, s, token) is { } shorter && shorter.End.Q >= minimum &&
                    shorter.Moves.Length < known.Moves.Length) return shorter;
                return known;
            }
            if (s.Heart && s.Cp <= 220 && s.Condition is not (Good or Excellent) &&
                Solver.Advance(r, s, Solver.Skills[(int)Tricks - 1], out var restored))
                return new([Tricks], restored, Recheck: true);
            if (optional ? UseMiracle(r, s, odds) :
                s.Step > 1 && s.Miracles > 0 && !s.MiracleActive && s.Condition == Normal &&
                s.GS == 0 && s.MM == 0 && s.Q < minimum - 23 * r.BaseQ)
                return new([Miracle], s, Recheck: true);
            // Look for a complete route before spending more turns on setup.
            // These estimates only limit search cost. Use the planning target for this search.
            int gap = minimum - s.Q;
            if (s.IQ >= 4 && s.GS == 0 && s.Cp >= 148 && r.Goal - s.P <= r.BaseP * 540 / 100 &&
                gap > 23 * r.BaseQ && gap <= 60 * r.BaseQ &&
                s.Cp + 2 * s.D + 8 * s.Manip + (s.CanFree || s.Free ? 32 : 0) > gap * 11 / r.BaseQ - 35 &&
                Solver.Forecast(r, s, token) is { } early && early.End.Q >= minimum) return early;
            var pick = optional ? SteadySetup(r, s, odds) : None;
            if (pick == None) pick = DemandingSetup(r, s, minimum, odds, waits, allowWaiting);
            if (optional)
            {
                pick = MiracleSetup(r, s, pick);
                // When a repair discount is impossible, favor a reliable stack over a risky touch.
                if (pick == Hasty && s.DutyUsed && s.Steady == 0 && s.IQ < 8 && s.Inn > 0 &&
                    !s.Free && s.D > 10 && s.Cp >= 300 && s.Condition is Normal or Malleable && odds[(int)Pliant] == 0)
                    pick = s.Combo == Observe ? Advanced : Observe;
            }
            // Without repair discounts, estimate the remaining work in CP.
            // Reroll weak conditions before a risky Rapid or a boosted touch
            // only if durability, free actions and CP leave a deficit.
            if (ExpertRisk.LimitedDurability(r, s) && minimum >= 60 * r.BaseQ && odds[(int)Pliant] == 0 &&
                s.Step is > 1 and < 94 && s.GS == 0 && !s.Heart && s.Cp is > 120 and <= 600 &&
                s.Condition is Normal or Primed or Malleable &&
                (pick == Rapid && s.Condition != Malleable || s.Inn > 0 && s.D > 10 && s.IQ >= 6) &&
                (minimum - s.Q) * 11 / r.BaseQ + (r.Goal - s.P) * 5 / r.BaseP >
                s.Cp + 2 * s.D + 8 * s.Manip + (s.CanFree || s.Free ? 32 : 0) &&
                ExpertRisk.Activate(s, CarefulObservation, out var changed))
                return new([CarefulObservation], changed, Recheck: true);

            // Reroll only when behind on both durability and the estimated CP budget.
            int budget = (minimum - s.Q) / Math.Max(1, (r.BaseQ * 13 + 50) / 100)
                + (r.Goal - s.P) / Math.Max(1, (r.BaseP * 3 + 5) / 10) - 30;
            if (s.Q < minimum - 23 * r.BaseQ && !s.Heart && s.GS == 0 && s.Step < 84 &&
                s.Condition is not (Good or Excellent or Pliant) && s.D <= 15 && s.Manip == 0 && !s.Free &&
                (rerollOdds[(int)Pliant] > 0 || s.Condition is Robust or GoodOmen) &&
                pick is FullMend or None && s.Cp < budget && ExpertRisk.Activate(s, CarefulObservation, out var roll))
                return new([CarefulObservation], roll, Recheck: true);
            // Preserve a reliable synthesis while funding a final quality push.
            if (s.Cp <= 190 && s.GS == 0 && s.Step < 94 && minimum - s.Q > 15 * r.BaseQ &&
                s.IQ >= 8 && !s.Heart && r.Goal - s.P <= r.BaseP * 180 / 100 && s.Manip == 0 &&
                s.D <= 15 && !s.DutyUsed && s.Charges == 0 && s.Miracles == 0 && !s.MiracleActive && s.Steady == 0)
            {
                // Heart and Soul unlocks Tricks of the Trade on the same step.
                if (r.Durability <= 35 && minimum >= 60 * r.BaseQ && odds[(int)Pliant] == 0 &&
                    s.Cp <= 140 && s.Condition is Normal or Primed or Malleable &&
                    ExpertRisk.Activate(s, HeartAndSoul, out var heart))
                    return new([HeartAndSoul], heart, Recheck: true);
                if (r.Durability >= 60 && minimum >= 80 * r.BaseQ && r.Goal >= 30 * r.BaseP &&
                    s.Condition == Pliant && s.D <= 10 && s.Cp >= 110 && minimum - s.Q > 22 * r.BaseQ)
                    pick = FullMend;
            }
            if (pick == None) pick = DemandingRecovery(r, s, minimum);
            // Recover a full refund when a Good would otherwise spend the last synthesis CP.
            // Keep Excellent, active quality buffs and the final touch window intact.
            if (pick == Precise && s.Condition == Good && s.GS == 0 && s.Inn == 0 &&
                !s.Free && s.Cp <= r.MaxCp - 20 && minimum - s.Q > 25 * r.BaseQ)
            {
                var reserve = ExpertRisk.FinishCost(r, s);
                int repair = s.D <= 15 && s.Manip == 0 ? 88 : 0;
                if (reserve.Move != None && s.Cp < reserve.Cp + repair + 18) pick = Tricks;
            }
            if (pick != None && new ExpertRisk(minimum).Apply(r, s, pick, 0, out var next, out var appraisal) &&
                Completion.Allowed(r, next, minimum))
                return appraisal
                    ? new([FinalAppraisal], ExpertRisk.WithAppraisal(s), Recheck: true)
                    : new([pick], next, Recheck: true);
        }
        // A very high quality target demands multiple favorable conditions.
        // Save the wider search for the close or when a reserve cannot be proven.
        if (!resin && ExpertRisk.Eligible(r, s, minimum))
        {
            var safe = PlanHardRecipe();
            var risk = new ExpertRisk(minimum);
            var result = transitions == null ? safe : risk.Improve(r, s, safe, transitions, rerolls ?? transitions, waits, token, tuning);
            // With no plan left, try a free touch only if a synthesis remains affordable.
            if (result == null && demanding && s.Q < minimum && s.Step < 100 &&
                r.Goal - s.P <= r.BaseP * 180 / 100 && (r.Goal - s.P <= r.BaseP * 120 / 100 || s.Cp >= 7))
            {
                var touch = s.Expedience ? Daring : Hasty;
                if (risk.Apply(r, s, touch, 0, out var hit, out _) && hit.D > 0)
                    return new([touch], hit, Recheck: true);
            }
            return result;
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
        bool spare = (odds[(int)Pliant] > 0 || s.Condition is Robust or GoodOmen) && s.Condition != Pliant && s.Cp <= 180 && s.Inn == 0 && s.GS == 0 &&
            s.Manip == 0 && s.Waste == 0 && s.Ven == 0 && plan.End.Cp >= 7;
        if (waits < 4 && (window || spare))
        {
            var wait = Solver.Replay(r, s, [Observe, .. plan.Moves]);
            if (wait != null && wait.End.Q >= plan.End.Q) return wait;
        }
        return plan;
    }

    // On recipes without native Pliant, keep the timed repair discounts
    // for the CP-intensive part of the craft. Let strong conditions resolve first.
    private static bool UseMiracle(RecipeStats r, State s, double[] odds)
    {
        if (s.Step <= 1 || s.Miracles <= 0 || s.MiracleActive || s.GS > 0 ||
            s.MM > 0 || s.Q >= r.Target - 23 * r.BaseQ) return false;
        if (odds[(int)Pliant] > 0) return s.Condition == Normal;
        return s.Cp < 550 && s.Condition is Normal or Primed or Malleable;
    }

    // Use spare CP to build two stacks and extend repairs before the window ends.
    private static Move MiracleSetup(RecipeStats r, State s, Move move)
    {
        if (s.Step == 1 || s.Heart || s.GS > 0 || s.Cp < 180 || s.Q >= r.Target - 23 * r.BaseQ ||
            s.Miracles == 0 && !s.MiracleActive) return move;
        if (s.Condition == Good && move == Tricks && s.Cp >= 320 && s.D > 10 && s.IQ < 10)
            return Precise;
        if (s.Condition == Primed && s.Manip == 0 && s.D <= r.Durability - 15 && r.Manip)
            return Manipulation;
        return move;
    }

    private static Move SteadySetup(RecipeStats r, State s, double[] odds)
    {
        if (s.Miracles > 0 || s.MiracleActive || s.Charges == 0 && s.Steady == 0 && !s.DutyUsed ||
            r.Durability < 45 || r.Goal < 25 * r.BaseP ||
            s.Heart || s.GS > 0 || s.Step > 84 || s.Q + 23 * r.BaseQ >= r.Target) return None;

        if (s.Step == 1) return Reflect;
        bool good = s.Condition is Good or Excellent;
        bool sturdy = s.Condition is Sturdy or Robust;
        if (s.Steady > 0)
        {
            // Malleable can make the last guaranteed Rapid end the craft prematurely.
            if (r.Goal - s.P > r.BaseP * 180 / 100 &&
                Solver.Advance(r, s, Solver.Skills[(int)Rapid - 1], out var next) && next.P < r.Goal)
                return Rapid;
            return good && s.Cp >= 160 ? Precise : s.Expedience ? Daring : Hasty;
        }

        if (s.Cp < 160) return None;
        if (s.Charges > 0)
        {
            // Prime the repair before starting Veneration so the whole buff covers progress.
            if (s.Condition == Primed && s.Manip == 0 && s.Ven == 0 && r.Manip) return Manipulation;
            // Leave room for three ten-durability actions plus a finishing move.
            if (s.D < 35 || r.Goal - s.P <= 10 * r.BaseP) return None;
            return s.Ven == 0 ? Veneration : Steady;
        }

        // Without Pliant, a Primed Manipulation gives up to 50 durability.
        if (odds[(int)Pliant] > 0 || odds[(int)Robust] == 0) return None;
        if (s.Condition == Primed && s.Manip <= 1 && s.D <= 40 && r.Manip) return Manipulation;
        if (good) return s.D > 10 && s.Inn > 0 ? Precise : Tricks;
        if (s.Condition == Centered && s.Inn == 0 && s.D > 10 && s.IQ >= 5 && !s.Expedience &&
            r.Goal - s.P <= r.BaseP * 180 / 100) return Innovation;
        // A tight bar can gain a cheaper recovery on Primed or a reduced-cost Sturdy touch.
        if (s.Manip == 0 && s.D is > 5 and <= 10 && !s.Free && s.Condition == Normal && s.Cp >= 200)
            return Observe;
        if (s.Manip > 0 && !s.Free)
        {
            if (s.D <= 10 && !sturdy) return s.Inn == 0 ? Innovation : Observe;
            // Spend a recovery tick on Observe to discount Advanced Touch.
            if (s.Condition is Normal or Primed or Malleable && r.Goal - s.P <= r.BaseP * 180 / 100)
            {
                if (s.Inn == 0) return Innovation;
                return s.Combo == Observe ? Advanced : Observe;
            }
        }
        return None;
    }

    private static Plan? CollectableFinish(RecipeStats r, State s, Plan? plan, int waits, CancellationToken token,
        double[][]? transitions, double[][]? rerolls, int tuning)
    {
        // Expanded search already evaluates ExpertClose. Avoid paying for the same search twice.
        if (tuning != ExpertRisk.Classic || transitions == null || plan is not { Moves.Length: > 0 } ||
            plan.End.Q >= r.Target || s.Q >= r.Target || s.Step >= 95 || s.Steady > 0 || s.Appraisal != 0 ||
            s.IQ < 7 || s.Cp is < 12 or > 150 || s.MiracleActive || r.Target - s.Q > 30 * r.BaseQ ||
            ExpertRisk.FinishCost(r, s).Move == None) return plan;

        var next = plan.Moves[0];
        if (s.Cp > 64 && next is not (Blessing or CarefulObservation or QuickInnovation or Observe)) return plan;

        // Once Blessing consumes Inner Quiet we cannot take another fully boosted touch.
        // Prefer a guaranteed cap, or keep those stacks if the alternative can still reach it.
        var end = new ExpertClose(r, r.Target, transitions, rerolls ?? transitions, token).Find(s, waits);
        if (end.Pass <= 0 || end.Move == None || end.Move == next ||
            end.Pass < 1 - 1e-9 && next != Blessing && (next != CarefulObservation || end.Pass < .40)) return plan;

        if (Specialist.CostsItem(end.Move))
            return ExpertRisk.Activate(s, end.Move, out var paid) ? new([end.Move], paid, Recheck: true) : plan;
        return Solver.Advance(r, s, Solver.Skills[(int)end.Move - 1], out var n)
            ? new([end.Move], n, Recheck: true) : plan;
    }
}
