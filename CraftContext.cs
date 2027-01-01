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

// Bound observations to one requested batch. Never infer a score multiplier
// from quality alone. Use the observed score only to budget time, never to
// abandon a recipe or lower its mandatory quality.
internal sealed class MissionPace
{
    private int completed = -1;
    private uint before, gained;
    private int samples;
    internal void Observe(int done, uint score)
    {
        if (completed == done) return;
        if (done == completed + 1 && completed >= 0 && score > before)
        {
            gained += score - before;
            samples++;
        }
        else { gained = 0; samples = 0; }
        before = score;
        completed = done;
    }

    internal int ForTier(int remaining, uint score, uint silver, uint gold)
    {
        if (remaining <= 1 || samples == 0 || gained == 0 || gold == 0 || score >= gold) return remaining;
        // Reserve enough future attempts to reach the next achievable tier
        // using the observed pace. Keep crafting the full requested batch.
        int Needed(uint tier) => (int)Math.Min(int.MaxValue,
            Math.Ceiling((double)(tier - score) * samples / gained));
        int needed = Needed(gold);
        if (needed > remaining && silver > score && silver < gold) needed = Needed(silver);
        return Math.Clamp(needed, 1, remaining);
    }
}

internal readonly record struct MissionActions(int Miracle, int Steady)
{
    // Null means unavailable recipe data. Keep the final charge until the main recipe is known.
    internal uint? MainRecipe { get; init; }
    internal bool Reserves(uint recipe) => MainRecipe != recipe || recipe == 0;

    // Limits are remaining per-craft allowances, independent of the mission's charge floor.
    internal (int Miracles, int Steady) Usable(uint recipe, int miracles, int steady, int attempts = 1, int spentMiracles = 0, int spentSteady = 0)
    {
        // Recreate the charge pool at the start of this craft so consuming one charge
        // does not unlock a second share. Odd charges go to earlier final crafts.
        int Share(int remaining, int spent) => attempts <= 1 ? remaining :
            Math.Max(0, (int)Math.Ceiling((remaining + spent) / (double)attempts) - spent);
        if (!Reserves(recipe))
            return (Math.Clamp(miracles, 0, Share(Miracle, spentMiracles)),
                Math.Clamp(steady, 0, Share(Steady, spentSteady)));
        const int reserve = 1;
        return (Math.Clamp(miracles, 0, Math.Max(0, Miracle - reserve)),
            0);
    }

    internal static int Budget(int left, int attempts, int work, int nextWork, bool gold)
    {
        if (attempts <= 1 || left == int.MaxValue) return left;
        // Reserve setup time for the next crafts, weighting the current craft by work left.
        long future = (long)(attempts - 1) * (Math.Max(1, nextWork) + 2);
        if (left >= future + work + 6) return (int)(left - future);
        int share = (int)((long)left * work / Math.Max(1L, work + future));
        // Before reaching gold, avoid abandoning a nearly finished attempt to chase another.
        return Math.Min(left, Math.Max(share, gold ? 1 : Math.Min(work, 6)));
    }

    internal static MissionActions From(ushort mission, uint first, int count1, uint second, int count2)
    {
        if (mission == 0) return default;
        int Count(uint id) => first == id ? count1 : second == id ? count2 : 0;
        return new(Count(Solver.ActionId(Move.Miracle)), Count(Solver.ActionId(Move.Steady)));
    }
}
