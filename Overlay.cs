using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CraftPivot;

public sealed partial class Plugin
{
    private bool? nextCollapsed;

    private static readonly string VersionText = "v" + typeof(Plugin).Assembly.GetName().Version!.ToString(3);
    private Theme savedTheme;
    private Theme? draft;
    private Theme Colours => draft ?? savedTheme;
    private Vector4 Gold => Colours[Tone.Reward];
    private Vector4 Ink => Colours[Tone.Text];
    private Vector4 Muted => Colours[Tone.Muted];
    private Vector4 Good => Colours[Tone.Met];
    private Vector4 Bad => Colours[Tone.Remaining];

    private static readonly (ImGuiCol Key, Tone Value)[] Palette =
    [
        (ImGuiCol.ChildBg, Tone.Surface),(ImGuiCol.CheckMark,Tone.Reward),(ImGuiCol.SliderGrab,Tone.Reward),(ImGuiCol.SliderGrabActive,Tone.Streak),
        (ImGuiCol.TableHeaderBg,Tone.Button),(ImGuiCol.TableBorderLight,Tone.Divider),(ImGuiCol.TableBorderStrong,Tone.Divider),
        (ImGuiCol.WindowBg, Tone.Surface), (ImGuiCol.PopupBg, Tone.Surface),
        (ImGuiCol.TitleBg, Tone.Bar), (ImGuiCol.TitleBgActive, Tone.Bar), (ImGuiCol.TitleBgCollapsed, Tone.Bar),
        (ImGuiCol.Text, Tone.Text), (ImGuiCol.TextDisabled, Tone.Muted),
        (ImGuiCol.Button, Tone.Button), (ImGuiCol.ButtonHovered, Tone.Hover), (ImGuiCol.ButtonActive, Tone.Bar),
        (ImGuiCol.FrameBg, Tone.Button), (ImGuiCol.FrameBgHovered, Tone.Hover), (ImGuiCol.FrameBgActive, Tone.Bar),
        (ImGuiCol.Header, Tone.Bar), (ImGuiCol.HeaderHovered, Tone.Hover), (ImGuiCol.HeaderActive, Tone.Bar),
        (ImGuiCol.Border, Tone.Divider), (ImGuiCol.Separator, Tone.Divider)
    ];

    private static void PushPalette(Theme theme)
    {
        foreach (var (key, tone) in Palette) ImGui.PushStyleColor(key, theme[tone]);
    }

    private bool Button(string label, bool small = false)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Colours[Tone.Controls]);
        try { return small ? ImGui.SmallButton(label) : ImGui.Button(label); }
        finally { ImGui.PopStyleColor(); }
    }
    private static float Unit => ImGui.GetFontSize();
    private static float Width => ImGui.GetContentRegionAvail().X;
    private static void Right(float width)
    {
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X <= ImGui.GetCursorScreenPos().X + Width - width)
            ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, Width - width));
    }

    private static void Pair(string left, string right, Vector4 a, Vector4 b)
    {
        ImGui.TextColored(a, left);
        Right(ImGui.CalcTextSize(right).X);
        ImGui.TextColored(b, right);
    }

    private void Bar(int current, int target)
    {
        var (fraction, color) = GoalBar.Style(current, target, Colours);
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(Width, MathF.Round(Unit * .48f));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(Colours[Tone.Track]), 2);
        if (fraction > 0) draw.AddRectFilled(pos, pos + new Vector2(size.X * fraction, size.Y), ImGui.GetColorU32(color), 2);
        ImGui.Dummy(size);
    }

    private static void Divider()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
    }

    private bool ToolIcon(bool gear)
    {
        var size = ImGui.GetFrameHeight();
        var origin = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton(gear ? "##settings" : "##history", new Vector2(size));
        var hover = ImGui.IsItemHovered();
        if (hover) ImGui.SetTooltip(gear ? "Settings" : "Condition statistics");
        var d = ImGui.GetWindowDrawList();
        var mid = origin + new Vector2(size / 2);
        var col = ImGui.GetColorU32(hover ? Ink : Muted);
        var line = MathF.Max(1.3f, size * .055f);
        d.AddCircle(mid, size * (gear ? .20f : .26f), col, 24, line);
        if (gear)
        {
            d.AddCircleFilled(mid, size * .066f, col);
            for (var i = 0; i < 8; i++)
            {
                var dir = new Vector2(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4)) * size;
                d.AddLine(mid + dir * .18f, mid + dir * .29f, col, line * 1.65f);
            }
        }
        else
        {
            d.AddLine(mid, mid - new Vector2(0, size * .17f), col, line);
            d.AddLine(mid, mid + new Vector2(size * .12f, size * .07f), col, line);
        }
        return hit;
    }
    private void Gauge(string name, int value, int target)
    {
        if (target <= 0) return;
        Pair($"{name}   {value:N0} / {target:N0}", value >= target ? "Complete" : $"{100d * value / target:F1}%", Ink, value >= target ? Good : Bad);
        Bar(value, target);
    }
    private void Windows(long now)
    {
        float s = Unit;
        PushPalette(Colours);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(s, s * .78f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(s * .55f, s * .4f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(s * .42f, s * .44f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, s * .26f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, s * .46f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowTitleAlign, new Vector2(0, .5f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        var style = ImGui.GetStyle();
        var side = style.WindowMenuButtonPosition;
        style.WindowMenuButtonPosition = ImGuiDir.Left;
        try
        {
            Statistics();
            DrawBatchRow();
            // Follow the active game window even between recipe and solver polls.
            var anchor = ReadAnchorBounds();
            if (settings || maintenance != null || context.Show(anchor.HasValue, config.AutoShow || simulationOpen && !context.Live, auto.Running || preparation != null))
                DrawOverlay(now, anchor);
            else wasExpanded = false;
            if (draft != null) DrawAppearance(draft);
        }
        finally
        {
            style.WindowMenuButtonPosition = side;
            ImGui.PopStyleVar(8); ImGui.PopStyleColor(Palette.Length);
        }
    }

    private float compactHeight, liveHeight, autoFitContentHeight;
    private bool wasExpanded, detailsOpen;

    private void DrawOverlay(long now, AnchorBounds? anchor)
    {
        var visible = true;
        var viewport = ImGui.GetMainViewport();
        var area = viewport.WorkSize;
        float width = Math.Min(area.X * .97f, Unit * 29);
        float maxHeight = area.Y * .95f;
        bool live = context.Live;
        // Keep the action row stable. Only expanded live content needs a resizable scroll area.
        bool expanded = live && (detailsOpen || settings);
        var flags = expanded ? ImGuiWindowFlags.None : ImGuiWindowFlags.AlwaysAutoResize;
        float availableHeight = Math.Min(maxHeight, area.Y - 2 * ImGui.GetStyle().DisplaySafeAreaPadding.Y);
        if (!expanded && OverlayFit.Fits(autoFitContentHeight, availableHeight))
            flags |= ImGuiWindowFlags.NoScrollbar;
        float height = expanded ? Math.Min(maxHeight, liveHeight > 0 ? liveHeight : Unit * 29) : compactHeight;
        if (anchor is { } window)
        {
            var origin = viewport.WorkPos - viewport.Pos;
            var bounds = new AnchorBounds(window.X - origin.X, window.Y - origin.Y, window.Width);
            var (x, y) = bounds.Attach(area.X, area.Y, width, height, Unit * .35f);
            ImGui.SetNextWindowPos(viewport.WorkPos + new Vector2(x, y));
            flags |= ImGuiWindowFlags.NoMove;
        }
        if (expanded && !wasExpanded) ImGui.SetNextWindowSize(new Vector2(width, height));
        wasExpanded = expanded;
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, expanded ? Math.Min(maxHeight, Unit * 24) : 0), new Vector2(width, maxHeight));
        ImGui.SetNextWindowBgAlpha(1);
        if (nextCollapsed is bool collapse) { ImGui.SetNextWindowCollapsed(collapse, ImGuiCond.Always); nextCollapsed = null; }
        ImGui.PushStyleColor(ImGuiCol.Text, Colours[Tone.Heading]);
        bool show = ImGui.Begin($"Craft Pivot {VersionText}###Craft Pivot", ref visible, flags);
        ImGui.PopStyleColor();
        try
        {
            var offset = ImGui.GetMousePos() - ImGui.GetWindowPos();
            if (ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right) && offset.Y >= 0 && offset.Y < ImGui.GetFrameHeight())
                nextCollapsed = !ImGui.IsWindowCollapsed();
            if (!visible) { StopCrafting(); context.Dismissed = true; settings = false; return; }
            if (!show) return;
            if (expanded) liveHeight = ImGui.GetWindowSize().Y;
            else compactHeight = ImGui.GetWindowSize().Y;
            if (live)
            {
                Advice();
                Divider();
            }
            bool action = true;
            if (preparation is { Live: false })
            {
                if (Button(preparation.Starting ? "Stop after start" : "Cancel start")) StopCrafting();
            }
            else if (context.Selection is { } recipe && !NativeStartAvailable(recipe))
            {
                if (Button("Start Crafting")) BeginPreparation(recipe, now);
            }
            else if (auto.Continuous)
            {
                if (Button("Stop Auto")) StopCrafting();
            }
            else if (live)
            {
                bool ready = !auto.Running && snapshot != null && pending is { IsCompletedSuccessfully: true, Result: not null };
                ImGui.BeginDisabled(!ready);
                if (Button(auto.Waiting ? "Confirming..." : "Use next step") && ready) UseNextStep(now);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use the displayed action once. Auto stays off.");
                ImGui.SameLine();
                if (Button("Start Auto") && !auto.Running && snapshot is { } input) auto.Start(input.S.Step, now);
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use the suggested actions for this craft only.");
            }
            else action = false;
            bool showPreparation = !live && (context.Selection != null || preparation != null);
            if (!showPreparation)
            {
                if (action) ImGui.SameLine();
                if (ToolIcon(true)) settings = !settings;
            }
            if (auto.Continuous)
            {
                var status = "Auto active";
                Right(ImGui.CalcTextSize(status).X);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Good, status);
            }
            DutyControls();
            if (live && preparation is { Live: true, Total: > 1 } batch)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Gold, $"Craft {batch.Done + 1} of {batch.Total}");
                ImGui.SameLine();
                if (Button("Stop batch", true)) StopCrafting();
            }
            if (showPreparation) PreparationControls(now);
            if (!settings) DetailsHeader();
            bool showSimulation = simulationOpen && !live && context.Selection != null;
            if (!settings && !detailsOpen && !showSimulation) return;
            if (live && !expanded) return; // Allocate the expanded area on the next frame.
            if (!expanded || ImGui.BeginChild("##details", Vector2.Zero, false))
            {
                if (settings)
                {
                    DrawSettings();
                    DetailsHeader();
                }
                if (detailsOpen) DrawDetails();
                if (showSimulation)
                {
                    Divider();
                    ImGui.PushID("CraftPivotSimulation");
                    try { SimulationView(); }
                    finally { ImGui.PopID(); }
                }
            }
            if (expanded) ImGui.EndChild();
        }
        finally
        {
            // Include the title and bottom padding even when the compact view returns early.
            if (show && !expanded)
            {
                var style = ImGui.GetStyle();
                autoFitContentHeight = ImGui.GetCursorPosY() - style.ItemSpacing.Y + style.WindowPadding.Y;
            }
            ImGui.End();
        }
    }

    private void DetailsHeader()
    {
        Divider();
        ImGui.SetNextItemOpen(detailsOpen, ImGuiCond.Always);
        detailsOpen = ImGui.CollapsingHeader("Details###CraftPivotDetails");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(context.Live
            ? "Forecast, condition chances, rotations and statistics"
            : "Condition statistics and Raphael rotation");
    }

    private void DrawDetails()
    {
        if (ToolIcon(false)) { if (showStats) showStats = false; else OpenStats(); }
        ImGui.SameLine();
        if (Button("Stats")) OpenStats(1);
        if (context.Live)
        {
            if (snapshot is { } craft) Forecast(craft.R, craft.S);
            else Pair("Forecasted finish", "Reading synthesis...", Muted, Muted);
            if (ImGui.TreeNode("Projected rotation"))
            {
                ImGui.TextDisabled(pending is { IsCompletedSuccessfully: true, Result.ProgressReserve: true } ? "Progress reserve only. Replans each step." : "Unknown steps assume Normal.");
                if (ImGui.BeginChild("rotation", new Vector2(0, 6 * ImGui.GetTextLineHeightWithSpacing()), false))
                {
                    if (pending is { IsCompletedSuccessfully: true, Result: { } plan })
                    {
                        for (int i = 0; i < plan.Moves.Length; i++) ImGui.TextUnformatted($"{i + 1,2}   {Solver.Name(plan.Moves[i])}");
                    }
                    else ImGui.TextDisabled(pending?.IsCompleted == true ? "No route available." : "Recalculating...");
                }
                ImGui.EndChild();
                ImGui.TreePop();
            }
        }
        RaphaelOverlay();
    }

    private void DrawSettings()
    {
        Divider();
        ImGui.TextColored(Gold, "Settings");
        Right(ImGui.CalcTextSize("Appearance").X + ImGui.GetStyle().FramePadding.X * 2);
        if (Button("Appearance")) OpenAppearance();
        bool edit = ImGui.Checkbox("Show in crafting logs and during synthesis", ref config.AutoShow);
        edit |= ImGui.Checkbox("Replace Synthesize with Start Crafting", ref config.ReplaceSynthesize);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use Craft Pivot's food, medicine, repeat count and Auto settings from the crafting log.");
        edit |= ImGui.Checkbox("End craft if stalled", ref config.EndCraftIfStalled);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("If the solver has no plan, finish progress when possible.\nBelow the required quality, the craft fails and the batch stops.");
        Divider();
        ImGui.TextColored(Gold, "Before each craft");
        ImGui.BeginDisabled(preparation != null);
        edit |= ImGui.Checkbox("Extract materia", ref config.ExtractMateria);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Extract from equipped gear at 100% spiritbond before using food and medicine.");
        edit |= ImGui.Checkbox("Repair gear", ref config.RepairGear);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Repair equipped gear below the minimum. Broken gear always blocks crafting.");
        if (config.RepairGear)
        {
            ImGui.SetNextItemWidth(Unit * 10);
            edit |= ImGui.SliderInt("Minimum condition", ref config.RepairBelow, 1, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp);
            edit |= ImGui.Checkbox("Use nearby NPC mender", ref config.RepairAtMender);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Walk to a visible mender within 60 yalms using Mapping The Realm. Stay there after repairs.");
            ImGui.TextColored(Colours[Tone.Streak], config.RepairAtMender ? "Repair All spends gil." : "Self-repair uses dark matter.");
        }
        ImGui.EndDisabled();
        Divider();
        edit |= ImGui.Checkbox("Learn from observed conditions", ref config.Learn);
        edit |= ImGui.Checkbox("Expanded expert search (experimental)", ref config.ExperimentalExpertSearch);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The five strategies focus on progress, Inner Quiet,\n" +
                "saving durability, using favorable conditions\n" +
                "or saving delineations.\n\n" +
                "Both modes use the same expert setup.\n" +
                "This option expands the search near the finish.");
        ImGui.PushTextWrapPos(0);
        try
        {
            ImGui.TextDisabled("Compares five strategies to reach the required quality on difficult expert recipes. Each suggestion takes longer and may not improve your success rate.");
        }
        finally { ImGui.PopTextWrapPos(); }
        edit |= ImGui.Checkbox("Use Crafter's Delineations", ref config.Delineations);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("One per specialist action. Auto can spend up to five per craft.");
        if (config.Delineations) ImGui.TextColored(Colours[Tone.Streak], "Auto may spend up to 5 per craft.");
        ImGui.SetNextItemWidth(Unit * 11);
        edit |= ImGui.SliderInt("Quality target", ref config.Target, 0, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp);
        if (ImGui.Checkbox("Generate Raphael on recipe change", ref config.AutoRaphael))
        {
            requested = 0;
            edit = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Runs the local raphael-cli.exe in the background.");
        edit |= ImGui.Checkbox("Prefer guaranteed Raphael rotations", ref config.PreferRaphael);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Uses a generated rotation only when all modeled conditions reach the quality target and finish. Otherwise solves live.");
        ResultVisibility("Never show Raphael results");
        config.TimingMode = Math.Clamp(config.TimingMode, 0, Timing.Modes.Length - 1);
        ImGui.SetNextItemWidth(Unit * 11);
        if (ImGui.BeginCombo("Auto timing", Timing.Modes[config.TimingMode]))
        {
            for (int i = 0; i < Timing.Modes.Length; i++)
                if (ImGui.Selectable(Timing.Modes[i], i == config.TimingMode)) { config.TimingMode = i; edit = true; }
            ImGui.EndCombo();
        }
        if (config.TimingMode == 1)
        {
            ImGui.SetNextItemWidth(Unit * 11);
            edit |= ImGui.SliderInt("Minimum interval", ref config.IntervalMs, 0, 10000, "%d ms", ImGuiSliderFlags.AlwaysClamp);
        }
        if (config.TimingMode == 2) ImGui.TextDisabled("2s for most buffs, 3s for other actions.");
        if (config.TimingMode != 0) ImGui.TextDisabled("Longer waits can cost Miracle time.");
        if (edit) { auto.Stop(); Stop(); pi.SavePluginConfig(config); }
    }

    private void DutyControls()
    {
        if (mission.Miracle <= 0 && mission.Steady <= 0) return;
        ImGui.Separator();
        uint current = context.Live ? (uint)recipeId : context.Selection?.Id ?? 0;
        bool reserve = mission.Reserves(current);
        string status = mission.MainRecipe == null || current == 0 ? "Waiting for mission recipe" :
            reserve ? "1 of each saved for main craft" : "Uses per craft   ·   0 disables";
        Pair("Duty actions", status, Gold, reserve ? Gold : Muted);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("On precrafts, the final charge of each duty action is saved for the main recipe.\nThe limits below apply to every craft. Set 0 to disable an action.");
        bool edit = false;
        void Limit(string name, int charges, ref int limit)
        {
            if (charges <= 0) return;
            ImGui.SetNextItemWidth(Math.Clamp(Width - Unit * 14, Unit * 5, Unit * 10));
            edit |= ImGui.SliderInt(name, ref limit, 0, 5, "%d", ImGuiSliderFlags.AlwaysClamp);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{charges} mission charges left. Set the maximum per craft. 0 disables.\n" +
                    (reserve ? "One charge is reserved for the main recipe.\n" : "") +
                    "Changing the limit stops Auto and recalculates the next step.");
        }
        Limit("Material Miracle", mission.Miracle, ref config.Miracle);
        Limit("Stellar Steady Hand", mission.Steady, ref config.Steady);
        if (!edit) return;
        auto.Stop();
        previous = null;
        Stop();
        pi.SavePluginConfig(config);
    }

    private void Advice()
    {
        var plan = pending is { IsCompletedSuccessfully: true } ? pending.Result : null;
        ImGui.BeginGroup();
        if (snapshot is { } craft)
        {
            var status = pending == null || !pending.IsCompleted ? "Recalculating..." : "No reliable finish found";
            Pair(plan == null ? status : Solver.Name(plan.Moves[0]), $"Step {craft.S.Step}   ·   {craft.S.Condition}", Gold, Colours[Tone.Streak]);
        }
        else ImGui.TextDisabled("Waiting for craft data...");
        ImGui.EndGroup();
        if (!ImGui.IsItemHovered()) return;
        string reason = plan?.FinishStall == true ? "Solver stalled. Finishing progress even if quality falls short." :
            transitioning ? "Finishing previous action" :
            auto.Message.Length > 0 ? auto.Message :
            snapshot == null ? "Reading synthesis" :
            pending == null || !pending.IsCompleted ? SolverWait(Environment.TickCount64) :
            pending.IsFaulted ? "Solver error" :
            plan == null ? "No reliable finish found" :
            auto.Running ? "Checking action readiness" : "Ready for manual use";
        ImGui.SetTooltip(reason);
    }

    private void DrawFinishForecast(RecipeStats r, State s, Plan? plan)
    {
        FinishForecast? finish = null;
        bool calculating = pending == null || !pending.IsCompleted;
        if (plan != null && FinishForecast.Complete(r, plan))
            finish = new(plan.End.Q, plan.Moves.Length);
        else if (plan != null && cancel != null)
        {
            // Only search when Details is visible. The live action never waits for this.
            var token = cancel.Token;
            finishEstimate ??= Task.Run(() => FinishForecast.Estimate(r, s, plan, token), token);
            calculating = !finishEstimate.IsCompleted;
            if (finishEstimate.IsCompletedSuccessfully) finish = finishEstimate.Result;
            else if (finishEstimate.IsFaulted) _ = finishEstimate.Exception;
        }
        if (finish is not { } result)
        {
            Pair("Forecasted finish", calculating ? "Calculating..." : "No finish found", Muted, Muted);
            return;
        }
        int quality = Math.Min(result.Quality, maximumQuality);
        string actions = result.Actions == 1 ? "1 action" : $"{result.Actions} actions";
        string value = r.Target > 0 ? $"{quality:N0} quality   ·   {actions}" : actions;
        Pair("Forecasted finish", value, Ink, quality >= r.Target ? Good : quality < requiredQuality ? Bad : Gold);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Estimated final quality and remaining actions, including the next action. Assumes success and Normal for unknown conditions.");
    }

    private void Forecast(RecipeStats r, State s)
    {
        if (currentOdds is { } odds) Pair("Next condition", $"Good {odds[1]:P1}   ·   Excellent {odds[2]:P1}", Muted, Muted);
        else ImGui.TextDisabled("Next condition   ·   Recalculating...");
        var plan = pending is { IsCompletedSuccessfully: true } ? pending.Result : null;
        DrawFinishForecast(r, s, plan);
        if (plan != null)
        {
            if (plan.FromRaphael) ImGui.TextColored(Good, "Raphael   ·   Target guaranteed in simulation");
            var next = plan.Moves[0];
            if (Specialist.CostsItem(next)) ImGui.TextColored(Colours[Tone.Streak], "Consumes 1 Crafter's Delineation");
            if (plan.Recheck && ExpertRisk.Risk(next))
                ImGui.TextColored(Colours[Tone.Streak], $"Success chance {ExpertRisk.Chance(s, next):P0}   ·   Recheck after action");
            else if (plan.Recheck) ImGui.TextDisabled("Rechecking after this action.");
            else if (next is Move.Miracle or Move.CarefulObservation) ImGui.TextDisabled("Recheck after the condition changes.");
            else if (plan.Moves[^1] == Move.Miracle) ImGui.TextDisabled("Preview ends at Material Miracle.");
            else if (plan.ProgressReserve) ImGui.TextDisabled("Progress reserved. Rechecking quality each step.");
            if (!plan.ProgressReserve && plan.End.P >= r.Goal && plan.End.Q < r.Target)
            {
                if (plan.End.Q < requiredQuality) ImGui.TextColored(Bad, "Below the recipe minimum.");
                else if (plan.Moves.Length == 1) ImGui.TextColored(Colours[Tone.Streak], "Finishing below the quality target.");
                else ImGui.TextDisabled("Below target. Completion takes priority.");
            }
            if (s.Combo != Move.None)
            {
                bool keep = s.Combo == Move.Touch ? next is Move.Standard or Move.Refined : next == Move.Advanced;
                ImGui.TextDisabled(keep ? "Continue the touch combo." : "Break the touch combo.");
            }
            if (plan.Alternative != null) ImGui.TextWrapped(plan.Alternative);
        }

        if (config.Delineations) Pair("Delineations", $"{s.Special.Stock} available", Ink, Muted);
        if (mission.Miracle > 0) Pair("Material Miracle", $"{s.Miracles} usable / {mission.Miracle} left   ·   {seconds}s", Ink, Muted);
        if (mission.Steady > 0) Pair("Stellar Steady Hand", $"{s.Charges} usable / {mission.Steady} left   ·   {s.Steady} steps", Ink, Muted);
        if (seconds > 0 && mission.Miracle == 0) Pair("Active effect", $"{seconds}s remaining", Ink, Muted);
        if (s.Steady > 0 && mission.Steady == 0) Pair("Guaranteed success", $"{s.Steady} steps left", Ink, Muted);
        if (mission.Miracle > 0 && recipeId == 37987 && (!Resin.Matches(r) || config.Miracle != 1))
        {
            ImGui.TextDisabled("General solver   ·   Resin preset unavailable");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Requires 315 base progress, 305 base quality, 776 CP, enhanced Good, 100% target and 1 Miracle.");
        }
    }
}
