// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
namespace PivotModel.Core;

[Flags]
internal enum ActionTraits : ushort
{
    None = 0,
    Progress = 1,
    Quality = 2,
    /// <summary>Free actions do not advance the step, tick buffs or trigger Manipulation.</summary>
    Free = 4,
    Specialist = 8,
    Mission = 16,
    /// <summary>Long actions have both a start and a finish animation. Most buffs have only a finish animation.</summary>
    Long = 32,
}

/// <summary>Static action data. Simulator applies level-dependent efficiencies.</summary>
internal readonly record struct ActionInfo(CraftAction Action, uint GameId, string Name, byte Level, short CP, byte Durability, byte SuccessPercent, ActionTraits Traits)
{
    public bool Has(ActionTraits t) => (Traits & t) != 0;

    /// <summary>Estimated seconds until the next action, excluding network latency. These community timings need in-game calibration.</summary>
    public float Seconds => Has(ActionTraits.Long) ? 2.5f : 1.25f;

    /// <summary>Wait time in seconds for macros.</summary>
    public int MacroWait => Has(ActionTraits.Long) ? 3 : 2;

    private const ActionTraits P = ActionTraits.Progress, Q = ActionTraits.Quality, L = ActionTraits.Long, F = ActionTraits.Free, S = ActionTraits.Specialist, M = ActionTraits.Mission;

    // IDs refer to Carpenter actions. The upstream self-test checks levels and CP costs against data/actions.tsv.
    private static readonly ActionInfo[] Table = Build(
        new(CraftAction.None, 0, "None", 0, 0, 0, 100, ActionTraits.None),
        new(CraftAction.BasicSynthesis, 100001, "Basic Synthesis", 1, 0, 10, 100, P | L),
        new(CraftAction.CarefulSynthesis, 100203, "Careful Synthesis", 62, 7, 10, 100, P | L),
        new(CraftAction.RapidSynthesis, 100363, "Rapid Synthesis", 9, 0, 10, 50, P | L),
        new(CraftAction.Groundwork, 100403, "Groundwork", 72, 18, 20, 100, P | L),
        new(CraftAction.IntensiveSynthesis, 100315, "Intensive Synthesis", 78, 6, 10, 100, P | L),
        new(CraftAction.PrudentSynthesis, 100427, "Prudent Synthesis", 88, 18, 5, 100, P | L),
        new(CraftAction.MuscleMemory, 100379, "Muscle Memory", 54, 6, 10, 100, P | L),
        new(CraftAction.BasicTouch, 100002, "Basic Touch", 5, 18, 10, 100, Q | L),
        new(CraftAction.StandardTouch, 100004, "Standard Touch", 18, 32, 10, 100, Q | L),
        new(CraftAction.AdvancedTouch, 100411, "Advanced Touch", 68, 46, 10, 100, Q | L),
        new(CraftAction.HastyTouch, 100355, "Hasty Touch", 9, 0, 10, 60, Q | L),
        new(CraftAction.DaringTouch, 100451, "Daring Touch", 96, 0, 10, 60, Q | L),
        new(CraftAction.PreparatoryTouch, 100299, "Preparatory Touch", 71, 40, 20, 100, Q | L),
        new(CraftAction.PreciseTouch, 100128, "Precise Touch", 53, 18, 10, 100, Q | L),
        new(CraftAction.PrudentTouch, 100227, "Prudent Touch", 66, 25, 5, 100, Q | L),
        new(CraftAction.TrainedFinesse, 100435, "Trained Finesse", 90, 32, 0, 100, Q | L),
        new(CraftAction.RefinedTouch, 100443, "Refined Touch", 92, 24, 10, 100, Q | L),
        new(CraftAction.Reflect, 100387, "Reflect", 69, 6, 10, 100, Q | L),
        new(CraftAction.ByregotsBlessing, 100339, "Byregot's Blessing", 50, 24, 10, 100, Q | L),
        new(CraftAction.TrainedEye, 100283, "Trained Eye", 80, 250, 0, 100, Q | L),
        new(CraftAction.DelicateSynthesis, 100323, "Delicate Synthesis", 76, 32, 10, 100, P | Q | L),
        new(CraftAction.Veneration, 19297, "Veneration", 15, 18, 0, 100, ActionTraits.None),
        new(CraftAction.Innovation, 19004, "Innovation", 26, 18, 0, 100, ActionTraits.None),
        new(CraftAction.GreatStrides, 260, "Great Strides", 21, 32, 0, 100, ActionTraits.None),
        new(CraftAction.WasteNot, 4631, "Waste Not", 15, 56, 0, 100, ActionTraits.None),
        new(CraftAction.WasteNot2, 4639, "Waste Not II", 47, 98, 0, 100, ActionTraits.None),
        new(CraftAction.Manipulation, 4574, "Manipulation", 65, 96, 0, 100, ActionTraits.None),
        new(CraftAction.MastersMend, 100003, "Master's Mend", 7, 88, 0, 100, L),
        new(CraftAction.ImmaculateMend, 100467, "Immaculate Mend", 98, 112, 0, 100, L),
        new(CraftAction.TricksOfTheTrade, 100371, "Tricks of the Trade", 13, 0, 0, 100, L),
        new(CraftAction.Observe, 100010, "Observe", 13, 7, 0, 100, L),
        new(CraftAction.FinalAppraisal, 19012, "Final Appraisal", 42, 1, 0, 100, F),
        new(CraftAction.TrainedPerfection, 100475, "Trained Perfection", 100, 0, 0, 100, L),
        new(CraftAction.CarefulObservation, 100395, "Careful Observation", 55, 0, 0, 100, F | S | L),
        new(CraftAction.HeartAndSoul, 100419, "Heart and Soul", 86, 0, 0, 100, F | S | L),
        new(CraftAction.QuickInnovation, 100459, "Quick Innovation", 96, 0, 0, 100, F | S | L),
        new(CraftAction.MaterialMiracle, 41269, "Material Miracle", 0, 0, 0, 100, F | M),
        new(CraftAction.SteadyHand, 46843, "Stellar Steady Hand", 0, 0, 0, 100, M));

    private static ActionInfo[] Build(params ActionInfo[] rows)
    {
        for (var i = 0; i < rows.Length; i++)
            if ((int)rows[i].Action != i)
                throw new InvalidOperationException($"Unexpected action table order for {rows[i].Action}");
        return rows;
    }

    public static ref readonly ActionInfo Of(CraftAction a) => ref Table[(int)a];

    /// <summary>All actions except CraftAction.None.</summary>
    public static ReadOnlySpan<ActionInfo> All => Table.AsSpan(1);

    public static CraftAction Parse(string s)
    {
        s = s.Trim();
        foreach (ref readonly var a in All)
            if (a.Name == s || a.Action.ToString().Equals(s, StringComparison.OrdinalIgnoreCase) || a.GameId.ToString() == s)
                return a.Action;
        throw new FormatException($"Unknown action {s}");
    }
}
