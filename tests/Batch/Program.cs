using CraftPivot;
using System.Diagnostics;
using System.Text.Json;

bool useAssist = args.Contains("--neural-assist");
args = args.Where(a => a != "--neural-assist").ToArray();
int count = args.Length > 0 ? int.Parse(args[0]) : 10000;
int seed = args.Length > 1 ? int.Parse(args[1]) : 91400000;
int limit = args.Length > 2 ? int.Parse(args[2]) : Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
if (limit is < 1 or > 6 || count is < 1 or > Simulation.MaxCount || seed < 0 || seed > int.MaxValue - count)
    throw new ArgumentOutOfRangeException(nameof(args));
using var exclusive = File.Open("batch.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
var rows = JsonSerializer.Deserialize<Profile[]>(File.ReadAllText("unique.json"))!;
int Target(Profile x) => x.Hq || x.Collectable || x.Variable ? x.Q : x.Minimum;
if (rows.Length == 0 || rows.DistinctBy(x => x.Id).Count() != rows.Length ||
    rows.Any(x => x.Initial != 0 || x.Level != 100 || Target(x) <= 0 || x.Blocked != null))
    throw new InvalidDataException("Expected unique level 100 quality recipes with zero starting quality.");

// The build identifier also changes for unpublished solver modifications.
var build = typeof(Simulation).Module.ModuleVersionId;
var version = args.Length > 3 ? args[3] : "local";
var settings = JsonSerializer.Serialize(new
{
    build, solver = typeof(CraftSolver).Module.ModuleVersionId,
    assist = useAssist ? typeof(NeuralAssist).Module.ModuleVersionId : Guid.Empty,
    count, seed, version, rows
});
if (File.Exists("checkpoint.json") && !File.Exists("inputs.json"))
    throw new InvalidDataException("Missing checkpoint inputs.");
if (File.Exists("inputs.json") && File.ReadAllText("inputs.json") != settings)
    throw new InvalidDataException("Different build, seeds or profiles. Use a fresh run directory.");
void Save(string path, string data)
{
    File.WriteAllText(path + ".tmp", data);
    File.Move(path + ".tmp", path, true);
}
Save("inputs.json", settings);
var budget = new BalancedWorkers(limit);
using var cpu = Process.GetCurrentProcess();
var clock = Stopwatch.StartNew();
var file = "checkpoint.json";
var run = File.Exists(file) ? JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(file))! :
    new Snapshot(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 0, 0, 0, default, new());
var wallBefore = run.Wall;
var cpuBefore = run.Cpu;
var gate = new object();
var history = File.Exists("history.json")
    ? JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText("history.json"))! : new();
double Weight(Profile x) => (x.Expert ? 6 : 1) * (1 + x.P / 5000d + Target(x) / 15000d) / (1 + x.Steady + x.Miracles);
var measured = rows.SelectMany(x => new[] { "S", "N" }
    .Where(p => history.ContainsKey(p + x.Id)).Select(p => history[p + x.Id] / Weight(x))).ToArray();
double scale = measured.Length == 0 ? 1 : measured.Average();
double Cost(Profile x, string key) => history.GetValueOrDefault(key, Weight(x) * scale);
var order = rows.OrderByDescending(x => Cost(x, $"S{x.Id}") + Cost(x, $"N{x.Id}"))
    .ThenBy(x => x.Flags).ThenBy(x => x.Table).ToArray();

if (args.Length > 4) Save("ready.txt", args[4]);
Console.WriteLine($"Resuming at {run.Rows.Values.Sum(x => x.Totals.Done)} attempts");
Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(order, true),
    new ParallelOptions { MaxDegreeOfParallelism = Math.Min(2, limit) }, x =>
{
    var engine = new SimulationEngine(budget);
    CacheCounts last = default;
    var stats = new RecipeStats(x.Level, x.Bp, x.Bq, x.P, x.Q, x.D, x.Cp, true, true);
    var recipe = new MacroInput(x.Id, x.Name, stats, x.Table, x.Level, x.Expert, x.Craft, x.Control, 0);
    // Keep matched seeds adjacent while the pair's bounded caches are hot.
    for (int offset = 0; offset < count; offset += 250)
    foreach (bool specialist in new[] { true, false })
    {
        string key = (specialist ? "S" : "N") + x.Id;
        Saved old;
        lock (gate) old = run.Rows.GetValueOrDefault(key) ?? new(new(), 0, 0);
        if (old.Totals.Done > offset) continue;
        if (old.Totals.Done != offset) throw new InvalidDataException("Non-contiguous checkpoint");
        var input = new SimulationInput(recipe, Target(x), x.Minimum, x.Flags, x.Rates, null, false,
            specialist, specialist ? 5 : 0, x.Miracles, x.Steady, 0, 0, Math.Min(250, count - offset), seed + offset, true, UseNeuralAssist: useAssist);
        int free = old.Free;
        TrialTotals part = new();
        var timer = Stopwatch.StartNew();
        Simulation.Run(input, step => part = step, default, engine, (i, trial) =>
        {
            int spent = trial.Heart + trial.Quick + trial.Rerolls;
            if (spent == 0) free++;
            if (spent > input.Stock || trial.Steady > x.Steady || trial.Miracles > x.Miracles ||
                trial.Outcome == TrialOutcome.Success && trial.Quality < x.Minimum)
                throw new InvalidDataException("Invalid outcome");
        });
        timer.Stop();
        if (part.Done != input.Count) throw new InvalidDataException("Incomplete range");
        var current = engine.Counts();
        var delta = new CacheCounts(current.Hits - last.Hits, current.Misses - last.Misses, current.Waits - last.Waits);
        last = current;
        lock (gate)
        {
            run.Rows[key] = new(old.Totals.Merge(part), free, old.Seconds + timer.Elapsed.TotalSeconds);
            run = run with { Wall = wallBefore + clock.Elapsed.TotalSeconds,
                Cpu = cpuBefore + cpu.TotalProcessorTime.TotalSeconds, Heap = GC.GetTotalMemory(false),
                Cache = run.Cache + delta };
            Save(file, JsonSerializer.Serialize(run));
            Console.WriteLine($"{key} {offset + part.Done}/{count}");
        }
    }
});

Directory.CreateDirectory("done");
foreach (var (key, saved) in run.Rows)
{
    var t = saved.Totals;
    if (t.Done != count) throw new InvalidDataException("Missing results");
    history[key] = saved.Seconds / count;
    Save($"done/{key}.json", JsonSerializer.Serialize(new { Id = uint.Parse(key[1..]), t.Done, t.Success,
        t.Target, t.Max, t.Quality, t.Steps, t.Heart, t.Quick, t.Rerolls, t.Miracles, t.Steady,
        t.Blocked, t.Limited, t.BelowMinimum, saved.Free }));
}
Save("history.json", JsonSerializer.Serialize(history));

record Snapshot(long Started, double Wall, double Cpu, long Heap, CacheCounts Cache, Dictionary<string, Saved> Rows);
record Saved(TrialTotals Totals, int Free, double Seconds);
record Profile(uint Id, string Name, uint Table, int Level, int Craft, int Control, int Cp, int P, int Q, int D,
    int Bp, int Bq, int Minimum, int Flags, int Miracles, int Steady, bool Cosmic, bool Precraft, bool Estimated,
    double Score, string? Blocked, double[][][] Rates,bool Expert,bool Hq,bool Collectable,bool Variable,uint Job,uint Action,int Initial,int HqCount,int Factor);
