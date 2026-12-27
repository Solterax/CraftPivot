using System.Runtime.InteropServices;

namespace CraftPivot;

// Two generations per stripe keep hot entries while retiring old, one-off states.
// Never run a solver or publish a result while holding a cache lock.
internal sealed class SimulationMemo<TKey, TValue>(int capacity) where TKey : notnull
{
    private sealed class Stripe
    {
        internal readonly HashSet<TKey> Pending = new();
        internal long Hits, Misses, Waits;
        internal Dictionary<TKey, TValue> Recent = new(), Older = new();
    }

    private readonly Stripe[] stripes = Enumerable.Range(0, 32).Select(_ => new Stripe()).ToArray();
    private Stripe Bucket(TKey key) => stripes[key.GetHashCode() & 31];

    internal bool TryGet(TKey key, out TValue value) => Lookup(key, default, false, out value);
    internal bool Claim(TKey key, CancellationToken token, out TValue value) => Lookup(key, token, true, out value);

    // A miss reserves the key. Its owner must Store or Abort, even on cancellation.
    private bool Lookup(TKey key, CancellationToken token, bool reserve, out TValue value)
    {
        var stripe = Bucket(key);
        lock (stripe)
        {
            bool waited = false;
            while (true)
            {
                if (stripe.Recent.TryGetValue(key, out value!)) { stripe.Hits++; return true; }
                if (stripe.Older.TryGetValue(key, out value!))
                {
                    Add(stripe, key, value);
                    stripe.Hits++;
                    return true;
                }
                if (!reserve || stripe.Pending.Add(key)) { stripe.Misses++; return false; }
                if (!waited) stripe.Waits++;
                waited = true;
                token.ThrowIfCancellationRequested();
                Monitor.Wait(stripe, 50);
            }
        }
    }

    internal void Abort(TKey key)
    {
        var stripe = Bucket(key);
        lock (stripe)
            if (stripe.Pending.Remove(key)) Monitor.PulseAll(stripe);
    }

    internal void Store(TKey key, TValue value)
    {
        var stripe = Bucket(key);
        lock (stripe)
        {
            Add(stripe, key, value);
            if (stripe.Pending.Remove(key)) Monitor.PulseAll(stripe);
        }
    }

    internal CacheCounts Counts()
    {
        CacheCounts result = default;
        foreach (var stripe in stripes)
            lock (stripe) result += new CacheCounts(stripe.Hits, stripe.Misses, stripe.Waits);
        return result;
    }

    private void Add(Stripe stripe, TKey key, TValue value)
    {
        if (stripe.Recent.Count >= capacity / 64)
        {
            stripe.Older.Clear();
            (stripe.Recent, stripe.Older) = (stripe.Older, stripe.Recent);
        }
        stripe.Recent[key] = value;
    }
}

internal readonly record struct CacheCounts(long Hits, long Misses, long Waits)
{
    public static CacheCounts operator +(CacheCounts a, CacheCounts b) =>
        new(a.Hits + b.Hits, a.Misses + b.Misses, a.Waits + b.Waits);
}

// One engine belongs to the simulator, never to the live crafting overlay.
internal sealed class SimulationEngine(BalancedWorkers? budget = null)
{
    internal readonly BalancedWorkers Budget = budget ?? BalancedWorkers.Shared;
    private SimulationInput? settings;
    private SimulationBatch? latest;
    internal SimulationBatch Batch(SimulationInput input)
    {
        // Profile resources are in State. Share only identical immutable settings.
        var key = input with { Seed = 0, Count = 0, Stock = 0, SpecialistEnabled = false };
        lock (completed)
        {
            if (settings == key && latest != null && latest.Unchanged(input)) return latest;
            settings = key;
            return latest = new SimulationBatch(this, input.Rates, input.Rotation?.Moves);
        }
    }

    internal CacheCounts Counts() => Searches.Counts() + (latest?.Decisions.Counts() ?? default)
        + (latest?.ExpertPicks.Counts() ?? default);

    internal readonly SimulationMemo<(RecipeStats, State, bool Rescue, bool Hold), Plan?> Searches = new(32768);
    private readonly List<(SimulationInput Input, TrialTotals Result)> completed = new();

    // A repeat uses the original seed. Explicit seeds in the batch runner are never replaced.
    internal bool Repeat(SimulationInput request, out SimulationInput input, out TrialTotals totals)
    {
        lock (completed)
        {
            foreach (var item in completed)
            {
                var old = item.Input;
                if ((request with { Seed = old.Seed, Rates = old.Rates, Rotation = old.Rotation }) != old ||
                    request.Rotation?.Input != old.Rotation?.Input ||
                    !(request.Rotation?.Moves).AsSpan().SequenceEqual(old.Rotation?.Moves) ||
                    request.Rates.Length != old.Rates.Length) continue;
                bool same = true;
                for (int i = 0; i < old.Rates.Length && same; i++)
                {
                    var a = old.Rates[i];
                    var b = request.Rates[i];
                    same = a.Length == b.Length;
                    for (int j = 0; j < a.Length && same; j++) same = a[j].AsSpan().SequenceEqual(b[j]);
                }
                if (!same) continue;
                (input, totals) = item;
                return true;
            }
        }
        input = request;
        totals = new();
        return false;
    }

    internal void Remember(SimulationInput input, TrialTotals totals)
    {
        if (totals.Done != input.Count) return;
        // Don't keep references to mutable probability tables or macro buffers.
        input = input with
        {
            Rates = input.Rates.Select(mode => mode.Select(row => row.ToArray()).ToArray()).ToArray(),
            Rotation = input.Rotation is { } m ? m with { Moves = m.Moves.ToArray() } : null
        };
        lock (completed)
        {
            completed.Insert(0, (input, totals));
            if (completed.Count > 8) completed.RemoveAt(8);
        }
    }
}

internal sealed class SimulationBatch(SimulationEngine engine, double[][][]? rates = null, Move[]? rotation = null)
{
    // Scope these to synchronous simulation work. Task-pool threads must be restored on every exit.
    [ThreadStatic] internal static SimulationBatch? Active;
    private readonly Move[]? original = rotation?.ToArray();
    internal bool Unchanged(SimulationInput input)
    {
        if (!original.AsSpan().SequenceEqual(input.Rotation?.Moves)) return false;
        for (int i = 0; i < Tables.Length; i++)
        {
            var rows = input.Rates[i];
            if (rows.Length != Tables[i].Length) return false;
            for (int j = 0; j < rows.Length; j++)
                if (!Tables[i][j].Matches(rows[j])) return false;
        }
        return true;
    }

    internal readonly ConditionSampler[][] Tables = rates?.Select(rows =>
        rows.Select(row => new ConditionSampler(row)).ToArray()).ToArray() ?? [];
    internal ConditionSampler[]? Table(double[][] rows)
    {
        if (rates != null)
            for (int i = 0; i < rates.Length; i++)
                if (ReferenceEquals(rates[i], rows)) return Tables[i];
        return null;
    }
    internal readonly SimulationEngine Engine = engine;
    internal readonly SimulationMemo<DecisionKey, Decision> Decisions = new(65536);
    internal readonly SimulationMemo<(RecipeStats, State, int Minimum, int Waits, Move Original,
        int Tuning, double[][] Odds, double[][] Rerolls), Move?> ExpertPicks = new(16384);

    // All other inputs (recipe, rates, flags, rotation, duty budgets and settings) are fixed per batch.
    internal readonly record struct DecisionKey(State State, int Waits, Move[]? Tail)
    {
        public bool Equals(DecisionKey other) => Waits == other.Waits && State == other.State &&
            (ReferenceEquals(Tail, other.Tail) || Tail != null && other.Tail != null && Tail.AsSpan().SequenceEqual(other.Tail));
        public override int GetHashCode() => HashCode.Combine(State, State.Condition, State.Step, State.Special,
            Waits, Tail?.Length, Tail is { Length: > 0 } ? Tail[0] : Move.None);
    }

    internal readonly record struct Decision(Move First, Move[]? Tail, bool Recheck, bool FromRaphael, bool FinishStall)
    {
        internal static Decision From(Plan? plan)
        {
            if (plan is not { Moves.Length: > 0 }) return default;
            var first = plan.Moves[0];
            Move[]? tail = first is Move.Miracle or Move.FinalAppraisal || Specialist.CostsItem(first)
                ? null : plan.Moves.Length == 1 ? Array.Empty<Move>() : plan.Moves[1..];
            return new(first, tail, plan.Recheck, plan.FromRaphael, plan.FinishStall);
        }
    }
}

// Exact subtractive sampling at bucket boundaries preserves seeded sequences.
internal sealed class ConditionSampler
{
    private readonly double[] rates;
    private readonly Condition[] buckets = new Condition[128];

    internal ConditionSampler(double[] row)
    {
        rates = row.ToArray();
        for (int i = 0; i < buckets.Length; i++)
        {
            var a = Slow(i / 128d);
            var b = Slow(Math.BitDecrement((i + 1) / 128d));
            buckets[i] = a == b ? a : (Condition)(-1);
        }
    }

    internal bool Matches(double[] row) => rates.AsSpan().SequenceEqual(row);

    private Condition Slow(double roll)
    {
        for (int i = 0; i < rates.Length; i++)
            if ((roll -= rates[i]) < 0) return (Condition)i;
        return (Condition)(-1);
    }

    internal Condition Draw(double roll)
    {
        var c = buckets[(int)(roll * 128)];
        if ((int)c < 0) c = Slow(roll);
        return (int)c < 0 ? Condition.Normal : c;
    }
}

internal sealed class BalancedWorkers(int? maximum = null)
{
    internal static readonly BalancedWorkers Shared = new();
    private int used;
    internal int Rent(bool serial, CancellationToken token)
    {
        lock (this)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int available = Count() - used;
                if (available > 0)
                {
                    int take = serial ? 1 : Math.Min(3, available);
                    used += take;
                    return take;
                }
                Monitor.Wait(this, 100);
            }
        }
    }

    internal void Release(int count)
    {
        lock (this)
        {
            used -= count;
            Monitor.PulseAll(this);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    private long idle, total, nextSample;
    private readonly int limit = maximum ?? Math.Clamp(Environment.ProcessorCount / 2, 1, 3);
    private int workers = maximum ?? 1;

    internal static int Adjust(int workers, int limit, double busy) =>
        Math.Clamp(workers + (busy > .90 ? -1 : busy < .75 ? 1 : 0), 1, limit);

    internal int Count()
    {
        long now = Environment.TickCount64;
        if (limit == 1 || now < nextSample) return workers;
        nextSample = now + 1000;
        if (!OperatingSystem.IsWindows() || !GetSystemTimes(out long free, out long kernel, out long user))
            return workers = Math.Min(2, limit);
        long current = kernel + user; // Windows includes idle time in kernel time.
        workers = total == 0 ? maximum ?? Math.Min(2, limit) : current > total
            ? Adjust(workers, limit, 1 - (double)(free - idle) / (current - total)) : workers;
        idle = free;
        total = current;
        return workers;
    }
}
