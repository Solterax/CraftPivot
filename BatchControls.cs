using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private int? craftLimit;
    private uint countRecipe;
    private int countEdit;
    private long nextLayoutWarning;

    private int? AvailableCrafts(Preview recipe)
    {
        if (ReadSelection() != recipe) return null;
        var addon = VisibleWindow(recipe.Cosmic ? "WKSRecipeNotebook" : "RecipeNote");
        if (addon == null) return null;
        var text = recipe.Cosmic ? addon->GetTextNodeById(34)
            : ((AddonRecipeNote*)addon)->SelectedRecipeQuantityCraftableFromMaterialsInInventory;
        return text == null ? null : BatchCount.Parse(text->NodeText.ToString());
    }

    private void DrawBatchRow()
    {
        if (context.Selection is not { } recipe || context.Live || preparation != null) return;
        if (countRecipe != recipe.Id)
        {
            countRecipe = recipe.Id;
            craftCount = 1;
            countEdit++;
        }
        craftLimit = AvailableCrafts(recipe);
        int clamped = BatchCount.Clamp(craftCount, craftLimit);
        if (clamped != craftCount) { craftCount = clamped; countEdit++; }
        if (context.Dismissed || !config.AutoShow && !settings) return;
        var addon = VisibleWindow(recipe.Cosmic ? "WKSRecipeNotebook" : "RecipeNote");
        if (addon == null || addon->NumBlockingAddons != 0 || TrialDialog() != null) return;
        if (recipe.Cosmic)
        {
            // The Cosmic notebook has a different addon layout and only a start button.
            var button = SynthesizeButton(addon, true);
            if (button == null || button->OwnerNode == null) return;
            var node = &button->OwnerNode->AtkResNode;
            if (!node->IsVisible() || node->Height == 0) return;
            float zoom = BatchCount.RowScale(0, 0, node->Transform.M11, addon->GetScale());
            var row = BatchCount.QuantityOnlyRow(addon->X, node->ScreenX, zoom);
            if (row is not { } bounds) return;
            DrawLogControls(recipe, addon, null, node, zoom, bounds.X, bounds.Width);
            return;
        }
        var log = (AddonRecipeNote*)addon;
        var trial = log->TrialSynthesisButton;
        var quick = log->QuickSynthesisButton;
        var start = log->SynthesizeButton;
        if (start == null || start->OwnerNode == null) return;
        var right = &start->OwnerNode->AtkResNode;
        if (!right->IsVisible() || right->Height == 0) return;
        AtkResNode* left = trial == null || trial == start || trial->OwnerNode == null
            ? null : &trial->OwnerNode->AtkResNode;
        AtkResNode* middle = quick == null || quick == start || quick->OwnerNode == null
            ? null : &quick->OwnerNode->AtkResNode;
        bool showTrial = left != null && left->IsVisible();
        bool showQuick = middle != null && middle->IsVisible();
        // The game can hide either optional button before the crafter unlocks it.
        // Anchor quantities to Start alone, leaving any visible Trial button untouched.
        if (!showQuick || !showTrial)
        {
            float zoom = BatchCount.RowScale(0, 0, right->Transform.M11, addon->GetScale());
            float boundary = showTrial ? Math.Max(addon->X, left->ScreenX + left->Width * zoom) : addon->X;
            if (!showQuick)
            {
                if (BatchCount.QuantityOnlyRow(boundary, right->ScreenX, zoom) is { } bounds)
                    DrawLogControls(recipe, addon, null, right, zoom, bounds.X, bounds.Width);
                return;
            }
            if (quick != trial && HasStartEvent(addon, quick, null) &&
                BatchCount.QuickOnlyRow(boundary, middle->ScreenX, right->ScreenX, zoom) is { } row)
                DrawLogControls(recipe, addon, quick, middle, zoom, row.X, row.Width);
            return;
        }
        if (quick == trial || !HasStartEvent(addon, quick, null)) return;
        float localGap = left->ParentNode == right->ParentNode ? right->X - left->X : 0;
        float scale = BatchCount.RowScale(right->ScreenX - left->ScreenX, localGap,
            middle->Transform.M11, addon->GetScale());
        if (!BatchCount.Fits(left->ScreenX, left->Width, middle->ScreenX, right->ScreenX, scale))
        {
            long now = Environment.TickCount64;
            if (now >= nextLayoutWarning)
            {
                nextLayoutWarning = now + 30000;
                this.log.Warning($"Batch controls skipped. Zoom={addon->GetScale()} Scale={scale} LocalGap={localGap} " +
                    $"TrialX={left->ScreenX} TrialWidth={left->Width} QuickX={middle->ScreenX} StartX={right->ScreenX}");
            }
            return;
        }
        float x = left->ScreenX + left->Width * scale;
        DrawLogControls(recipe, addon, quick, middle, scale, x, right->ScreenX - x);
    }

    private void DrawLogControls(Preview recipe, AtkUnitBase* addon, AtkComponentButton* quick,
        AtkResNode* anchor, float scale, float x, float width)
    {
        float height = MathF.Ceiling(Math.Max(anchor->Height, (ushort)22) * scale) + 4;
        var pos = ImGui.GetMainViewport().Pos + new Vector2(x, anchor->ScreenY + (anchor->Height * scale - height) / 2);
        var size = new Vector2(width, height);
        // Yield to a game dialog or another addon covering the same spot.
        var stage = AtkStage.Instance();
        var collision = stage == null ? null : stage->AtkCollisionManager;
        if (collision != null && collision->IntersectingAddon != null && collision->IntersectingAddon != addon &&
            ImGui.IsMouseHoveringRect(pos, pos + size, false)) return;

        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        try
        {
            if (!ImGui.Begin("##CraftPivotBatch", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse)) return;
            float center = pos.Y + height * .5f;
            if (quick != null)
            {
                // Only the regular log needs its full-size Quick Synthesis button covered.
                float left = anchor->ScreenX + ImGui.GetMainViewport().Pos.X;
                ImGui.GetWindowDrawList().AddRectFilled(new Vector2(left, center - 10 * scale),
                    new Vector2(Math.Min(pos.X + width, left + anchor->Width * scale), center + 11 * scale),
                    0xFF292929, 5 * scale);
            }
            float unit = quick == null ? scale : Math.Min(width / 126f, scale);
            ImGui.SetWindowFontScale(11.8f * unit / Unit);
            float padding = (quick == null ? 4.5f : 3f) * unit;
            float h = Unit + 2 * padding;
            float top = BatchCount.CenteredTop(center, h) - ImGui.GetWindowPos().Y;
            ImGui.SetCursorPos(new Vector2(2 * unit, Math.Max(0, top)));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(2 * unit, 0));
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(unit, padding));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, h / 2);
            ImGui.PushStyleColor(ImGuiCol.FrameBg, 0xFF191919u);
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, 0xFF252525u);
            ImGui.PushStyleColor(ImGuiCol.FrameBgActive, 0xFF181818u);
            ImGui.PushStyleColor(ImGuiCol.TextSelectedBg, 0xAA386B99u);
            try
            {
                bool clicked = false;
                if (quick != null)
                {
                    ImGui.BeginDisabled(!quick->IsEnabled || auto.Running || transitioning);
                    clicked = LogButton("QS", 24 * unit, h);
                    ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Quick Synthesis");
                    ImGui.SameLine();
                }
                QuantityControls(width - (quick == null ? 4 : 30) * unit, h, unit);
                if (clicked && ReadSelection() == recipe && addon->NumBlockingAddons == 0)
                    PressNativeButton(addon, quick);
            }
            finally
            {
                ImGui.PopStyleColor(4);
                ImGui.PopStyleVar(3);
                ImGui.SetWindowFontScale(1);
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(4);
        }
    }

    private static void LogLabel(string text, Vector2 min, Vector2 max, uint color)
    {
        var draw = ImGui.GetWindowDrawList();
        var size = ImGui.CalcTextSize(text);
        float fit = Math.Min(1, (max.X - min.X - 2) / Math.Max(1, size.X));
        var center = (min + max - size * fit) * .5f;
        var at = new Vector2(MathF.Round(center.X), MathF.Round(center.Y));
        draw.AddText(ImGui.GetFont(), Unit * fit, at + Vector2.UnitY, ImGui.GetColorU32(0xE0000000u), text);
        draw.AddText(ImGui.GetFont(), Unit * fit, at, ImGui.GetColorU32(color), text);
    }

    private static bool LogButton(string label, float width, float height)
    {
        bool clicked = ImGui.InvisibleButton(label, new Vector2(width, height));
        bool down = ImGui.IsItemActive(), hover = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        float radius = Math.Min(width, height) * .5f;
        float px = Math.Max(1f, height / 18f);
        var inset = new Vector2(px);
        // Dark rim, upper bevel and a shaded lower face like the adjacent Trial button.
        draw.AddRectFilled(min, max + Vector2.UnitY * px, ImGui.GetColorU32(hover ? 0xFF8DAED0u : 0xFF121212u), radius);
        min += inset;
        max -= inset;
        draw.AddRectFilled(min, max, ImGui.GetColorU32(down ? 0xFF242424u : 0xFF393939u), radius);
        draw.PushClipRect(min, new Vector2(max.X, min.Y + (max.Y - min.Y) * .48f), true);
        draw.AddRectFilled(min, max, ImGui.GetColorU32(down ? 0xFF343434u : hover ? 0xFF807465u : 0xFF565656u), radius);
        draw.AddRect(min, max, ImGui.GetColorU32(down ? 0xFF222222u : 0xFF898989u), radius);
        draw.PopClipRect();
        if (down) { min.Y += px; max.Y += px; }
        if (label is "-" or "+")
        {
            var c = (min + max) * .5f;
            float d = height * .21f;
            draw.AddLine(c - Vector2.UnitX * d, c + Vector2.UnitX * d, ImGui.GetColorU32(0xFFEDF5FAu), px * 1.4f);
            if (label == "+") draw.AddLine(c - Vector2.UnitY * d, c + Vector2.UnitY * d, ImGui.GetColorU32(0xFFEDF5FAu), px * 1.4f);
        }
        else LogLabel(label, min, max, label == "QS" ? 0xFFB5D9F6u : 0xFFF0F4FAu);
        return clicked;
    }

    private void QuantityControls(float width, float height, float scale)
    {
        int maximum = craftLimit ?? 1;
        float step = 16 * scale, maxWidth = 29 * scale;
        float field = Math.Max(24 * scale, width - 2 * step - maxWidth - 3 * ImGui.GetStyle().ItemSpacing.X);
        ImGui.BeginDisabled(craftCount <= 1);
        if (LogButton("-", step, height)) craftCount--;
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.SetNextItemWidth(field);
        ImGui.PushStyleColor(ImGuiCol.Text, 0xFFA8DCFFu);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, scale * 2);
        ImGui.BeginDisabled(maximum < 1);
        string entered = craftCount.ToString();
        if (ImGui.InputText($"##crafts{countEdit}", ref entered, 32,
            ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.AutoSelectAll) && entered.Length != 0)
        {
            craftCount = BatchCount.FromInput(entered, craftLimit);
            // Discard the active text buffer if the typed or pasted value was out of range.
            if (entered != craftCount.ToString()) countEdit++;
        }
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var draw = ImGui.GetWindowDrawList();
        if (!ImGui.IsItemActive())
        {
            draw.AddRectFilled(min, max, 0xFF191919, 3 * scale);
            LogLabel(craftCount.ToString(), min, max, 0xFFA8DCFF);
        }
        draw.AddRect(min, max, ImGui.IsItemActive() || ImGui.IsItemHovered() ? 0xFF86B5DBu : 0xFF514D47u, 3 * scale);
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(craftLimit is int available ? $"Crafts available: {available:N0}" : "Waiting for the crafting log quantity.");
        ImGui.SameLine();
        ImGui.BeginDisabled(craftCount >= maximum);
        if (LogButton("+", step, height)) craftCount++;
        ImGui.SameLine();
        if (LogButton("Max", maxWidth, height)) craftCount = maximum;
        ImGui.EndDisabled();
    }
}
