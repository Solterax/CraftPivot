using Dalamud.Game.ClientState.Conditions;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;
using System.Numerics;

namespace CraftPivot;

[Serializable]
public class Config : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public Dictionary<ulong, Dictionary<uint, JobSnapshot>> CrafterJobs { get; set; } = new();
    public bool UseSupplies, AutoOnStart, VerboseLogging;
    public bool ExtractMateria, RepairGear, RepairAtMender;
    public int RepairBelow = 30;
    public uint Food, Medicine;
    public bool AutoRaphael;
    public bool NeverShowRaphaelResult;
    public bool PreferRaphael = true;
    public bool ProgressOnly;
    public int RewardMode;
    public int RewardTier = 1;
    public bool UseNeuralAssist;
    public bool ExperimentalExpertSearch;
    public int TimingMode;
    public int IntervalMs = 2500;
    public int Target = 100;
    public int Miracle = 1;
    public int Steady = 1;
    public Dictionary<string, Dictionary<string, int>> CustomThemes { get; set; } = new();
    public string? ActiveThemeName { get; set; }
    public Dictionary<string, int> ThemeColours { get; set; } = new();
    public bool AutoShow = true;
    public bool EndCraftIfStalled = true;
    public bool ReplaceSynthesize = true;
    public bool Delineations = false;
    public bool Learn = true;
    public List<RecipeHistory> History = new();
}

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IGameGui gui;
    private readonly ICondition conditions;
    private readonly IClientState clientState;
    private readonly IChatGui chat;
    private bool transitioning;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Config config;
    private readonly Activity activity;
    private readonly CraftTrace diagnostics;
    private readonly CraftJournal journal;
    private sealed class Measurement
    {
        public long Us, Bytes;
        public readonly long Started = Environment.TickCount64;
        public volatile string Stage = "Starting solver";
    }
    private Measurement? measurement;
    private readonly OverlaySettings overlaySettings = new();
    private bool settings
    {
        get => overlaySettings.Open;
        set => overlaySettings.Set(value, value ? SettingsHost() : null);
    }

    private string? SettingsHost()
    {
        foreach (var name in BatchWindows)
            if (VisibleWindow(name) != null) return name;
        return null;
    }
    private int recipeId, lastStep, seconds;
    private readonly Budget miracles = new(), steady = new();
    private readonly Dictionary<uint, uint[]> ids = new();
    private Restoration? currentRewards;
    private (RecipeStats R, State S)? snapshot;
    private CancellationTokenSource? cancel;
    private Task<Plan?>? pending;
    private LiveProjection? finishEstimate;
    private bool quickAvailable;
    private int maximumQuality;
    private HashSet<uint>? cosmicRecipes;
    private bool CosmicRecipe(uint id)
    {
        cosmicRecipes ??= data.GetExcelSheet<WKSMissionRecipe>()
            .SelectMany(row => row.Recipe.ToArray().Select(entry => entry.RowId))
            .Where(recipe => recipe != 0).ToHashSet();
        return cosmicRecipes.Contains(id);
    }
    private long nextRead, changed;
    private Move[]? previous;
    private int previousStep;
    private State? lastExpertStep;
    private int observeRun, observationsUsed;
    private State? previousSpecial;
    private static readonly uint[] Quests = [67979, 68153, 68132, 68137, 68147, 67969, 67974, 68142];

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IGameGui gui, IObjectTable objects,
        IDataManager data, IPluginLog log, ICondition conditions, IFramework framework, IAddonLifecycle lifecycle, IClientState clientState, IChatGui chat, IPlayerState playerState)
    {
        this.clientState = clientState; this.chat = chat;
        this.conditions = conditions; this.pi = pi; this.commands = commands; this.gui = gui; this.objects = objects; this.data = data; this.log = log;
        config = pi.GetPluginConfig() as Config ?? new();
        this.framework = framework;
        this.playerState = playerState;
        crafters = new(config.CrafterJobs);
        book = new(config.History);
        savedTheme = new(config.ThemeColours);
        activity = new(pi.GetPluginConfigDirectory());
        string logDirectory = Path.Combine(pi.GetPluginConfigDirectory(), "CraftLogs");
        journal = new CraftJournal(logDirectory, (level, text) =>
        {
            switch (level)
            {
                case CraftLevel.Debug: log.Debug("{CraftEvent}", text); break;
                case CraftLevel.Information: log.Information("{CraftEvent}", text); break;
                case CraftLevel.Warning: log.Warning("{CraftEvent}", text); break;
                case CraftLevel.Error: log.Error("{CraftEvent}", text); break;
            }
        }) { Verbose = config.VerboseLogging };
        diagnostics = new(logDirectory, VersionText, message => log.Warning(message), journal);
        auto.Trace = (message, issue, level) =>
        {
            diagnostics.Record(Environment.TickCount64, message, issue, level);
            if (issue && message.Contains("timed out."))
                chat.Print($"[Craft Pivot] {message} Use /craftpivot log to copy diagnostics.");
        };
        rotationCache = new(pi.GetPluginConfigDirectory());
        RegisterIpc(framework);
        commands.AddHandler("/craftpivot", new CommandInfo((_, args) => { if (LogCommand(args) || SimulationCommand(args)) return; if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) StopCrafting(); else if (args.Trim().Equals("stats", StringComparison.OrdinalIgnoreCase)) OpenStats(); else if (args.Trim().Equals("perf", StringComparison.OrdinalIgnoreCase)) OpenStats(3); else if (args.Trim().Equals("raphael", StringComparison.OrdinalIgnoreCase)) OpenStats(4); else if (settings) settings = false; else Open(); }) { HelpMessage = "Settings and advice. Use /craftpivot log to copy diagnostics, /craftpivot simulate 100 for trials, /craftpivot stats for condition rates or /craftpivot stop to cancel Auto." });
        pi.UiBuilder.OpenConfigUi += Open;
        pi.UiBuilder.OpenMainUi += Open;
        this.lifecycle = lifecycle;
        RegisterSynthesisButtons();
        framework.Update += SampleCrafter;
        pi.UiBuilder.Draw += Draw;
    }
    private bool LogCommand(string args)
    {
        bool current = args.Trim().Equals("log current", StringComparison.OrdinalIgnoreCase);
        if (!current && !args.Trim().Equals("log", StringComparison.OrdinalIgnoreCase)) return false;
        if (diagnostics.Report(current) is not { } report)
            chat.Print("[Craft Pivot] No batch or craft observed this session. Previous reports are in the CraftLogs folder.");
        else
        {
            ImGui.SetClipboardText(report);
            chat.Print("[Craft Pivot] Copied " + report.Split('\n', 2)[0]);
        }
        return true;
    }

    private void Open() { settings = true; context.Dismissed = false; nextCollapsed = false; }
    public void Dispose()
    {
        framework.Update -= SampleCrafter;
        StopMaintenance();
        RemoveSynthesisButtons();
        UnregisterIpc();
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenConfigUi -= Open;
        pi.UiBuilder.OpenMainUi -= Open;
        commands.RemoveHandler("/craftpivot");
        simulationCancel?.Cancel();
        simulationCancel?.Dispose();
        generationCancel?.Cancel();
        generationCancel?.Dispose();
        diagnostics.Dispose();
        journal.Dispose();
        activity.Dispose();
        if (activity.Error != null) log.Warning($"Activity save failed. {activity.Error}");
        SaveHistory();
        Stop();
    }
    private void Stop()
    {
        cancel?.Cancel();
        cancel?.Dispose();
        cancel = null;
        pending = null;
        StopForecast();
        snapshot = null;
        auto.ResetAvailability();
    }

    private uint[] Actions(uint job)
    {
        if (ids.TryGetValue(job, out var found)) return found;
        var sheet = data.GetExcelSheet<CraftAction>();
        uint[] rows = [Solver.ActionId(Move.Standard), Solver.ActionId(Move.Advanced), Solver.ActionId(Move.Perfection)];
        var names = rows.Select(id => sheet.GetRow(id).Name.ToString()).ToArray();
        var result = new uint[3];
        foreach (var row in sheet)
        {
            if (row.ClassJobCategory.RowId != job + 1) continue;
            int index = Array.IndexOf(names, row.Name.ToString());
            if (index >= 0) result[index] = row.RowId;
        }
        return ids[job] = result;
    }

    private (RecipeStats, State)? Read()
    {
        var player = objects.LocalPlayer;
        var observedMission = player == null ? null : ReadMission();
        mission = observedMission ?? default;
        transitioning = false;
        var ui = (AddonSynthesis*)gui.GetAddonByName("Synthesis").Address;
        if (ui == null || !ui->IsVisible || player == null)
        {
            if (player != null && context.Live && conditions[ConditionFlag.ExecutingCraftingAction])
            {
                transitioning = true;
                return null;
            }
            FinishComparison();
            book.End();
            live = null;
            ResetForecastDisplay();
            SaveHistory();
            activity.Close();
            context.Update(player == null ? null : ReadSelection(), false);
            diagnostics.End(Environment.TickCount64, "Synthesis closed without a confirmed outcome.", auto.Waiting);
            lastStep = recipeId = 0;
            resultRecorded = false;
            return null;
        }
        context.Update(null, true);
        var note = RecipeNote.Instance();
        var ps = PlayerState.Instance();
        var am = ActionManager.Instance();
        uint job = player.ClassJob.RowId;
        if (note == null || ps == null || am == null || job < 8 || job > 15 || ui->AtkValuesCount <= 15 || ui->AtkValues == null) return null;
        var v = ui->AtkValues;
        int step = v[15].Int;
        uint id = note->CraftingRecipeId != 0 ? note->CraftingRecipeId : note->ActiveCraftRecipeId;
        if (id == 0 || step < 1 ||
            !data.GetExcelSheet<Recipe>().TryGetRow(id, out var recipe)) return null;
        bool newCraft = recipeId != id || step < lastStep;
        if (newCraft)
        {
            auto.Stop();
            FinishComparison();
            book.End();
            live = null;
            ResetForecastDisplay();
            previous = null;
            previousSpecial = null;
            observationsUsed = 0;
            quickAvailable = false;
            lastExpertStep = null;
            observeRun = 0;
            recipeId = (int)id;
            resultRecorded = false;
            miracles.Reset(); steady.Reset();
        }
        lastStep = step;
        int level = player.Level;
        var table = RecipeTable(recipe, level);
        if (!ConditionBook.Supported(table.ConditionsFlag) || (uint)v[12].Int >= ConditionBook.All.Length)
        {
            CancelPreparation("Unsupported crafting condition. Batch stopped.");
            auto.Stop("New crafting condition. Update Craft Pivot before using Auto.");
            return null;
        }
        int goal = table.Difficulty * recipe.DifficultyFactor / 100;
        int quality = (int)((long)table.Quality * recipe.QualityFactor / 100);
        int durability = recipe.RecipeLevelTable.Value.Durability * recipe.DurabilityFactor / 100;
        if (goal <= 0 || durability <= 0 || table.ProgressDivider == 0 || table.QualityDivider == 0) return null;
        maximumQuality = quality;
        requiredQuality = (int)recipe.RequiredQuality;
        bool isTrial = v[1].Type == FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Bool && v[1].Byte == 1;
        if (newCraft)
            diagnostics.Begin(Environment.TickCount64, id, recipe.ItemResult.Value.Name.ToString(), job, level, goal,
                quality, requiredQuality, isTrial, config.TimingMode, config.IntervalMs);
        if (preparation is { } batch && !batch.MatchesMode(isTrial)) StopCrafting();
        if (goal <= v[5].Int || v[7].Int <= 0)
        {
            FinishComparison(v[5].Int, v[9].Int);
            bool success = v[5].Int >= goal && v[9].Int >= requiredQuality;
            if (!resultRecorded)
            {
                diagnostics.End(Environment.TickCount64, $"{(success ? "Success" : "Failed")} at step {step} | " +
                    $"Progress {v[5].Int}/{goal} Quality {v[9].Int}/{quality} Durability {v[7].Int}", !success);
                lastResult = new((lastResult?.Sequence ?? 0) + 1, id, success, v[9].Int, quality, step);
                resultRecorded = true;
            }
            ConfirmCraft(id, success);
            bool qualityApplies = QualityPolicy.Matters(recipe, CosmicRecipe(id));
            activity.Finish((int)id, v[5].Int >= goal && v[9].Int >= requiredQuality, v[9].Int, qualityApplies ? quality : 0);
            return null;
        }
        int target = QualityPolicy.Target(recipe, CosmicRecipe(id), quality, config.Target, OptionsFor(id)?.ProgressOnly ?? config.ProgressOnly);
        var inv = InventoryManager.Instance();
        var r = Stats(recipe, table, level, job, ps, inv, (int)player.MaxCp, goal, target, durability) with
        { HqCap = QualityPolicy.HqCap(recipe, CosmicRecipe(id), quality) };
        if (r.BaseP <= 0 || r.BaseQ <= 0) return null;
        var s = new State(step, v[5].Int, v[9].Int, v[7].Int, (int)player.CurrentCp, (Condition)v[12].Int);
        seconds = 0;
        wasteEffect = Move.None;
        foreach (var b in player.StatusList)
        {
            int t = b.Param;
            switch (b.StatusId)
            {
                case 251: s.IQ = t; break;
                case 2189: s.Inn = t; break;
                case 2226: s.Ven = t; break;
                case 254: s.GS = t; break;
                case 1164: s.Manip = t; break;
                case 252: s.Waste = t; wasteEffect = Move.Waste; break;
                case 257: s.Waste = t; wasteEffect = Move.WasteII; break;
                case 2190: s.Appraisal = t; break;
                case 2191: s.MM = t; break;
                case 2665: s.Heart = true; break;
                case 3812: s.Expedience = true; break;
                case 3813: s.Free = true; break;
                case 4220: s.MiracleActive = true; seconds = (int)Math.Ceiling(b.RemainingTime); break;
                case 4839: s.Steady = t; break;
            }
        }
        var actions = Actions(job);
        bool Lit(int i) => actions[i] != 0 && am->IsActionHighlighted(ActionType.CraftAction, actions[i]);
        s.Combo = Lit(0) ? Move.Touch : Lit(1) ? Move.Standard : Move.None;
        s.CanFree = Solver.Unlocked(Move.Perfection, level) && !s.Free && actions[2] != 0 && am->GetActionStatus(ActionType.CraftAction, actions[2]) == 0;
        // Record raw changes first. A reserved charge has not been consumed.
        (s.Miracles, s.Charges) = mission.Usable(id,
            miracles.Available(observedMission?.Miracle, MiracleCap(id)),
            steady.Available(observedMission?.Steady, SteadyCap(id)), MissionAttempts(id), miracles.Used, steady.Used);
        s.DutyUsed = miracles.Used > 0 || steady.Used > 0;
        s.Special = Availability(job, level, inv, am, s);
        live ??= book.Find((int)id, recipe.ItemResult.Value.Name.ToString(), table.ConditionsFlag, recipe.IsExpert, level >= 63);
        activity.Observe((int)id, step, isTrial, auto.Continuous, Environment.TickCount64, s.Special.Stock, miracles.Used, steady.Used);
        currentRewards = LiveRewards(id, r, quality, recipe.IsExpert, requiredQuality);
        if (currentRewards is { FixedTarget: > 0 } selected) r = r with { Target = selected.FixedTarget };
        diagnostics.Observe(Environment.TickCount64, s, wasteEffect, r.Target);
        TrackComparison(id, r with { Target = quality }, s, requiredQuality);
        return (r, s);
    }

    private void Draw()
    {
        long now = Environment.TickCount64;
        if (now >= nextRead)
        {
            nextRead = now + (auto.Running || preparation != null ? 40 : 100);
            try
            {
                activity.Tick(now);
                if (pending is { IsCompletedSuccessfully: true } && measurement is { } done)
                {
                    if (pending.Result is { Moves.Length: > 0 } plan && snapshot is { } source)
                        diagnostics.Record(Environment.TickCount64, $"Plan step {source.S.Step} {Solver.Name(plan.Moves[0])} " +
                            $"({done.Us}us, {(plan.FromRaphael ? "Raphael" : "Pivot")})");
                    activity.Solved(done.Us, done.Bytes);
                    measurement = null;
                }
                var current = Read();
                PollGeneration();
                TickPreparation(now, current?.Item2);
                if (preparation == null || preparation.Live) AutoGenerate(now);
                if (current != snapshot)
                {
                    if (pending is { IsCompletedSuccessfully: true, Result: { } old } && snapshot is { } prior)
                    {
                        previous = old.Moves;
                        previousStep = prior.S.Step;
                    }
                    if (current == null) previous = null;
                    if (current == null && !transitioning) book.End();
                    Stop();
                    snapshot = current;
                    changed = now;
                }
                if (snapshot is { } input && pending == null && now - changed >= (auto.Running ? 80 : 150))
                {
                    cancel = new();
                    var token = cancel.Token;
                    var tail = previous != null && previousStep + 1 == input.S.Step ? previous[1..] : null;
                    bool resin = recipeId == 37987 && MiracleCap((uint)recipeId) == 1 && (input.S.Miracles == 1 || miracles.Used == 1 || input.S.MiracleActive);
                    if (previousSpecial is { } before && before.Step == input.S.Step && before.Special.Stock == input.S.Special.Stock + 1 &&
                        before.Heart == input.S.Heart && before.Inn == input.S.Inn && before.MiracleActive == input.S.MiracleActive)
                        observationsUsed = Math.Min(3, observationsUsed + 1);
                    if (input.S.Inn == 0) quickAvailable = input.S.Special.Quick;
                    else if (previousSpecial is { } last && last.Step == input.S.Step && last.Inn == 0 &&
                        last.Special.Stock == input.S.Special.Stock + 1) quickAvailable = false;
                    previousSpecial = input.S;
                    book.See(live!, input.S);
                    if (book.Unsaved >= 25) SaveHistory();
                    var odds = book.CachedRead(live!, input.S.MiracleActive ? 1 : 0, (int)input.S.Condition, false, config.Learn).Used;
                    currentOdds = odds;
                    var rerollOdds = input.S.Special.Can(Move.CarefulObservation)
                        ? book.CachedRead(live!, input.S.MiracleActive ? 4 : 3, (int)input.S.Condition, false, config.Learn).Used : odds;
                    int required = requiredQuality;
                    bool finishStalls = config.EndCraftIfStalled;
                    var rotation = config.PreferRaphael ? macro : null;
                    uint activeRecipe = (uint)recipeId;
                    int flags = live!.Flags;
                    bool expert = live.Expert;
                    var rewards = currentRewards;
                    var miracleMs = seconds * 1000;
                    var normal = rewards == null && !expert && required <= 0 && input.R.HqCap <= 0 ? null : book.CachedRead(live!, 0, (int)Condition.Normal, false, config.Learn).Used;
                    int actionsLeft = MissionBudget(activeRecipe, input.R, input.S);
                    if (expert && lastExpertStep?.Step != input.S.Step)
                    {
                        observeRun = Expert.CountWaits(lastExpertStep, input.S, observeRun);
                        lastExpertStep = input.S;
                    }
                    int waits = observeRun;
                    var transitions = input.R.Target > 0 && expert && !resin && ExpertRisk.Eligible(input.R, input.S, required)
                        ? ConditionBook.All.Select(c => c == input.S.Condition ? odds : book.CachedRead(live!, 0, (int)c, false, config.Learn).Used).ToArray()
                        : null;
                    var rerolls = transitions != null && input.S.Special.Can(Move.CarefulObservation)
                        ? ConditionBook.All.Select(c => c == input.S.Condition ? rerollOdds : book.CachedRead(live!, 3, (int)c, false, config.Learn).Used).ToArray()
                        : null;
                    // Live action availability takes priority over an inferred inventory change.
                    var expertState = input.S with { Special = input.S.Special with { Observations = Math.Max(0, 3 - observationsUsed) } };
                    var planner = config.UseNeuralAssist ? NeuralAssist.Solver : CraftSolver.Default;
                    bool expanded = config.ExperimentalExpertSearch;
                    var measure = measurement = new Measurement();
                    StopForecast();
                    pending = Task.Run(() =>
                    {
                        long start = System.Diagnostics.Stopwatch.GetTimestamp();
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        bool progressOnly = input.R.Target == 0;
                        measure.Stage = progressOnly ? "Planning progress" : "Checking Raphael rotation";
                        var result = progressOnly ? Solver.ProgressRoute(input.R, input.S, 0, token)
                            : rewards?.Choose(input.R, input.S, activeRecipe, rotation, tail, normal!, token)
                              ?? ReliableRotation.Choose(rotation, activeRecipe, input.R, input.S, flags, expert, token);
                        if (!progressOnly && result == null)
                        {
                            measure.Stage = expert ? "Planning expert craft" : "Solving rotation";
                            result = planner.Recommend(input.R, expertState, required, odds, rerollOdds,
                                tail, waits, token, resin, transitions, rerolls, expanded, actionsLeft,
                                flags, expert, finishStalls, normal, miracleMs, out _);
                        }
                        if (!progressOnly && !expert && result?.Evaluated != true)
                            result = Completion.BeforeDeadline(input.R, input.S, result, required, actionsLeft, token);
                        if (!progressOnly) result = Completion.OnStall(input.R, input.S, result, finishStalls, token, required);
                        measure.Us = (long)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                        measure.Bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                        return result;
                    }, token);
                }
                if (!transitioning) TryAuto(now);
            }
            catch (Exception e)
            {
                mission = default;
                Stop();
                if (maintenance != null) GearFailure("Could not read the gear maintenance window.");
                else CancelPreparation("Craft data unavailable.");
                auto.Stop("Auto stopped. Craft data unavailable.");
                nextRead = now + 3000;
                journal.Write(CraftLevel.Error, $"Recipe #{recipeId} error reading synthesis ({e.GetType().Name}).");
                log.Error(e, "Reading synthesis");
            }
        }
        Windows(now);
    }
}
