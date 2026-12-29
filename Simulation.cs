using static CraftPivot.Move;

namespace CraftPivot;

internal sealed class SimulationQuality
{
    private uint recipe;
    internal int Value { get; private set; }
    internal int Maximum { get; private set; }
    internal int Revision { get; private set; }

    internal void Select(uint id, int quality, int materialPercent)
    {
        int maximum = (int)((long)Math.Max(0, quality) * Math.Clamp(materialPercent, 0, 100) / 100);
        if (recipe == id && Maximum == maximum) return;
        Value = recipe == id ? Math.Min(Value, maximum) : 0;
        recipe = id;
        Maximum = maximum;
        Revision++;
    }

    internal void Edit(string text)
    {
        long value = 0;
        foreach (char c in text)
        {
            if (!char.IsAsciiDigit(c)) { value = 0; break; }
            value = Math.Min(Maximum, value * 10 + c - '0');
        }
        Value = (int)value;
        // A changed ID discards ImGui's unbounded input buffer on the next frame.
        if (text.Length != 0 && text != Value.ToString()) Revision++;
    }
}

// Snapshot everything on the framework thread. The worker has no game or inventory handles.
internal sealed record SimulationInput(MacroInput Recipe, int Target, int Minimum, int Flags,
    double[][][] Rates, Raphael? Rotation, bool Expanded, bool SpecialistEnabled, int Stock,
    int Miracles, int Charges, int TimingMode, int IntervalMs, int Count, int Seed, bool EndCraftIfStalled = false);

internal enum TrialOutcome { Success, Stalled, Blocked, Limit, BelowMinimum }
internal readonly record struct Trial(TrialOutcome Outcome, int Quality, int Steps, int Heart, int Quick, int Rerolls,
    int Miracles, int Steady);

internal sealed record TrialTotals(int Done = 0, int Success = 0, int Target = 0, int Max = 0, long Quality = 0,
    long Steps = 0, int Heart = 0, int Quick = 0, int Rerolls = 0, int Miracles = 0, int Steady = 0,
    int Blocked = 0, int Limited = 0, int BelowMinimum = 0)
{
    internal TrialTotals Merge(TrialTotals b) => new(Done + b.Done, Success + b.Success, Target + b.Target,
        Max + b.Max, Quality + b.Quality, Steps + b.Steps, Heart + b.Heart, Quick + b.Quick,
        Rerolls + b.Rerolls, Miracles + b.Miracles, Steady + b.Steady, Blocked + b.Blocked,
        Limited + b.Limited, BelowMinimum + b.BelowMinimum);

    internal int Items => Heart + Quick + Rerolls;
    internal TrialTotals Add(Trial t, SimulationInput input)
    {
        bool ok = t.Outcome == TrialOutcome.Success;
        return new(Done + 1, Success + (ok ? 1 : 0), Target + (ok && t.Quality >= input.Target ? 1 : 0),
            Max + (ok && t.Quality >= input.Recipe.Stats.Target ? 1 : 0), Quality + t.Quality, Steps + t.Steps,
            Heart + t.Heart, Quick + t.Quick, Rerolls + t.Rerolls, Miracles + t.Miracles, Steady + t.Steady,
            Blocked + (t.Outcome == TrialOutcome.Blocked ? 1 : 0), Limited + (t.Outcome == TrialOutcome.Limit ? 1 : 0),
            BelowMinimum + (t.Outcome == TrialOutcome.BelowMinimum ? 1 : 0));
    }
}

// Only the first move is fixed. Subsequent choices use the simulated state.
internal sealed record Continuation(State Start, SimulationBatch.Decision First, int Waits,
    int MiracleMs, bool Resin, bool QuickAvailable, int MinStepsBeforeMiracle = 0);

internal sealed record FinishForecast(int Done = 0, int Success = 0, int Max = 0, long Quality = 0, int Actions = 0)
{
    internal const int Samples = 100;
    internal FinishForecast Add(Trial trial, int cap) => trial.Outcome != TrialOutcome.Success
        ? this with { Done = Done + 1 }
        : new(Done + 1, Success + 1, Max + (cap > 0 && trial.Quality >= cap ? 1 : 0),
            Quality + trial.Quality, Actions + trial.Steps);
}

// Presentation state only. It never feeds old values back to the solver.
internal sealed class ForecastDisplay
{
    internal FinishForecast? Finish { get; private set; }
    internal int Step { get; private set; }
    internal double? Chance { get; private set; }
    internal string? Error { get; private set; }

    internal void Update(int step, FinishForecast? sample, double? chance, string? error)
    {
        if (chance.HasValue || error != null) Chance = chance;
        if (error == null && sample?.Done != FinishForecast.Samples) return;
        Finish = error == null ? sample : null;
        Step = step;
        Error = error;
    }
}

internal static class Simulation
{
    internal const int MaxCount = 50000;
    internal static void Run(SimulationInput input, Action<TrialTotals> publish, CancellationToken token,
        SimulationEngine? engine = null, Action<int, Trial>? observe = null)
    {
        if (input.Count is < 1 or > MaxCount) throw new ArgumentOutOfRangeException(nameof(input.Count));
        token.ThrowIfCancellationRequested();
        var totals = new TrialTotals();
        var batch = (engine ?? new()).Batch(input);
        var balance = batch.Engine.Budget;
        var results = observe == null ? null : new Trial[48];
        var partial = new TrialTotals[3];
        // Resin's specialised breakpoint uses shared, lazily populated lookup tables.
        bool serial = input.Count < 8 || input.Recipe.Id == 37987 && input.Miracles == 1;
        int offset = 0;
        while (offset < input.Count)
        {
            int cursor = offset - 1;
            int workers = balance.Rent(serial, token);
            int end = Math.Min(Math.Min(offset + workers * 16, input.Count), (offset / 250 + 1) * 250);
            try
            {
                if (workers == 1) RunWorker(0);
                else Parallel.For(0, workers, new ParallelOptions
                {
                    MaxDegreeOfParallelism = workers, CancellationToken = token, TaskScheduler = TaskScheduler.Default
                }, RunWorker);
            }
            finally { balance.Release(workers); }

            // Commit a contiguous seed range, with no callbacks or locks inside workers.
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < workers; i++) totals = totals.Merge(partial[i]);
            if (observe != null)
                for (int i = offset; i < end; i++) observe(i, results![i - offset]);
            publish(totals);
            offset = end;

            void RunWorker(int worker)
            {
                var prior = SimulationBatch.Active;
                try
                {
                    SimulationBatch.Active = batch;
                    var local = new TrialTotals();
                    while (true)
                    {
                        int i = Interlocked.Increment(ref cursor);
                        if (i >= end) break;
                        var trial = Attempt(input, input.Seed + i, token, batch);
                        local = local.Add(trial, input);
                        if (results != null) results[i - offset] = trial;
                    }
                    partial[worker] = local;
                }
                finally { SimulationBatch.Active = prior; }
            }
        }
        token.ThrowIfCancellationRequested();
        engine?.Remember(input, totals);
    }

    private static Condition Draw(double[] rates, Random rng)
    {
        double roll = rng.NextDouble();
        foreach (var c in ConditionBook.All)
            if ((roll -= rates[(int)c]) < 0) return c;
        return Condition.Normal;
    }

    internal static Trial Attempt(SimulationInput input, int seed, CancellationToken token = default) =>
        Attempt(input, seed, token, null);

    internal static void Forecast(SimulationInput input, Continuation live, Action<FinishForecast> publish,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var engine = new SimulationEngine();
        var batch = engine.Batch(input);
        var summary = new FinishForecast();
        // One background worker, sharing Balanced's budget. Publish early so the
        // overlay can use partial samples on steps that change before all 100 finish.
        for (int i = 0; i < FinishForecast.Samples; i++)
        {
            int workers = engine.Budget.Rent(true, token);
            var prior = SimulationBatch.Active;
            Trial trial;
            try
            {
                SimulationBatch.Active = batch;
                trial = Attempt(input, input.Seed + i, token, batch, live);
            }
            finally
            {
                SimulationBatch.Active = prior;
                engine.Budget.Release(workers);
            }
            token.ThrowIfCancellationRequested();
            summary = summary.Add(trial, input.Recipe.Stats.Target);
            publish(summary);
        }
    }

    private static Trial Attempt(SimulationInput input, int seed, CancellationToken token, SimulationBatch? cache,
        Continuation? live = null)
    {
        var recipe = input.Recipe;
        var r = recipe.Stats with { Target = input.Target };
        var s = live?.Start ?? new State(1, 0, recipe.Initial, r.Durability, r.MaxCp, CanFree: Solver.Unlocked(Move.Perfection, r.Level),
            Miracles: input.Miracles, Charges: input.Charges);
        var random = new Random(seed);
        var actions = new Random(seed ^ 0x3769a234);
        var extra = new Random(seed ^ 0x7842af33);
        int waits = live?.Waits ?? 0, heart = 0, quick = 0, observations = 0, remainingMs = live?.MiracleMs ?? 0;
        int actionsUsed = 0;
        int deferred = live == null ? 0 : input.Miracles - s.Miracles;
        var risk = new ExpertRisk(recipe.Expert ? ExpertRisk.Objective(r, input.Minimum) : input.Minimum);
        Move[]? tail = null;
        Trial End(TrialOutcome outcome) => new(outcome, Math.Min(s.Q, recipe.Stats.Target),
            live == null ? s.Step - 1 : actionsUsed + (outcome is TrialOutcome.Success or TrialOutcome.BelowMinimum ? 1 : 0),
            heart, quick, observations, input.Miracles - s.Miracles - deferred, input.Charges - s.Charges);
        for (; actionsUsed < 150 && s.Step <= 110; actionsUsed++)
        {
            token.ThrowIfCancellationRequested();
            if (live != null)
            {
                if (deferred > 0 && s.Step > live.MinStepsBeforeMiracle)
                {
                    s.Miracles += deferred;
                    deferred = 0;
                }
                // Activate already decrements stock and consumes the corresponding permission.
                // Quick Innovation can become available again when ordinary Innovation expires.
                if (actionsUsed > 0)
                    s.Special = s.Special with { Quick = live.QuickAvailable && quick == 0 && s.Inn == 0 };
            }
            else if (input.SpecialistEnabled)
                s.Special = new(input.Stock - heart - quick - observations, observations < 3 && Solver.Unlocked(Move.CarefulObservation, r.Level),
                    heart == 0 && !s.Heart && Solver.Unlocked(Move.HeartAndSoul, r.Level), quick == 0 && s.Inn == 0 && Solver.Unlocked(Move.QuickInnovation, r.Level), 3 - observations);
            int c = (int)s.Condition;
            var rates = input.Rates[s.MiracleActive ? 1 : 0];
            var rerolls = input.Rates[s.MiracleActive ? 4 : 3];
            bool resin = live?.Resin ?? (recipe.Id == 37987 && input.Miracles == 1);
            var key = new SimulationBatch.DecisionKey(s, waits, tail);
            SimulationBatch.Decision decision;
            if (live != null && actionsUsed == 0) decision = live.First;
            else if (cache == null || !cache.Decisions.Claim(key, token, out decision))
            {
                try
                {
                    bool share = false;
                    bool progressOnly = r.Target == 0;
                    var plan = progressOnly ? Solver.ProgressRoute(r, s, 0, token)
                        : ReliableRotation.Choose(input.Rotation, recipe.Id, r, s, input.Flags, recipe.Expert, token);
                    if (!progressOnly && plan == null && recipe.Expert)
                    {
                        bool hard = !resin && ExpertRisk.Eligible(r, s, input.Minimum);
                        bool reroll = s.Special.Can(CarefulObservation);
                        plan = Expert.PlanStep(r, s, input.Minimum, rates[c], reroll ? rerolls[c] : rates[c], tail, waits,
                            token, resin, hard ? rates : null, hard && reroll ? rerolls : null,
                            input.Expanded ? 0 : ExpertRisk.Classic);
                    }
                    else if (!progressOnly && plan == null)
                    {
                        plan = (resin ? Resin.Project(r, s, token, rates[c]) : null) ?? Solver.Solve(r, s, token, tail);
                        plan = Lookahead.Choose(r, s, plan, rates[c], input.Minimum);
                        plan = Solver.PreserveStacks(r, s, plan, token);
                        var ordinary = plan;
                        plan = Specialist.Improve(r, s, plan, rerolls[c], input.Minimum);
                        share = ReferenceEquals(ordinary, plan);
                        plan = Completion.Ensure(r, s, plan, input.Minimum, token);
                    }
                    if (!progressOnly) plan = Completion.OnStall(r, s, plan, input.EndCraftIfStalled, token);
                    decision = SimulationBatch.Decision.From(plan);
                    // Only alias ordinary decisions where Improve cannot spend a delineation.
                    if (share && s.Special != default)
                        cache?.Decisions.Store(key with { State = s with { Special = default } }, decision);
                }
                catch { cache?.Decisions.Abort(key); throw; }
                cache?.Decisions.Store(key, decision);
            }
            var move = decision.First;
            if (move == None) return End(TrialOutcome.Stalled);
            tail = null;
            if (move == Miracle)
            {
                if (s.Miracles < 1 || s.MiracleActive) return End(TrialOutcome.Blocked);
                s.Miracles--;
                s.DutyUsed = true;
                s.Combo = None;
                s.MiracleActive = true;
                s.Condition = cache?.Tables[2][c].Draw(extra.NextDouble()) ?? Draw(input.Rates[2][c], extra);
                remainingMs = 45000;
                continue;
            }
            if (s.MiracleActive)
                remainingMs -= Math.Max(Timing.Seconds(move) == 2 ? 1250 : 2500,
                    Timing.Delay(move, input.TimingMode, input.IntervalMs));
            if (Specialist.CostsItem(move))
            {
                if (!ExpertRisk.Activate(s, move, out var paid)) return End(TrialOutcome.Blocked);
                s = paid;
                if (move == HeartAndSoul) heart++;
                if (move == QuickInnovation) quick++;
                if (move == CarefulObservation) { observations++; s.Condition = cache?.Tables[s.MiracleActive ? 4 : 3][c].Draw(extra.NextDouble()) ?? Draw(rerolls[c], extra); }
                s.MiracleActive = remainingMs > 0;
                continue;
            }
            if (move == FinalAppraisal)
            {
                if (!decision.Recheck || !risk.Allowed(r, s, move)) return End(TrialOutcome.Blocked);
                s = ExpertRisk.WithAppraisal(s);
                s.MiracleActive = remainingMs > 0;
                continue;
            }
            double roll = actions.NextDouble();
            State next = default;
            bool valid = ExpertRisk.Risk(move) && s.Steady == 0
                ? decision.Recheck && risk.Allowed(r, s, move) &&
                  risk.Apply(r, s, move, roll, out next, out var needsBuff) && !needsBuff
                : Solver.Advance(r, s, Solver.Skills[(int)move - 1], out next, replay: decision.FromRaphael);
            if (!valid || !Completion.Allowed(r, next, r.Target == 0 || decision.FinishStall ? 0 : input.Minimum)) return End(TrialOutcome.Blocked);
            if (move == Eye) next.Q = recipe.Stats.Target;
            waits = Expert.CountWaits(s, next, waits);
            tail = decision.Tail;
            next.MiracleActive = remainingMs > 0;
            next.Condition = cache?.Tables[next.MiracleActive ? 1 : 0][c].Draw(random.NextDouble()) ?? Draw(input.Rates[next.MiracleActive ? 1 : 0][c], random);
            s = next;
            if (s.P >= r.Goal) return End(s.Q >= input.Minimum ? TrialOutcome.Success : TrialOutcome.BelowMinimum);
        }
        return End(TrialOutcome.Limit);
    }
}
