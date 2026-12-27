using CraftPivot;
using System.Text.Json;
#if SCAN
using Lumina;
using Lumina.Excel.Sheets;

if (args is ["scan", var folder, var destination, var limit, var craftsmanship, var control, var cp])
{
    using var game = new GameData(folder);
    var tables = game.GetExcelSheet<RecipeLevelTable>() ?? throw new InvalidDataException();
    int cap = tables.Where(t => t.ProgressDivider > 0 && t.QualityDivider > 0).Max(t => t.ClassJobLevel);
    int craft = int.Parse(craftsmanship), ctl = int.Parse(control);
    var duties = new Dictionary<uint, (uint main, uint action)>();
    foreach (var mission in game.GetExcelSheet<WKSMissionUnit>() ?? throw new InvalidDataException())
    {
        if (mission.WKSMissionRecipe.RowId == 0) continue;
        var ids = mission.WKSMissionRecipe.Value.Recipe.Select(x => x.RowId).Where(i => i != 0).ToArray();
        if (ids.Length == 0) continue;
        foreach (var todo in mission.MissionToDo)
        {
            if (todo.RowId == 0) continue;
            uint action = todo.Value.TemporaryAction.RowId;
            foreach (var id in ids)
                if (action > 0 || !duties.ContainsKey(id)) duties[id] = (ids[^1], action);
        }
    }

    var recipes = new List<Profile>();
    foreach (var x in game.GetExcelSheet<Recipe>() ?? throw new InvalidDataException())
    {
        if (!x.IsExpert || x.RequiredQuality == 0 || x.ItemResult.RowId == 0) continue;
        var t = x.RecipeLevelTable.Value;
        if (t.ClassJobLevel != cap) continue;
        int p = t.Difficulty * x.DifficultyFactor / 100;
        int q = (int)((long)t.Quality * x.QualityFactor / 100);
        int d = t.Durability * x.DurabilityFactor / 100;
        int bp = RecipeRules.BaseGain(craft, t.ProgressDivider, 2, t.ProgressModifier, cap, t.ClassJobLevel);
        int bq = RecipeRules.BaseGain(ctl, t.QualityDivider, 35, t.QualityModifier, cap, t.ClassJobLevel);
        if (bp <= 0 || bq <= 0 || d <= 0 || p <= 0 || q < x.RequiredQuality)
            throw new InvalidDataException($"Invalid stats on recipe {x.RowId}");
        var (main, action) = duties.GetValueOrDefault(x.RowId);
        var duty = MissionActions.From(1, action, 1, 0, 0) with { MainRecipe = main };
        var uses = duty.Usable(x.RowId, 1, 1);
        string name = x.ItemResult.Value.Name.ToString();
        int flags = t.ConditionsFlag;
        var book = new ConditionBook([]);
        var row = book.Find((int)x.RowId, name, flags, true, cap >= 63);
        var rates = Enumerable.Range(0, 5).Select(m => ConditionBook.All.Select(c =>
            book.Read(row, m, (int)c, learn: false).Used).ToArray()).ToArray();
        string? blocked = !ConditionBook.Supported(flags) ? "Unknown condition" :
            action != 0 && action != Solver.ActionId(Move.Miracle) && action != Solver.ActionId(Move.Steady) ? "Unknown duty action" :
            craft < x.RequiredCraftsmanship || ctl < x.RequiredControl ? "Insufficient stats" : null;
        double score = (double)p / bp + (double)x.RequiredQuality / bq + .6 * (80 - d);
        recipes.Add(new(x.RowId, name, t.RowId, cap, craft, ctl, int.Parse(cp), p, q, d, bp, bq,
            (int)x.RequiredQuality, flags, uses.Miracles, uses.Steady, main != 0, main != 0 && main != x.RowId,
            ConditionBook.EstimatedSet(row), score, blocked, rates));
    }
    var ranked = recipes.OrderByDescending(x => x.Score).ThenBy(x => x.Id).ToArray();
    File.WriteAllText(destination + ".inventory.json", JsonSerializer.Serialize(ranked));
    var chosen = ranked.Where(x => x.Blocked == null).DistinctBy(x =>
        (x.P, x.Q, x.D, x.Bp, x.Bq, x.Minimum, x.Flags, x.Miracles, x.Steady, x.Precraft, x.Cosmic))
        .Take(int.Parse(limit)).ToArray();
    Console.WriteLine($"Level {cap}, {ranked.Length} recipes, {ranked.Count(x => x.Blocked != null)} blocked, {chosen.Length} distinct profiles.");
    if (chosen.Length == 0) throw new InvalidDataException("No eligible expert recipes. Check the inventory, stats and client sheets.");
    File.WriteAllText(destination, JsonSerializer.Serialize(chosen));
    return;
}
#endif
if (args is not ["run", var source, var output, var start, var attempts]) throw new ArgumentException("Expected run, profiles, output, first seed and count.");
int seed = int.Parse(start), count = int.Parse(attempts), done = 0;
using var csv = new StreamWriter(output);
csv.WriteLine("id,seed,result,quality,steps,items,miracle,steady");
foreach (var x in JsonSerializer.Deserialize<Profile[]>(File.ReadAllText(source))!)
{
    var stats = new RecipeStats(x.Level, x.Bp, x.Bq, x.P, x.Q, x.D, x.Cp, true, true);
    var recipe = new MacroInput(x.Id, x.Name, stats, x.Table, x.Level, true, x.Craft, x.Control, 0);
    var input = new SimulationInput(recipe, x.Minimum, x.Minimum, x.Flags, x.Rates, null, false, true, 5,
        x.Miracles, x.Steady, 0, 0, count, seed);
    var lines = new string[count];
#if SCAN
    Simulation.Run(input, _ => { }, default, observe: (i, t) =>
    {
#else
    Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
    {
        var t = Simulation.Attempt(input, seed + i);
#endif
        lines[i] = $"{x.Id},{seed+i},{t.Outcome},{t.Quality},{t.Steps},{t.Heart+t.Quick+t.Rerolls},{t.Miracles},{t.Steady}";
    });
    foreach (var line in lines)
    {
        csv.WriteLine(line);
        if (++done % 1000 == 0) Console.WriteLine($"{done} attempts complete");
    }
}
record Profile(uint Id, string Name, uint Table, int Level, int Craft, int Control, int Cp, int P, int Q, int D,
    int Bp, int Bq, int Minimum, int Flags, int Miracles, int Steady, bool Cosmic, bool Precraft, bool Estimated,
    double Score, string? Blocked, double[][][] Rates);
