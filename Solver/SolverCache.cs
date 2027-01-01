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

internal class SolverCache(SimulationMemo<(RecipeStats, State, bool Rescue, bool Hold, bool Conserve), Plan?> searches, double[][][]? rates)
{
    [ThreadStatic] internal static SolverCache? Current;
    internal readonly SimulationMemo<(RecipeStats, State, bool Rescue, bool Hold, bool Conserve), Plan?> Searches = searches;
    internal readonly ConditionSampler[][] Tables = rates?.Select(rows =>
        rows.Select(row => new ConditionSampler(row)).ToArray()).ToArray() ?? [];
    internal ConditionSampler[]? Table(double[][] rows)
    {
        if (rates != null)
            for (int i = 0; i < rates.Length; i++)
                if (ReferenceEquals(rates[i], rows)) return Tables[i];
        return null;
    }
    internal readonly SimulationMemo<(RecipeStats, State, int Minimum, int Waits, Move Original,
        int Tuning, double[][] Odds, double[][] Rerolls), Move?> ExpertPicks = new(16384);

}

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

