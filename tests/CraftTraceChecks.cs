using CraftPivot;

static class CraftTraceChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string path = Path.Combine(Path.GetTempPath(), "CraftPivotTest-" + Guid.NewGuid().ToString("N"));
        var errors = new List<string>();
        string issue;
        using (var trace = new CraftTrace(path, "test", errors.Add))
        {
            check(trace.Report(false) == null, "empty session");
            trace.Begin(1000, 123, "Gravity Generator Expansion Component", 8, 100, 1600, 21000, 21000, false, 0, 0);
            var s = new State(11, 948, 5000, 35, 300, Inn: 3);
            long now = 1000;
            var gate = new AutoGate { Trace = (line, error, level) => trace.Record(now, line, error, level) };
            gate.Start(11, now);
            trace.Observe(now, s, Move.None, 21000);
            gate.Sent(Move.Standard, now, s);
            trace.Record(now, "UseAction returned True");
            for (int i = 1; i <= 200; i++) trace.Observe(now + i * 40, s, Move.None, 21000);
            check(trace.SampleDue(1000) && !trace.SampleDue(1050) && trace.SampleDue(2000), "periodic polling only");
            now = 9040;
            check(!gate.Ready(s, now) && !gate.Running, "timeout stops auto");
            trace.Observe(9900, s with { Step = 12, Q = 6721, D = 25, IQ = 9, Inn = 2 }, Move.None, 21000);
            trace.Record(9980, "Plan step 12 Advanced Touch");
            string log = trace.Report(false)!;
            check(log.Contains("Standard Touch not confirmed") && log.Contains("Last step at timeout was 11") &&
                log.IndexOf("Step 12 Normal") > log.IndexOf("timed out") && log.Contains("8900ms") &&
                log.Contains("Quality 6721") && log.Contains("Gap between craft readings"), "late state remains visible");
            check(log.Split("Step 11 Normal").Length == 2, "unchanged samples folded");
            for (int i = 0; i < 500; i++) trace.Record(10000+i, "continued");
            trace.End(11000, "Success at step 30");
            issue = trace.Report(false)!;
            check(issue.Contains("Standard Touch") && issue.EndsWith("Success at step 30") &&
                trace.Report(true)!.Split('\n').Length <= 195, "bounded storage and preserved outcome");
            trace.Begin(12000, 124, "Other recipe", 9, 100, 1, 1, 0, false, 0, 0);
            trace.End(12100, "Success");
            check(trace.Report(false) == issue && trace.Report(true)!.Contains("Other recipe"), "successful craft preserves issue");
        }
        check(errors.Count == 0 && File.ReadAllText(Path.Combine(path, "last-issue.txt")) == issue &&
            File.ReadAllText(Path.Combine(path, "last-craft.txt")).Contains("Other recipe") &&
            Directory.GetFiles(path).Length == 2, "flush latest atomic reports on disposal");
        using (var trace = new CraftTrace(Path.Combine(path, "last-craft.txt"), "test", errors.Add))
        {
            trace.Begin(1, 124, "Other recipe", 9, 100, 1, 1, 0, false, 0, 0);
            trace.End(2, "Failed", true);
            check(trace.Report(false)!.EndsWith("Failed"), "in-memory copy on write error");
        }
        check(errors.Count == 2, "file errors reported");
        string batchPath = Path.Combine(path, "batch");
        using (var trace = new CraftTrace(batchPath, "test", errors.Add))
        {
            trace.StartBatch(1, 123, "Recipe", "Count 2");
            for (int i = 0; i < 500; i++) trace.BatchStatus(i + 1, "Checking gear");
            trace.BatchEvent(501, CraftTrace.RepairCheck(true, true, "Inventory"));
            trace.EndBatch(502, "Repair mismatch", true);
            issue = trace.Report(false)!;
            check(issue.Contains("expected service=Mender filter=Equipped") &&
                issue.Contains("observed service=SelfRepair filter=Inventory") &&
                issue.Split("Checking gear").Length == 2 && issue.EndsWith("Repair mismatch"), "before synthesis repair mismatch");
            trace.StartBatch(600, 124, "Next", "Count 2");
            trace.BatchEvent(610, "Food confirmed");
            trace.Begin(620, 124, "Next", 8, 100, 1, 1, 0, false, 0, 0);
            trace.End(630, "Success");
            trace.BatchEvent(640, "Confirmed craft 1/2");
            check(trace.Report(true)!.Contains("Food confirmed") && trace.Report(false) == issue, "batch persists across synthesis");
            for (int i = 0; i < 200; i++) trace.BatchEvent(650 + i, "event");
            trace.EndBatch(900, "Recipe disappeared", true);
            issue = trace.Report(false)!;
            check(issue.Contains("Recipe disappeared") && issue.Split("ms  event").Length == 96, "bounded batch interruption");
            trace.Begin(901, 125, "Manual", 8, 100, 1, 1, 0, false, 0, 0);
            check(!trace.Report(true)!.Contains("Recipe disappeared"), "manual craft isolated");
        }
        check(File.ReadAllText(Path.Combine(batchPath, "last-issue.txt")) == issue &&
            File.ReadAllText(Path.Combine(batchPath, "last-batch.txt")) == issue, "batch reports persisted");
        using (var trace = new CraftTrace(batchPath, "test", errors.Add))
        {
            trace.StartBatch(1, 123, "Recipe", "Count 1");
            trace.Begin(2, 123, "Recipe", 8, 100, 1, 1, 0, false, 0, 0);
            trace.Record(3, "Original timeout", true);
            for (int i = 0; i < 250; i++) trace.Record(4 + i, "continued");
            trace.End(300, "Failed", true);
            trace.EndBatch(301, "Batch stopped", true);
            check(trace.Report(false)!.Contains("Original timeout") && trace.Report(false)!.EndsWith("Batch stopped"),
                "batch stop preserves original action failure");
        }
        string logs = Path.Combine(path, "logs");
        var events = new System.Collections.Concurrent.ConcurrentQueue<(CraftLevel Level, string Text)>();
        using (var journal = new CraftJournal(logs, (level, text) => events.Enqueue((level, text))))
        using (var trace = new CraftTrace(logs, "test", errors.Add, journal))
        {
            long now = 1000;
            trace.Begin(now, 123, "Recipe", 8, 100, 1600, 21000, 21000, false, 0, 0);
            var s = new State(11, 948, 5000, 35, 300);
            var gate = new AutoGate { Trace = (line, error, level) => trace.Record(now, line, error, level) };
            gate.Start(11, now);
            trace.Observe(now, s, Move.None, 21000);
            gate.Sent(Move.Standard, now, s);
            trace.Record(now, "hidden detail");
            foreach (long time in new long[] { 4100, 4200, 9040 }) gate.Ready(s, now = time);
            trace.Observe(9900, s with { Step = 12 }, Move.None, 21000);
            trace.Observe(9950, s with { Step = 13 }, Move.None, 21000);
            journal.Verbose = true;
            trace.Record(9960, "visible detail");
            trace.End(9990, "Success");
            check(trace.Report(true)!.Contains("hidden detail"), "clipboard retains debug detail");
        }
        string active = Path.Combine(logs, "CraftPivot.log");
        string[] entries = File.ReadAllLines(active);
        check(entries.Length == events.Count && entries.All(x => !x.Contains("hidden detail")) &&
            entries.Any(x => x.Contains("[Debug]") && x.Contains("visible detail")), "file and Dalamud filtering");
        check(events.Count(x => x.Level == CraftLevel.Warning && x.Text.Contains("Still waiting")) == 1 &&
            events.Any(x => x.Level == CraftLevel.Error && x.Text.Contains("timed out")) &&
            events.Count(x => x.Level == CraftLevel.Information && x.Text.Contains("First step change")) == 1,
            "single wait warning, timeout and late step");
        using (var journal = new CraftJournal(logs, (_, _) => { }, 128))
            for (int i = 0; i < 10; i++) journal.Write(CraftLevel.Information, new string('x', 50) + i);
        check(Directory.GetFiles(logs, "*.log").Length == 5 && Enumerable.Range(0, 5).All(i =>
        {
            var file = i == 0 ? active : Path.Combine(logs, $"CraftPivot.{i}.log");
            return new FileInfo(file).Length <= 128 && File.ReadAllText(file).TrimEnd().EndsWith((9-i).ToString());
        }), "rotation keeps five most recent files in order");
        foreach (var file in Directory.GetFiles(logs)) File.Delete(file);
        Directory.Delete(logs);
        File.Delete(Path.Combine(path, "last-issue.txt"));
        File.Delete(Path.Combine(path, "last-craft.txt"));
        foreach (var file in Directory.GetFiles(batchPath)) File.Delete(file);
        Directory.Delete(batchPath);
        Directory.Delete(path);
    }
}
