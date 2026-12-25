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
    public int Target = 100;
    public int Miracle = 1;
    public int Steady = 1;
    public bool AutoShow = true;
    public bool Delineations = false;
    public bool Learn = true;
    public List<RecipeHistory> History = new();
}

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IGameGui gui;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Config config;
    private bool settings, active;
    private int recipeId, lastStep, miracleCharges, steadyCharges, seconds;
    private readonly Budget miracles = new(), steady = new();
    private readonly Dictionary<uint, uint[]> ids = new();
    private (RecipeStats R, State S)? snapshot;
    private CancellationTokenSource? cancel;
    private Task<Plan?>? pending;
    private long nextRead, changed;
    private Move[]? previous;
    private int previousStep;
    private static readonly uint[] Quests = [67979, 68153, 68132, 68137, 68147, 67969, 67974, 68142];

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IGameGui gui, IObjectTable objects,
        IDataManager data, IPluginLog log)
    {
        this.pi = pi; this.commands = commands; this.gui = gui; this.objects = objects; this.data = data; this.log = log;
        config = pi.GetPluginConfig() as Config ?? new();
        book = new(config.History);
        commands.AddHandler("/craftpivot", new CommandInfo((_, args) => { if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) auto.Stop(); else if (args.Trim().Equals("stats", StringComparison.OrdinalIgnoreCase)) OpenStats(); else settings = !settings; }) { HelpMessage = "Settings and advice. Use /craftpivot stats for condition rates or /craftpivot stop to cancel Auto." });
        pi.UiBuilder.OpenConfigUi += Open;
        pi.UiBuilder.OpenMainUi += Open;
        pi.UiBuilder.Draw += Draw;
    }
    private void Open() => settings = true;
    public void Dispose()
    {
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenConfigUi -= Open;
        pi.UiBuilder.OpenMainUi -= Open;
        commands.RemoveHandler("/craftpivot");
        SaveHistory();
        Stop();
    }
    private void Stop()
    {
        cancel?.Cancel();
        cancel?.Dispose();
        cancel = null;
        pending = null;
        snapshot = null;
    }

    private uint[] Actions(uint job)
    {
        if (ids.TryGetValue(job, out var found)) return found;
        var sheet = data.GetExcelSheet<CraftAction>();
        uint[] rows = [100004, 100411, 100475];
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
        var ui = (AddonSynthesis*)gui.GetAddonByName("Synthesis").Address;
        if (ui == null || !ui->IsVisible || player == null)
        {
            book.End();
            live = null;
            SaveHistory();
            active = false;
            lastStep = recipeId = 0;
            return null;
        }
        active = true;
        var note = RecipeNote.Instance();
        var ps = PlayerState.Instance();
        var am = ActionManager.Instance();
        uint job = player.ClassJob.RowId;
        if (note == null || ps == null || am == null || job < 8 || job > 15 || ui->AtkValuesCount <= 15 || ui->AtkValues == null) return null;
        var v = ui->AtkValues;
        int step = v[15].Int;
        uint id = note->CraftingRecipeId != 0 ? note->CraftingRecipeId : note->ActiveCraftRecipeId;
        if (id == 0 || step < 1 || v[7].Int <= 0 || v[12].Int is < 0 or > 10 ||
            !data.GetExcelSheet<Recipe>().TryGetRow(id, out var recipe)) return null;
        if (recipeId != id || step < lastStep)
        {
            auto.Stop();
            book.End();
            live = null;
            previous = null;
            recipeId = (int)id;
            miracles.Reset(); steady.Reset();
        }
        lastStep = step;
        var table = recipe.RecipeLevelTable.Value;
        int level = player.Level;
        if (recipe.Number == 0 && level < 100) table = data.GetExcelSheet<RecipeLevelTable>().First(t => t.ClassJobLevel == level);
        int goal = table.Difficulty * recipe.DifficultyFactor / 100;
        int quality = (int)((long)table.Quality * recipe.QualityFactor / 100);
        int durability = recipe.RecipeLevelTable.Value.Durability * recipe.DurabilityFactor / 100;
        if (goal <= v[5].Int || goal <= 0 || durability <= 0 || table.ProgressDivider == 0 || table.QualityDivider == 0) return null;
        requiredQuality = (int)recipe.RequiredQuality;
        int target = Math.Max((int)recipe.RequiredQuality, quality * config.Target / 100);
        if (!recipe.CanHq && !recipe.ItemResult.Value.AlwaysCollectable && recipe.Number != 0) target = (int)recipe.RequiredQuality;
        int Base(int stat, int div, int add, int mod) => (int)((stat * 10.0 / div + add) * (level <= table.ClassJobLevel ? mod / 100.0 : 1));
        var inv = InventoryManager.Instance();
        var tool = inv == null ? null : inv->GetInventorySlot(InventoryType.EquippedItems, 0);
        bool enhanced = tool != null && data.GetExcelSheet<Item>().TryGetRow(tool->ItemId, out var item) &&
            item.LevelEquip is 90 or 100 && item.Rarity >= 4;
        var r = new RecipeStats(level, Base(ps->Attributes[70], table.ProgressDivider, 2, table.ProgressModifier),
            Base(ps->Attributes[71], table.QualityDivider, 35, table.QualityModifier), goal, target, durability,
            (int)player.MaxCp, enhanced, QuestManager.IsQuestComplete(Quests[job - 8]), level >= table.ClassJobLevel + 10 && !recipe.IsExpert && recipe.Number != 0);
        if (r.BaseP <= 0 || r.BaseQ <= 0) return null;
        var s = new State(step, v[5].Int, v[9].Int, v[7].Int, (int)player.CurrentCp, (Condition)v[12].Int);
        seconds = 0;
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
                case 252: case 257: s.Waste = t; break;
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
        s.CanFree = level >= 100 && !s.Free && actions[2] != 0 && am->GetActionStatus(ActionType.CraftAction, actions[2]) == 0;
        miracleCharges = steadyCharges = 0;
        var duty = DutyActionManager.GetInstanceIfReady();
        if (duty != null)
            for (int i = 0; i < 2; i++)
            {
                int count = duty->CurCharges[i];
                if (duty->ActionId[i] == 41269) s.Miracles = miracles.Available(miracleCharges = count, config.Miracle);
                if (duty->ActionId[i] == 46843) s.Charges = steady.Available(steadyCharges = count, config.Steady);
            }
        s.Special = Availability(job, level, inv, am, s);
        live ??= book.Find((int)id, recipe.ItemResult.Value.Name.ToString(), table.ConditionsFlag, recipe.IsExpert, level >= 63);
        return (r, s);
    }

    private void Draw()
    {
        long now = Environment.TickCount64;
        if (now >= nextRead)
        {
            nextRead = now + (auto.Running ? 40 : 100);
            try
            {
                var current = Read();
                if (current != snapshot)
                {
                    if (pending is { IsCompletedSuccessfully: true, Result: { } old } && snapshot is { } prior)
                    {
                        previous = old.Moves;
                        previousStep = prior.S.Step;
                    }
                    if (current == null) previous = null;
                    if (current == null) book.End();
                    currentOdds = null;
                    Stop();
                    snapshot = current;
                    changed = now;
                }
                if (snapshot is { } input && pending == null && now - changed >= (auto.Running ? 80 : 150))
                {
                    cancel = new();
                    var token = cancel.Token;
                    var tail = previous != null && previousStep + 1 == input.S.Step ? previous[1..] : null;
                    bool resin = recipeId == 37987 && config.Miracle == 1 && (input.S.Miracles == 1 || miracles.Used == 1 || input.S.MiracleActive);
                    book.See(live!, input.S);
                    if (book.Unsaved >= 25) SaveHistory();
                    var odds = book.Read(live!, input.S.MiracleActive ? 1 : 0, (int)input.S.Condition, false, config.Learn).Used;
                    currentOdds = odds;
                    var rerollOdds = input.S.Special.Can(Move.CarefulObservation)
                        ? book.Read(live!, input.S.MiracleActive ? 4 : 3, (int)input.S.Condition, false, config.Learn).Used : odds;
                    int required = requiredQuality;
                    pending = Task.Run(() =>
                    {
                        var plan = (resin ? Resin.Project(input.R, input.S, token, odds) : null) ?? Solver.Solve(input.R, input.S, token, tail);
                        plan = Lookahead.Choose(input.R, input.S, plan, odds, required);
                        return Specialist.Improve(input.R, input.S, plan, rerollOdds, required);
                    }, token);
                }
                TryAuto(now);
            }
            catch (Exception e)
            {
                Stop();
                auto.Stop("Auto stopped. Craft data unavailable.");
                nextRead = now + 3000;
                log.Error(e, "Reading synthesis");
            }
        }
        Statistics();
        if (!auto.Running && !settings && !(active && config.AutoShow)) return;
        if (ImGui.Begin("Craft Pivot", ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (snapshot is { } x)
            {
                if (recipeId == 37987 && (!Resin.Matches(x.R) || config.Miracle != 1))
                    ImGui.TextDisabled("Resin preset requires 315 base progress, 305 base quality,\n776 CP, enhanced Good, 100% target and 1 Miracle.");
                Advice(x.R, x.S);
            }
            else ImGui.TextUnformatted(active ? "Waiting for craft data..." : "Start a synthesis to see your next action.");
            if (auto.Running)
            {
                if (ImGui.Button("Stop Auto")) auto.Stop();
                ImGui.SameLine();
                ImGui.TextUnformatted("Auto active for this craft");
            }
            else if (snapshot is { } craft && pending is { IsCompletedSuccessfully: true, Result: not null })
            {
                if (ImGui.Button("Start Auto for this craft")) auto.Start(craft.S.Step, now);
                if (auto.Message.Length > 0) ImGui.TextDisabled(auto.Message);
            }
            if (ImGui.Button(settings ? "Hide settings" : "Settings")) settings = !settings;
            ImGui.SameLine();
            if (ImGui.Button("Condition statistics")) OpenStats();
            if (settings)
            {
                ImGui.Separator();
                bool edit = ImGui.Checkbox("Show during synthesis", ref config.AutoShow);
                edit |= ImGui.Checkbox("Learn from observed conditions", ref config.Learn);
                edit |= ImGui.Checkbox("Use Crafter's Delineations", ref config.Delineations);
                ImGui.TextDisabled("Each specialist action consumes one. Auto can spend up to five per craft.");
                ImGui.SetNextItemWidth(160);
                edit |= ImGui.SliderInt("Quality target", ref config.Target, 0, 100, "%d%%");
                ImGui.TextDisabled("Maximum uses per craft (0 disables)");
                ImGui.SetNextItemWidth(160);
                edit |= ImGui.SliderInt("Material Miracle", ref config.Miracle, 0, 5);
                ImGui.SetNextItemWidth(160);
                edit |= ImGui.SliderInt("Stellar Steady Hand", ref config.Steady, 0, 5);
                if (edit) { auto.Stop(); Stop(); pi.SavePluginConfig(config); }
            }
        }
        ImGui.End();
    }

    private void Advice(RecipeStats r, State s)
    {
        ImGui.TextUnformatted($"Step {s.Step}    {s.Condition}    IQ {s.IQ}    {s.Cp} CP    {s.D} durability");
        ImGui.TextUnformatted($"Progress {s.P}/{r.Goal}    Quality {s.Q}/{r.Target}");
        if (config.Delineations) ImGui.TextUnformatted($"Specialist    {s.Special.Stock} delineations available");
        if (currentOdds is { } rates) ImGui.TextDisabled($"Next step    Good {rates[1]:P1}    Excellent {rates[2]:P1}");
        if (seconds > 0 || miracleCharges > 0 || miracles.Used > 0)
            ImGui.TextUnformatted($"Miracle   {s.Miracles} usable / {miracleCharges} left    {seconds}s");
        if (s.Steady > 0 || steadyCharges > 0 || steady.Used > 0)
            ImGui.TextUnformatted($"Steady   {s.Charges} usable / {steadyCharges} left    {s.Steady} steps");
        ImGui.Separator();
        if (pending == null || !pending.IsCompleted) ImGui.TextDisabled("Recalculating...");
        else if (!pending.IsCompletedSuccessfully) ImGui.TextDisabled("Search interrupted.");
        else if (pending.Result is not { } plan) ImGui.TextUnformatted("No reliable finish found.");
        else
        {
            var next = plan.Moves[0];
            ImGui.TextColored(new Vector4(.45f, .94f, .78f, 1), Solver.Name(next));
            if (next is Move.Miracle or Move.CarefulObservation) ImGui.TextDisabled(plan.Alternative ?? "Recalculate after the condition changes.");
            else if (Specialist.CostsItem(next)) ImGui.TextDisabled($"Costs 1 delineation. Planned follow-up: {Solver.Name(plan.Moves[1])}");
            else
            {
                if (s.Combo != Move.None)
                {
                    bool keep = s.Combo == Move.Touch ? next is Move.Standard or Move.Refined : next == Move.Advanced;
                    ImGui.TextDisabled(keep ? "Continue the touch combo." : "Break the touch combo.");
                }
                if (plan.Moves[^1] == Move.Miracle) ImGui.TextDisabled("Resin plan up to Material Miracle");
                else ImGui.TextUnformatted($"Projected quality {Math.Min(plan.End.Q, r.Target)} / {r.Target}    {plan.Moves.Length} actions");
                if (plan.Moves[^1] != Move.Miracle && plan.End.Q < r.Target) ImGui.TextColored(new Vector4(1, .7f, .32f, 1), "Below target. Check required quality.");
                if (plan.Alternative != null) ImGui.TextUnformatted(plan.Alternative);
                if (ImGui.TreeNode("Projected rotation"))
                {
                    ImGui.TextDisabled("Unknown conditions assume Normal.");
                    for (int i = 0; i < plan.Moves.Length; i++) ImGui.TextUnformatted($"{i + 1,2}   {Solver.Name(plan.Moves[i])}");
                    ImGui.TreePop();
                }
            }
        }
    }
}
