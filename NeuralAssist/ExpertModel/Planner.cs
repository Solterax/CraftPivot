// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
using System.Runtime.CompilerServices;
using PivotModel.Core;

namespace PivotModel.Solver;

/// <summary>An action and its estimated outcome.</summary>
internal readonly record struct Choice(CraftAction Action, Estimate Estimate)
{
    public float Value => Estimate.Value;
    public float Seconds => Estimate.Seconds;
}

/// <summary>
/// Evaluate after each action before the next condition is known. Weight success and condition branches by probability.
/// No per-craft state is retained. The planner can be shared across threads.
/// </summary>
internal sealed class Planner(ValueNet net)
{
    private readonly float GambleCost = net.GambleCost;
    /// <summary>Time discounts by action.</summary>
    private readonly float[] _discount = [.. Enum.GetValues<CraftAction>().Order().Select(a => MathF.Pow(net.TimeFactor, ActionInfo.Of(a).Seconds / ValueNet.TimeStep))];

    /// <summary>Action cost accounts for time and failure risk.</summary>
    private float Price(CraftAction a, float p) => _discount[(int)a] * (1 - GambleCost * (1 - p));

    public ValueNet Net { get; } = net;

    /// <summary>Total network evaluations on this thread.</summary>
    public static long Evaluated => _evaluated;
    [ThreadStatic] private static long _evaluated;

    // Keep the configurations used across reward tiers in the cache.
    [ThreadStatic] private static (ValueNet Net, CraftSpec Spec, float[] Start)[]? _recent;
    [ThreadStatic] private static int _oldest;

    private float[] Start(CraftSpec s)
    {
        var recent = _recent ??= new (ValueNet, CraftSpec, float[])[16];
        foreach (ref var x in recent.AsSpan()) if (x.Spec == s && x.Net == Net) return x.Start;
        ref var slot = ref recent[_oldest++ % recent.Length];
        slot = (Net, s, Net.Prepare(s));
        return slot.Start;
    }

    [InlineArray(40)]
    public struct Actions { private CraftAction _0; }

    /// <summary>
    /// Additional success probability traded per second beyond the time discount used in training.
    /// Separate duration estimates allow this tradeoff to change without retraining.
    /// </summary>
    public float TimePrice { get; init; }
    /// <summary>Live time penalty. Upstream measured about 1.5 seconds saved at similar success rates. Training uses zero.</summary>
    public const float UsualTimePrice = 0.0004f;

    /// <summary>Maximum branching factor beyond the first search level.</summary>
    public int Inner { get; init; } = 2;

    /// <summary>One Basic Synthesis away from completion.</summary>
    private Estimate Finish => new(_discount[(int)CraftAction.BasicSynthesis], ActionInfo.Of(CraftAction.BasicSynthesis).Seconds);

    private float Score(CraftSpec s, Estimate e) => e.Value - (s.TimePrice ?? TimePrice) * e.Seconds;

    /// <summary>State value before revealing the next condition.</summary>
    public Estimate Value(CraftSpec s, in CraftState a)
    {
        var e = Predict(s, a);
        if (e.Value <= 0 || a.Progress >= s.MaxProgress) return e;
        // A value estimate assumes that a last-ditch Rapid can be attempted.
        // Price progress debt before the execution guard would veto that gamble.
        float need = (s.MaxProgress - a.Progress) / (float)s.BaseProgress;
        float reach = (a.Durability + a.Manipulation * 5 + (a.TrainedPerfectionReady || a.TrainedPerfectionActive ? 15 : 0)) * .18f
            + a.CP * .062f + a.SteadyHand * 3f + (a.HeartAndSoulReady || a.HeartAndSoulActive ? 2 : 0);
        float debt = Math.Clamp((need + 3 - reach) / 8, 0, 1);
        float late = Math.Clamp((a.Step + e.Seconds / 2.15f - 94) / 15, 0, 1);
        // Favour a credible finish before spending the last resources on quality.
        float distance = Math.Clamp((need - 1.2f) / 5, 0, 1);
        float reserve = Math.Clamp((300 - a.CP) / 200f, 0, 1);
        float premium = .05f * distance * reserve * reserve;
        if (s.AdaptiveExpert && a.Quality < s.MinimumQuality)
        {
            // Reserve what the remaining synthesis actually needs. Active Veneration
            // and Steady Hand can make one more quality action affordable.
            float closing = a.SteadyHand > 0 ? 5 : a.CP >= 7 ? 1.8f : 1.2f;
            if (a.Veneration > 0) closing *= 1.5f;
            if (need <= closing) { premium = 0; debt = 0; }
            else if (a.CP < 100 && a.Durability >= 15) premium *= .8f;
        }
        return new(e.Value * (1 - .08f * debt * debt - premium) - .0015f * late * e.Seconds, e.Seconds);
    }

    private Estimate Predict(CraftSpec s, in CraftState a)
    {
        if (s.Ladder is { } ladder)
        {
            // Sum each tier's probability times its incremental value. Retain the lower rewards when aiming higher.
            var sum = default(Estimate);
            for (var i = 0; i < ladder.Length; i++)
            {
                var gain = ladder[i].Gain;
                // All achieved tiers now depend only on completion. Evaluate them together.
                while (i + 1 < ladder.Length && ladder[i + 1].Goal.MinimumQuality <= a.Quality) gain += ladder[++i].Gain;
                sum += gain * Value(ladder[i].Goal, a);
            }
            return sum;
        }
        if (a.Progress >= s.MaxProgress) return new(a.Quality >= s.MinimumQuality ? 1 : 0, 0);
        if (a.Durability <= 0) return default;
        // Basic Synthesis finishes under every condition.
        if (a.Quality >= s.MinimumQuality && (s.MaxProgress - a.Progress) * 100L <= s.BaseProgress * 100L) return Finish;
        // Cache repeated evaluations by network, configuration and state. Step number does not affect the estimate.
        var k = default(Known);
        k.State = a with { Step = 0 };
        k.Spec = s; k.Net = Net;
        ref var w = ref Unsafe.As<CraftState, ulong>(ref k.State);
        var h = (ulong)(uint)s.Serial;
        for (var i = 0; i < StateWords; i++) h = (h ^ Unsafe.Add(ref w, i)) * 0x9E3779B97F4A7C15 is var m ? m ^ m >> 32 : 0;
        ref var slot = ref (_known ??= new Known[1 << KnownBits])[(int)(h >> 7) & (1 << KnownBits) - 1];
        if (slot.Spec == s && slot.Net == Net && slot.State == k.State) return slot.Estimate;
        var e = Ask(s, a);
        k.Estimate = e;
        slot = k;
        return e;
    }

    /// <summary>One entry in a fixed per-thread cache of about 256 KB. Collisions overwrite older entries.</summary>
    private struct Known { public CraftSpec? Spec; public ValueNet? Net; public CraftState State; public Estimate Estimate; }
    private const int KnownBits = 12;
    private static readonly int StateWords = Unsafe.SizeOf<CraftState>() / 8;
    [ThreadStatic] private static Known[]? _known;

    /// <summary>Evaluate the state once.</summary>
    
    private Estimate Ask(CraftSpec s, in CraftState a)
    {
        Span<int> index = stackalloc int[Encoder.MaxActive];
        Span<float> weight = stackalloc float[Encoder.MaxActive];
        var n = Encoder.Encode(s, a, index, weight);
        _evaluated++;
        return Net.Evaluate(Start(s), index[..n], weight[..n]);
    }

    /// <summary>Excellent represents a forced Normal transition because no condition forces Excellent.</summary>
    public const Condition CertainlyNormal = Condition.Excellent;

    /// <summary>
    /// Apply the action and encode the next transition. Normal means random and CertainlyNormal means forced Normal.
    /// All other markers specify a forced condition, such as Sturdy after Robust, Good after Good Omen or Poor after Excellent.
    /// </summary>
    public static CraftState After(CraftSpec s, in CraftState st, CraftAction a, bool success)
    {
        var after = Simulator.Apply(s, st, a, success, st.Condition switch
        {
            Condition.Robust => Condition.Sturdy, Condition.GoodOmen => Condition.Good, Condition.Excellent => Condition.Poor, Condition.Poor => CertainlyNormal,
            Condition.Good when s.GoodReturnsToNormal => CertainlyNormal, _ => Condition.Normal,
        });
        if (after.MaterialMiracleMs > 0) after.Condition = Condition.Normal; // Material Miracle restricts rolls to six favorable conditions.
        return after;
    }

    /// <summary>Next condition probabilities for the state returned by <see cref="After"/>.</summary>
    public static ReadOnlySpan<double> NextOdds(CraftSpec s, in CraftState after)
        => after.MaterialMiracleMs > 0 ? s.MiracleOdds : after.Condition == Condition.Normal ? s.ConditionOdds : s.Certain(after.Condition == CertainlyNormal ? Condition.Normal : after.Condition);

    /// <summary>This action preserves the condition and requires another decision immediately.</summary>
    public static bool KeepsCondition(CraftSpec s, CraftAction a) => !Simulator.ChangesCondition(s, a);

    /// <summary>Combine success and failure branches and account for the action cost.</summary>
    private Estimate Combine(CraftAction a, float p, Estimate success, Estimate failure)
    {
        var e = p < 1 ? p * success + (1 - p) * failure : success;
        return new(e.Value * Price(a, p), e.Seconds + ActionInfo.Of(a).Seconds);
    }

    /// <summary>Value of an action given the current condition.</summary>
    public Estimate ValueOf(CraftSpec s, in CraftState st, CraftAction a)
    {
        if (KeepsCondition(s, a)) return Combine(a, 1, Best(s, Simulator.Apply(s, st, a, true, st.Condition), a).Estimate, default);
        var p = (float)Simulator.SuccessRate(st, a);
        return Combine(a, p, Value(s, After(s, st, a, true)), p < 1 ? Value(s, After(s, st, a, false)) : default);
    }

    /// <summary>Best action given the condition. The previous action, if present, preserved the condition.</summary>
    public Choice Best(CraftSpec s, in CraftState st, CraftAction previous = CraftAction.None)
    {
        if (Simulator.IsFinished(s, st)) return new(CraftAction.None, Value(s, st));
        var actions = new Actions();
        var n = Candidates(s, st, ref actions, previous);
        var (best, score) = (default(Choice), float.NegativeInfinity);
        for (var i = 0; i < n; i++)
        {
            var e = ValueOf(s, st, actions[i]);
            float rank = Score(s, e);
            if (s.AdaptiveExpert && st.Quality < s.MinimumQuality && st.CP < 300 && e.Value > .02f)
            {
                // Use the current condition only as a tie break between close estimates.
                rank += (st.Condition, actions[i]) switch
                {
                    (Condition.Good, CraftAction.PreciseTouch or CraftAction.TricksOfTheTrade) => .0015f,
                    (Condition.Pliant, CraftAction.Manipulation or CraftAction.ImmaculateMend or CraftAction.MastersMend) => .002f,
                    (Condition.Sturdy or Condition.Robust, CraftAction.PreparatoryTouch or CraftAction.Groundwork) => .001f,
                    (Condition.Malleable, CraftAction.Groundwork or CraftAction.IntensiveSynthesis) => .001f,
                    _ => 0
                };
            }
            if (rank > score) (best, score) = (new(actions[i], e), rank);
        }
        return best;
    }

    /// <summary>Refine the network estimate by averaging over the possible next conditions.</summary>
    public Estimate Backup(CraftSpec s, in CraftState a) => Simulator.IsFinished(s, a) ? Value(s, a) : Average(s, a, 1, 0);

    private Estimate Average(CraftSpec s, in CraftState a, int depth, int width)
    {
        var st = a;
        var odds = NextOdds(s, a);
        var sum = default(Estimate);
        for (var c = 0; c < odds.Length; c++)
        {
            if (odds[c] <= 0) continue;
            st.Condition = (Condition)c;
            sum += (float)odds[c] * Search(s, st, depth, width).Estimate;
        }
        return sum;
    }

    /// <summary>
    /// Depth one uses the network. Each extra level expands leading actions and conditions. Record expanded actions in seen.
    /// </summary>
    public Choice Search(CraftSpec s, in CraftState st, int depth, int width = 6, CraftAction previous = CraftAction.None, ICollection<Choice>? seen = null)
    {
        if (depth <= 1 || Simulator.IsFinished(s, st)) return Best(s, st, previous);
        var actions = new Actions();
        var n = Candidates(s, st, ref actions, previous);
        if (n == 1 && !KeepsCondition(s, actions[0])) return new(actions[0], ValueOf(s, st, actions[0]));
        Span<float> rough = stackalloc float[n];
        for (var i = 0; i < n; i++) rough[i] = -Score(s, ValueOf(s, st, actions[i]));
        Span<CraftAction> order = actions;
        rough.Sort(order[..n]);

        var (best, score) = (default(Choice), float.NegativeInfinity);
        for (var i = 0; i < Math.Min(n, width); i++)
        {
            // Prune actions far below the leading estimate.
            if (i > 0 && -rough[i] < score * 0.8f) break;
            var a = order[i];
            Estimate e;
            if (KeepsCondition(s, a)) e = Combine(a, 1, Search(s, Simulator.Apply(s, st, a, true, st.Condition), depth, width, a).Estimate, default);
            else
            {
                var p = (float)Simulator.SuccessRate(st, a);
                e = Combine(a, p, Expect(s, After(s, st, a, true), depth - 1, width), p < 1 ? Expect(s, After(s, st, a, false), depth - 1, width) : default);
            }
            seen?.Add(new(a, e));
            if (Score(s, e) > score) (best, score) = (new(a, e), Score(s, e));
        }
        return best;
    }

    private Estimate Expect(CraftSpec s, in CraftState a, int depth, int width)
        => Simulator.IsFinished(s, a) ? Value(s, a) : Average(s, a, depth, Math.Min(width, Inner));

    /// <summary>Evaluate one action at a fixed depth for fair comparisons. Search expands only the leading estimates.</summary>
    public Estimate Judge(CraftSpec s, in CraftState st, CraftAction a, int depth = 2, int width = 6)
    {
        if (depth <= 1) return ValueOf(s, st, a);
        if (KeepsCondition(s, a)) return Combine(a, 1, Search(s, Simulator.Apply(s, st, a, true, st.Condition), depth, width, a).Estimate, default);
        var p = (float)Simulator.SuccessRate(st, a);
        return Combine(a, p, Expect(s, After(s, st, a, true), depth - 1, width), p < 1 ? Expect(s, After(s, st, a, false), depth - 1, width) : default);
    }

    /// <summary>Filter unavailable and redundant actions, including duplicate buffs and repairs near full durability.</summary>
    public static int Candidates(CraftSpec s, in CraftState state, ref Actions list, CraftAction previous = CraftAction.None)
    {
        var st = state;
        var n = 0;
        var cp = st.CP;
        var pliant = st.Condition == Condition.Pliant;
        var proc = st.Condition is Condition.Good or Condition.Excellent || st.HeartAndSoulActive;
        var wantQuality = st.Quality < s.MinimumQuality;
        // Finishing below maximum quality can still earn a reward.
        var mayFinish = st.Quality >= s.LowestQuality;
        var left = s.MaxProgress - st.Progress;
        var missing = s.MaxDurability - st.Durability;
        // Check level and CP here. The caller checks the remaining requirements.
        void Add(CraftAction a, ref Actions list)
        {
            ref readonly var info = ref ActionInfo.Of(a);
            int cost = a is CraftAction.StandardTouch or CraftAction.AdvancedTouch ? Simulator.CPCost(st, a) : pliant ? (info.CP + 1) / 2 : info.CP;
            if (s.Level >= info.Level && cp >= cost && !s.IsBanned(a)) list[n++] = a;
        }

        // Heart and Soul is free and does not expire. Defer it until needed.
        if (previous == CraftAction.HeartAndSoul)
        {
            Add(CraftAction.IntensiveSynthesis, ref list);
            if (wantQuality) Add(CraftAction.PreciseTouch, ref list);
            Add(CraftAction.TricksOfTheTrade, ref list);
            if (st.QuickInnovationLeft > 0 && st.Innovation == 0 && wantQuality) Add(CraftAction.QuickInnovation, ref list);
            return n;
        }

        if (st.MaterialMiracleLeft > 0 && st.MaterialMiracleMs <= 0) Add(CraftAction.MaterialMiracle, ref list);
        if (st.Step == 1)
        {
            var before = n;
            if (!wantQuality || Simulator.ProgressGain(s, st, CraftAction.MuscleMemory) < left) Add(CraftAction.MuscleMemory, ref list);
            if (wantQuality && s.TrainedEyeAllowed) Add(CraftAction.TrainedEye, ref list);
            if (wantQuality) Add(CraftAction.Reflect, ref list);
            // Prefer openers on expert recipes. Short ordinary crafts can finish without them.
            if (n > before && s.Expert)
            {
                if (st.QuickInnovationLeft > 0 && st.Innovation == 0 && wantQuality) Add(CraftAction.QuickInnovation, ref list);
                return n;
            }
        }

        if (previous != CraftAction.QuickInnovation)
        {
            bool Overshoots(CraftAction a) => Simulator.ProgressGain(s, st, a) >= left;
            if (previous == CraftAction.FinalAppraisal)
            {
                // Final Appraisal only helps when the next action would finish early.
                void Finisher(CraftAction a, ref Actions list) { if (Overshoots(a)) Add(a, ref list); }
                Finisher(CraftAction.CarefulSynthesis, ref list);
                Finisher(CraftAction.RapidSynthesis, ref list);
                Finisher(CraftAction.Groundwork, ref list);
                Finisher(CraftAction.DelicateSynthesis, ref list);
                if (st.WasteNot == 0) Finisher(CraftAction.PrudentSynthesis, ref list);
                if (proc) Finisher(CraftAction.IntensiveSynthesis, ref list);
                return n;
            }
            if (st.FinalAppraisal == 0 && wantQuality && left > 1 && Overshoots(CraftAction.RapidSynthesis)) Add(CraftAction.FinalAppraisal, ref list);

            // When finishing below target has no value, exclude synthesis actions that end the craft prematurely.
            void Synthesis(CraftAction a, ref Actions list) { if (mayFinish || st.FinalAppraisal > 0 && left > 1 || !Overshoots(a)) Add(a, ref list); }
            if (mayFinish || cp < 7 || s.Level < ActionInfo.Of(CraftAction.CarefulSynthesis).Level) Add(CraftAction.BasicSynthesis, ref list);
            else if (Overshoots(CraftAction.CarefulSynthesis) && !Overshoots(CraftAction.BasicSynthesis)) Add(CraftAction.BasicSynthesis, ref list);
            Synthesis(CraftAction.CarefulSynthesis, ref list);
            Synthesis(CraftAction.RapidSynthesis, ref list);
            Synthesis(CraftAction.Groundwork, ref list);
            if (st.WasteNot == 0) Synthesis(CraftAction.PrudentSynthesis, ref list);
            if (proc) Synthesis(CraftAction.IntensiveSynthesis, ref list);
            if (st.Veneration <= 1 && left * 100L > s.BaseProgress * 180L) Add(CraftAction.Veneration, ref list);
        }
        if (wantQuality)
        {
            Add(CraftAction.DelicateSynthesis, ref list);
            Add(CraftAction.BasicTouch, ref list);
            if (st.Combo == Combo.BasicTouch)
            {
                Add(CraftAction.StandardTouch, ref list);
                Add(CraftAction.RefinedTouch, ref list);
            }
            Add(CraftAction.AdvancedTouch, ref list);
            // Expedience replaces Hasty Touch with Daring Touch.
            Add(st.Expedience > 0 ? CraftAction.DaringTouch : CraftAction.HastyTouch, ref list);
            Add(CraftAction.PreparatoryTouch, ref list);
            if (proc) Add(CraftAction.PreciseTouch, ref list);
            if (st.WasteNot == 0) Add(CraftAction.PrudentTouch, ref list);
            if (st.InnerQuiet == Simulator.MaxInnerQuiet) Add(CraftAction.TrainedFinesse, ref list);
            if (st.InnerQuiet >= 3) Add(CraftAction.ByregotsBlessing, ref list);
            if (st.GreatStrides <= 1) Add(CraftAction.GreatStrides, ref list);
            if (previous == CraftAction.QuickInnovation) return n;
            if (st.Innovation <= 1) Add(CraftAction.Innovation, ref list);
            if (st.QuickInnovationLeft > 0 && st.Innovation == 0) Add(CraftAction.QuickInnovation, ref list);
        }
        if (st.WasteNot <= 1)
        {
            Add(CraftAction.WasteNot, ref list);
            Add(CraftAction.WasteNot2, ref list);
        }
        if (st.Manipulation <= 3 && s.ManipulationUnlocked) Add(CraftAction.Manipulation, ref list);
        if (missing >= 20) Add(CraftAction.MastersMend, ref list);
        if (missing >= 35) Add(CraftAction.ImmaculateMend, ref list);
        Add(CraftAction.Observe, ref list);
        if (proc) Add(CraftAction.TricksOfTheTrade, ref list);
        if (st.TrainedPerfectionReady) Add(CraftAction.TrainedPerfection, ref list);
        if (st.SteadyHandLeft > 0 && st.SteadyHand == 0) Add(CraftAction.SteadyHand, ref list);
        if (st.CarefulObservationLeft > 0) Add(CraftAction.CarefulObservation, ref list);
        if (st.HeartAndSoulReady && !proc) Add(CraftAction.HeartAndSoul, ref list);
        return n;
    }
}

