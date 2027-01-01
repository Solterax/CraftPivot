// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
namespace PivotModel.Core;

/// <summary>Immutable recipe, crafter stats and condition probabilities shared across threads.</summary>
internal sealed class CraftSpec
{
    private static int _count;
    /// <summary>Instance identifier for cache lookups.</summary>
    public readonly int Serial = Interlocked.Increment(ref _count);

    public required int MaxProgress { get; init; }
    public required int MaxQuality { get; init; }
    public required int MaxDurability { get; init; }
    public required int MaxCP { get; init; }
    public required int BaseProgress { get; init; }
    public required int BaseQuality { get; init; }
    public required int Level { get; init; }

    /// <summary>Required quality or the minimum collectability tier for a successful craft.</summary>
    public int MinimumQuality { get; init; }
    /// <summary>Quality thresholds for the three collectability tiers. Zero indicates an absent tier.</summary>
    public (int Low, int Mid, int High) Tiers { get; init; }
    public int InitialQuality { get; init; }
    public bool Expert { get; init; }
    public bool Specialist { get; init; }
    public bool ManipulationUnlocked { get; init; } = true;
    public bool TrainedEyeAllowed { get; init; }
    /// <summary>Quality multiplier on Good, either 1.5 or 1.75.</summary>
    public float GoodMultiplier { get; init; } = 1.5f;
    public int MaterialMiracleCharges { get; init; }
    public int SteadyHandCharges { get; init; }

    /// <summary>Bit n disables CraftAction n independently of level, specialist status and Manipulation unlocks.</summary>
    public ulong Banned { get; init; }
    public bool IsBanned(CraftAction a) => (Banned >> (int)a & 1) != 0;

    /// <summary>Whether the crafter has the action for this recipe before applying disabled actions.</summary>
    public bool Knows(CraftAction a)
    {
        ref readonly var i = ref ActionInfo.Of(a);
        return a != CraftAction.None && Level >= i.Level && (Specialist || !i.Has(ActionTraits.Specialist)) && a switch
        {
            CraftAction.Manipulation => ManipulationUnlocked,
            CraftAction.TrainedEye => TrainedEyeAllowed,
            CraftAction.MaterialMiracle => MaterialMiracleCharges > 0,
            CraftAction.SteadyHand => SteadyHandCharges > 0,
            _ => true,
        };
    }
    public bool CanUse(CraftAction a) => Knows(a) && !IsBanned(a);

    public RuleOptions Rules { get; init; } = RuleOptions.Default;

    /// <summary>Success probability traded for each extra second. Null uses the solver default.</summary>
    public float? TimePrice { get; init; }
    public bool AdaptiveExpert { get; init; }

    /// <summary>
    /// Tier requirements and incremental values in ascending quality order.
    /// Null targets only the highest tier.
    /// </summary>
    public (CraftSpec Goal, float Gain)[]? Ladder { get; init; }
    /// <summary>Minimum quality needed for any reward.</summary>
    public int LowestQuality => Ladder is [var first, ..] ? first.Goal.MinimumQuality : MinimumQuality;

    private readonly double[][] _after = new double[Conditions][];
    private const int Conditions = 11;
    private static readonly double[][] Fixed = [.. Enumerable.Range(0, Conditions).Select(i => One((Condition)i))];

    /// <summary>Condition probabilities indexed by Condition. The entries sum to one.</summary>
    public required double[] ConditionOdds
    {
        get => _after[0];
        init
        {
            if (value.Length != Conditions || value.Any(p => p < 0) || Math.Abs(value.Sum() - 1) > 1e-9)
                throw new ArgumentException("Expected 11 condition probabilities that sum to one.");
            Array.Fill(_after, value);
            _after[(int)Condition.Excellent] = Fixed[(int)Condition.Poor];
            _after[(int)Condition.Poor] = Fixed[(int)Condition.Normal];
            _after[(int)Condition.GoodOmen] = Fixed[(int)Condition.Good];
            _after[(int)Condition.Robust] = Fixed[(int)Condition.Sturdy];
        }
    }

    /// <summary>Copy with the specified overrides. The goal sets the required quality.</summary>
    public CraftSpec With(double[]? odds = null, RuleOptions? rules = null, int? goal = null, int? maxProgress = null, int? maxQuality = null, int? maxDurability = null,
        int? miracles = null, int? steadyHands = null, (CraftSpec Goal, float Gain)[]? ladder = null, ulong? banned = null, float? timePrice = null) => new()
    {
        MaxProgress = maxProgress ?? MaxProgress, MaxQuality = maxQuality ?? MaxQuality, MaxDurability = maxDurability ?? MaxDurability, MaxCP = MaxCP,
        BaseProgress = BaseProgress, BaseQuality = BaseQuality, Level = Level, MinimumQuality = goal ?? MinimumQuality, Tiers = Tiers, InitialQuality = InitialQuality,
        Expert = Expert, Specialist = Specialist, ManipulationUnlocked = ManipulationUnlocked, TrainedEyeAllowed = TrainedEyeAllowed, GoodMultiplier = GoodMultiplier,
        MaterialMiracleCharges = miracles ?? MaterialMiracleCharges, SteadyHandCharges = steadyHands ?? SteadyHandCharges, Rules = rules ?? Rules,
        AdaptiveExpert = AdaptiveExpert, Ladder = ladder, Banned = banned ?? Banned, TimePrice = timePrice ?? TimePrice,
        GoodReturnsToNormal = !Expert || (rules ?? Rules).ExpertGoodReturnsToNormal, ConditionOdds = odds ?? ConditionOdds,
    };

    /// <summary>Good always leads to Normal on ordinary recipes. Expert recipes can use a different rule.</summary>
    public required bool GoodReturnsToNormal { get; init; }

    /// <summary>Material Miracle provides six favorable conditions, assumed equally likely.</summary>
    public double[] MiracleOdds { get; } = Uniform(Condition.Good, Condition.Centered, Condition.Sturdy, Condition.Pliant, Condition.Malleable, Condition.Primed);

    public ReadOnlySpan<double> OddsAfter(Condition c) => c == Condition.Good && GoodReturnsToNormal ? Fixed[0] : _after[(int)c];
    public ReadOnlySpan<double> Certain(Condition c) => Fixed[(int)c];

    private static double[] One(Condition c) { var r = new double[Conditions]; r[(int)c] = 1; return r; }
    private static double[] Uniform(params Condition[] cs) { var r = new double[Conditions]; foreach (var c in cs) r[(int)c] = 1.0 / cs.Length; return r; }

}
