// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
namespace PivotModel.Core;

/// <summary>
/// Configurable rules for mechanics that still need in-game verification.
/// </summary>
internal sealed record RuleOptions
{
    public static readonly RuleOptions Default = new();

    /// <summary>Single-precision quality arithmetic follows observed multiplication order. Exact integer arithmetic can differ by one.</summary>
    public bool SinglePrecisionQuality { get; init; } = true;
    /// <summary>Force Normal after Good on expert recipes. Craftimizer and BestCraft assume this, while Artisan samples differ.</summary>
    public bool ExpertGoodReturnsToNormal { get; init; }
    /// <summary>Allow the 18 CP Advanced Touch discount after an unchained Standard Touch, as in Artisan.</summary>
    public bool LooseAdvancedTouchCombo { get; init; }
    /// <summary>Free actions interrupt combos.</summary>
    public bool FreeActionsBreakCombo { get; init; } = true;
    /// <summary>Primed extends Stellar Steady Hand from three to five steps, observed in game on 2026-12-29.</summary>
    public bool PrimedExtendsSteadyHand { get; init; } = true;
    /// <summary>Material Miracle changes the condition immediately instead of waiting for the next step.</summary>
    public bool MiracleChangesConditionAtOnce { get; init; } = true;
    /// <summary>Free actions clear Expedience in Artisan. The client description suggests retention, pending verification.</summary>
    public bool FreeActionsClearExpedience { get; init; }
}
