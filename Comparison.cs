using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using System.Numerics;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly Dictionary<int, RecipeLevelTable> scaledTables = new();
    private readonly Dictionary<uint, bool> toolEffects = new();

    private RecipeLevelTable RecipeTable(Recipe recipe, int level)
    {
        var table = recipe.RecipeLevelTable.Value;
        // Level-scaled recipes carry their own ceiling. Keep older ceilings after an expansion.
        if (!RecipeRules.Scales(recipe.Number == 0, level, table.ClassJobLevel)) return table;
        if (!scaledTables.TryGetValue(level, out var scaled))
        {
            scaled = data.GetExcelSheet<RecipeLevelTable>().FirstOrDefault(t => t.ClassJobLevel == level);
            if (scaled.RowId == 0) throw new InvalidOperationException($"Missing crafting data for level {level}.");
            scaledTables.Add(level, scaled);
        }
        return scaled;
    }

    private bool EnhancedTool(uint id)
    {
        if (id == 0) return false;
        if (toolEffects.TryGetValue(id, out var cached)) return cached;
        if (!data.GetExcelSheet<Item>(Dalamud.Game.ClientLanguage.English).TryGetRow(id, out var item)) return false;
        return toolEffects[id] = RecipeRules.EnhancedGood(item.Description.ToString());
    }

    private RecipeStats Stats(Recipe recipe, RecipeLevelTable table, int level, uint job, PlayerState* ps,
        InventoryManager* inv, int maxCp, int goal, int target, int durability)
    {
        int Base(int stat, int div, int add, int mod) => RecipeRules.BaseGain(stat, div, add, mod, level, table.ClassJobLevel);

        var tool = inv == null ? null : inv->GetInventorySlot(InventoryType.EquippedItems, 0);
        bool enhanced = tool != null && EnhancedTool(tool->ItemId);
        return new RecipeStats(level, Base(ps->Attributes[70], table.ProgressDivider, 2, table.ProgressModifier),
            Base(ps->Attributes[71], table.QualityDivider, 35, table.QualityModifier), goal, target, durability,
            maxCp, enhanced, QuestManager.IsQuestComplete(Quests[job - 8]), level >= table.ClassJobLevel + 10 && !recipe.IsExpert && recipe.Number != 0);
    }

    private readonly RaphaelCache rotationCache;
    private readonly record struct Loadout(uint Job, int Level, int Craftsmanship, int Control, int Cp, uint Tool, int Quality, bool Reliable);
    private Loadout? requestedStats;

    private Loadout? CurrentStats()
    {
        var ps = PlayerState.Instance();
        var inv = InventoryManager.Instance();
        if (ps == null || inv == null || objects.LocalPlayer is not { } player) return null;
        var tool = inv->GetInventorySlot(InventoryType.EquippedItems, 0);
        int initial = tracking?.Start.Q ?? (editRecipe == CurrentRecipe ? startingQuality : 0);
        return new(player.ClassJob.RowId, player.Level, ps->Attributes[70], ps->Attributes[71], (int)player.MaxCp,
            tool == null ? 0 : tool->ItemId, initial, config.PreferRaphael);
    }

    private Task<Raphael>? generation;
    private CancellationTokenSource? generationCancel;
    private string? generationError, generatingName;
    private Raphael? macro;
    private MacroResult? baseline;
    private int startingQuality, scrollStep;
    private uint editRecipe;
    private bool expandRotation;
    private sealed class Trace(uint id, RecipeStats stats, State initial, int minimum)
    {
        public readonly uint Id = id;
        public readonly RecipeStats Stats = stats;
        public readonly State Start = initial;
        public readonly int Minimum = minimum;
        public readonly Dictionary<int, Condition> Conditions = new();
        public int? Progress, Quality;
        public int LastStep;
    }
    private Trace? tracking, lastTrace;
    private uint CurrentRecipe => context.Selection?.Id ?? (uint)recipeId;

    private void TrackComparison(uint id, RecipeStats r, State s, int minimum)
    {
        if (s.Step == 1 && tracking == null)
        {
            tracking = new(id, r, s, minimum);
            editRecipe = id;
            startingQuality = s.Q;
        }
        if (tracking is { } t && t.Id == id)
        {
            // The final action consumes the last displayed step. Rerolls stay on that step.
            t.LastStep = s.Step;
            if (s.Step <= 256) t.Conditions[s.Step] = s.Condition;
        }
    }

    private void FinishComparison(int? progress = null, int? quality = null)
    {
        if (tracking is not { } t) return;
        tracking = null;
        if (t.Id != macro?.Input.Id && (generation == null || requested != t.Id)) return;
        t.Progress = progress;
        t.Quality = quality;
        lastTrace = t;
        ShowResult(t);
    }

    private uint requested, candidate;
    private long generateAfter;

    private void AutoGenerate(long now)
    {
        if (!config.AutoRaphael) return;
        uint id = CurrentRecipe;
        if (id == 0) return;
        if (candidate != id)
        {
            candidate = id;
            generateAfter = now + 800;
        }
        if (CurrentStats() is not { } stats) return;
        bool matches = stats == requestedStats;
        if (Raphael.DeferGeneration(id, matches ? requested : 0, matches ? macro?.Input.Id : null, tracking?.Id, now < generateAfter)) return;
        if (generation != null)
        {
            // Keep the previous solve alive if a completed craft still needs its comparison.
            if (lastTrace?.Id != requested) generationCancel?.Cancel();
            return;
        }
        BeginGeneration();
    }

    private MacroInput ReadRecipeInput(out int flags, out int minimum)
    {
        var player = objects.LocalPlayer;
        var ps = PlayerState.Instance();
        uint job = player?.ClassJob.RowId ?? 0;
        uint id = CurrentRecipe;
        if (player == null || ps == null || job is < 8 or > 15 ||
            !data.GetExcelSheet<Recipe>().TryGetRow(id, out var recipe) || recipe.CraftType.RowId + 8 != job)
            throw new InvalidOperationException("Equip the crafting job for this recipe first.");
        int level = player.Level;
        var table = RecipeTable(recipe, level);
        if (!ConditionBook.Supported(table.ConditionsFlag))
            throw new InvalidOperationException("This recipe includes a new condition that needs a solver update.");
        int goal = table.Difficulty * recipe.DifficultyFactor / 100;
        int quality = (int)((long)table.Quality * recipe.QualityFactor / 100);
        int durability = recipe.RecipeLevelTable.Value.Durability * recipe.DurabilityFactor / 100;
        if (goal <= 0 || durability <= 0 || table.ProgressDivider == 0 || table.QualityDivider == 0)
            throw new InvalidOperationException("Recipe stats unavailable.");
        var r = Stats(recipe, table, level, job, ps, InventoryManager.Instance(), (int)player.MaxCp, goal, quality, durability);
        int initial = tracking?.Start.Q ?? Math.Clamp(editRecipe == id ? startingQuality : 0, 0, quality);
        string name = recipe.ItemResult.Value.Name.ToString();
        flags = table.ConditionsFlag;
        minimum = (int)recipe.RequiredQuality;
        return new(id, name, r, table.RowId, table.ClassJobLevel, recipe.IsExpert, ps->Attributes[70], ps->Attributes[71], initial);
    }

    private void BeginGeneration(bool refresh = false)
    {
        requested = CurrentRecipe;
        requestedStats = CurrentStats();
        if (editRecipe != requested) { editRecipe = requested; startingQuality = 0; }
        generationError = null;
        try
        {
            var input = ReadRecipeInput(out _, out _);
            generatingName = input.Name;
            var directory = pi.AssemblyLocation.DirectoryName!;
            generationCancel = new();
            var token = generationCancel.Token;
            lastTrace = null;
            macro = null;
            bool preferReliable = config.PreferRaphael;
            generation = Task.Run(() => rotationCache.Resolve(input, preferReliable, refresh,
                () => Raphael.Generate(Raphael.Locate(directory), input, token, preferReliable),
                token, message => log.Warning(message)), token);
        }
        catch (Exception e) { generationError = e.Message; }
    }

    private void PollGeneration()
    {
        if (generation is not { IsCompleted: true } done) return;
        generation = null;
        generationCancel?.Dispose();
        generationCancel = null;
        if (done.IsCanceled) { generationError = "Generation cancelled or timed out."; return; }
        if (done.Exception is { } error) { generationError = error.GetBaseException().Message; return; }
        macro = done.Result;
        // A new macro can supersede an in-flight live search, but never a sent action.
        if (config.PreferRaphael && recipeId == macro.Input.Id && snapshot != null && !auto.Waiting)
        {
            cancel?.Cancel();
            cancel?.Dispose();
            cancel = null;
            pending = null;
        }
        var r = macro.Input.Stats;
        baseline = macro.Replay(r, new(1, 0, macro.Input.Initial, r.Durability, r.MaxCp, CanFree: Solver.Unlocked(Move.Perfection, r.Level)));
        expandRotation = true;
        scrollStep = 0;
        if (lastTrace != null) ShowResult(lastTrace);
    }

    private void GenerateControls(bool detailed)
    {
        if (generation != null)
        {
            ImGui.TextWrapped($"Raphael is solving {generatingName} in the background. You can craft now.");
            if (Button("Cancel Raphael", true)) generationCancel?.Cancel();
            return;
        }
        if (CurrentRecipe != 0)
        {
            if (editRecipe != CurrentRecipe) { editRecipe = CurrentRecipe; startingQuality = 0; }
            if (detailed && context.Selection is { } preview)
            {
                ImGui.SetNextItemWidth(Unit * 11);
                if (ImGui.SliderInt("Starting quality", ref startingQuality, 0, Math.Max(0, preview.Quality), "%d", ImGuiSliderFlags.AlwaysClamp))
                    generateAfter = Environment.TickCount64 + 800;
            }
            bool refresh = CurrentRecipe == macro?.Input.Id && requestedStats == CurrentStats();
            if (Button(refresh ? "Regenerate macro" : "Generate Raphael macro", true)) BeginGeneration(refresh);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(refresh ? "Bypass the cache and solve again." : "Reuse a saved rotation if the recipe and stats match. Otherwise run Raphael.");
        }
        if (generationError != null) ImGui.TextWrapped(generationError);
    }

    private void RaphaelOverlay()
    {
        if (CurrentRecipe == 0 && macro == null && generation == null) return;
        Divider();
        GenerateControls(false);
        if (CurrentRecipe != 0 && generation == null && generationError == null) ImGui.SameLine();
        if (Button("Raphael", true)) OpenStats(4);
        if (macro is not { } m) return;
        if (expandRotation) { ImGui.SetNextItemOpen(true); expandRotation = false; }
        if (!ImGui.TreeNode(m.Cached ? "Raphael rotation (cached)###RaphaelRotation" : "Raphael rotation###RaphaelRotation")) return;
        ImGui.TextWrapped(m.Input.Name);
        Rotation(m, false);
        ImGui.TreePop();
    }

    private void Rotation(Raphael m, bool detailed)
    {
        bool match = m.Input.Id == CurrentRecipe;
        int step = match ? snapshot?.S.Step ?? 0 : 0;
        if (!match && CurrentRecipe != 0) ImGui.TextColored(Bad, "Different recipe");
        var trace = tracking?.Id == m.Input.Id ? tracking : lastTrace?.Id == m.Input.Id ? lastTrace : null;
        if (ImGui.BeginChild("##RaphaelMoves", new Vector2(0, Math.Min(detailed ? 12 : 6, m.Moves.Length) * ImGui.GetTextLineHeightWithSpacing()), false))
        {
            for (int i = 0; i < m.Moves.Length; i++)
            {
                var move = m.Moves[i];
                bool current = i + 1 == step;
                string c = trace != null && trace.Conditions.TryGetValue(i + 1, out var condition) ? condition.ToString() : "";
                Pair($"{i + 1,2}   {Solver.Name(move)}", detailed ? $"{c}   {Timing.Seconds(move)}s" : c, current ? Gold : Ink, current ? Gold : Muted);
                if (current && !detailed && scrollStep != step) ImGui.SetScrollHereY(.35f);
            }
            if (!detailed) scrollStep = step;
        }
        ImGui.EndChild();
    }

    private bool showResult;
    private (string Name, Trace Craft, MacroResult Replay)? resultSnapshot;

    private void ShowResult(Trace craft)
    {
        if (macro is not { } m || m.Input.Id != craft.Id) return;
        resultSnapshot = (m.Input.Name, craft, m.Replay(craft.Stats, craft.Start, craft.Conditions));
        showResult = !config.NeverShowRaphaelResult;
    }

    private void ResultVisibility(string label)
    {
        if (ImGui.Checkbox(label, ref config.NeverShowRaphaelResult))
        {
            showResult = !config.NeverShowRaphaelResult && resultSnapshot != null;
            pi.SavePluginConfig(config);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hide the result window for all crafts. Change this in Craft Pivot settings. Comparisons still run.");
    }

    private void ResultWindow()
    {
        if (!showResult || resultSnapshot is not { } summary) return;
        var viewport = ImGui.GetMainViewport().WorkSize;
        float width = Math.Min(viewport.X * .97f, Unit * 27);
        ImGui.SetNextWindowSizeConstraints(new(width, 0), new(width, viewport.Y * .95f));
        bool visible = ImGui.Begin($"Raphael result {VersionText}###CraftPivotResult", ref showResult,
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing);
        try
        {
            if (!visible) return;
            var (name, craft, replay) = summary;
            ImGui.TextWrapped(name);
            Divider();
            bool finished = craft.Progress >= craft.Stats.Goal && craft.Quality >= craft.Minimum;
            bool valid = replay.Error == null && replay.End.Q >= craft.Minimum;
            int cap = craft.Stats.Target;
            string Score(int q) => cap > 0 ? $"{q:N0} / {cap:N0}" : "Finished";
            static string Steps(int n) => n == 1 ? "1 step" : $"{n} steps";
            string actual = craft.Quality == null ? $"Seen step {craft.LastStep}" : Steps(craft.LastStep);
            string label = replay.Missing > 0 ? "Raphael (est.)" : "Raphael";
            if (replay.Steps is int steps) label += $"   ·   {Steps(steps)}";
            Pair($"Your craft   ·   {actual}", craft.Quality == null ? "Unconfirmed" : finished ? Score(craft.Quality.Value) : "Failed",
                Ink, finished ? Good : Muted);
            Pair(label,
                replay.Error != null ? "Unavailable" : valid ? Score(replay.End.Q) : "Below minimum",
                Ink, valid ? Gold : Muted);
            if (finished && valid && cap > 0)
            {
                int difference = craft.Quality!.Value - replay.End.Q;
                ImGui.TextColored(difference == 0 ? Muted : difference > 0 ? Good : Gold,
                    difference == 0 ? "Same quality" : difference > 0 ? $"You led by {difference:N0} quality" : $"Raphael led by {-difference:N0} quality");
            }
            Divider();
            ResultVisibility("Never show");
        }
        finally { ImGui.End(); }
    }

    private void ComparisonView()
    {
        GenerateControls(true);
        ImGui.TextWrapped("Fixed rotation using equipped stats, without duty or specialist actions.");
        if (macro is not { } m || baseline == null)
        {
            ImGui.TextWrapped("Generate before or during synthesis. Craft Pivot checks the rotation against live conditions.");
            return;
        }
        Divider();
        var input = m.Input;
        ImGui.TextWrapped(input.Name);
        Pair($"{input.Craftsmanship} craftsmanship   {input.Control} control   {input.Stats.MaxCp} CP", $"{m.Moves.Length} steps   {m.Moves.Sum(Timing.Seconds)}s", Ink, Muted);
        if (baseline.Error != null) ImGui.TextWrapped(baseline.Error);
        else Pair($"Normal conditions   ·   Start {input.Initial:N0}", $"{baseline.End.Q:N0} / {input.Stats.Target:N0}", Ink, Gold);
        if (tracking?.Id == input.Id) ImGui.TextColored(Good, "Recording conditions by step");
        else if (lastTrace is { } t && t.Id == input.Id)
        {
            Divider();
            var result = m.Replay(t.Stats, t.Start, t.Conditions);
            int cap = t.Stats.Target;
            bool success = t.Progress >= t.Stats.Goal && t.Quality >= t.Minimum;
            if (input.Initial != t.Start.Q || input.Stats != t.Stats) ImGui.TextWrapped($"Replay uses live starting stats and {t.Start.Q:N0} initial quality.");
            Pair("Actual craft", t.Quality == null ? "Unconfirmed" : $"{(success ? "Finished" : "Failed")}   {t.Quality:N0} / {cap:N0}", Ink, success ? Good : Muted);
            if (result.Error != null) ImGui.TextWrapped(result.Error);
            else
            {
                bool complete = result.End.Q >= t.Minimum;
                Pair("Raphael replay", $"{(complete ? "Finished" : "Below minimum")}   {result.End.Q:N0} / {cap:N0}", Ink, complete ? Gold : Bad);
                if (success && complete)
                {
                    int diff = t.Quality!.Value - result.End.Q;
                    Pair("Actual minus Raphael", $"{diff:+#,0;-#,0;0} quality", Ink, diff < 0 ? Bad : Good);
                }
                Pair("Recorded conditions", $"{result.Observed} of {result.Observed + result.Missing}", Ink, Muted);
                if (result.Missing > 0) ImGui.TextWrapped("Estimate. Missing steps use Normal or the forced next condition.");
            }
        }
        ImGui.TextWrapped("Each step uses its last observed condition, including rerolls. Different actions or timing can change the rolls.");
        Rotation(m, true);
        var parts = m.Parts;
        for (int i = 0; i < parts.Length; i++)
        {
            if (i % 3 != 0) ImGui.SameLine();
            if (Button($"Copy macro {i + 1}")) ImGui.SetClipboardText(parts[i]);
        }
    }
}
