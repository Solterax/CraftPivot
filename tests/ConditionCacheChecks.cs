using CraftPivot;
using System.Diagnostics;
using System.Text.Json;

static class ConditionCacheChecks
{
    static void Compare(ConditionBook book, RecipeHistory row, int mode, int from, bool pooled, bool learn)
    {
        var a = book.Read(row, mode, from, pooled, learn);
        var b = book.CachedRead(row, mode, from, pooled, learn);
        if (!a.Initial.SequenceEqual(b.Initial) || !a.Observed.SequenceEqual(b.Observed) ||
            !a.Used.SequenceEqual(b.Used) || a.Samples != b.Samples || a.OtherSamples != b.OtherSamples ||
            a.Forced != b.Forced)
            throw new Exception($"Stale odds for {row.Recipe} {mode} {from} {pooled} {learn}");
    }

    public static void Run(List<RecipeHistory> rows)
    {
        var book = new ConditionBook(rows);
        int checks = 0;
        foreach (var row in rows)
        {
            var related = rows.FirstOrDefault(x => x != row && row.SameSet(x)) ?? row;
            State start = new(1, 0, 0, 60, 700, Special: new(3, true, true, true));
            var snapshot = book.CachedRead(row, 0, 0);
            var prior = snapshot.Used.ToArray();
            for (int mode = 0; mode < 5; mode++)
            {
                var before = start with { MiracleActive = mode is 1 or 4 };
                var after = before with { Step = mode < 2 ? 2 : 1, MiracleActive = mode is 1 or 2 or 4,
                    Condition = Condition.Good, Special = before.Special with { Stock = mode >= 3 ? 2 : 3 } };
                book.End();
                book.See(related, before);
                Verify();
                book.See(related, after);
                Verify();
                void Verify()
                {
                    for (int source = 0; source < 5; source++)
                    for (int from = -1; from <= 0; from++)
                    for (int flags = 0; flags < 4; flags++)
                    {
                        Compare(book, row, source, from, (flags & 1) != 0, (flags & 2) != 0);
                        checks++;
                    }
                }
            }
            if (!prior.SequenceEqual(snapshot.Used)) throw new Exception("Worker snapshot mutated");
            for (int mode = 0; mode < 5; mode++)
            foreach (var c in ConditionBook.All)
            {
                Compare(book, row, mode, (int)c, false, true);
                checks++;
            }
        }
        Console.WriteLine($"{checks} cached odds comparisons passed across {rows.Count} histories.");
    }

    // Only the in-memory copy is updated. Exercise both live expert tables after every step.
    public static void Profile(string path)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(path));
        var data = config.RootElement.GetProperty("History");
        List<RecipeHistory> Load() => data.Deserialize<List<RecipeHistory>>(new JsonSerializerOptions { IncludeFields = true })!;
        Run(Load());
        void Time(bool cached, int steps)
        {
            var rows = Load();
            var book = new ConditionBook(rows);
            var experts = rows.Where(x => x.Expert).ToArray();
            double sum = 0;
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < steps; i++)
            {
                var row = experts[i / 40 % experts.Length];
                book.See(row, new State(i % 40 + 1, 0, 0, 60, 700, (Condition)(i % 2)));
                for (int mode = 0; mode <= 3; mode += 3)
                foreach (var c in ConditionBook.All)
                    sum += (cached ? book.CachedRead(row, mode, (int)c) : book.Read(row, mode, (int)c)).Used[0];
            }
            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds / steps;
            bytes = (GC.GetAllocatedBytesForCurrentThread() - bytes) / steps;
            Console.WriteLine($"Cached {cached} {steps} steps {us:F2} us/step {bytes} B/step checksum {sum:R}");
        }
        Time(false, 500);
        Time(true, 500);
        Time(false, 10000);
        Time(true, 10000);
    }
}
