using CraftPivot;
using static CraftPivot.Move;
using static CraftPivot.Condition;

static class ExpansionChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(RecipeRules.Scales(true, 100, 110) && RecipeRules.Scales(true, 109, 110), "scale to the recipe ceiling");
        check(!RecipeRules.Scales(true, 110, 110) && !RecipeRules.Scales(true, 105, 100) &&
            !RecipeRules.Scales(false, 100, 110), "respect fixed and older level ceilings");
        check(RecipeRules.BaseGain(5000, 100, 2, 80, 110, 110) == 401 &&
            RecipeRules.BaseGain(5000, 100, 2, 80, 110, 100) == 502 &&
            RecipeRules.BaseGain(5000, 0, 2, 80, 110, 110) == 0, "apply data-driven level modifiers");
        check(RecipeRules.EnhancedGood("Increases to quality are 1.75 times higher than normal when material condition is Good.") &&
            !RecipeRules.EnhancedGood("Replica") && !RecipeRules.EnhancedGood("1.75 times the rewards"), "check actual tool effect");
        check(Enum.GetValues<Move>().Skip(1).SequenceEqual(Solver.Skills.Select(x => x.Id)), "action table matches solver indexing");
        check(Solver.Skills.Select(x => x.ActionId).Distinct().Count() == Solver.Skills.Length, "unique reference action IDs");
        foreach (var a in Solver.Skills)
        {
            check(Solver.ActionId(a.Id) > 0 && Timing.Seconds(a.Id) is 2 or 3 &&
                Solver.Unlocked(a.Id, a.Level) && !Solver.Unlocked(a.Id, a.Level - 1), $"action metadata for {a.Id}");
            if (a.Upgrade > 0) check(a.ProgressAt(a.Upgrade - 1) < a.ProgressAt(a.Upgrade) &&
                a.ProgressAt(110) == a.Progress, $"potency upgrade for {a.Id}");
        }
        var book = new ConditionBook([]);
        var row = book.Find(99001, "Future", 259 + 32, true, true);
        check(ConditionBook.Supported(row.Flags) && !ConditionBook.Supported(1 << 11) &&
            ConditionBook.EstimatedSet(row) && !ConditionBook.EstimatedSet(book.Find(99002, "Known", 1459, true, true)),
            "separate unknown flags from new combinations");
        var first = book.Read(row, 0, (int)Normal);
        check(first.Used[(int)Sturdy] == .25 && first.Used[(int)Pliant] == 0 &&
            ConditionBook.Confidence(first, true) == "Uncalibrated", "new set starts with allowed conditions only");
        row.Regular[(int)Centered] = 100;
        row.Regular[(int)Sturdy] = 99;
        var limited = book.Read(row, 0, 0);
        check(limited.Samples == 99 && limited.Used[(int)Centered] == 0 && limited.Used[(int)Sturdy] > .25 &&
            ConditionBook.Confidence(limited, true) == "Low confidence", "exclude impossible history");
        row.Regular[(int)Sturdy]++;
        check(ConditionBook.Confidence(book.Read(row, 0, 0), true) == "Growing sample", "growing sample");
        row.Regular[(int)Sturdy] = 500;
        check(ConditionBook.Confidence(book.Read(row, 0, 0), true) == "Established sample" &&
            ConditionBook.Confidence(book.Read(row, 0, 0), false) == "Uncalibrated", "paused learning and sample confidence");
    }
}
