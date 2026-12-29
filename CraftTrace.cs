namespace CraftPivot;

// The framework thread owns the trace. Only immutable text goes to the file worker.
internal sealed class CraftTrace(string directory, string version, Action<string> warn) : IDisposable
{
    private readonly Queue<string> lines = new();
    private readonly object sync = new();
    private readonly Dictionary<string, string> writes = new();
    private Task? worker;
    private string? header, incident;
    private long started, lastPoll, nextSample;
    private int follow;
    private bool open, hasIssue;
    private State? previous;
    private Move previousWaste;
    private const int Capacity = 192;

    internal void Begin(long now, uint id, string name, uint job, int level, int goal, int quality,
        int minimum, bool trial, int mode, int interval)
    {
        End(now, "Recipe changed or step counter reset.");
        lines.Clear();
        previous = null;
        hasIssue = false;
        follow = 0;
        open = true;
        started = lastPoll = nextSample = now;
        header = $"Craft Pivot {version} | {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC | {name} #{id}\n" +
            $"Job {job} Lv{level} | Progress {goal} | Quality {quality} | Required {minimum} | Trial {trial}\n" +
            $"Timing mode {mode} | Configured interval {interval}ms | Elapsed from first observation";
    }

    internal void Observe(long now, State s, Move waste, int target)
    {
        if (!open) return;
        long gap = now - lastPoll;
        lastPoll = now;
        if (gap > 500) Record(now, $"Gap between craft readings {gap}ms");
        if (previous == s && waste == previousWaste) return;
        previous = s;
        previousWaste = waste;
        Record(now, $"Step {s.Step} {s.Condition} | Progress {s.P} Quality {s.Q} Target {target} CP {s.Cp} Durability {s.D} " +
            $"IQ {s.IQ} Combo {s.Combo} | Innovation {s.Inn} GS {s.GS} Veneration {s.Ven} Manipulation {s.Manip} " +
            $"Waste {s.Waste} ({waste}) Muscle {s.MM} Appraisal {s.Appraisal} Perfection {s.Free} Heart {s.Heart} " +
            $"Expedience {s.Expedience} Miracle {s.MiracleActive} Steady {s.Steady} | " +
            $"Usable MM {s.Miracles} SSH {s.Charges} Delineations {s.Special.Stock}");
    }

    internal bool SampleDue(long now)
    {
        if (!open || now < nextSample) return false;
        nextSample = now + 1000;
        return true;
    }

    internal void Record(long now, string message, bool issue = false)
    {
        if (!open) return;
        string line = $"+{now - started,7}ms  {message}";
        if (lines.Count >= Capacity) lines.Dequeue();
        lines.Enqueue(line);
        if (issue)
        {
            hasIssue = true;
            follow = 12;
            incident = Current;
        }
        else if (follow > 0)
        {
            follow--;
            incident += "\n" + line;
        }
        else return;
        Save("last-issue.txt", incident!);
    }

    internal void End(long now, string result, bool failed = false)
    {
        if (!open) return;
        // Preserve the final outcome even when the player continued manually for many steps.
        if (hasIssue && follow == 0) follow = 1;
        Record(now, result, failed && !hasIssue);
        Save("last-craft.txt", Current!);
        open = false;
    }

    private string? Current => header == null ? null : header + "\n" + string.Join("\n", lines);
    internal string? Report(bool current) => current ? Current : incident ?? Current;

    private void Save(string file, string text)
    {
        lock (sync)
        {
            writes[file] = text;
            worker ??= Task.Run(Flush);
        }
    }

    private void Flush()
    {
        while (true)
        {
            KeyValuePair<string, string> pending;
            lock (sync)
            {
                if (writes.Count == 0) { worker = null; return; }
                pending = writes.First();
                writes.Remove(pending.Key);
            }
            string path = Path.Combine(directory, pending.Key);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(temp, pending.Value);
                File.Move(temp, path, true);
            }
            catch (Exception e)
            {
                warn($"Craft log save failed ({e.GetType().Name}). Use /craftpivot log to copy from memory.");
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    public void Dispose()
    {
        End(Environment.TickCount64, "Plugin unloaded.");
        Task? pending;
        lock (sync) pending = worker;
        pending?.GetAwaiter().GetResult();
    }
}
