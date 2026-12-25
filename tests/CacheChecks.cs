using CraftPivot;
using static CraftPivot.Move;

static class CacheChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("CraftPivot-cache-");
        try
        {
            var cache = new RaphaelCache(dir.FullName);
            RecipeStats r = new(100, 100, 100, 120, 350, 70, 710, true, true);
            MacroInput input = new(3, "Test", r, 770, 100, false, 5900, 5500, 0);
            int launches = 0, warnings = 0;
            Raphael Load(MacroInput key, bool reliable = true, bool refresh = false, bool valid = true)
            {
                return cache.Resolve(key, reliable, refresh, () =>
                {
                    launches++;
                    return Task.FromResult(new Raphael(key, valid ? [Reflect, Innovation, Touch, Basic] : [Blessing]));
                }, default, _ => warnings++).GetAwaiter().GetResult();
            }
            check(!Load(input).Cached && launches == 1, "cache miss");
            check(Load(input).Cached && launches == 1, "same craft reuses result");
            cache = new RaphaelCache(dir.FullName);
            check(Load(input with { Name = "Translated" }).Cached && launches == 1, "reload across restarts and languages");
            var file = dir.EnumerateFiles("*.json", SearchOption.AllDirectories).Single();
            File.WriteAllText(file.FullName, "broken");
            check(!Load(input).Cached && warnings == 1 && launches == 2, "corrupt rotation solved again");
            check(Load(input).Cached && launches == 2, "corrupt entry repaired");
            check(!Load(input with { Id = 4 }).Cached && Load(input).Cached, "switch back to saved recipe");
            check(!Load(input with { Initial = 50 }).Cached, "different HQ materials");
            check(!Load(input with { Control = 5501 }).Cached, "changed control");
            check(!Load(input with { Stats = r with { MaxCp = 730 } }).Cached, "different CP");
            check(!Load(input with { Stats = r with { Manip = false } }).Cached, "different unlocks");
            check(!Load(input, false).Cached && Load(input, false).Cached, "separate reliable and standard keys");
            int before = launches;
            check(!Load(input, refresh: true).Cached && launches == before + 1 && Load(input).Cached, "explicit refresh");
            var bad = input with { Id = 5 };
            check(!Load(bad, valid: false).Cached && !Load(bad).Cached, "skip incomplete rotation");
            check(Load(input).Cached && warnings == 1, "no incidental warnings");
        }
        finally { dir.Delete(true); }
    }
}
