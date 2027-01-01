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
        DrawToolIcon(gear, origin, size, hover ? Ink : Muted);
        return hit;
    }

    private static void DrawToolIcon(bool gear, Vector2 origin, float size, Vector4 colour)
    {
        var d = ImGui.GetWindowDrawList();
        var mid = origin + new Vector2(size / 2);
        var col = ImGui.GetColorU32(colour);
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
    }

    private void LiveSettingsButton()
    {
        // The native close button occupies the rightmost frame of the title bar.
        float size = ImGui.GetFrameHeight();
        var at = ImGui.GetWindowPos() + new Vector2(ImGui.GetWindowWidth() - 2 * size, 0);
        var end = at + new Vector2(size);
        bool hover = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, end, false);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(at, end, false);
        try
        {
            if (hover || settings) draw.AddCircleFilled(at + new Vector2(size / 2), size * .44f, ImGui.GetColorU32(Colours[Tone.Hover]));
            DrawToolIcon(true, at, size, Colours[Tone.Heading]);
        }
        finally { draw.PopClipRect(); }
        if (!hover) return;
        ImGui.SetTooltip("Settings");
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) overlaySettings.Set(!settings, "Synthesis");
    }

    private void LiveDetailsButton()
    {
        float width = ImGui.CalcTextSize("Details").X + 2 * ImGui.GetStyle().FramePadding.X + Unit;
        Right(width);
        ImGui.PushStyleColor(ImGuiCol.Button, Colours[Tone.Bar]);
        bool clicked;
        try { clicked = ImGui.Button("##liveDetails", new Vector2(width, ImGui.GetFrameHeight())); }
        finally { ImGui.PopStyleColor(); }
        if (clicked) detailsOpen = !detailsOpen;
        var min = ImGui.GetItemRectMin();
        var center = min + new Vector2(ImGui.GetStyle().FramePadding.X + Unit * .3f, ImGui.GetFrameHeight() / 2);
        var x = Vector2.UnitX * Unit * .28f;
        var y = Vector2.UnitY * Unit * .28f;
        var draw = ImGui.GetWindowDrawList();
        uint colour = ImGui.GetColorU32(Colours[Tone.Controls]);
        if (detailsOpen) draw.AddTriangleFilled(center - x - y, center + x - y, center + y, colour);
        else draw.AddTriangleFilled(center - x - y, center + x, center - x + y, colour);
        draw.AddText(min + ImGui.GetStyle().FramePadding + Vector2.UnitX * Unit, colour, "Details");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Forecast, condition chances and rotations");
    }

    private void Gauge(string name, int value, int target)
    {
        if (target <= 0) return;
        Pair($"{name}   {value:N0} / {target:N0}", value >= target ? "Complete" : $"{100d * value / target:F1}%", Ink, value >= target ? Good : Bad);
        Bar(value, target);
    }
    private void Windows(long now)
    {
        if (settings && overlaySettings.CloseIfHidden(SettingsHost())) draft = null;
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
            if (!forecastVisible) StopForecast();
            forecastVisible = false;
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
        float maxHeight = area.Y * .95f;
        bool live = context.Live;
        // Keep the action row stable. Only expanded live content needs a resizable scroll area.
        bool expanded = live && (detailsOpen || settings);
        float width = Math.Min(area.X * .97f, Unit * (live ? 340f / 15 : 29));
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
        if (live) ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Unit * .7f, Unit * .87f));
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
                LiveSettingsButton();
                Advice();
            }
            bool action = true;
            bool continuous = auto.Continuous;
            if (preparation is { Live: false })
            {
                if (Button(preparation.Starting ? "Stop after start" : "Cancel start")) StopCrafting();
            }
            else if (context.Selection is { } recipe && !NativeStartAvailable(recipe))
            {
                if (Button("Start Crafting")) BeginPreparation(recipe, now);
            }
            else if (continuous)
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
            if (!live && !showPreparation)
            {
                if (action) ImGui.SameLine();
                if (ToolIcon(true)) settings = !settings;
            }
            if (continuous && auto.Continuous)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                var dot = ImGui.GetCursorScreenPos() + new Vector2(Unit * .65f, ImGui.GetFrameHeight() / 2);
                ImGui.GetWindowDrawList().AddCircleFilled(dot, Unit * .22f, ImGui.GetColorU32(Good));
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Unit * 1.25f);
                ImGui.TextColored(Good, "Auto active");
            }
            if (live)
            {
                LiveDetailsButton();
                if (!auto.Running && auto.Message.Length > 0) ImGui.TextWrapped(auto.Message);
                else if (pending is { IsCompletedSuccessfully: true, Result.FinishStall: true })
                    ImGui.TextColored(Gold, "Finishing below the quality target.");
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
            if (!live && !settings) DetailsHeader();
            bool showSimulation = simulationOpen && !live && context.Selection != null;
            if (!settings && !detailsOpen && !showSimulation) return;
            if (live && !expanded) return; // Allocate the expanded area on the next frame.
            if (!expanded || ImGui.BeginChild("##details", Vector2.Zero, false))
            {
                if (live) ImGui.PushTextWrapPos(0);
                try
                {
                    if (settings)
                    {
                        DrawSettings();
                        if (!live) DetailsHeader();
                    }
                    if (detailsOpen) DrawDetails();
                }
                finally { if (live) ImGui.PopTextWrapPos(); }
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
            if (live) ImGui.PopStyleVar();
        }
    }

    private void DetailsHeader()
    {
        Divider();
        ImGui.SetNextItemOpen(detailsOpen, ImGuiCond.Always);
        detailsOpen = ImGui.CollapsingHeader("Details###CraftPivotDetails");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Raphael rotation and comparison");
    }

    private void DrawDetails()
    {
        if (context.Live)
        {
            if (snapshot is { } craft) Forecast(craft.R, craft.S);
            else if (forecastTarget is { } target)
            {
                DrawConditionOdds();
                DrawForecastRows(target);
            }
            else Pair("Forecasted finish", "Reading synthesis...", Muted, Muted);
            if (ImGui.TreeNode("Projected rotation"))
            {
                ImGui.TextDisabled(pending is { IsCompletedSuccessfully: true, Result.ProgressReserve: true } ? "Progress reserve only." : "Unknown steps assume Normal.");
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

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold, "Settings");
        ImGui.SameLine();
        if (ToolIcon(false)) { if (showStats) showStats = false; else OpenStats(); }
        ImGui.SameLine();
        if (Button("Stats")) OpenStats(1);
        Right(ImGui.CalcTextSize("Appearance").X + ImGui.GetStyle().FramePadding.X * 2);
        if (Button("Appearance")) OpenAppearance();
        bool edit = ImGui.Checkbox("Show in log and during synthesis", ref config.AutoShow);
        edit |= ImGui.Checkbox("Replace Synthesize with Start Crafting", ref config.ReplaceSynthesize);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use Craft Pivot's food, medicine, repeat count and Auto settings from the crafting log.");
        if (ImGui.Checkbox("Progress only", ref config.ProgressOnly))
        {
            previous = null;
            ResetForecastDisplay();
            edit = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Ordinary non-HQ items use progress only automatically.\nEnable to skip quality on every recipe, including collectables and expert crafts.");
        if (config.ProgressOnly)
            ImGui.TextColored(Colours[Tone.Streak], "Missing mandatory quality fails the craft.");
        else if (CurrentRecipe != 0 && data.GetExcelSheet<Lumina.Excel.Sheets.Recipe>().TryGetRow(CurrentRecipe, out var selected) &&
            !QualityPolicy.Matters(selected, context.Selection?.Cosmic == true || CosmicRecipe(CurrentRecipe)))
        {
            Right(ImGui.CalcTextSize("Automatic for this recipe").X);
            ImGui.TextColored(Muted, "Automatic for this recipe");
        }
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
            ControlWidth("Minimum condition", 10);
            edit |= ImGui.SliderInt("Minimum condition", ref config.RepairBelow, 1, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp);
            edit |= ImGui.Checkbox("Use nearby NPC mender", ref config.RepairAtMender);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Walk to a visible mender within 60 yalms using Mapping The Realm. Stay there after repairs.");
            ImGui.TextColored(Colours[Tone.Streak], config.RepairAtMender ? "Repair All spends gil." : "Self-repair uses dark matter.");
        }
        ImGui.EndDisabled();
        Divider();
        edit |= ImGui.Checkbox("Learn from observed conditions", ref config.Learn);
        edit |= ImGui.Checkbox("Neural Assist", ref config.UseNeuralAssist);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Uses a local neural model on supported difficult crafts.\nApplies to live advice, forecasts and simulations.\nLeave off to use Craft Pivot Solver alone.");
        edit |= ImGui.Checkbox("Expanded expert search", ref config.ExperimentalExpertSearch);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Experimental. The five strategies focus on progress, Inner Quiet,\n" +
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
        ImGui.BeginDisabled(config.ProgressOnly);
        ControlWidth("Quality target", 11);
        edit |= ImGui.SliderInt("Quality target", ref config.Target, 0, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp);
        ImGui.EndDisabled();
        DrawRewardMode(ref edit);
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
        ControlWidth("Auto timing", 11);
        if (ImGui.BeginCombo("Auto timing", Timing.Modes[config.TimingMode]))
        {
            for (int i = 0; i < Timing.Modes.Length; i++)
                if (ImGui.Selectable(Timing.Modes[i], i == config.TimingMode)) { config.TimingMode = i; edit = true; }
            ImGui.EndCombo();
        }
        if (config.TimingMode == 1)
        {
            ControlWidth("Minimum interval", 11);
            edit |= ImGui.SliderInt("Minimum interval", ref config.IntervalMs, 0, 10000, "%d ms", ImGuiSliderFlags.AlwaysClamp);
        }
        if (config.TimingMode == 2) ImGui.TextDisabled("2s for most buffs, 3s for other actions.");
        if (config.TimingMode != 0) ImGui.TextDisabled("Longer waits can cost Miracle time.");
        Divider();
        if (ImGui.Checkbox("Verbose crafting logs", ref config.VerboseLogging))
        {
            journal.Verbose = config.VerboseLogging;
            if (!edit) pi.SavePluginConfig(config);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Add solver choices, buffs, polling and confirmations to CraftLogs/CraftPivot.log and Dalamud debug logs.\nNormal logging stays on. Keeps five 5 MiB files.");
        if (edit) { previous = null; ResetForecastDisplay(); auto.Stop(); Stop(); pi.SavePluginConfig(config); }
    }

    private static readonly string[] RewardOptions =
        ["Automatic", "EXP per hour", "Scrips per hour", "Maximum per craft", "Cosmic mission", "Minimum tier"];

    private void ControlWidth(string label, float units)
    {
        float room = Width - ImGui.CalcTextSize(label).X - ImGui.GetStyle().ItemInnerSpacing.X;
        ImGui.SetNextItemWidth(Math.Clamp(room, Unit * 4, Unit * units));
    }

    private void DrawRewardMode(ref bool edit)
    {
        config.RewardMode = Math.Clamp(config.RewardMode, 0, RewardOptions.Length - 1);
        bool disabled = config.ProgressOnly || config.Target != 100;
        ImGui.BeginDisabled(disabled);
        ControlWidth("Collectables", 12);
        if (ImGui.BeginCombo("Collectables", RewardOptions[config.RewardMode]))
        {
            for (int i = 0; i < RewardOptions.Length; i++)
                if (ImGui.Selectable(RewardOptions[i], i == config.RewardMode)) { config.RewardMode = i; edit = true; }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Requires a 100% quality target. Automatic favours Firmament EXP, shop rewards, top custom deliveries and Cosmic gold.\nHourly goals use action waits. Expert crafts aim for the highest tier. Unknown rewards keep the full quality target.");
        if (config.RewardMode == (int)RewardGoal.Minimum)
        {
            ControlWidth("Reward tier", 12);
            edit |= ImGui.SliderInt("Reward tier", ref config.RewardTier, 1, 3, "%d", ImGuiSliderFlags.AlwaysClamp);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Aim for this tier and then finish. Two-tier deliveries use their top reward for 2 or 3.");
        }
        ImGui.EndDisabled();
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
            string action = plan == null ? status : Solver.Name(plan.Moves[0]);
            string step = $"Step {craft.S.Step}  ·  {craft.S.Condition}";
            float right = ImGui.CalcTextSize(step).X;
            float available = Math.Max(1, Width - right - ImGui.GetStyle().ItemSpacing.X);
            float fit = Math.Min(1, available / Math.Max(1, ImGui.CalcTextSize(action).X));
            var pos = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), Unit * fit,
                pos + Vector2.UnitY * ((1 - fit) * Unit / 2), ImGui.GetColorU32(Gold), action);
            ImGui.Dummy(new Vector2(Width, Unit));
            ImGui.GetWindowDrawList().AddText(new Vector2(ImGui.GetItemRectMax().X - right, pos.Y),
                ImGui.GetColorU32(Colours[Tone.Streak]), step);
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

    private bool forecastVisible;
    private ForecastDisplay? displayedForecast;
    private int? forecastTarget;

    private void ResetForecastDisplay()
    {
        currentOdds = null;
        displayedForecast = null;
        forecastTarget = null;
        StopForecast();
    }


    // Each job owns its result slot. A cancelled worker cannot publish into the next step.
    private sealed class LiveProjection
    {
        internal readonly CancellationTokenSource Cancel;
        internal readonly Task Worker;
        internal readonly int Seconds;
        internal static readonly FinishForecast Empty = new();
        internal volatile FinishForecast Result = Empty;

        internal LiveProjection(SimulationInput input, Continuation continuation, CancellationToken token)
        {
            Cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            Seconds = continuation.MiracleMs / 1000;
            var linked = Cancel.Token;
            Worker = Task.Run(() => Simulation.Forecast(input, continuation, value => Result = value, linked), linked);
        }
    }

    private void StopForecast()
    {
        if (finishEstimate is not { } job) return;
        finishEstimate = null;
        job.Cancel.Cancel();
        job.Cancel.Dispose();
    }

    private LiveProjection StartForecast(RecipeStats r, State s, Plan plan, RecipeHistory row, CancellationToken token)
    {
        var rates = Enumerable.Range(0, 5).Select(mode => ConditionBook.All.Select(c =>
            book.CachedRead(row, mode, (int)c, false, config.Learn).Used.ToArray()).ToArray()).ToArray();
        var recipe = new MacroInput((uint)recipeId, row.Name, r with { Target = maximumQuality },
            0, r.Level, row.Expert, 0, 0, s.Q);
        var input = new SimulationInput(recipe, r.Target, requiredQuality, row.Flags, rates,
            r.Target > 0 && config.PreferRaphael ? macro : null, config.ExperimentalExpertSearch, config.Delineations,
            s.Special.Stock, s.Miracles, s.Charges, config.TimingMode, config.IntervalMs,
            FinishForecast.Samples, Random.Shared.Next(int.MaxValue - FinishForecast.Samples), config.EndCraftIfStalled,
            currentRewards, config.UseNeuralAssist);
        s.Special = s.Special with { Observations = Math.Max(0, 3 - observationsUsed) };
        bool resin = recipeId == 37987 && MiracleCap((uint)recipeId) == 1 &&
            (s.Miracles == 1 || miracles.Used == 1 || s.MiracleActive);
        var start = new Continuation(s, SimulationBatch.Decision.From(plan), observeRun, seconds * 1000,
            resin, config.Delineations && quickAvailable, MissionBudget((uint)recipeId, r, s));
        return new LiveProjection(input, start, token);
    }

    private void DrawFinishForecast(RecipeStats r, State s, Plan? plan)
    {
        forecastVisible = true;
        if (plan != null && cancel != null && live != null)
        {
            if (finishEstimate is { } old && s.MiracleActive && old.Seconds - seconds >= 5) StopForecast();
            finishEstimate ??= StartForecast(r, s, plan, live, cancel.Token);
        }
        bool failed = finishEstimate?.Worker.IsFaulted == true;
        if (failed) _ = finishEstimate!.Worker.Exception;
        string? error = failed || pending?.IsFaulted == true ? "Forecast unavailable" :
            pending is { IsCompletedSuccessfully: true, Result: null } ? "No route found" : null;
        forecastTarget = r.Target;
        displayedForecast ??= new();
        displayedForecast.Update(s.Step, finishEstimate?.Result,
            plan == null ? null : ExpertRisk.Chance(s, plan.Moves[0]), error);
        DrawForecastRows(r.Target);
    }

    private void DrawForecastRows(int target)
    {
        if (displayedForecast is not { } display) return;
        var result = display.Finish ?? LiveProjection.Empty;
        bool failed = display.Error != null;
        string status = display.Error ?? (result.Done == 0 ? "Calculating..." :
            $"{result.Done} / {FinishForecast.Samples} samples");
        Pair("Forecasted finish", status, Ink, failed ? Bad : Muted);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip((display.Finish != null ? $"Last complete forecast from step {display.Step}.\n" : "") +
                "Results update after 100 samples. Quality and actions average successful finishes only.");
        bool ready = result.Done > 0 && !failed;
        bool finished = ready && result.Success > 0;
        double quality = finished ? (double)result.Quality / result.Success : 0;
        string Empty() => ready ? "No finishes" : "...";
        void ChanceRow(string label, int count)
        {
            double rate = ready ? (double)count / result.Done : 0;
            Pair(label, ready ? $"{rate:P0}" : "...", Muted, ready ? GoalBar.Style(count, result.Done, Colours).Color : Muted);
        }
        if (target > 0)
        {
            Pair("Average quality", finished ? $"{quality:N0} / {maximumQuality:N0}" : Empty(), Muted,
                !finished ? Muted : quality >= target ? Good : quality < requiredQuality ? Bad : Gold);
            ChanceRow("Maximum quality chance", result.Max);
        }
        ChanceRow("Completion chance", result.Success);
        Pair("Remaining actions", finished ? $"{(double)result.Actions / result.Success:N1}" : Empty(), Muted, Ink);
        var chance = display.Chance;
        Pair("Next action success", chance == null ? "..." : $"{chance:P0}", Muted,
            chance == null ? Muted : chance < 1 ? Colours[Tone.Streak] : Good);
    }

    private void DrawConditionOdds()
    {
        if (currentOdds is { } odds) Pair("Next condition", $"Good {odds[1]:P1}   ·   Excellent {odds[2]:P1}", Muted, Muted);
        else Pair("Next condition", "Calculating...", Muted, Muted);
    }

    private void Forecast(RecipeStats r, State s)
    {
        DrawConditionOdds();
        var plan = pending is { IsCompletedSuccessfully: true } ? pending.Result : null;
        DrawFinishForecast(r, s, plan);
        if (r.Target == 0 && s.Q < requiredQuality)
            ImGui.TextColored(Bad, $"Progress only   ·   {requiredQuality:N0} quality required");
        if (plan != null)
        {
            if (plan.FromRaphael) ImGui.TextColored(Good, "Raphael   ·   Selected for this step");
            var next = plan.Moves[0];
            if (Specialist.CostsItem(next)) ImGui.TextColored(Colours[Tone.Streak], "Consumes 1 Crafter's Delineation");
            if (plan.Moves.Length > 1 && plan.Moves[^1] == Move.Miracle) ImGui.TextDisabled("Preview ends at Material Miracle.");
            else if (plan.ProgressReserve) ImGui.TextDisabled("Progress reserved.");
            if (currentRewards is { } payouts && plan.End.P >= r.Goal && plan.End.Q >= payouts.Low)
                Pair("Planned collectability", $"{Math.Min(plan.End.Q, maximumQuality) / 10:N0}", Muted, Good);
            else if (!plan.ProgressReserve && plan.End.P >= r.Goal && plan.End.Q < r.Target)
            {
                if (plan.End.Q < requiredQuality) ImGui.TextColored(Bad, "Below the recipe minimum.");
                else if (plan.Moves.Length == 1) ImGui.TextColored(Colours[Tone.Streak], "Finishing below the quality target.");
                else ImGui.TextDisabled("Below target. Completion takes priority.");
            }
            if (r.Target > 0 && s.Combo != Move.None)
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
        if (mission.Miracle > 0 && recipeId == 37987 && (!Resin.Matches(r) || MiracleCap((uint)recipeId) != 1))
        {
            ImGui.TextDisabled("General solver   ·   Resin preset unavailable");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Requires 315 base progress, 305 base quality, 776 CP, enhanced Good, 100% target and 1 Miracle.");
        }
    }
}
