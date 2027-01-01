// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
using PivotModel.Core;

namespace PivotModel.Solver;

/// <summary>
/// Encode the state after the action, before the next condition is revealed.
/// Express remaining progress and quality in base gains so gear changes do not require retraining.
/// Interpolate continuous features linearly between adjacent points.
/// </summary>
internal static class Encoder
{
    /// <summary>Maximum number of active inputs for one state.</summary>
    public const int MaxActive = 128;

    private sealed class Scale
    {
        private readonly float[] _knots, _inverse;
        private readonly byte[] _bucket;
        private readonly float _perUnit;
        public readonly int Offset;
        public int Count => _knots.Length;

        public Scale(ref int offset, float perUnit, params (float To, float Step)[] segments)
        {
            var k = new List<float> { 0 };
            foreach (var (to, step) in segments)
                while (k[^1] + step <= to + 1e-4f) k.Add(k[^1] + step);
            _knots = [.. k];
            _inverse = [.. k.Zip(k.Skip(1), (a, b) => 1 / (b - a))];
            _perUnit = perUnit;
            // Each cell spans at most one breakpoint because spacing is a multiple of the cell width.
            _bucket = [.. Enumerable.Range(0, (int)Math.Round(k[^1] * perUnit)).Select(i => (byte)(k.FindLastIndex(x => x <= (i + 0.001f) / perUnit)))];
            Offset = offset;
            offset += k.Count;
        }

        public void Add(float x, Span<int> index, Span<float> weight, ref int n)
        {
            var b = (int)(x * _perUnit);
            if (b >= _bucket.Length) { index[n] = Offset + _knots.Length - 1; weight[n++] = 1; return; }
            int i = _bucket[b];
            var f = (x - _knots[i]) * _inverse[i];
            index[n] = Offset + i; weight[n++] = 1 - f;
            index[n] = Offset + i + 1; weight[n++] = f;
        }
    }

    private static readonly Scale Quality, Progress, Durability, CP, Miracle, MaxDurability;
    private static readonly int InnerQuiet, StridesInnovation, WasteNot, Manipulation, Veneration, MuscleMemory, FinalAppraisal, Expedience, Perfection, Combos,
        NextSturdy, NextGood, NextPoor, NextNormal, Observations, Heart, Quick, Finishers, MiracleLeft, SteadyLeft, SteadyHand, Odds, StrongGood, Unlocks, Bans;
    /// <summary>Each action unlock or efficiency upgrade activates an additional level feature.</summary>
    private static readonly int[] UnlockLevels = [.. ActionInfo.All.ToArray().Select(a => (int)a.Level).Concat([31, 63, 82, 86, 94]).Where(l => l > 1).Distinct().Order()];
    /// <summary>Treat a level as locked when all actions unlocked there are disabled.</summary>
    private static bool Gone(CraftSpec s, int level)
    {
        var any = false;
        foreach (ref readonly var a in ActionInfo.All)
            if (a.Level == level) { if (!s.IsBanned(a.Action)) return false; any = true; }
        return any;
    }
    private static readonly int ManipulationLevel = ActionInfo.Of(CraftAction.Manipulation).Level;
    private const int MaxCharges = 4;
    private const float OddsScale = 4;
    public static readonly int Size;
    /// <summary>Match stored input blocks by name. Append new features at the end of existing blocks.</summary>
    public static readonly (string Name, int Offset, int Size)[] Layout;

    static Encoder()
    {
        var n = 0;
        var layout = new List<(string, int, int)>();
        Scale Line(string name, float perUnit, params (float, float)[] segments) { var from = n; var x = new Scale(ref n, perUnit, segments); layout.Add((name, from, n - from)); return x; }
        int Block(string name, int size) { layout.Add((name, n, size)); n += size; return n - size; }
        Quality = Line("Quality", 2, (24, 1), (50, 2), (102, 4), (150, 6));
        Progress = Line("Progress", 5, (6, 0.6f), (18, 1.2f), (42, 3), (66, 4));
        Durability = Line("Durability", 1, (80, 5));
        CP = Line("CP", 0.25f, (120, 8), (400, 20), (840, 40));
        Miracle = Line("Miracle", 1, (36, 4));
        MaxDurability = Line("MaxDurability", 1, (80, 10));
        InnerQuiet = Block("InnerQuiet", 11); StridesInnovation = Block("StridesInnovation", 6 * 7); WasteNot = Block("WasteNot", 11); Manipulation = Block("Manipulation", 11); Veneration = Block("Veneration", 7);
        MuscleMemory = Block("MuscleMemory", 8); FinalAppraisal = Block("FinalAppraisal", 2); Expedience = Block("Expedience", 1); Perfection = Block("Perfection", 2); Combos = Block("Combos", 4);
        NextSturdy = Block("NextSturdy", 1); NextGood = Block("NextGood", 1); NextPoor = Block("NextPoor", 1); NextNormal = Block("NextNormal", 1); Observations = Block("Observations", 4); Heart = Block("Heart", 2); Quick = Block("Quick", 1);
        Finishers = Block("Finishers", 3); MiracleLeft = Block("MiracleLeft", MaxCharges + 1); SteadyLeft = Block("SteadyLeft", MaxCharges + 1); SteadyHand = Block("SteadyHand", 6);
        Odds = Block("Odds", 11); StrongGood = Block("StrongGood", 1); Unlocks = Block("Unlocks", UnlockLevels.Length);
        Bans = Block("Bans", ActionInfo.All.Length);
        Layout = [.. layout];
        Size = n;
    }

    /// <summary>Compute condition odds, maximum durability, tool bonus, level and disabled actions once per craft.</summary>
    public static int EncodeCraft(CraftSpec s, Span<int> index, Span<float> weight)
    {
        var n = 0;
        MaxDurability.Add(s.MaxDurability, index, weight, ref n);
        for (var c = 0; c < s.ConditionOdds.Length; c++)
            if (s.ConditionOdds[c] > 0) { index[n] = Odds + c; weight[n++] = (float)s.ConditionOdds[c] * OddsScale; }
        if (s.GoodMultiplier > 1.6f) { index[n] = StrongGood; weight[n++] = 1; }
        for (var i = 0; i < UnlockLevels.Length && s.Level >= UnlockLevels[i]; i++)
        {
            // Manipulation requires its quest unlock.
            if (UnlockLevels[i] == ManipulationLevel && (!s.ManipulationUnlocked || s.IsBanned(CraftAction.Manipulation))) continue;
            if (s.Banned != 0 && Gone(s, UnlockLevels[i])) continue;
            index[n] = Unlocks + i; weight[n++] = 1;
        }
        // The level feature already represents Manipulation. Skip disabled actions the crafter cannot use.
        if (s.Banned != 0)
            foreach (ref readonly var a in ActionInfo.All)
                if (s.IsBanned(a.Action) && a.Action != CraftAction.Manipulation && s.Knows(a.Action)) { index[n] = Bans + (int)a.Action - 1; weight[n++] = 1; }
        return n;
    }

    /// <summary>
    /// Condition describes the next transition as defined by Planner.After. Return the active feature count.
    /// </summary>
    public static int Encode(CraftSpec s, in CraftState a, Span<int> index, Span<float> weight)
    {
        var n = 0;
        var left = s.MaxProgress - a.Progress;
        Quality.Add(Math.Max(0, s.MinimumQuality - a.Quality) / (float)s.BaseQuality, index, weight, ref n);
        Progress.Add(left / (float)s.BaseProgress, index, weight, ref n);
        Durability.Add(a.Durability, index, weight, ref n);
        CP.Add(a.CP, index, weight, ref n);

        void On(int i, Span<int> index, Span<float> weight) { index[n] = i; weight[n++] = 1; }
        On(InnerQuiet + a.InnerQuiet, index, weight);
        On(StridesInnovation + a.GreatStrides * 7 + a.Innovation, index, weight);
        On(WasteNot + a.WasteNot, index, weight);
        On(Manipulation + a.Manipulation, index, weight);
        On(Veneration + a.Veneration, index, weight);
        On(MuscleMemory + a.MuscleMemory, index, weight);
        On(Combos + (int)a.Combo, index, weight);
        if (a.FinalAppraisal > 0) On(FinalAppraisal + (a.FinalAppraisal > 1 ? 1 : 0), index, weight);
        if (a.Expedience > 0) On(Expedience, index, weight);
        if (a.TrainedPerfectionReady) On(Perfection, index, weight);
        if (a.TrainedPerfectionActive) On(Perfection + 1, index, weight);
        if (a.Condition == Condition.Sturdy) On(NextSturdy, index, weight);
        if (a.Condition == Condition.Good) On(NextGood, index, weight);
        if (a.Condition == Condition.Poor) On(NextPoor, index, weight);
        if (a.Condition == Planner.CertainlyNormal) On(NextNormal, index, weight);
        if (a.CarefulObservationLeft > 0) On(Observations + a.CarefulObservationLeft, index, weight);
        if (a.HeartAndSoulReady) On(Heart, index, weight);
        if (a.HeartAndSoulActive) On(Heart + 1, index, weight);
        if (a.QuickInnovationLeft > 0) On(Quick, index, weight);
        if (a.MaterialMiracleLeft > 0) On(MiracleLeft + Math.Min(MaxCharges, (int)a.MaterialMiracleLeft), index, weight);
        if (a.SteadyHandLeft > 0) On(SteadyLeft + Math.Min(MaxCharges, (int)a.SteadyHandLeft), index, weight);
        // Training covered up to three Steady Hand charges. Cap the estimate until the model is retrained.
        if (a.SteadyHand > 0) On(SteadyHand + Math.Min(3, (int)a.SteadyHand), index, weight);
        if (a.MaterialMiracleMs > 0) Miracle.Add(a.MaterialMiracleMs / 1250f, index, weight, ref n);
        // Check for an unbuffed finish with Basic Synthesis, Careful Synthesis or Groundwork.
        if (left * 100L <= s.BaseProgress * 120L) On(Finishers, index, weight);
        else if (left * 100L <= s.BaseProgress * 180L) On(Finishers + 1, index, weight);
        else if (left * 100L <= s.BaseProgress * 360L) On(Finishers + 2, index, weight);
        return n;
    }
}
