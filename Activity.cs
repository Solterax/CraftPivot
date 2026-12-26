using System.Text.Json;

namespace CraftPivot;

internal readonly record struct Totals(long Done = 0, long Failed = 0, long Unknown = 0, long Capped = 0, long Rated = 0,
    long AutoMs = 0, long ManualMs = 0, long Steps = 0, long Miracles = 0, long Steady = 0, long Items = 0, long Trials = 0,
    long Plans = 0, long SolveUs = 0, long Bytes = 0, long QualityPoints = 0, long Meals = 0, long Medicines = 0, long Extracted = 0, long Repairs = 0)
{
    internal Totals Add(Totals b, int sign = 1) => new(
        Done + sign * b.Done, Failed + sign * b.Failed, Unknown + sign * b.Unknown, Capped + sign * b.Capped, Rated + sign * b.Rated,
        AutoMs + sign * b.AutoMs, ManualMs + sign * b.ManualMs, Steps + sign * b.Steps, Miracles + sign * b.Miracles,
        Steady + sign * b.Steady, Items + sign * b.Items, Trials + sign * b.Trials, Plans + sign * b.Plans,
        SolveUs + sign * b.SolveUs, Bytes + sign * b.Bytes, QualityPoints + sign * b.QualityPoints,
        Meals + sign * b.Meals, Medicines + sign * b.Medicines, Extracted + sign * b.Extracted, Repairs + sign * b.Repairs);
}

internal sealed class Activity : IDisposable
{
    private readonly string file;
    private readonly Dictionary<int, Totals> session = new(), dirty = new();
    private Dictionary<int, Totals> disk = new();
    private Dictionary<int, Totals>? sending;
    private Task<Dictionary<int, Totals>>? writer;
    private long next = Environment.TickCount64 + 30000;
    private int recipe, step, first, stock, mm, steady;
    private bool finished, trial;
    private long tick, elapsed, lastChange;
    internal readonly Queue<(int Recipe, long Duration, int Quality)> Recent = new();
    internal string? Error { get; private set; }
    internal long PeakUs { get; private set; }
    internal Activity(string directory)
    {
        file = Path.Combine(directory, "activity-totals.json");
        try { disk = Read(); } catch (Exception e) { Error = e.Message; }
    }
    private Dictionary<int, Totals> Read() => File.Exists(file)
        ? JsonSerializer.Deserialize<Dictionary<int, Totals>>(File.ReadAllText(file)) ?? throw new InvalidDataException("Missing activity data")
        : new();
    private static void Merge(Dictionary<int, Totals> target, int id, Totals change) =>
        target[id] = target.GetValueOrDefault(id).Add(change);
    private void Add(Totals change)
    {
        if (recipe == 0 || change == default) return;
        Merge(session, recipe, change); Merge(dirty, recipe, change);
    }
    internal void Maintained(int id, bool extraction)
    {
        Totals change = extraction ? new(Extracted: 1) : new(Repairs: 1);
        Merge(session, id, change);
        Merge(dirty, id, change);
    }

    internal void Consumed(int id, bool food)
    {
        Totals change = food ? new(Meals: 1) : new(Medicines: 1);
        Merge(session, id, change);
        Merge(dirty, id, change);
    }

    internal Totals Get(bool lifetime, int id = 0)
    {
        Totals Sum(Dictionary<int, Totals>? map) => map == null ? default : id != 0 ? map.GetValueOrDefault(id) :
            map.Values.Aggregate(default(Totals), (a, b) => a.Add(b));
        return lifetime ? Sum(disk).Add(Sum(sending)).Add(Sum(dirty)) : Sum(session);
    }
    internal void Close()
    {
        if (recipe != 0 && !finished) Add(trial ? new(Trials: 1) : new(Unknown: 1));
        recipe = 0;
    }
    internal void Observe(int id, int index, bool test, bool automatic, long now, int inventory, int miracleUsed, int steadyUsed)
    {
        if (recipe != id || index < step)
        {
            Close();
            recipe = id; trial = test; first = step = index; tick = lastChange = now; elapsed = 0; finished = false;
            stock = inventory; mm = miracleUsed; steady = steadyUsed;
        }
        if (finished) return;
        long ms = now - tick is >= 0 and <= 2000 ? now - tick : 0;
        if (now - lastChange > 30000) ms = 0;
        if (index != step || stock != inventory || mm != miracleUsed || steady != steadyUsed) lastChange = now;
        elapsed += ms; tick = now;
        Add(new(AutoMs: automatic ? ms : 0, ManualMs: automatic ? 0 : ms, Steps: index - step,
            Items: inventory == stock - 1 ? 1 : 0, Miracles: Math.Max(0, miracleUsed - mm), Steady: Math.Max(0, steadyUsed - steady)));
        stock = inventory; mm = miracleUsed; steady = steadyUsed; step = index;
    }
    internal void Finish(int id, bool success, int quality, int maximum)
    {
        if (recipe != id || finished) return;
        finished = true;
        if (trial) { Add(new(Trials: 1)); return; }
        bool rated = success && maximum > 0;
        int points = rated ? (int)Math.Clamp(10000L * quality / maximum, 0, 10000) : 0;
        Add(new(Done: success ? 1 : 0, Failed: success ? 0 : 1, Rated: rated ? 1 : 0, Capped: rated && quality >= maximum ? 1 : 0,
            QualityPoints: points, Steps: 1));
        if (first != 1 || !success) return;
        if (Recent.Count == 20) Recent.Dequeue();
        Recent.Enqueue((id, elapsed, rated ? points : -1));
    }
    internal void Solved(long us, long bytes)
    {
        if (recipe == 0 || finished) return;
        Add(new(Plans: 1, SolveUs: us, Bytes: bytes)); PeakUs = Math.Max(PeakUs, us);
    }
    internal void Reset() { session.Clear(); Recent.Clear(); PeakUs = 0; first = 0; Checkpoint(); }
    internal void Tick(long now)
    {
        if (writer?.IsCompleted == true) Collect();
        if (now < next) return;
        next = now + 30000;
        Checkpoint();
    }
    private void Checkpoint()
    {
        if (writer != null || dirty.Count == 0) return;
        var changes = new Dictionary<int, Totals>(dirty);
        sending = changes; dirty.Clear();
        writer = Task.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var guard = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var all = Read();
            foreach (var pair in changes) Merge(all, pair.Key, pair.Value);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(all));
            File.Move(file + ".tmp", file, true);
            return all;
        });
    }
    private void Collect()
    {
        if (writer == null) return;
        try { disk = writer.GetAwaiter().GetResult(); Error = null; }
        catch (Exception e)
        {
            foreach (var pair in sending!) Merge(dirty, pair.Key, pair.Value);
            Error = e.Message;
        }
        sending = null; writer = null;
    }
    public void Dispose() { Close(); Collect(); Checkpoint(); Collect(); }
}
