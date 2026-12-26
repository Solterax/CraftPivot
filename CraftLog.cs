using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Game.WKS;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly CraftContext context = new();
    private MissionActions mission;

    private AnchorBounds? ReadAnchorBounds()
    {
        if (context.AnchorAddon is not { } name) return null;
        var addon = (AtkUnitBase*)gui.GetAddonByName(name).Address;
        if (addon == null || !addon->IsVisible || !addon->IsReady) return null;
        float width = addon->GetScaledWidth(true);
        return width > 0 ? new AnchorBounds(addon->X, addon->Y, width) : null;
    }

    private Preview? ReadSelection()
    {
        bool Visible(string name)
        {
            var addon = (AtkUnitBase*)gui.GetAddonByName(name).Address;
            return addon != null && addon->IsVisible && addon->IsReady;
        }
        bool cosmic = Visible("WKSRecipeNotebook");
        if (!cosmic && !Visible("RecipeNote")) return null;
        var note = RecipeNote.Instance();
        var list = note == null ? null : note->RecipeList;
        if (list == null || list->Recipes == null || list->SelectedIndex >= list->RecipeCount) return null;
        var entry = list->SelectedRecipe;
        if (entry == null || entry->RecipeId == 0) return null;
        if (context.Selection is { } cached && cached.Id == entry->RecipeId && cached.Cosmic == cosmic) return cached;
        if (!data.GetExcelSheet<Recipe>().TryGetRow(entry->RecipeId, out var recipe)) return null;
        return new(entry->RecipeId, recipe.ItemResult.Value.Name.ToString(), entry->Difficulty,
            (int)entry->Quality, entry->Durability, cosmic, recipe.CraftType.RowId + 8);
    }

    // A mission can be active without a duty action or with all charges spent.
    private static ushort ActiveMissionId()
    {
        var wks = WKSManager.Instance();
        if (wks == null || !wks->IsLoaded ||
            wks->State.CurrentMission.Rank == WKSMissionModule.MissionRank.Failed) return 0;
        return wks->State.CurrentMission.MissionUnitRowId;
    }

    private MissionActions? ReadMission()
    {
        var wks = WKSManager.Instance();
        if (wks == null || !wks->IsLoaded || wks->State.CurrentMission.MissionUnitRowId == 0) return default;
        var duty = DutyActionManager.GetInstanceIfReady();
        if (duty == null) return default;
        ushort unit = wks->State.CurrentMission.MissionUnitRowId;
        var actions = MissionActions.From(unit,
            duty->ActionId[0], duty->CurCharges[0], duty->ActionId[1], duty->CurCharges[1]);
        if (actions == default || !data.GetExcelSheet<WKSMissionUnit>().TryGetRow(unit, out var row) ||
            row.WKSMissionRecipe.RowId == 0 ||
            !data.GetExcelSheet<WKSMissionRecipe>().TryGetRow(row.WKSMissionRecipe.RowId, out var recipes)) return actions;
        // The last populated slot is the mission product. Earlier recipes supply its ingredients.
        // Match the recipe itself so retries and reopening the log never release a reserved charge.
        uint? main = null;
        foreach (var recipe in recipes.Recipe)
            if (recipe.RowId != 0) main = recipe.RowId;
        return actions with { MainRecipe = main };
    }
}
