// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
using System.Runtime.InteropServices;

namespace PivotModel.Core;

/// <summary>Complete craft state. Value semantics allow copying, comparison and use as a dictionary key.</summary>
[StructLayout(LayoutKind.Auto)]
internal record struct CraftState
{
    public int Progress;
    public int Quality;
    public short Durability;
    public short CP;
    /// <summary>One-based step number. Free actions leave this unchanged.</summary>
    public short Step;
    public Condition Condition;
    public Combo Combo;

    public byte InnerQuiet;
    public byte WasteNot;
    public byte Manipulation;
    public byte GreatStrides;
    public byte Innovation;
    public byte Veneration;
    public byte MuscleMemory;
    public byte FinalAppraisal;
    public byte SteadyHand;
    /// <summary>Expedience enables Daring Touch after a successful Hasty Touch.</summary>
    public byte Expedience;

    public bool TrainedPerfectionReady;
    public bool TrainedPerfectionActive;
    public bool HeartAndSoulReady;
    public bool HeartAndSoulActive;
    public byte QuickInnovationLeft;
    public byte CarefulObservationLeft;
    public byte MaterialMiracleLeft;
    public byte SteadyHandLeft;
    /// <summary>Material Miracle time remaining in milliseconds.</summary>
    public int MaterialMiracleMs;

    public override readonly string ToString()
    {
        var b = new System.Text.StringBuilder($"#{Step} {Text.Of(Condition)} Progress {Progress} Quality {Quality} Durability {Durability} CP {CP}");
        void Add(string n, int v) { if (v > 0) b.Append($" {n} {v}"); }
        Add("Inner Quiet", InnerQuiet); Add("Waste Not", WasteNot); Add("Manipulation", Manipulation); Add("Great Strides", GreatStrides); Add("Innovation", Innovation);
        Add("Veneration", Veneration); Add("Muscle Memory", MuscleMemory); Add("Final Appraisal", FinalAppraisal); Add("Stellar Steady Hand", SteadyHand); Add("Expedience", Expedience);
        if (TrainedPerfectionActive) b.Append(" Trained Perfection");
        if (HeartAndSoulActive) b.Append(" Heart and Soul");
        if (MaterialMiracleMs > 0) b.Append($" Material Miracle {MaterialMiracleMs / 1000.0:0.0}s");
        return b.ToString();
    }
}

/// <summary>Deterministic SplitMix64 generator for reproducible seeds across machines.</summary>
internal struct Rng(ulong seed)
{
    private ulong _s = seed;

    public ulong NextUInt64()
    {
        var z = _s += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>[0, 1)</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    public int Next(int maxExclusive) => (int)(NextDouble() * maxExclusive);
}

internal static class Text
{
    private static readonly string[] Conditions = ["Normal", "Good", "Excellent", "Poor", "Centered", "Sturdy", "Pliant", "Malleable", "Primed", "Good Omen", "Robust"];
    public static string Of(Condition c) => Conditions[(int)c];

    public static Condition ParseCondition(string s)
    {
        var i = Array.IndexOf(Conditions, s.Trim());
        return i >= 0 ? (Condition)i : Enum.Parse<Condition>(s, true);
    }

    public static string Of(ActionError e) => e switch
    {
        ActionError.None => "Available",
        ActionError.CraftFinished => "Craft finished",
        ActionError.LevelTooLow => "Level too low",
        ActionError.NotAvailable => "Action unavailable for this crafter or mission",
        ActionError.NotEnoughCP => "Insufficient CP",
        ActionError.FirstStepOnly => "First step only",
        ActionError.NeedsGood => "Requires Good or Excellent",
        ActionError.WasteNotActive => "Unavailable during Waste Not",
        ActionError.NeedsInnerQuiet => "Insufficient Inner Quiet stacks",
        ActionError.NeedsExpedience => "Requires Expedience",
        ActionError.NoChargesLeft => "No charges left or effect still active",
        ActionError.InnovationActive => "Unavailable during Innovation",
        ActionError.RecipeNotEligible => "Recipe ineligible",
        ActionError.Banned => "Disabled",
        _ => e.ToString(),
    };
}
