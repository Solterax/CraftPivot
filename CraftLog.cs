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
            (int)entry->Quality, entry->Durability, cosmic);
    }

    private static MissionActions? ReadMission()
    {
        var wks = WKSManager.Instance();
        if (wks == null || !wks->IsLoaded || wks->State.CurrentMission.MissionUnitRowId == 0) return default;
        var duty = DutyActionManager.GetInstanceIfReady();
        if (duty == null) return default;
        return MissionActions.From(wks->State.CurrentMission.MissionUnitRowId,
            duty->ActionId[0], duty->CurCharges[0], duty->ActionId[1], duty->CurCharges[1]);
    }
}
