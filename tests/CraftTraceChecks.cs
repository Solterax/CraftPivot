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
            var gate = new AutoGate { Trace = (line, error) => trace.Record(now, line, error) };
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
        File.Delete(Path.Combine(path, "last-issue.txt"));
        File.Delete(Path.Combine(path, "last-craft.txt"));
        Directory.Delete(path);
    }
}
