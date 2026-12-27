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
        var engine = new SimulationEngine();
        var r = new RecipeStats(100, 315, 305, 300, 2400, 40, 500, true, true);
        var batch = new SimulationBatch(engine);
        SimulationBatch.Active = batch;
        try
        {
            var paid = state with { Special = new(5, true, true, true) };
            var a = Solver.Forecast(r, paid, default);
            check(engine.Searches.TryGet((r, state, false, false), out var cached) &&
                a != null && cached != null && cached.End.Special == default && a.End.Special == paid.Special &&
                a.Moves.SequenceEqual(cached.Moves), "share ordinary searches and restore specialist resources");
            check(!engine.Searches.TryGet((r, state with { Heart = true }, false, false), out _) &&
                !engine.Searches.TryGet((r, state, true, false), out _), "active effects and search modes stay separate");
        }
        finally { SimulationBatch.Active = null; }
        var recipe = new MacroInput(555, "Test", r, 1, 100, false, 5000, 5000, 0);
        double[][][] rates = [[[1.0]]];
        var input = new SimulationInput(recipe, 2400, 0, 15, rates, new(recipe, [Basic]), false, false,
            0, 0, 0, 0, 0, 8, 356);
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
