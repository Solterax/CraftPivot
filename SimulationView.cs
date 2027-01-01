using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly SimulationEngine simulationEngine = new();
    private bool simulationOpen, simulationReused;
    private readonly SimulationQuality simulationQuality = new();
    private int simulationCount = 100;
    private SimulationInput? simulated;
    private TrialTotals totals = new();
    private Task? simulationTask;
    private CancellationTokenSource? simulationCancel;
    private string? simulationError;
    private bool Simulating => simulationTask is { IsCompleted: false };

    private bool SimulationCommand(string args)
    {
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals("simulate", StringComparison.OrdinalIgnoreCase)) return false;
        if (words.Length == 2 && words[1].Equals("cancel", StringComparison.OrdinalIgnoreCase))
        {
            simulationCancel?.Cancel();
            return true;
        }
        if (context.Selection == null || context.Live)
        {
            chat.PrintError("[Craft Pivot] Select a recipe in the crafting log to view the simulator.");
            return true;
        }
        simulationOpen = true;
        nextCollapsed = false;
        context.Dismissed = false;
        if (words.Length == 1) return true;
        if (words.Length == 2 && int.TryParse(words[1], out int count) && count is >= 1 and <= Simulation.MaxCount)
        {
            if (!Simulating) { simulationCount = count; StartSimulation(); }
        }
        else simulationError = $"Use /craftpivot simulate with a count from 1 to {Simulation.MaxCount:N0}.";
        return true;
    }

    private SimulationInput CaptureSimulation(int count)
    {
        if (context.Selection is not { } preview || context.Live)
            throw new InvalidOperationException("Select a recipe in the crafting log before starting a simulation.");
        var saved = SimulationStats(preview.Job) ?? throw new InvalidOperationException(
            "Equip this recipe's crafting job and wait a moment for its stats to be saved.");
        var input = ReadRecipeInput(out int flags, out int minimum, saved.Stats);
        var r = input.Stats;
        if (r.BaseP <= 0 || r.BaseQ <= 0 || r.MaxCp <= 0)
            throw new InvalidOperationException("Crafting stats are unavailable.");
        var recipe = data.GetExcelSheet<Recipe>().GetRow(input.Id);
        SelectSimulationQuality(recipe, r.Target);
        input = input with { Initial = simulationQuality.Value };
        int target = QualityPolicy.Target(recipe, preview.Cosmic || CosmicRecipe(input.Id), r.Target, config.Target, config.ProgressOnly);
        // Read a private copy of the probabilities without recording a synthetic recipe or step.
        var history = new ConditionBook([.. config.History]);
        var row = history.Find((int)input.Id, input.Name, flags, input.Expert, r.Level >= 63);
        var rates = Enumerable.Range(0, 5).Select(m => ConditionBook.All.Select(c =>
            history.Read(row, m, (int)c, false, config.Learn).Used).ToArray()).ToArray();
        var inv = InventoryManager.Instance();
        bool specialist = config.Delineations && Solver.Unlocked(Move.CarefulObservation, r.Level) && saved.Stats.Specialist && inv != null;
        int stock = specialist ? Math.Min(5, inv->GetInventoryItemCount(28724)) : 0;
        var duty = preview.Cosmic && r.Level >= 90 ? mission : default;
        var available = duty.Usable(input.Id, config.Miracle, config.Steady);
        return new(input, target, minimum, flags, rates,
            target > 0 && config.PreferRaphael && macro?.Input == input ? macro : null,
            config.ExperimentalExpertSearch, specialist, stock,
            available.Miracles, available.Steady,
            config.TimingMode, config.IntervalMs, count, Random.Shared.Next(int.MaxValue - Simulation.MaxCount), config.EndCraftIfStalled,
            RewardsFor(input.Id, r with { Target = target }, r.Target, input.Expert, minimum), config.UseNeuralAssist);
    }

    private void StartSimulation(int? count = null, bool fresh = false)
    {
        if (Simulating) return;
        try
        {
            var input = CaptureSimulation(count ?? simulationCount);
            simulationCancel?.Dispose();
            simulationCancel = null;
            simulationError = null;
            simulationReused = false;
            if (!fresh && simulationEngine.Repeat(input, out var previousInput, out var previousTotals))
            {
                simulationReused = true;
                simulated = previousInput;
                totals = previousTotals;
                simulationTask = Task.CompletedTask;
                return;
            }
            simulationCancel = new();
            var token = simulationCancel.Token;
            simulated = input;
            totals = new();
            simulationTask = Task.Run(() => Simulation.Run(input, t => Volatile.Write(ref totals, t), token, simulationEngine), token);
        }
        catch (Exception e) { simulationError = e.Message; }
    }

    private uint materialRecipe;
    private int materialPercent;

    private void SelectSimulationQuality(Recipe recipe, int quality)
    {
        if (materialRecipe != recipe.RowId)
        {
            materialPercent = 0;
            if (recipe.MaterialQualityFactor > 0)
                for (int i = 0; i < recipe.Ingredient.Count; i++)
                {
                    if (recipe.AmountIngredient[i] == 0 || recipe.Ingredient[i].RowId == 0) continue;
                    var item = recipe.Ingredient[i].Value;
                    if (!item.CanBeHq || item.LevelItem.RowId == 0) continue;
                    materialPercent = recipe.MaterialQualityFactor;
                    break;
                }
            materialRecipe = recipe.RowId;
        }
        simulationQuality.Select(recipe.RowId, quality, materialPercent);
    }

    private void StartingQualityField(Preview preview, CrafterStats stats)
    {
        var recipe = data.GetExcelSheet<Recipe>().GetRow(preview.Id);
        var table = RecipeTable(recipe, stats.Level);
        int quality = (int)((long)table.Quality * recipe.QualityFactor / 100);
        SelectSimulationQuality(recipe, quality);
        int max = simulationQuality.Maximum;
        string entered = simulationQuality.Value.ToString();
        ImGui.SetNextItemWidth(Unit * 10);
        ImGui.BeginDisabled(max == 0);
        if (ImGui.InputText($"Starting quality##initial{simulationQuality.Revision}", ref entered, 32,
            ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.AutoSelectAll))
            simulationQuality.Edit(entered);
        ImGui.EndDisabled();
        Right(ImGui.CalcTextSize($"Max {max:N0}").X);
        ImGui.TextDisabled($"Max {max:N0}");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Maximum starting quality from HQ materials for this recipe.");
    }

    private void SimulationView()
    {
        bool running = Simulating;
        if (running)
        {
            if (Button("Cancel simulation")) simulationCancel?.Cancel();
            string statusText = simulationCancel?.IsCancellationRequested == true ? "Stopping..." : "Balanced";
            Right(ImGui.CalcTextSize(statusText).X);
            ImGui.TextDisabled(statusText);
        }
        else
        {
            if (context.Selection is { } preview)
            {
                ImGui.TextWrapped(preview.Name);
                var saved = SimulationStats(preview.Job);
                bool ready = saved != null && preparation == null;
                if (saved != null)
                {
                    try { StartingQualityField(preview, saved.Stats); }
                    catch (InvalidOperationException e) { ready = false; ImGui.TextWrapped(e.Message); }
                }
                ImGui.SetNextItemWidth(Unit * 10);
                ImGui.InputInt("Crafts", ref simulationCount);
                ImGui.SameLine();
                bool valid = simulationCount is >= 1 and <= Simulation.MaxCount;
                ImGui.BeginDisabled(!valid || !ready);
                if (Button("Run simulation") && valid && ready) StartSimulation(fresh: ImGui.GetIO().KeyShift);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Balanced adjusts worker count to CPU load. Hold Shift to run fresh trials.");
                ImGui.EndDisabled();
                if (!valid) ImGui.TextColored(Bad, $"Enter 1 to {Simulation.MaxCount:N0} crafts.");
                if (saved is { Stats: var stats })
                {
                    Pair($"Lv. {stats.Level}  ·  Craft / Control / CP", $"{stats.Craftsmanship} / {stats.Control} / {stats.MaxCp}", Ink, Muted);
                    ImGui.TextDisabled($"Saved {saved.CapturedUtc.ToLocalTime():g}  ·  Buffs included");
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Equip this job to refresh its stats. Simulations spend no items.");
                }
                else ImGui.TextWrapped("Equip this recipe's crafting job briefly to save its stats.");
            }
            else ImGui.TextWrapped("Select a recipe in the crafting log to simulate it.");
        }
        if (simulationError != null) ImGui.TextWrapped(simulationError);
        if (simulationTask?.Exception is { } failure) ImGui.TextWrapped($"Simulation stopped. {failure.GetBaseException().Message}");
        if (simulated is not { } input) return;
        var result = Volatile.Read(ref totals);
        Divider();
        ImGui.TextWrapped(input.Recipe.Name);
        if (input.Target == 0) ImGui.TextDisabled("Progress only");
        string status = Simulating ? "Simulating" : result.Done == input.Count ? "Complete" : "Partial results";
        if (simulationReused) status = "Cached";
        Pair(status, $"{result.Done:N0} / {input.Count:N0}", Gold, Ink);
        if (simulationReused) ImGui.TextDisabled("Shift-click Run simulation for a fresh sample.");
        Bar(result.Done, input.Count);
        if (result.Done == 0) return;
        double n = result.Done;
        string Rate(int value) => $"{value:N0}  ({value / n:P2})";
        Pair("Successful crafts", Rate(result.Success), Ink, Good);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Reached the required progress and mandatory quality.");
        Pair("Unsuccessful crafts", $"{result.Done - result.Success:N0}", Ink, result.Success == n ? Muted : Bad);
        int goal = input.Rewards is { FixedTarget: > 0 } fixedGoal ? fixedGoal.FixedTarget : input.Target;
        if (input.Rewards is { } tiers)
        {
            if (tiers.Low > 0) Pair($"Collectability   {tiers.Low / 10:N0}+", Rate(result.Eligible), Ink, Muted);
            if (tiers.Mid > tiers.Low) Pair($"Collectability   {tiers.Mid / 10:N0}+", Rate(result.Middle), Ink, Gold);
            Pair($"Collectability   {tiers.High / 10:N0}+", Rate(result.Top), Ink, Good);
        }
        else if (goal > 0) Pair($"Target quality   {goal:N0}", Rate(result.Target), Ink, Gold);
        if (input.Target > 0 && input.Recipe.Stats.Target > 0)
        {
            Pair($"Max quality   {input.Recipe.Stats.Target:N0}", Rate(result.Max), Ink, Good);
            Pair("Average quality", $"{result.Quality / n:N0}", Ink, Ink);
        }
        Pair("Average steps", $"{result.Steps / n:N2}", Ink, Ink);
        Pair("Delineations", $"{result.Items:N0} total   ·   {result.Items / n:N2} per craft", Ink, Ink);
        if (ImGui.TreeNode("Run details"))
        {
            try
            {
                Pair("Craftsmanship / Control / CP", $"{input.Recipe.Craftsmanship} / {input.Recipe.Control} / {input.Recipe.Stats.MaxCp}", Ink, Muted);
                Pair("Starting / mandatory quality", $"{input.Recipe.Initial:N0} / {input.Minimum:N0}", Ink, Muted);
                Pair("Delineations per trial", input.Stock.ToString(), Ink, Muted);
                Pair("Heart / Quick / Rerolls", $"{result.Heart} / {result.Quick} / {result.Rerolls}", Ink, Muted);
                if (input.Miracles + input.Charges > 0)
                    Pair("Material Miracle / Steady Hand uses", $"{result.Miracles} / {result.Steady}", Ink, Muted);
                Pair("Finished below minimum", result.BelowMinimum.ToString("N0"), Ink, result.BelowMinimum > 0 ? Bad : Muted);
                if (result.Broken > 0) Pair("Broken", result.Broken.ToString("N0"), Ink, Bad);
                Pair("Stalled / blocked / step limit", $"{result.Done - result.Success - result.BelowMinimum - result.Blocked - result.Limited - result.Broken} / {result.Blocked} / {result.Limited}", Ink, Muted);
                if (input.Target > 0 && input.Recipe.Expert) Pair("Expert search", input.Expanded ? "Expanded" : "Default", Ink, Muted);
                Pair("Raphael rotation", input.Rotation != null ? "Checked" : "None", Ink, Muted);
                ImGui.TextWrapped("Each attempt starts with the same resources. Averages include unfinished crafts. Results are estimates and do not count toward your activity history.");
            }
            finally { ImGui.TreePop(); }
        }
        if (Button("Copy results"))
            ImGui.SetClipboardText($"Craft Pivot {VersionText} | {input.Recipe.Name} | {status} | {n:N0} trials\n" +
                $"Success {Rate(result.Success)} | Target {goal} reached {Rate(result.Target)} | Max quality {Rate(result.Max)}\n" +
                $"Finished below minimum {result.BelowMinimum} | Broken {result.Broken} | End craft if stalled {input.EndCraftIfStalled}\n" +
                $"Mean quality {result.Quality/n:N1} | Steps {result.Steps/n:N2} | Delineations {result.Items} ({result.Items/n:N3} per trial)\n" +
                $"Craftsmanship {input.Recipe.Craftsmanship} | Control {input.Recipe.Control} | CP {input.Recipe.Stats.MaxCp} | Starting quality {input.Recipe.Initial} | Seed {input.Seed}");
    }
}
