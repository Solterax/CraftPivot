using CraftPivot;
static class ActivityChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("CraftPivot-");
        try
        {
            using (var a = new Activity(dir.FullName))
            {
                a.Maintained(10, true);
                a.Maintained(10, false);
                check(a.Get(false, 10) is { Extracted: 1, Repairs: 1 }, "gear counts per recipe");
                a.Consumed(10, true);
                a.Consumed(10, false);
                check(a.Get(false, 10) is { Meals: 1, Medicines: 1 }, "confirmed consumables by recipe");
                a.Observe(10, 1, false, false, 0, 10, 0, 0);
                a.Observe(10, 2, false, false, 1000, 10, 0, 0);
                a.Observe(10, 2, false, true, 1400, 9, 1, 0);
                a.Observe(10, 2, false, true, 1500, 9, 1, 0);
                a.Solved(2500, 16800);
                a.Finish(10, true, 100, 100);
                a.Finish(10, true, 100, 100);
                a.Close();
                check(a.Get(false) is
                {
                    Done: 1, Capped: 1, Rated: 1, QualityPoints: 10000, Items: 1, Miracles: 1,
                    Steps: 2, ManualMs: 1000, AutoMs: 500, Plans: 1, SolveUs: 2500
                }, "confirmed craft metrics");
                a.Observe(11, 1, true, false, 9200, 10, 0, 0);
                a.Finish(11, true, 100, 100);
                a.Close();
                a.Observe(11, 1, false, false, 10000, 10, 0, 0);
                a.Close();
                check(a.Get(false, 11) is { Unknown: 1, Trials: 1, Done: 0 }, "trial and unconfirmed separation");
                var total = a.Get(false);
                a.Reset();
                check(a.Get(true) == total && a.Get(false) == default, "reset preserves all-time");
                for (int i = 0; i < 24; i++)
                {
                    a.Observe(12, 1, false, false, i * 1000, 5, 0, 0);
                    a.Finish(12, true, 50, 100);
                    a.Close();
                }
                check(a.Recent.Count == 20 && a.Get(true).Done == 25, "bounded samples and pending deltas");
            }
            using (var a = new Activity(dir.FullName))
            using (var b = new Activity(dir.FullName))
            {
                check(a.Get(true).Done == 25 && a.Get(false).Done == 0, "restart totals");
                check(a.Get(true, 10) is { Extracted: 1, Repairs: 1 }, "gear counts persisted");
                check(a.Get(true, 10) is { Meals: 1, Medicines: 1 }, "persistent consumables by recipe");
                a.Observe(10, 1, false, false, 0, 5, 0, 0);
                a.Finish(10, false, 0, 100);
                a.Dispose();
                b.Observe(11, 1, false, false, 0, 5, 0, 0);
                b.Finish(11, true, 80, 100);
            }
            using (var c = new Activity(dir.FullName))
                check(c.Get(true) is { Failed: 1, Done: 26 }, "merge stale client by delta");
            File.WriteAllText(Path.Combine(dir.FullName, "activity-totals.json"), "invalid");
            using (var d = new Activity(dir.FullName))
                check(d.Error != null, "report damaged file");
        }
        finally
        {
            foreach (var file in dir.GetFiles()) file.Delete();
            dir.Delete();
        }
        check(Enum.GetValues<Tone>().Length == 18, "shared tones");
        for (int i = 0; i < 4; i++)
        {
            var theme = new Theme(); theme.Apply(i);
            var text = SharedTheme.Encode("Example", theme);
            var incoming = SharedTheme.Decode(text);
            check(text.Contains("CCDailyGoal.Theme/1") && incoming != null && theme.Same(new Theme(incoming.Colours)), "round-trip palette");
            check(GoalBar.Style(100, 100, theme).Color == theme[Tone.Full], "full progress tone");
            check(GoalBar.Style(90, 100, theme).Color == theme[Tone.Near], "near progress tone");
        }
        check(SharedTheme.Decode("{}") == null && SharedTheme.Decode("bad data") == null, "reject invalid themes");
    }
}
