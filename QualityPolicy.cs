using Lumina.Excel.Sheets;

namespace CraftPivot;

// Apply the same exclusions to preview, simulation and live planning.
// Protect special recipes independently of whether the result can be HQ.
internal static class QualityPolicy
{
    internal static bool Matters(Recipe recipe, bool cosmic)
    {
        if (recipe.ItemResult.RowId == 0) return true;
        var item = recipe.ItemResult.Value;
        return recipe.CanHq || item.CanBeHq || item.IsCollectable || item.AlwaysCollectable ||
            recipe.CollectableMetadataKey != 0 || recipe.RequiredQuality > 0 || recipe.IsExpert ||
            recipe.Number == 0 || recipe.MaxAdjustableJobLevel.RowId != 0 || cosmic;
    }

    internal static int HqCap(Recipe recipe, bool cosmic, int maximum) =>
        !cosmic && !recipe.IsExpert && recipe.CanHq && recipe.RequiredQuality == 0 &&
        recipe.CollectableMetadataKey == 0 && !recipe.ItemResult.Value.IsCollectable &&
        !recipe.ItemResult.Value.AlwaysCollectable ? maximum : 0;

    internal static int Target(Recipe recipe, bool cosmic, int maximum, int percent, bool forceProgress) =>
        forceProgress || !Matters(recipe, cosmic) ? 0 :
            Math.Max((int)recipe.RequiredQuality, (int)((long)maximum * percent / 100));
}
