using CraftPivot;
using System.Text.Json;

static class SnapshotChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var saved = new Dictionary<ulong, Dictionary<uint, JobSnapshot>>();
        var book = new CrafterSnapshots(saved);
        var crp = new CrafterStats(8, 100, 5953, 5605, 791, 123, true, true, true);
        var bsm = new CrafterStats(9, 70, 1270, 1150, 441, 222, false, false, false);
        check(!book.Observe(0, crp, 0) && !book.Observe(1, default, 200), "ignore unloaded characters");
        check(!book.Observe(1, crp, 500) && !book.Observe(1, crp, 1100) && book.Find(1, 8) == null,
            "wait for stable readings");
        check(book.Observe(1, crp, 1250) && !book.Observe(1, crp, 2000), "capture once per settled change");
        var first = book.Find(1, 8, crp)!;
        check(first.Stats == crp && book.Find(2, 8) == null && book.Find(1, 9) == null, "isolate jobs and characters");
        var buffed = crp with { MaxCp = 810, Control = 5660 };
        check(book.Find(1, 8, buffed) == null && !book.Observe(1, buffed, 3000) &&
            book.Observe(1, buffed, 4000) && book.Find(1, 8)!.Stats == buffed && first.Stats == crp,
            "buff updates do not alter a running trial");
        check(!book.Observe(1, bsm, 5000) && book.Observe(1, bsm, 6000) &&
            book.Find(1, 8)!.Stats.Specialist && !book.Find(1, 9)!.Stats.Specialist, "use recipe job's soul");
        check(!book.Observe(1, bsm with { Tool = 0 }, 6100) && book.Find(1, 9, bsm) == null &&
            book.Find(1, 9)!.Stats == bsm, "skip missing equipment and preserve the last valid snapshot");
        var restored = new CrafterSnapshots(JsonSerializer.Deserialize<Dictionary<ulong, Dictionary<uint, JobSnapshot>>>(
            JsonSerializer.Serialize(saved))!);
        check(restored.Find(1, 8)!.Stats == buffed && restored.Find(1, 9)!.Stats == bsm &&
            restored.Find(2, 9) == null, "saved jobs survive reload");
        var r = restored.Find(1, 9)!.Stats.ForRecipe(60, 100, 90, 110, 80, 1000, 3000, 70, false, false);
        check(r.Level == 70 && r.MaxCp == 441 && !r.EnhancedGood && !r.Manip && r.Eye &&
            r.BaseP == 129 && r.BaseQ == 139, "use saved job level, effective stats and tool");
        check(!crp.ForRecipe(90, 100, 90, 110, 80, 1000, 3000, 70, true, false).Eye,
            "expert recipe excludes Trained Eye");
    }
}
