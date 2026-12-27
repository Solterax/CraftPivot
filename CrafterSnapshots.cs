namespace CraftPivot;

// Effective values already include gear, soul stone, food and medicine.
public readonly record struct CrafterStats(uint Job, int Level, int Craftsmanship, int Control, int MaxCp,
    uint Tool, bool EnhancedGood, bool Manipulation, bool Specialist)
{
    internal bool Valid => Job is >= 8 and <= 15 && Level > 0 && Craftsmanship > 0 && Control > 0 && MaxCp > 0 && Tool != 0;

    internal RecipeStats ForRecipe(int recipeLevel, int progressDivider, int progressModifier,
        int qualityDivider, int qualityModifier, int goal, int quality, int durability, bool expert, bool variable) =>
        new(Level, RecipeRules.BaseGain(Craftsmanship, progressDivider, 2, progressModifier, Level, recipeLevel),
            RecipeRules.BaseGain(Control, qualityDivider, 35, qualityModifier, Level, recipeLevel),
            goal, quality, durability, MaxCp, EnhancedGood, Manipulation, Level >= recipeLevel + 10 && !expert && !variable);
}

public sealed record JobSnapshot(CrafterStats Stats, DateTime CapturedUtc);

internal sealed class CrafterSnapshots(Dictionary<ulong, Dictionary<uint, JobSnapshot>> saved)
{
    private (ulong Character, CrafterStats Stats)? candidate;
    private long since;
    private bool ready;

    // Job, attributes and equipment may arrive on different frames during gearset changes.
    internal bool Observe(ulong character, CrafterStats stats, long now)
    {
        if (character == 0 || !stats.Valid)
        {
            candidate = null;
            ready = false;
            return false;
        }
        if (candidate != (character, stats))
        {
            candidate = (character, stats);
            since = now;
            ready = false;
            return false;
        }
        if (ready || now - since < 750) return false;
        if (!saved.TryGetValue(character, out var jobs)) saved[character] = jobs = new();
        jobs[stats.Job] = new(stats, DateTime.UtcNow);
        ready = true;
        return true;
    }

    internal JobSnapshot? Find(ulong character, uint job, CrafterStats? equipped = null)
    {
        if (character == 0 || !saved.TryGetValue(character, out var jobs) ||
            !jobs.TryGetValue(job, out var entry) || entry is null || entry.Stats.Job != job || !entry.Stats.Valid)
            return null;
        if (equipped is { } current && (!ready || candidate != (character, current) || current != entry.Stats))
            return null;
        return entry;
    }
}
