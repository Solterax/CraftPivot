// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
using System.Runtime.CompilerServices;

namespace PivotModel.Core;

internal enum CraftOutcome : byte
{
    InProgress,
    /// <summary>Durability depleted before completion.</summary>
    Broken,
    /// <summary>Progress complete but required quality or minimum collectability missed.</summary>
    BelowRequirement,
    /// <summary>Craft succeeded.</summary>
    Completed,
}

/// <summary>
/// Pure rules derive a new state from the previous state, action, success flag and next condition.
/// Only Step samples random values. The solver can enumerate outcomes directly.
/// </summary>
internal static class Simulator
{
    public const int MaxInnerQuiet = 10;
    /// <summary>Duration of Material Miracle.</summary>
    public const int MaterialMiracleDurationMs = 45_000;

    public static CraftState Initial(CraftSpec s) => new()
    {
        Step = 1,
        Durability = (short)s.MaxDurability,
        CP = (short)s.MaxCP,
        Quality = Math.Min(s.InitialQuality, s.MaxQuality),
        Condition = Condition.Normal,
        TrainedPerfectionReady = s.Level >= ActionInfo.Of(CraftAction.TrainedPerfection).Level && !s.IsBanned(CraftAction.TrainedPerfection),
        HeartAndSoulReady = s.Specialist && s.Level >= ActionInfo.Of(CraftAction.HeartAndSoul).Level && !s.IsBanned(CraftAction.HeartAndSoul),
        QuickInnovationLeft = (byte)(s.Specialist && s.Level >= ActionInfo.Of(CraftAction.QuickInnovation).Level && !s.IsBanned(CraftAction.QuickInnovation) ? 1 : 0),
        CarefulObservationLeft = (byte)(s.Specialist && s.Level >= ActionInfo.Of(CraftAction.CarefulObservation).Level && !s.IsBanned(CraftAction.CarefulObservation) ? 3 : 0),
        MaterialMiracleLeft = (byte)(s.IsBanned(CraftAction.MaterialMiracle) ? 0 : s.MaterialMiracleCharges),
        SteadyHandLeft = (byte)(s.IsBanned(CraftAction.SteadyHand) ? 0 : s.SteadyHandCharges),
    };

    public static CraftOutcome Outcome(CraftSpec s, in CraftState st)
    {
        if (st.Progress >= s.MaxProgress)
            return st.Quality >= s.MinimumQuality ? CraftOutcome.Completed : CraftOutcome.BelowRequirement;
        return st.Durability <= 0 ? CraftOutcome.Broken : CraftOutcome.InProgress;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsFinished(CraftSpec s, in CraftState st) => st.Progress >= s.MaxProgress || st.Durability <= 0;

    public static ActionError Check(CraftSpec s, in CraftState st, CraftAction a)
    {
        if (IsFinished(s, st))
            return ActionError.CraftFinished;
        if (s.Level < ActionInfo.Of(a).Level)
            return ActionError.LevelTooLow;
        if (s.IsBanned(a))
            return ActionError.Banned;

        var error = a switch
        {
            CraftAction.None => ActionError.NotAvailable,
            CraftAction.IntensiveSynthesis or CraftAction.PreciseTouch or CraftAction.TricksOfTheTrade
                => IsGood(st.Condition) || st.HeartAndSoulActive ? ActionError.None : ActionError.NeedsGood,
            CraftAction.PrudentSynthesis or CraftAction.PrudentTouch => st.WasteNot == 0 ? ActionError.None : ActionError.WasteNotActive,
            CraftAction.MuscleMemory or CraftAction.Reflect => st.Step == 1 ? ActionError.None : ActionError.FirstStepOnly,
            CraftAction.TrainedEye => st.Step != 1 ? ActionError.FirstStepOnly : s.TrainedEyeAllowed ? ActionError.None : ActionError.RecipeNotEligible,
            CraftAction.TrainedFinesse => st.InnerQuiet == MaxInnerQuiet ? ActionError.None : ActionError.NeedsInnerQuiet,
            CraftAction.ByregotsBlessing => st.InnerQuiet > 0 ? ActionError.None : ActionError.NeedsInnerQuiet,
            CraftAction.DaringTouch => st.Expedience > 0 ? ActionError.None : ActionError.NeedsExpedience,
            CraftAction.Manipulation => s.ManipulationUnlocked ? ActionError.None : ActionError.NotAvailable,
            CraftAction.TrainedPerfection => st.TrainedPerfectionReady ? ActionError.None : ActionError.NoChargesLeft,
            CraftAction.CarefulObservation => !s.Specialist ? ActionError.NotAvailable : st.CarefulObservationLeft > 0 ? ActionError.None : ActionError.NoChargesLeft,
            CraftAction.HeartAndSoul => !s.Specialist ? ActionError.NotAvailable : st.HeartAndSoulReady ? ActionError.None : ActionError.NoChargesLeft,
            CraftAction.QuickInnovation => !s.Specialist ? ActionError.NotAvailable : st.QuickInnovationLeft == 0 ? ActionError.NoChargesLeft
                : st.Innovation > 0 ? ActionError.InnovationActive : ActionError.None,
            CraftAction.MaterialMiracle => s.MaterialMiracleCharges == 0 ? ActionError.NotAvailable
                : st.MaterialMiracleLeft > 0 && st.MaterialMiracleMs <= 0 ? ActionError.None : ActionError.NoChargesLeft,
            CraftAction.SteadyHand => s.SteadyHandCharges == 0 ? ActionError.NotAvailable : st.SteadyHandLeft > 0 ? ActionError.None : ActionError.NoChargesLeft,
            _ => ActionError.None,
        };
        if (error != ActionError.None)
            return error;
        return st.CP >= CPCost(st, a) ? ActionError.None : ActionError.NotEnoughCP;
    }

    private static bool IsGood(Condition c) => c is Condition.Good or Condition.Excellent;

    public static int CPCost(in CraftState st, CraftAction a)
    {
        int cost = a switch
        {
            CraftAction.StandardTouch when st.Combo == Combo.BasicTouch => 18,
            CraftAction.AdvancedTouch when st.Combo is Combo.StandardTouch or Combo.Observe => 18,
            _ => ActionInfo.Of(a).CP,
        };
        return st.Condition == Condition.Pliant ? (cost + 1) / 2 : cost;
    }

    public static int DurabilityCost(in CraftState st, CraftAction a)
    {
        int cost = ActionInfo.Of(a).Durability;
        if (cost == 0 || st.TrainedPerfectionActive)
            return 0;
        if (st.WasteNot > 0)
            cost = (cost + 1) / 2;
        if (st.Condition is Condition.Sturdy or Condition.Robust)
            cost = (cost + 1) / 2;
        return cost;
    }

    /// <summary>Success probability from zero to one.</summary>
    public static double SuccessRate(in CraftState st, CraftAction a)
    {
        int p = ActionInfo.Of(a).SuccessPercent;
        if (p == 100 || st.SteadyHand > 0)
            return 1;
        return (st.Condition == Condition.Centered ? p + 25 : p) / 100.0;
    }

    /// <summary>Progress gain on success before capping at recipe difficulty.</summary>
    public static int ProgressGain(CraftSpec s, in CraftState st, CraftAction a)
    {
        int efficiency = a switch
        {
            CraftAction.BasicSynthesis => s.Level >= 31 ? 120 : 100,
            CraftAction.CarefulSynthesis => s.Level >= 82 ? 180 : 150,
            CraftAction.RapidSynthesis => s.Level >= 63 ? 500 : 250,
            CraftAction.Groundwork => (s.Level >= 86 ? 360 : 300) / (st.Durability >= DurabilityCost(st, a) ? 1 : 2),
            CraftAction.IntensiveSynthesis => 400,
            CraftAction.PrudentSynthesis => 180,
            CraftAction.MuscleMemory => 300,
            CraftAction.DelicateSynthesis => s.Level >= 94 ? 150 : 100,
            _ => 0,
        };
        if (efficiency == 0)
            return 0;
        // Use integer arithmetic and round down only at the end. Add buffs and multiply by the condition.
        var buff = 2 + (st.MuscleMemory > 0 ? 2 : 0) + (st.Veneration > 0 ? 1 : 0);
        var condition = st.Condition == Condition.Malleable ? 3 : 2;
        return (int)((long)s.BaseProgress * efficiency * buff * condition / 400);
    }

    /// <summary>Quality gain on success before capping at maximum quality.</summary>
    public static int QualityGain(CraftSpec s, in CraftState st, CraftAction a)
    {
        int efficiency = a switch
        {
            CraftAction.BasicTouch or CraftAction.HastyTouch or CraftAction.PrudentTouch or CraftAction.TrainedFinesse
                or CraftAction.RefinedTouch or CraftAction.DelicateSynthesis => 100,
            CraftAction.StandardTouch => 125,
            CraftAction.AdvancedTouch or CraftAction.DaringTouch or CraftAction.PreciseTouch => 150,
            CraftAction.PreparatoryTouch => 200,
            CraftAction.Reflect => 300,
            CraftAction.ByregotsBlessing => 100 + 20 * st.InnerQuiet,
            CraftAction.TrainedEye => -1,
            _ => 0,
        };
        if (efficiency == 0)
            return 0;
        if (efficiency < 0)
            return s.MaxQuality;

        // Preserve single precision and multiplication order. Preparatory Touch can differ by one at integer boundaries.
        // Base 430 with Inner Quiet 3 and Innovation gives 1676. Exact arithmetic gives 1677.
        // Base 300 with Inner Quiet 3, Great Strides, Innovation and Good gives 2925. Applying Good after Inner Quiet gives 2924 (issue #5).
        var buff = 1f + (st.GreatStrides > 0 ? 1f : 0f) + (st.Innovation > 0 ? 0.5f : 0f);
        var innerQuiet = 1f + st.InnerQuiet / 10f;
        var condition = st.Condition switch
        {
            Condition.Good => s.GoodMultiplier,
            Condition.Excellent => 4f,
            Condition.Poor => 0.5f,
            _ => 1f,
        };
        if (!s.Rules.SinglePrecisionQuality)
            return (int)((long)s.BaseQuality * efficiency * (int)(buff * 2) * (10 + st.InnerQuiet) * (int)(condition * 4) / 8000);
        var q = s.BaseQuality * (float)efficiency / 100f;
        q *= buff;
        q *= condition;
        q *= innerQuiet;
        return (int)q;
    }

    /// <summary>Whether the condition changes after this action.</summary>
    public static bool ChangesCondition(CraftSpec s, CraftAction a) => !ActionInfo.Of(a).Has(ActionTraits.Free) || a == CraftAction.CarefulObservation
        || a == CraftAction.MaterialMiracle && s.Rules.MiracleChangesConditionAtOnce;

    /// <summary>Next condition probabilities indexed by Condition.</summary>
    public static ReadOnlySpan<double> NextConditionOdds(CraftSpec s, in CraftState st, CraftAction a)
    {
        if (!ChangesCondition(s, a))
            return s.Certain(st.Condition);
        return MiracleActiveAfter(st, a) ? s.MiracleOdds : s.OddsAfter(st.Condition);
    }

    // Action duration determines how many steps fit within Material Miracle's 45 seconds.
    private static int DurationMs(CraftAction a) => (int)(ActionInfo.Of(a).Seconds * 1000);

    private static bool MiracleActiveAfter(in CraftState st, CraftAction a) => a == CraftAction.MaterialMiracle || st.MaterialMiracleMs > DurationMs(a);

    /// <summary>
    /// Call Check before applying an action. Use next only when the condition changes.
    /// </summary>
    public static CraftState Apply(CraftSpec s, in CraftState st, CraftAction a, bool success, Condition next)
    {
        ref readonly var info = ref ActionInfo.Of(a);
        var free = info.Has(ActionTraits.Free);
        var n = st;

        // Pay action costs.
        n.CP = (short)(st.CP - CPCost(st, a));
        n.Durability = (short)Math.Max(0, st.Durability - DurabilityCost(st, a));
        if (info.Durability > 0)
            n.TrainedPerfectionActive = false;

        // Apply progress and quality.
        if (success)
        {
            var progress = ProgressGain(s, st, a);
            if (progress > 0)
            {
                n.MuscleMemory = 0;
                n.Progress = Math.Min(st.Progress + progress, s.MaxProgress);
                if (n.Progress >= s.MaxProgress && st.FinalAppraisal > 0)
                {
                    n.Progress = s.MaxProgress - 1;
                    n.FinalAppraisal = 0;
                }
            }
            if (info.Has(ActionTraits.Quality))
            {
                n.Quality = Math.Min(st.Quality + QualityGain(s, st, a), s.MaxQuality);
                n.GreatStrides = 0;
                n.InnerQuiet = (byte)InnerQuietAfter(s, st, a);
            }
        }

        // Consume Heart and Soul only when needed. Preserve it on naturally favorable conditions.
        if (st.HeartAndSoulActive && !IsGood(st.Condition) && a is CraftAction.IntensiveSynthesis or CraftAction.PreciseTouch or CraftAction.TricksOfTheTrade)
            n.HeartAndSoulActive = false;

        if (IsFinished(s, n))
        {
            if (!free) n.Step++;
            n.Combo = Combo.None;
            return n;
        }

        // At step end, restore durability from Manipulation and tick buffs.
        if (!free)
        {
            n.Step++;
            if (st.Manipulation > 0 && a != CraftAction.Manipulation)
                n.Durability = (short)Math.Min(s.MaxDurability, n.Durability + 5);
            Tick(ref n.WasteNot); Tick(ref n.Manipulation); Tick(ref n.GreatStrides); Tick(ref n.Innovation); Tick(ref n.Veneration);
            Tick(ref n.MuscleMemory); Tick(ref n.FinalAppraisal); Tick(ref n.SteadyHand); Tick(ref n.Expedience);
        }

        else if (s.Rules.FreeActionsClearExpedience) n.Expedience = 0;

        // Apply new effects.
        var extra = st.Condition == Condition.Primed ? 2 : 0;
        switch (a)
        {
            case CraftAction.WasteNot: n.WasteNot = (byte)(4 + extra); break;
            case CraftAction.WasteNot2: n.WasteNot = (byte)(8 + extra); break;
            case CraftAction.Manipulation: n.Manipulation = (byte)(8 + extra); break;
            case CraftAction.GreatStrides: n.GreatStrides = (byte)(3 + extra); break;
            case CraftAction.Innovation: n.Innovation = (byte)(4 + extra); break;
            case CraftAction.Veneration: n.Veneration = (byte)(4 + extra); break;
            case CraftAction.MuscleMemory: n.MuscleMemory = (byte)(5 + extra); break;
            case CraftAction.FinalAppraisal: n.FinalAppraisal = (byte)(5 + extra); break;
            case CraftAction.QuickInnovation: n.Innovation = (byte)(1 + extra); n.QuickInnovationLeft--; break;
            case CraftAction.HeartAndSoul: n.HeartAndSoulActive = true; n.HeartAndSoulReady = false; break;
            case CraftAction.CarefulObservation: n.CarefulObservationLeft--; break;
            case CraftAction.TrainedPerfection: n.TrainedPerfectionActive = true; n.TrainedPerfectionReady = false; break;
            case CraftAction.SteadyHand: n.SteadyHand = (byte)(3 + (s.Rules.PrimedExtendsSteadyHand ? extra : 0)); n.SteadyHandLeft--; break;
            case CraftAction.MastersMend: n.Durability = (short)Math.Min(s.MaxDurability, n.Durability + 30); break;
            case CraftAction.ImmaculateMend: n.Durability = (short)s.MaxDurability; break;
            case CraftAction.TricksOfTheTrade: n.CP = (short)Math.Min(s.MaxCP, n.CP + 20); break;
            // Hasty Touch cannot refresh active Expedience (raphael-rs #357).
            case CraftAction.HastyTouch when success && s.Level >= 96 && st.Expedience == 0: n.Expedience = 1; break;
        }

        n.MaterialMiracleMs = Math.Max(0, st.MaterialMiracleMs - DurationMs(a));
        if (a == CraftAction.MaterialMiracle)
        {
            n.MaterialMiracleMs = MaterialMiracleDurationMs;
            n.MaterialMiracleLeft--;
        }

        if (!free || s.Rules.FreeActionsBreakCombo)
            n.Combo = ComboAfter(s, st, a);
        if (ChangesCondition(s, a))
            n.Condition = next;
        return n;
    }

    private static int InnerQuietAfter(CraftSpec s, in CraftState st, CraftAction a)
    {
        if (a == CraftAction.ByregotsBlessing || s.Level < 11)
            return 0;
        var gain = a switch
        {
            CraftAction.PreparatoryTouch or CraftAction.PreciseTouch or CraftAction.Reflect => 2,
            CraftAction.RefinedTouch when st.Combo == Combo.BasicTouch => 2,
            _ => 1,
        };
        return Math.Min(MaxInnerQuiet, st.InnerQuiet + gain);
    }

    private static Combo ComboAfter(CraftSpec s, in CraftState st, CraftAction a) => a switch
    {
        CraftAction.BasicTouch => Combo.BasicTouch,
        // Advanced Touch requires Standard Touch to have been part of a combo.
        CraftAction.StandardTouch when st.Combo == Combo.BasicTouch || s.Rules.LooseAdvancedTouchCombo => Combo.StandardTouch,
        CraftAction.Observe => Combo.Observe,
        _ => Combo.None,
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Tick(ref byte turns)
    {
        if (turns > 0) turns--;
    }

    /// <summary>Draw success and the next condition. Always consume two draws to keep comparisons reproducible.</summary>
    public static CraftState Step(CraftSpec s, in CraftState st, CraftAction a, ref Rng rng)
        => Step(s, st, a, rng.NextDouble(), rng.NextDouble(), out _);

    public static CraftState Step(CraftSpec s, in CraftState st, CraftAction a, double successRoll, double conditionRoll, out bool success)
    {
        success = successRoll < SuccessRate(st, a);
        return Apply(s, st, a, success, Pick(NextConditionOdds(s, st, a), conditionRoll));
    }

    private static Condition Pick(ReadOnlySpan<double> odds, double roll)
    {
        var last = Condition.Normal;
        for (var i = 0; i < odds.Length; i++)
        {
            if (odds[i] <= 0) continue;
            last = (Condition)i;
            roll -= odds[i];
            if (roll < 0) break;
        }
        return last;
    }
}
