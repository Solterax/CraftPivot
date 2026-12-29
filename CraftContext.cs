namespace CraftPivot;

internal readonly record struct Preview(uint Id, string Name, int Difficulty, int Quality, int Durability, bool Cosmic, uint Job = 0);

internal readonly record struct AnchorBounds(float X, float Y, float Width)
{
    internal (float X, float Y) Attach(float screenWidth, float screenHeight, float width, float height, float gap)
    {
        float right = X + Width + gap;
        float left = X - width - gap;
        bool useRight = right + width <= screenWidth || screenWidth - right >= X - gap;
        return (Math.Clamp(useRight ? right : left, 0, Math.Max(0, screenWidth - width)),
            Math.Clamp(Y, 0, Math.Max(0, screenHeight - height)));
    }
}

internal static class OverlayFit
{
    // ImGui rounds auto-fit heights down. Ignore a fractional pixel of overflow.
    internal static bool Fits(float content, float available) => content <= MathF.Floor(available) + 1;
}

internal sealed class OverlaySettings
{
    internal bool Open { get; private set; }
    internal string? Host { get; private set; }

    internal void Set(bool open, string? host)
    {
        Open = open;
        Host = open ? host : null;
    }

    // Standalone settings can attach later, even if the log has no recipe selected yet.
    internal bool CloseIfHidden(string? visibleHost)
    {
        if (!Open) return false;
        Host ??= visibleHost;
        if (Host == visibleHost) return false;
        Set(false, null);
        return true;
    }
}

internal sealed class CraftContext
{
    internal Preview? Selection { get; private set; }
    internal bool Live { get; private set; }
    internal string? AnchorAddon => Live ? "Synthesis" : Selection?.Cosmic switch
    {
        true => "WKSRecipeNotebook",
        false => "RecipeNote",
        null => null
    };
    internal bool Dismissed { get; set; }
    public void Update(Preview? selection, bool live)
    {
        if (live && !Live || selection != null && Selection?.Id != selection?.Id) Dismissed = false;
        Live = live;
        Selection = live ? null : selection;
    }
    internal bool Show(bool logVisible, bool autoShow = true, bool running = false) =>
        (Live || logVisible && Selection != null) && (running || autoShow && !Dismissed);
}

internal readonly record struct MissionActions(int Miracle, int Steady)
{
    // Null means unavailable recipe data. Keep the final charge until the main recipe is known.
    internal uint? MainRecipe { get; init; }
    internal bool Reserves(uint recipe) => MainRecipe != recipe || recipe == 0;

    // Limits are remaining per-craft allowances, independent of the mission's charge floor.
    internal (int Miracles, int Steady) Usable(uint recipe, int miracles, int steady)
    {
        int reserve = Reserves(recipe) ? 1 : 0;
        return (Math.Clamp(miracles, 0, Math.Max(0, Miracle - reserve)),
            Math.Clamp(steady, 0, Math.Max(0, Steady - reserve)));
    }

    internal static MissionActions From(ushort mission, uint first, int count1, uint second, int count2)
    {
        if (mission == 0) return default;
        int Count(uint id) => first == id ? count1 : second == id ? count2 : 0;
        return new(Count(Solver.ActionId(Move.Miracle)), Count(Solver.ActionId(Move.Steady)));
    }
}
