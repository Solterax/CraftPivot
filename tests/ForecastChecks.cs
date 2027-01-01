using CraftPivot;
using static CraftPivot.Move;
using static CraftPivot.Condition;

internal static class ForecastChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var display = new ForecastDisplay();
        var full = new FinishForecast(100, 92, 82, 1700000, 400);
        display.Update(7, full, .5, null);
        display.Update(8, null, null, null);
        check(display.Finish == full && display.Chance == .5, "hold last rows between actions");
        for (int n = 1; n < 100; n++) display.Update(8, new FinishForecast(n), .75, null);
        check(display.Finish == full && display.Step == 7 && display.Chance == .75,
            "known chance updates without flickering partial forecast");
        var next = full with { Success = 95 };
        display.Update(8, next, .75, null);
        check(display.Finish == next && display.Step == 8, "replace complete forecast together");
        display.Update(9, null, null, "No route found");
        check(display.Finish == null && display.Chance == null && display.Error != null, "real failure clears old forecast");
        var stats = new RecipeStats(100, 332, 346, 11250, 31520, 60, 791, true, true);
        var recipe = new MacroInput(38252, "Crumbling Aqueduct Resin", stats, 776, 100, true, 5953, 5605, 0);
        var book = new ConditionBook([]);
        var row = book.Find(38252, recipe.Name, 1523, true, true);
        var rates = Enumerable.Range(0, 5).Select(mode => ConditionBook.All.Select(c =>
            book.Read(row, mode, (int)c).Used).ToArray()).ToArray();
        const int seed = 724900;
        var input = new SimulationInput(recipe, stats.Target, 31500, 1523, rates, null, false, false,
            0, 0, 0, 0, 0, 100, seed, true);
        var start = new State(40, 11249, 31499, 15, 0);
        Continuation Begin(State state, Move move) => new(state,
            new(move, null, true, false, false), 0, 0, false, false);
        FinishForecast Run(State state, Move move)
        {
            FinishForecast result = new();
            Simulation.Forecast(input, Begin(state, move), next =>
            {
                if (next.Done != result.Done + 1) throw new Exception("Skipped forecast sample");
                result = next;
            }, default);
            return result;
        }
        // Isolate the action roll. A future Good can otherwise fund a second attempt.
        var regular = rates[0];
        rates[0] = regular.Select(_ => new double[] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }).ToArray();
        // Exactly one touch fits before the last synthesis. A miss cannot reach minimum.
        foreach (var (move, condition, chance) in new[] {
            (Hasty, Normal, .60), (Hasty, Centered, .85), (Daring, Normal, .60) })
        {
            var state = start with { Condition = condition, Expedience = move == Daring };
            var result = Run(state, move);
            int hits = Enumerable.Range(seed, 100).Count(i => new Random(i ^ 0x3769a234).NextDouble() < chance);
            check(result == new FinishForecast(100, hits, hits, hits * stats.Target, hits * 2),
                $"Live forecast {move} {condition} expected {hits} passes, got {result}");
        }
        // Rapid must land to leave a Delicate finish within the remaining durability.
        foreach (var (condition, chance) in new[] { (Normal, .50), (Centered, .75) })
        {
            var rapid = Run(start with { P = 9350, Cp = 32, Condition = condition }, Rapid);
            int hits = Enumerable.Range(seed, 100).Count(i => new Random(i ^ 0x3769a234).NextDouble() < chance);
            check(rapid.Success == hits && rapid.Actions == hits * 2,
                $"Rapid {condition} expected {hits} passes, got {rapid}");
        }
        check(Run(start with { Steady = 1 }, Hasty) == new FinishForecast(100, 100, 100, 3152000, 200),
            "Stellar Steady Hand guarantees the touch");
        check(Run(start with { Q = 31500 }, Basic) == new FinishForecast(100, 100, 0, 3150000, 100),
            "successful below-cap finish is distinct from maximum quality");
        var ready = start with { Q = 31520, D = 5, Special = new(1, true, false, false, 1) };
        check(Run(ready, CarefulObservation).Actions == 200, "same-step specialist actions count");
        check(Run(ready with { Special = default }, CarefulObservation).Success == 0,
            "a spent specialist action stays unavailable");
        check(Run(ready with { Miracles = 1 }, Miracle).Actions == 200, "same-step duty actions count");
        check(Run(ready, Miracle).Success == 0, "no duty charges are invented");
        // A forced Good reroll makes Delicate reach the cap. Normal falls short.
        var reroll = ready with { Q = 31000, Cp = 32 };
        var forced = new double[ConditionBook.All.Length];
        rates[3][(int)Normal] = forced;
        forced[(int)Good] = 1;
        check(Run(reroll, CarefulObservation).Max == 100, "forecast uses reroll probabilities");
        forced[(int)Good] = 0;
        forced[(int)Normal] = 1;
        check(Run(reroll, CarefulObservation).Max == 0, "unavailable Good cannot roll");
        rates[0] = regular;
        using var cancel = new CancellationTokenSource();
        int received = 0;
        try
        {
            Simulation.Forecast(input, Begin(ready, Basic), _ => { received++; cancel.Cancel(); }, cancel.Token);
            throw new Exception("Stale forecast continued");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        check(received == 1 && SimulationBatch.Active == null, "forecast stops and releases worker on cancellation");
    }
}
