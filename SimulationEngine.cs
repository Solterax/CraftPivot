using System.Runtime.InteropServices;

namespace CraftPivot;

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

    internal readonly SimulationMemo<(RecipeStats, State, bool Rescue, bool Hold, bool Conserve), Plan?> Searches = new(32768);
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

internal sealed class SimulationBatch(SimulationEngine engine, double[][][]? rates = null, Move[]? rotation = null) : SolverCache(engine.Searches, rates)
{
    // Scope these to synchronous simulation work. Task-pool threads must be restored on every exit.
    internal static SimulationBatch? Active { get => (SimulationBatch?)Current; set => Current = value; }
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

    internal readonly SimulationEngine Engine = engine;
    internal readonly SimulationMemo<DecisionKey, Decision> Decisions = new(65536);
    // All other inputs (recipe, rates, flags, rotation, duty budgets and settings) are fixed per batch.
    internal readonly record struct DecisionKey(State State, int Waits, Move[]? Tail, int ActionsLeft = int.MaxValue, int MiracleMs = 0)
    {
        public bool Equals(DecisionKey other) => MiracleMs == other.MiracleMs && ActionsLeft == other.ActionsLeft && Waits == other.Waits && State == other.State &&
            (ReferenceEquals(Tail, other.Tail) || Tail != null && other.Tail != null && Tail.AsSpan().SequenceEqual(other.Tail));
        public override int GetHashCode() => HashCode.Combine(State, State.Condition, State.Step, State.Special,
            Waits, HashCode.Combine(ActionsLeft, MiracleMs), Tail?.Length, Tail is { Length: > 0 } ? Tail[0] : Move.None);
    }

    internal readonly record struct Decision(Move First, Move[]? Tail, bool Recheck, bool FromRaphael, bool FinishStall, bool Evaluated = false)
    {
        internal static Decision From(Plan? plan)
        {
            if (plan is not { Moves.Length: > 0 }) return default;
            var first = plan.Moves[0];
            Move[]? tail = first is Move.Miracle or Move.FinalAppraisal || Specialist.CostsItem(first)
                ? null : plan.Moves.Length == 1 ? Array.Empty<Move>() : plan.Moves[1..];
            return new(first, tail, plan.Recheck, plan.FromRaphael, plan.FinishStall, plan.Evaluated);
        }
    }
}

// Exact subtractive sampling at bucket boundaries preserves seeded sequences.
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
