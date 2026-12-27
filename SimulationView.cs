using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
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
        OpenStats(5);
        if (words.Length == 1) return true;
        if (words.Length == 2 && words[1].Equals("cancel", StringComparison.OrdinalIgnoreCase))
            simulationCancel?.Cancel();
        else if (words.Length == 2 && int.TryParse(words[1], out int count) && count is >= 1 and <= Simulation.MaxCount)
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
        bool hasQuality = recipe.CanHq || recipe.ItemResult.Value.AlwaysCollectable || recipe.Number == 0;
        int target = hasQuality ? Math.Max(minimum, r.Target * config.Target / 100) : minimum;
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
            config.PreferRaphael && macro?.Input == input ? macro : null,
            config.ExperimentalExpertSearch, specialist, stock,
            available.Miracles, available.Steady,
            config.TimingMode, config.IntervalMs, count, Random.Shared.Next(int.MaxValue - Simulation.MaxCount), config.EndCraftIfStalled);
    }

    private void StartSimulation(int? count = null)
    {
        if (Simulating) return;
        try
        {
            var input = CaptureSimulation(count ?? simulationCount);
            simulationCancel?.Dispose();
            simulationCancel = new();
            var token = simulationCancel.Token;
            simulationError = null;
            simulated = input;
            totals = new();
            simulationTask = Task.Run(() => Simulation.Run(input, t => Volatile.Write(ref totals, t), token), token);
        }
        catch (Exception e) { simulationError = e.Message; }
    }

    private void SimulationView()
    {
        bool running = Simulating;
        if (running)
        {
            if (Button("Cancel simulation")) simulationCancel?.Cancel();
            if (simulationCancel?.IsCancellationRequested == true) { ImGui.SameLine(); ImGui.TextDisabled("Stopping..."); }
        }
        else
        {
            if (context.Selection is { } preview)
            {
                ImGui.TextWrapped(preview.Name);
                ImGui.SetNextItemWidth(Unit * 10);
                ImGui.InputInt("Crafts", ref simulationCount);
                ImGui.SameLine();
                bool valid = simulationCount is >= 1 and <= Simulation.MaxCount;
                var saved = SimulationStats(preview.Job);
                ImGui.BeginDisabled(!valid || saved == null);
                if (Button("Run simulation") && valid && saved != null) StartSimulation();
                ImGui.EndDisabled();
                if (!valid) ImGui.TextColored(Bad, $"Enter 1 to {Simulation.MaxCount:N0} crafts.");
                if (saved is { Stats: var stats })
                {
                    Pair($"Lv. {stats.Level}  ·  Craftsmanship / Control / CP", $"{stats.Craftsmanship} / {stats.Control} / {stats.MaxCp}", Ink, Muted);
                    ImGui.TextDisabled($"Saved {saved.CapturedUtc.ToLocalTime():g}  ·  Includes buffs at capture");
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
        string status = Simulating ? "Simulating" : result.Done == input.Count ? "Complete" : "Partial results";
        Pair(status, $"{result.Done:N0} / {input.Count:N0}", Gold, Ink);
        Bar(result.Done, input.Count);
        if (result.Done == 0) return;
        double n = result.Done;
        string Rate(int value) => $"{value:N0}  ({value / n:P2})";
        Pair("Successful crafts", Rate(result.Success), Ink, Good);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Reached the required progress and mandatory quality.");
        Pair("Unsuccessful crafts", $"{result.Done - result.Success:N0}", Ink, result.Success == n ? Muted : Bad);
        if (input.Target > 0) Pair($"Target quality   {input.Target:N0}", Rate(result.Target), Ink, Gold);
        if (input.Recipe.Stats.Target > 0)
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
                Pair("Delineations available per trial", input.Stock.ToString(), Ink, Muted);
                Pair("Heart and Soul / Quick Innovation / Rerolls", $"{result.Heart} / {result.Quick} / {result.Rerolls}", Ink, Muted);
                if (input.Miracles + input.Charges > 0)
                    Pair("Material Miracle / Steady Hand uses", $"{result.Miracles} / {result.Steady}", Ink, Muted);
                Pair("Finished below minimum", result.BelowMinimum.ToString("N0"), Ink, result.BelowMinimum > 0 ? Bad : Muted);
                Pair("Stalled / blocked / step limit", $"{result.Done - result.Success - result.BelowMinimum - result.Blocked - result.Limited} / {result.Blocked} / {result.Limited}", Ink, Muted);
                if (input.Recipe.Expert) Pair("Expert search", input.Expanded ? "Expanded" : "Default", Ink, Muted);
                Pair("Raphael rotation", input.Rotation != null ? "Checked" : "None", Ink, Muted);
                ImGui.TextWrapped("Each attempt starts with the same resources. Averages include unfinished crafts. Results are estimates and do not count toward your activity history.");
            }
            finally { ImGui.TreePop(); }
        }
        if (Button("Copy results"))
            ImGui.SetClipboardText($"Craft Pivot {VersionText} | {input.Recipe.Name} | {status} | {n:N0} trials\n" +
                $"Success {Rate(result.Success)} | Target {input.Target} reached {Rate(result.Target)} | Max quality {Rate(result.Max)}\n" +
                $"Finished below minimum {result.BelowMinimum} | End craft if stalled {input.EndCraftIfStalled}\n" +
                $"Mean quality {result.Quality/n:N1} | Steps {result.Steps/n:N2} | Delineations {result.Items} ({result.Items/n:N3} per trial)\n" +
                $"Craftsmanship {input.Recipe.Craftsmanship} | Control {input.Recipe.Control} | CP {input.Recipe.Stats.MaxCp} | Seed {input.Seed}");
    }
}
