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
    private bool inlineCount;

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
        inlineCount = false;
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
        if (recipe.Cosmic || !config.ReplaceSynthesize || context.Dismissed || !config.AutoShow && !settings) return;
        var addon = VisibleWindow("RecipeNote");
        if (addon == null || addon->NumBlockingAddons != 0 || TrialDialog() != null)
        {
            inlineCount = true; // No extra panel row while a native dialog is open.
            return;
        }
        var log = (AddonRecipeNote*)addon;
        var trial = log->TrialSynthesisButton;
        var quick = log->QuickSynthesisButton;
        var start = log->SynthesizeButton;
        if (trial == null || quick == null || start == null || quick == trial || quick == start ||
            trial->OwnerNode == null || quick->OwnerNode == null || start->OwnerNode == null ||
            !HasStartEvent(addon, quick, null)) return;
        var left = &trial->OwnerNode->AtkResNode;
        var middle = &quick->OwnerNode->AtkResNode;
        var right = &start->OwnerNode->AtkResNode;
        float scale = addon->GetScale();
        if (!left->IsVisible() || !middle->IsVisible() || !right->IsVisible() ||
            !BatchCount.Fits(left->ScreenX, left->Width, middle->ScreenX, right->ScreenX, scale)) return;
        float x = left->ScreenX + left->Width * scale;
        float width = right->ScreenX - x;
        float height = Math.Max(middle->Height, (ushort)22) * scale;
        var pos = ImGui.GetMainViewport().Pos + new Vector2(x, middle->ScreenY + (middle->Height * scale - height) / 2);
        var size = new Vector2(width, height);
        // Yield to a game dialog or another addon covering the same spot.
        var stage = AtkStage.Instance();
        var collision = stage == null ? null : stage->AtkCollisionManager;
        if (collision != null && collision->IntersectingAddon != null && collision->IntersectingAddon != addon &&
            ImGui.IsMouseHoveringRect(pos, pos + size, false))
        {
            inlineCount = true;
            return;
        }

        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Colours[Tone.Surface]);
        try
        {
            if (!ImGui.Begin("##CraftPivotBatch", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse)) return;
            inlineCount = true;
            float unit = Math.Min(width / 136f, height / 20f);
            ImGui.SetWindowFontScale(11.5f * unit / Unit);
            float h = Unit + 6 * unit;
            ImGui.SetCursorPos(new Vector2(2 * unit, Math.Max(0, (height - h) / 2)));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(2 * unit, 0));
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(unit, 3 * unit));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, h / 2);
            ImGui.PushStyleColor(ImGuiCol.Text, Colours[Tone.Controls]);
            try
            {
                ImGui.BeginDisabled(!quick->IsEnabled || auto.Running || transitioning);
                bool clicked = ImGui.Button("QS", new Vector2(25 * unit, h));
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Quick Synthesis");
                ImGui.SameLine();
                QuantityControls(width - 31 * unit, h, unit);
                if (clicked && ReadSelection() == recipe && addon->NumBlockingAddons == 0)
                    PressNativeButton(addon, quick);
            }
            finally
            {
                ImGui.PopStyleColor();
                ImGui.PopStyleVar(3);
                ImGui.SetWindowFontScale(1);
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }
    }

    private void QuantityControls(float width, float height, float scale)
    {
        int maximum = craftLimit ?? 1;
        float step = 17 * scale, maxWidth = 31 * scale;
        float field = Math.Max(24 * scale, width - 2 * step - maxWidth - 3 * ImGui.GetStyle().ItemSpacing.X);
        ImGui.BeginDisabled(craftCount <= 1);
        if (ImGui.Button("-##less", new Vector2(step, height))) craftCount--;
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.SetNextItemWidth(field);
        ImGui.PushStyleColor(ImGuiCol.Text, Gold);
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
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(craftLimit is int available ? $"Crafts available: {available:N0}" : "Waiting for the crafting log quantity.");
        ImGui.SameLine();
        ImGui.BeginDisabled(craftCount >= maximum);
        if (ImGui.Button("+##more", new Vector2(step, height))) craftCount++;
        ImGui.SameLine();
        if (ImGui.Button("Max", new Vector2(maxWidth, height))) craftCount = maximum;
        ImGui.EndDisabled();
    }
}
