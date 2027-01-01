using CraftPivot;
using static CraftPivot.Move;

internal static class SimulationEngineChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(BalancedWorkers.Adjust(2, 3, .92) == 1 && BalancedWorkers.Adjust(2, 3, .6) == 3 &&
            BalancedWorkers.Adjust(2, 3, .85) == 2 && BalancedWorkers.Adjust(1, 1, 1) == 1,
            "Balanced adjusts for contention without exceeding the worker budget");
        var state = new State(12, 200, 400, 40, 100);
        var key = new SimulationBatch.DecisionKey(state, 1, [Touch, Basic]);
        check(key == new SimulationBatch.DecisionKey(state, 1, [Touch, Basic]) &&
            key != (key with { Tail = [Touch, Careful] }) && key != (key with { Waits = 0 }) &&
            key != (key with { State = state with { Condition = Condition.Good } }) &&
            key != (key with { State = state with { Special = new(1, false, false, true) } }),
            "exact suffix and full state required for decision reuse");
        var memo = new SimulationMemo<int, int>(128);
        for (int i = 0; i < 10; i++) memo.Store(i * 32, i);
        check(!memo.TryGet(0, out _) && memo.TryGet(9 * 32, out int recent) && recent == 9,
            "full stripes retire old entries and accept new ones");
        check(!memo.Claim(5, default, out _), "first caller reserves work");
        var waiting = Task.Run(() => memo.Claim(5, default, out int shared) && shared == 99);
        bool joined = SpinWait.SpinUntil(() => memo.Counts().Waits > 0, 5000);
        memo.Store(5, 99);
        check(joined && waiting.Wait(5000) && waiting.Result, "concurrent miss shares one computation");
        memo.Claim(7, default, out _);
        memo.Abort(7);
        using var timeout = new CancellationTokenSource(5000);
        check(!memo.Claim(7, timeout.Token, out _), "failed computation releases claim");
        memo.Abort(7);
        double[] row = [.32, .12, 0, 0, .15, .10, 0, .12, .14, 0, .05];
        var table = new ConditionSampler(row);
        Condition Direct(double roll)
        {
            foreach (var c in ConditionBook.All)
                if ((roll -= row[(int)c]) < 0) return c;
            return Condition.Normal;
        }
        var rolls = Enumerable.Range(0, 4096).Select(i => i / 4096d)
            .Concat(Enumerable.Range(1, row.Length).Select(i => row.Take(i).Sum())
                .SelectMany(x => new[] { x, Math.BitDecrement(x), Math.BitIncrement(x) }).Where(x => x < 1));
        check(rolls.All(x => table.Draw(x) == Direct(x)), "exact sampling including boundaries and no Pliant");
        var engine = new SimulationEngine();
        var r = new RecipeStats(100, 315, 305, 300, 2400, 40, 500, true, true);
        var batch = new SimulationBatch(engine);
        SimulationBatch.Active = batch;
        try
        {
            var paid = state with { Special = new(5, true, true, true) };
            var a = Solver.Forecast(r, paid, default);
            var keyState = state with { Step = 2 };
            var shifted = paid with { Step = 23, Miracles = 2, MiracleActive = true, DutyUsed = true };
            var reused = Solver.Forecast(r, shifted, default);
            check(engine.Searches.Counts() is { Misses: 1, Hits: 1 } && reused != null &&
                reused.End.Step == shifted.Step + reused.Moves.Length &&
                Solver.Replay(r, shifted, reused.Moves)?.End == reused.End,
                "same beam on later steps preserves timer, duty and specialist metadata");
            check(!engine.Searches.TryGet((r, state with { Step = 1 }, false, false, false), out _),
                "opener cannot reuse a later beam");
            check(engine.Searches.TryGet((r, keyState, false, false, false), out var cached) &&
                a != null && cached != null && cached.End.Special == default && a.End.Special == paid.Special &&
                a.Moves.SequenceEqual(cached.Moves), "share ordinary searches and restore specialist resources");
            check(!engine.Searches.TryGet((r, keyState with { Heart = true }, false, false, false), out _) &&
                !engine.Searches.TryGet((r, keyState, false, false, true), out _) &&
                !engine.Searches.TryGet((r, keyState, true, false, false), out _), "active effects and search modes stay separate");
        }
        finally { SimulationBatch.Active = null; }
        var recipe = new MacroInput(555, "Test", r, 1, 100, false, 5000, 5000, 0);
        double[][][] rates = [[[1.0]]];
        var input = new SimulationInput(recipe, 2400, 0, 15, rates, new(recipe, [Basic]), false, false,
            0, 0, 0, 0, 0, 8, 356);
        var sharedBatch = engine.Batch(input);
        check(sharedBatch == engine.Batch(input with { Stock = 5, SpecialistEnabled = true, Seed = 1234 }) &&
            sharedBatch != engine.Batch(input with { Charges = 1 }), "share across profiles but isolate duty changes");
        var before = engine.Batch(input);
        rates[0][0][0] = .25;
        check(before != engine.Batch(input), "mutated probability table invalidates decisions");
        rates[0][0][0] = 1;
        var totals = new TrialTotals(8, 8);
        engine.Remember(input, totals with { Done = 7 });
        bool Hit(SimulationInput request) => engine.Repeat(request, out var saved, out var result) &&
            result == totals && saved.Seed == input.Seed;
        check(!Hit(input), "partial trials never reused");
        engine.Remember(input, totals);
        check(Hit(input with { Rates = [[[1.0]]], Rotation = new(recipe, [Basic]), Seed = 111 }),
            "matching completed settings return original sample and seed");
        check(!Hit(input with { Target = 100 }) && !Hit(input with { Count = 10 }) &&
            !Hit(input with { Stock = 1, SpecialistEnabled = true }) && !Hit(input with { Charges = 1 }) &&
            !Hit(input with { EndCraftIfStalled = true }) && !Hit(input with { Expanded = true }) &&
            !Hit(input with { TimingMode = 1 }) && !Hit(input with { Rotation = new(recipe, [Careful]) }) &&
            !Hit(input with { Recipe = recipe with { Initial = 50 } }), "settings invalidate completed trials");
        var easy = input with { Recipe = recipe with { Stats = r with { Goal = 50, Eye = true } },
            Rotation = null, Rates = Enumerable.Repeat(Enumerable.Repeat(new double[] { 1 }, 11).ToArray(), 5).ToArray(),
            Count = 32 };
        using var cancel = new CancellationTokenSource();
        int received = 0;
        try
        {
            Simulation.Run(easy, t => { received++; cancel.Cancel(); }, cancel.Token, engine);
            throw new Exception("Parallel cancellation ignored");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        check(received == 1 && !engine.Repeat(easy, out _, out _) && SimulationBatch.Active == null,
            "cancelled batch stops publishing, releases worker state and leaves no result");
        rates[0][0][0] = .5;
        check(!Hit(input), "condition changes invalidate cached samples");
        for (int i = 1; i <= 8; i++) engine.Remember(input with { Target = i }, totals);
        check(!Hit(input with { Rates = [[[1.0]]] }), "completed history is bounded");
    }
}
