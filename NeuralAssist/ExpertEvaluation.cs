using PivotModel.Core;
using PivotModel.Solver;

namespace CraftPivot;

// Score expert actions in units of remaining base gains. The model proposes
// one move. Real availability, progress floors and the miss path all stay
// under the same checks as the live executor.
internal static class ExpertEvaluation
{
    private static readonly Lazy<Planner?> Model = new(Load);
    private static readonly RuleOptions Rules = new()
    {
        PrimedExtendsSteadyHand = false,
        LooseAdvancedTouchCombo = true,
        SinglePrecisionQuality = false
    };
    [ThreadStatic] private static CraftSpec? previous;

    private static Planner? Load()
    {
        using var weights = typeof(ExpertEvaluation).Assembly.GetManifestResourceStream("CraftPivot.expert.net");
        if (weights == null) return null;
        try { return new Planner(ValueNet.Load(weights)); }
        catch (IOException) { return null; }
        catch (InvalidDataException) { return null; }
    }

    private static readonly Move[] map =
    [
        Move.None, Move.Basic, Move.Careful, Move.Rapid, Move.Groundwork,
        Move.Intensive, Move.PrudentSynth, Move.Muscle, Move.Touch, Move.Standard,
        Move.Advanced, Move.Hasty, Move.Daring, Move.Prep, Move.Precise,
        Move.Prudent, Move.Finesse, Move.Refined, Move.Reflect, Move.Blessing,
        Move.Eye, Move.Delicate, Move.Veneration, Move.Innovation, Move.Strides,
        Move.Waste, Move.WasteII, Move.Manipulation, Move.Mend, Move.FullMend,
        Move.Tricks, Move.Observe, Move.FinalAppraisal, Move.Perfection, Move.CarefulObservation,
        Move.HeartAndSoul, Move.QuickInnovation, Move.Miracle, Move.Steady
    ];

    internal static Plan? Choose(RecipeStats r, State s, int minimum, double[] odds, int miracleMs,
        int left, bool expanded, bool expert, bool finishStalls, CancellationToken token)
    {
        // Keep routine HQ, lower levels and short mission deadlines on their established routes.
        if ((!expert && minimum <= 0 && (r.HqCap <= 0 || r.Goal < 28 * r.BaseP || r.Target < 60 * r.BaseQ)) || r.Level != 100 || r.BaseP <= 0 || r.BaseQ <= 0 || r.Target <= 0 ||
            left <= Expert.EstimateActions(r, s) + 5 || odds.Length != 11 ||
            s.D <= 0 || s.P >= r.Goal || Model.Value is not { } planner) return null;
        token.ThrowIfCancellationRequested();
        int objective = minimum > 0 ? minimum : r.Target;
        // A dual gain can clear the floor even when progress alone would fail.
        if (expert && s.Q < minimum && r.Goal - s.P <= r.BaseP * 6 && s.Cp >= (s.Condition == Condition.Pliant ? 16 : 32) &&
            Solver.Advance(r, s, Solver.Skills[(int)Move.Delicate - 1], out var dual, replay: true) &&
            dual.P >= r.Goal && dual.Q >= r.Target)
            return new Plan([Move.Delicate], dual, Recheck: true, Evaluated: true);
        if (s.Q >= objective && Completion.Immediate(r, s, minimum) is { } finish) return finish;
        if (s.Step >= 108 && (finishStalls || s.Q >= minimum) && Reserve(r, s) is { } urgent)
            return urgent with { FinishStall = s.Q < minimum };
        var spec = previous;
        bool specialist = s.Special.Stock > 0;
        // Preserve the specialist policy even after the last delineation is spent.
        bool adaptive = expert && minimum > 0 && !specialist && !s.Special.Enabled;
        float? price = adaptive ? .00015f : null;
        if (spec == null || spec.MaxProgress != r.Goal || spec.MaxQuality != r.Target ||
            spec.BaseProgress != r.BaseP || spec.BaseQuality != r.BaseQ || spec.MaxCP != r.MaxCp ||
            spec.MaxDurability != r.Durability || spec.GoodMultiplier != (r.EnhancedGood ? 1.75f : 1.5f) ||
            spec.TimePrice != price || spec.Specialist != specialist || spec.Expert != expert || spec.MinimumQuality != objective || spec.ManipulationUnlocked != r.Manip ||
            spec.MaterialMiracleCharges != s.Miracles || spec.SteadyHandCharges != s.Charges ||
            !odds.AsSpan().SequenceEqual(spec.ConditionOdds))
        {
            if (odds.Any(x => !double.IsFinite(x) || x < 0) || Math.Abs(odds.Sum() - 1) > 1e-9) return null;
            spec = previous = new CraftSpec
            {
                MaxProgress = r.Goal, MaxQuality = r.Target, BaseProgress = r.BaseP, BaseQuality = r.BaseQ,
                TimePrice = price, AdaptiveExpert = adaptive,
                MaxCP = r.MaxCp, MaxDurability = r.Durability, Level = r.Level, Expert = expert,
                GoodMultiplier = r.EnhancedGood ? 1.75f : 1.5f, GoodReturnsToNormal = !expert,
                ConditionOdds = (double[])odds.Clone(), MinimumQuality = objective, ManipulationUnlocked = r.Manip,
                MaterialMiracleCharges = s.Miracles, SteadyHandCharges = s.Charges, Specialist = specialist, Rules = Rules
            };
        }
        var state = new CraftState
        {
            Step = (short)s.Step, Progress = s.P, Quality = Math.Min(s.Q, r.Target), CP = (short)s.Cp, Durability = (short)s.D,
            Condition = (PivotModel.Core.Condition)s.Condition, InnerQuiet = (byte)s.IQ,
            Innovation = (byte)s.Inn, GreatStrides = (byte)s.GS, Veneration = (byte)s.Ven,
            MuscleMemory = (byte)s.MM, WasteNot = (byte)s.Waste, Manipulation = (byte)s.Manip,
            FinalAppraisal = (byte)s.Appraisal, SteadyHand = (byte)s.Steady, Expedience = (byte)(s.Expedience ? 1 : 0),
            Combo = s.Combo switch { Move.Touch => Combo.BasicTouch, Move.Standard => Combo.StandardTouch,
                Move.Observe => Combo.Observe, _ => Combo.None },
            TrainedPerfectionReady = s.CanFree, TrainedPerfectionActive = s.Free,
            HeartAndSoulActive = s.Heart, HeartAndSoulReady = s.Special.Can(Move.HeartAndSoul),
            CarefulObservationLeft = (byte)(s.Special.Can(Move.CarefulObservation) ? Math.Min(3, Math.Min(s.Special.Stock, s.Special.Observations)) : 0),
            QuickInnovationLeft = (byte)(s.Special.Can(Move.QuickInnovation) ? 1 : 0),
            MaterialMiracleLeft = (byte)s.Miracles, SteadyHandLeft = (byte)s.Charges,
            MaterialMiracleMs = s.MiracleActive ? Math.Clamp(miracleMs, 1, 45000) : 0
        };
        var best = expanded ? planner.Search(spec, state, 2, 6) : planner.Best(spec, state);
        if (!expanded && s.Cp < 230 && best.Value is > .02f and < .999f && s.Q < objective)
            best = planner.Search(spec, state, 2, adaptive ? 3 : 4);
        // Save a delineation only if a free, deterministic action reaches the cap
        // and a normal-condition synthesis is guaranteed immediately afterwards.
        if (expert && s.Q < r.Target && s.IQ > 0 && s.Cp >= 12 &&
            best.Action is CraftAction.CarefulObservation or CraftAction.HeartAndSoul or CraftAction.QuickInnovation &&
            Solver.Advance(r, s, Solver.Skills[(int)Move.Blessing - 1], out var blessed) &&
            blessed.Q >= r.Target && blessed.D > 0 &&
            Completion.Immediate(r, blessed with { Condition = Condition.Normal }, minimum) != null)
            return new Plan([Move.Blessing], blessed, Recheck: true, Evaluated: true);
        if (best.Action == CraftAction.None) return null;
        if (Check(r, s, minimum, best.Action) is { } first) return first;

        // A high scoring move can leave no executable progress after a miss.
        // Compare the remaining feasible alternatives before falling back.
        var list = new Planner.Actions();
        int n = Planner.Candidates(spec, state, ref list);
        Plan? safe = null;
        float score = float.NegativeInfinity;
        for (int j = 0; j < n; j++)
        {
            var action = list[j];
            if (action == best.Action) continue;
            var e = planner.ValueOf(spec, state, action);
            var value = e.Value - (spec.TimePrice ?? planner.TimePrice) * e.Seconds;
            if (value <= score || Check(r, s, minimum, action) is not { } alternative) continue;
            score = value;
            safe = alternative;
        }
        // With a mandatory floor, compare a final reliable quality action with
        // available risks before committing to a below-minimum progress route.
        if (adaptive && s.Q < minimum && (safe == null || score <= 0) && s.Step < 108 &&
            s.D > 0 && s.IQ > 0 && r.Goal - s.P <= r.BaseP * 12 / 10)
        {
            ReadOnlySpan<CraftAction> attempts = [CraftAction.ByregotsBlessing, CraftAction.PreciseTouch,
                CraftAction.BasicTouch, s.Expedience ? CraftAction.DaringTouch : CraftAction.HastyTouch];
            foreach (var a in attempts)
            {
                if (Check(r, s, minimum, a) is not { } last) continue;
                if (last.End.Q >= minimum) return last;
                if ((a is CraftAction.HastyTouch or CraftAction.DaringTouch) && s.Steady == 0 &&
                    Solver.Advance(r, s with { Steady = 1 }, Solver.Skills[(int)map[(int)a] - 1], out var hit)
                    && hit.Q >= minimum) return last;
            }
        }
        if (safe != null && score > 0) return safe;
        if (Reserve(r, s) is { } route && (route.End.Q >= minimum || finishStalls))
            return route with { FinishStall = route.End.Q < minimum };
        return null;
    }

    private static Plan? Check(RecipeStats r, State s, int minimum, CraftAction action)
    {
        var move = map[(int)action];
        State end = s;
        if (Specialist.CostsItem(move))
        {
            if (!ExpertRisk.Activate(s, move, out end)) return null;
        }
        else if (move == Move.Miracle)
        {
            if (s.Miracles <= 0 || s.MiracleActive) return null;
        }
        else if (move == Move.FinalAppraisal || ExpertRisk.Risk(move) && s.Steady == 0)
        {
            var risk = new ExpertRisk(minimum);
            if (!risk.Allowed(r, s, move, evaluated: true)) return null;
            if (move == Move.FinalAppraisal) end = ExpertRisk.WithAppraisal(s);
            else if (!risk.Apply(r, s, move, 1, out end, out _)) return null;
        }
        else if (!Solver.Advance(r, s, Solver.Skills[(int)move - 1], out end, replay: true)
            || !Completion.Allowed(r, end, minimum)) return null;
        if (end.P < r.Goal && (end.Cp < 155 || end.D <= 20 && end.Cp < 220 || end.Step >= 96)
            && Reserve(r, end) == null) return null;
        return new Plan([move], end, Recheck: true, Evaluated: true);
    }

    private static Plan? Reserve(RecipeStats r, State start)
    {
        if (start.Step <= 110 && r.Goal - start.P <= r.BaseP * 12 / 10 &&
            Solver.Advance(r, start, Solver.Skills[(int)Move.Basic - 1], out var final) && final.P >= r.Goal)
            return new Plan([Move.Basic], final);
        int work = 300;
        bool Walk(State s, Span<Move> route, out State result, out int used)
        {
            result = s;
            used = 0;
            if (s.P >= r.Goal) return true;
            if (route.IsEmpty || s.Step > 110 || --work < 0) return false;
            ReadOnlySpan<Move> moves = [Move.Intensive, Move.Rapid, Move.Perfection, Move.Veneration, Move.Groundwork, Move.Careful,
                Move.Basic, Move.PrudentSynth, Move.Mend, Move.FullMend, Move.Tricks];
            for (int pass = 0; pass <= 1; pass++)
            foreach (var m in moves)
            {
                if (m == Move.Veneration && r.Goal - s.P <= r.BaseP * 18 / 10) continue;
                if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) continue;
                if ((n.P >= r.Goal) != (pass == 0)) continue;
                route[0] = m;
                if (!Walk(n, route[1..], out result, out used)) continue;
                used++;
                return true;
            }
            return false;
        }
        Span<Move> path = stackalloc Move[10];
        return Walk(start, path, out var end, out int count) && count > 0 ? new Plan(path[..count].ToArray(), end) : null;
    }
}
