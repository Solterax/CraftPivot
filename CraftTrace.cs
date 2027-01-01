namespace CraftPivot;

// The framework thread owns the trace. Only immutable text goes to the file worker.
internal sealed class CraftTrace(string directory, string version, Action<string> warn, CraftJournal? journal = null) : IDisposable
{
    private readonly Queue<string> lines = new();
    private readonly object sync = new();
    private readonly Dictionary<string, string> writes = new();
    private Task? worker;
    private string? header, incident;
    private uint recipe;
    private long started, lastPoll, nextSample;
    private int follow;
    private bool open, hasIssue, awaitingStep;
    private State? previous;
    private Move previousWaste;
    private const int Capacity = 192;

    private readonly Queue<string> batchLines = new();
    private string? batchHeader, lastStatus;
    private long batchStarted;
    private bool inBatch, batchCraftIssue;

    internal void StartBatch(long now, uint id, string name, string request)
    {
        End(now, "New preparation requested.");
        header = null;
        batchStarted = now;
        batchLines.Clear();
        lastStatus = null;
        inBatch = true;
        batchCraftIssue = false;
        recipe = id;
        batchHeader = $"Craft Pivot {version} | {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC | Batch {name} #{id} | {request}";
        BatchEvent(now, "Requested " + request);
    }

    internal void BatchStatus(long now, string status)
    {
        if (!inBatch || lastStatus == status) return;
        lastStatus = status;
        BatchEvent(now, status, CraftLevel.Debug);
    }

    internal void BatchEvent(long now, string text, CraftLevel level = CraftLevel.Information)
    {
        if (!inBatch) return;
        string line = $"Batch +{now - batchStarted,7}ms  {text}";
        if (batchLines.Count >= 96) batchLines.Dequeue();
        batchLines.Enqueue(line);
        batchCraftIssue = false;
        if (journal != null && (level != CraftLevel.Debug || journal.Verbose))
            journal.Write(level, $"Recipe #{recipe} {line}");
    }

    internal void EndBatch(long now, string result, bool failed)
    {
        if (!inBatch) return;
        bool preserveCraft = batchCraftIssue;
        BatchEvent(now, result, failed ? CraftLevel.Warning : CraftLevel.Information);
        inBatch = false;
        Save("last-batch.txt", Current!);
        if (!failed) return;
        incident = preserveCraft && incident != null ? incident + "\n" + batchLines.Last() : Current;
        Save("last-issue.txt", incident!);
    }

    internal static string RepairCheck(bool npc, bool self, string filter) =>
        $"Repair expected service={(npc ? "Mender" : "SelfRepair")} filter=Equipped | " +
        $"observed service={(self ? "SelfRepair" : "Mender")} filter={filter}";

    internal void Begin(long now, uint id, string name, uint job, int level, int goal, int quality,
        int minimum, bool trial, int mode, int interval)
    {
        End(now, "Recipe changed or step counter reset.");
        if (!inBatch) batchHeader = null;
        else BatchEvent(now, $"Synthesis observed #{id}, job {job}, trial {trial}");
        batchCraftIssue = false;
        lines.Clear();
        previous = null;
        hasIssue = awaitingStep = false;
        follow = 0;
        open = true;
        recipe = id;
        started = lastPoll = nextSample = now;
        header = $"Craft Pivot {version} | {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC | {name} #{id}\n" +
            $"Job {job} Lv{level} | Progress {goal} | Quality {quality} | Required {minimum} | Trial {trial}\n" +
            $"Timing mode {mode} | Configured interval {interval}ms | Elapsed from first observation";
        journal?.Write(CraftLevel.Information, "Craft started | " + header);
    }

    internal void Observe(long now, State s, Move waste, int target)
    {
        if (!open) return;
        long gap = now - lastPoll;
        lastPoll = now;
        if (gap > 500) Record(now, $"Gap between craft readings {gap}ms", level: CraftLevel.Warning);
        if (previous == s && waste == previousWaste) return;
        if (awaitingStep && previous is { } prior && prior.Step != s.Step)
        {
            awaitingStep = false;
            journal?.Write(CraftLevel.Information, $"Recipe #{recipe} +{now - started}ms First step change after issue {prior.Step} to {s.Step} | Progress {s.P} Quality {s.Q} CP {s.Cp} Durability {s.D}");
        }
        if (previous is { } before && before.Steady == 0 && s.Steady > 0)
            Record(now, $"Stellar Steady Hand observed | prior step {before.Step} {before.Condition} | current step {s.Step} | remaining {s.Steady}", level: CraftLevel.Information);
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

    internal void Record(long now, string message, bool issue = false, CraftLevel level = CraftLevel.Debug)
    {
        if (!open) return;
        string line = $"+{now - started,7}ms  {message}";
        if (journal != null && (level != CraftLevel.Debug || journal.Verbose))
            journal.Write(level, $"Recipe #{recipe} {line}");
        if (lines.Count >= Capacity) lines.Dequeue();
        lines.Enqueue(line);
        if (issue)
        {
            hasIssue = awaitingStep = true;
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
        BatchEvent(now, result, CraftLevel.Debug);
        // Preserve the final outcome even when the player continued manually for many steps.
        if (hasIssue && follow == 0) follow = 1;
        Record(now, result, failed && !hasIssue, failed ? CraftLevel.Error : CraftLevel.Information);
        batchCraftIssue = inBatch && hasIssue;
        Save("last-craft.txt", Current!);
        open = false;
    }

    private string? Current
    {
        get
        {
            string? craft = header == null ? null : header + "\n" + string.Join("\n", lines);
            if (batchHeader == null) return craft;
            return batchHeader + "\n" + string.Join("\n", batchLines) +
                (craft == null ? "" : "\n\nLatest synthesis\n" + craft);
        }
    }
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
        EndBatch(Environment.TickCount64, "Batch interrupted by plugin unload.", true);
        Task? pending;
        lock (sync) pending = worker;
        pending?.GetAwaiter().GetResult();
    }
}
