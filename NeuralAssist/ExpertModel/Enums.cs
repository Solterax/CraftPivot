// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
namespace PivotModel.Core;

/// <summary>Game condition IDs correspond to bit positions in ConditionsFlag.</summary>
internal enum Condition : byte
{
    /// <summary>Normal condition.</summary>
    Normal = 0,
    /// <summary>Good multiplies quality by 1.5 or 1.75 and enables Precise Touch, Intensive Synthesis and Tricks of the Trade.</summary>
    Good = 1,
    /// <summary>Excellent quadruples quality and forces Poor next.</summary>
    Excellent = 2,
    /// <summary>Poor halves quality.</summary>
    Poor = 3,
    /// <summary>Centered adds 25 percentage points to success chance.</summary>
    Centered = 4,
    /// <summary>Sturdy halves durability cost.</summary>
    Sturdy = 5,
    /// <summary>Pliant halves CP cost.</summary>
    Pliant = 6,
    /// <summary>Malleable multiplies progress by 1.5.</summary>
    Malleable = 7,
    /// <summary>Primed extends new buffs by two steps.</summary>
    Primed = 8,
    /// <summary>Good Omen forces Good next.</summary>
    GoodOmen = 9,
    /// <summary>Robust halves durability cost and forces Sturdy next.</summary>
    Robust = 10,
}

internal enum CraftAction : byte
{
    None,
    // Progress
    BasicSynthesis, CarefulSynthesis, RapidSynthesis, Groundwork, IntensiveSynthesis, PrudentSynthesis, MuscleMemory,
    // Quality
    BasicTouch, StandardTouch, AdvancedTouch, HastyTouch, DaringTouch, PreparatoryTouch, PreciseTouch, PrudentTouch,
    TrainedFinesse, RefinedTouch, Reflect, ByregotsBlessing, TrainedEye,
    // Progress and quality
    DelicateSynthesis,
    // Buffs and recovery
    Veneration, Innovation, GreatStrides, WasteNot, WasteNot2, Manipulation, MastersMend, ImmaculateMend,
    TricksOfTheTrade, Observe, FinalAppraisal, TrainedPerfection,
    // Specialist actions
    CarefulObservation, HeartAndSoul, QuickInnovation,
    // Cosmic Exploration mission actions
    MaterialMiracle, SteadyHand,
}

/// <summary>Combo eligibility left by the preceding action.</summary>
internal enum Combo : byte { None, BasicTouch, StandardTouch, Observe }

internal enum ActionError : byte
{
    None,
    CraftFinished,
    LevelTooLow,
    /// <summary>Missing Manipulation unlock, specialist status or mission action.</summary>
    NotAvailable,
    NotEnoughCP,
    /// <summary>Opening step only.</summary>
    FirstStepOnly,
    /// <summary>Requires Good, Excellent or Heart and Soul.</summary>
    NeedsGood,
    /// <summary>Unavailable during Waste Not.</summary>
    WasteNotActive,
    /// <summary>Insufficient Inner Quiet stacks.</summary>
    NeedsInnerQuiet,
    /// <summary>Requires Expedience.</summary>
    NeedsExpedience,
    /// <summary>No charges left or effect already active.</summary>
    NoChargesLeft,
    /// <summary>Unavailable during Innovation.</summary>
    InnovationActive,
    /// <summary>This recipe does not allow Trained Eye.</summary>
    RecipeNotEligible,
    /// <summary>Disabled by configuration.</summary>
    Banned,
}
