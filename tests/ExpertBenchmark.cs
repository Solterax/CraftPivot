using CraftPivot;
using System.Diagnostics;
using static CraftPivot.Move;

// Offline Crumbling Aqueduct Resin benchmark. Both policies receive the same
// seeded rolls, recipe, ordinary actions and fixed Raphael comparison macro.
static class ExpertBenchmark
{
    private const int Minimum = 31500, Recipe = 38252, Flags = 1523, Limit = 110;
    private static readonly RecipeStats Stats = new(100, 332, 346, 11250, 31520, 60, 791, true, true);
    private static readonly Raphael Macro = new(
        new(Recipe, "Crumbling Aqueduct Resin", Stats, 776, 100, true, 5953, 5605, 0),
        [Reflect, Delicate, Innovation, Prudent, Touch, Standard, Advanced, FullMend,
         Innovation, Prudent, Touch, Standard, Advanced, Strides, Innovation, Observe,
         Advanced, Strides, Blessing, FullMend, Waste, Veneration, Groundwork, Groundwork,
         Groundwork, Careful, Perfection, Veneration, Groundwork, Careful, PrudentSynth, Careful]);

    private enum Outcome { Success, Stalled, Blocked, StepLimit }
    private readonly record struct Result(Outcome Outcome, int Quality, int Steps, int Progress,
        int Cp, int D, int MaxObserveStreak, double Milliseconds, int Heart, int Quick, int Rerolls, int Delineations);

    private static (double[][] Odds, double[][] Rerolls) Conditions()
    {
        var book = new ConditionBook([]);
        var row = book.Find(Recipe, Macro.Input.Name, Flags, true, true);
        // Aggregate transitions from two trial syntheses, blended with the expert prior.
        row.Regular =
        [
            1,1,0,0,3,1,2,2,2,0,0,
            2,0,0,0,0,0,0,0,1,0,0,
            0,0,0,0,0,0,0,0,0,0,0,
            0,0,0,0,0,0,0,0,0,0,0,
            2,0,0,0,1,1,0,0,1,0,0,
            1,1,0,0,1,0,0,1,0,0,1,
            1,1,0,0,0,0,1,2,1,0,0,
            2,0,0,0,0,0,3,3,1,0,2,
            1,0,0,0,0,1,0,3,1,0,0,
            0,0,0,0,0,0,0,0,0,0,0,
            0,0,0,0,0,3,0,0,0,0,0
        ];
        var odds = ConditionBook.All.Select(c => book.Read(row, 0, (int)c).Used).ToArray();
        var rerolls = ConditionBook.All.Select(c => book.Read(row, 3, (int)c).Used).ToArray();
        return (odds, rerolls);
    }

    internal static void SimulationChecks(int count)
    {
        var (odds, rerolls) = Conditions();
        var input = new SimulationInput(Macro.Input, Stats.Target, Minimum, Flags,
            [odds, odds, odds, rerolls, rerolls], Macro, false, true, 5, 0, 0, 0, 0, count, 28670000);
        TrialTotals total = new();
        Simulation.Run(input, t => total = t, default);
        // Frozen against unmodified v0.19.0 (a6177eb) with the shorter expert rotations.
        if (count == 10)
        {
            var uncached = new TrialTotals();
            for (int i = 0; i < count; i++)
                uncached = uncached.Add(Simulation.Attempt(input, input.Seed + i), input);
            if (total != uncached) throw new Exception("Batch cache changed the simulation");
        }
        if (total.Done != count || total.Blocked + total.Limited != 0 ||
            count == 5000 && (total.Success != 4834 || total.Max != 4787 || total.Items != 1294 ||
                total.Steps != 319601 || total.Quality != 157066262))
            throw new Exception($"Simulation diverged from the frozen sample. {total}");
        Console.WriteLine(total);
        var easy = input with
        {
            Recipe = Macro.Input with { Id = 1, Expert = false, Stats = Stats with { Goal = 100, Target = 100, Eye = true } },
            Target = 100, Minimum = 0, Flags = 15, Rotation = null, SpecialistEnabled = false, Stock = 0, Count = 2
        };
        Simulation.Run(easy, t => total = t, default);
        if (total.Done != 2 || total.Success != 2 || total.Max != 2 || total.Items != 0)
            throw new Exception($"Normal recipe failed. {total}");
        var only = easy with { Target = 0, Rotation = new(easy.Recipe, [Eye, Basic]) };
        if (Simulation.Attempt(only, 101) is not { Outcome: TrialOutcome.Success, Steps: 1, Quality: 0 })
            throw new Exception("Progress mode must bypass even a guaranteed quality macro");
        var forced = only with { Recipe = easy.Recipe with { Expert = true }, Minimum = 100, Rotation = null };
        if (Simulation.Attempt(forced, 101) is not { Outcome: TrialOutcome.BelowMinimum, Steps: 1, Quality: 0 })
            throw new Exception("Forced progress must respect actual failure reporting with stall recovery off");
        if (Simulation.Attempt(forced with { Recipe = forced.Recipe with { Initial = 100 } }, 101)
            is not { Outcome: TrialOutcome.Success, Steps: 1, Quality: 100 })
            throw new Exception("Progress mode must retain initial quality when checking outcomes");
        var book = new ConditionBook([]);
        var row = book.Find(37987, "Archaeological Extraction Resin", 15, false, true);
        var baseBook = new ConditionBook([]);
        var aqueduct = baseBook.Find(Recipe, Macro.Input.Name, Flags, true, true);
        var stalledInput = input with
        {
            Rotation = null, Target = Minimum,
            Rates = Enumerable.Range(0, 5).Select(mode => ConditionBook.All.Select(c =>
                baseBook.Read(aqueduct, mode, (int)c, learn: false).Used).ToArray()).ToArray()
        };
        Console.WriteLine($"Former stalled seed {Simulation.Attempt(stalledInput, 81255701)}");
        // Force an unreachable quality floor with only enough durability to finish.
        stalledInput = stalledInput with
        {
            Recipe = Macro.Input with { Stats = Stats with { MaxCp = 0, Goal = 100, Durability = 5 } },
            SpecialistEnabled = false, Stock = 0
        };
        var stopped = Simulation.Attempt(stalledInput, 81255701);
        var ended = Simulation.Attempt(stalledInput with { EndCraftIfStalled = true }, 81255701);
        var counted = new TrialTotals().Add(ended, stalledInput);
        if (stopped.Outcome != TrialOutcome.Stalled || ended.Outcome != TrialOutcome.BelowMinimum ||
            ended.Steps != stopped.Steps + 1 || counted.Success != 0 || counted.BelowMinimum != 1)
            throw new Exception($"Stalled Aqueduct trial must finish as a failure only when enabled. {stopped} / {ended}");
        var cosmic = easy with
        {
            Recipe = easy.Recipe with { Id = 37987, Stats = new(100, 315, 305, 7200, 24100, 80, 776, true, true) },
            Target = 24100, Miracles = 1, Count = 1,
            Rates = Enumerable.Range(0, 5).Select(mode => ConditionBook.All.Select(c =>
                book.Read(row, mode, (int)c).Used).ToArray()).ToArray()
        };
        Simulation.Run(cosmic, t => total = t, default);
        if (total.Success != 1 || total.Miracles != 1 || total.Items != 0)
            throw new Exception($"Cosmic simulation missed the duty budget. {total}");
        using var cancel = new CancellationTokenSource();
        int received = 0;
        try
        {
            Simulation.Run(input with { Count = 2 }, t => { received++; cancel.Cancel(); }, cancel.Token);
            throw new Exception("Simulation ignored cancellation");
        }
        catch (OperationCanceledException) when (received == 1) { }
    }

    // Use matched rolls within each round. Only the strongest challenger sees
    // the validation seeds, and neither round touches the comparison sample.
    internal static void Tune()
    {
        const int count = 40, training = 412000, validation = 413000;
        var (odds, rerolls) = Conditions();
        (int Profile, int Wins, int Caps, int Items, int Steps) Measure(int profile, int seed)
        {
            var results = new Result[count];
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
                results[i] = Simulate(seed + i, true, odds, rerolls, true, profile));
            int wins = results.Count(r => r.Outcome == Outcome.Success);
            int caps = results.Count(r => r.Outcome == Outcome.Success && r.Quality == Stats.Target);
            int items = results.Sum(r => r.Delineations), steps = results.Sum(r => r.Steps);
            Console.WriteLine($"Seeds {seed}-{seed + count - 1}   Profile {profile}   Success {wins}/{count}   " +
                $"Max quality {caps}   Delineations {items}   Steps {steps}");
            return (profile, wins, caps, items, steps);
        }

        Measure(0, training);
        var challenger = new[] { Measure(1, training), Measure(2, training) }
            .OrderByDescending(x => x.Wins).ThenByDescending(x => x.Caps)
            .ThenBy(x => x.Items).ThenBy(x => x.Steps).First();
        var baseline = Measure(0, validation);
        var candidate = Measure(challenger.Profile, validation);
        bool improved = candidate.Wins > baseline.Wins ||
            candidate.Wins == baseline.Wins && candidate.Caps > baseline.Caps && candidate.Items <= baseline.Items;
        Console.WriteLine($"Recommended profile {(improved ? candidate.Profile : baseline.Profile)}   Total attempts {count * 5}");
    }

    internal static void Run(int count, int seed = 20000, bool newOnly = false,
        int maxDegree = 3, string? csvPath = null, bool specialist = false, bool classic = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (count > (newOnly ? 2000 : 1000)) throw new ArgumentOutOfRangeException(nameof(count), "Limit runs to 2,000 total attempts.");
        var (odds, rerolls) = Conditions();
        Console.WriteLine($"{Macro.Input.Name}, {count} seeds starting at {seed}, specialist {specialist}, no duty actions");
        using var csv = csvPath == null ? null : new StreamWriter(csvPath);
        csv?.WriteLine("Policy,Seed,Steps,Quality,Progress,Outcome,CP,D,MaxObserveStreak,Milliseconds,Heart,Quick,Rerolls,Delineations");
        foreach (bool expert in newOnly ? new[] { true } : new[] { false, true })
        {
            string policy = expert ? specialist ? "Specialist" : "Expert" : "Baseline";
            var results = new Result[count];
            int done = 0;
            var clock = Stopwatch.StartNew();
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = maxDegree }, i =>
            {
                results[i] = Simulate(checked(seed + i), expert, odds, rerolls, specialist, classic ? ExpertRisk.Classic : null);
                int n = Interlocked.Increment(ref done);
                if (n % 500 == 0) Console.WriteLine($"{policy} {n}/{count} in {clock.Elapsed.TotalSeconds:F1}s");
            });
            clock.Stop();
            if (csv != null)
            {
                for (int i = 0; i < count; ++i)
                {
                    var x = results[i];
                    csv.WriteLine(FormattableString.Invariant(
                        $"{policy},{seed + i},{x.Steps},{x.Quality},{x.Progress},{x.Outcome},{x.Cp},{x.D},{x.MaxObserveStreak},{x.Milliseconds:F3},{x.Heart},{x.Quick},{x.Rerolls},{x.Delineations}"));
                }
                csv.Flush();
            }
            int Total(Outcome outcome) => results.Count(x => x.Outcome == outcome);
            Console.WriteLine($"{policy}   " +
                $"Success {Total(Outcome.Success)}/{count}   Stalled {Total(Outcome.Stalled)}   " +
                $"Blocked {Total(Outcome.Blocked)}   Step limit {Total(Outcome.StepLimit)}   " +
                $"Mean quality {results.Average(x => x.Quality):F2}   Mean steps {results.Average(x => x.Steps):F2}   " +
                $"Max Observe streak {results.Max(x => x.MaxObserveStreak)}   Elapsed {clock.Elapsed.TotalSeconds:F2}s");
        }
    }

    private static Result Simulate(int seed, bool expert, double[][] odds, double[][] rerolls, bool specialist, int? tuning = null)
    {
        var start = Stopwatch.GetTimestamp();
        int streak = 0, longest = 0, heart = 0, quick = 0, observations = 0;
        var extra = new Random(seed ^ 0x7842af33);
        var random = new Random(seed);
        var actions = new Random(seed ^ 0x3769a234);
        var risk = new ExpertRisk(Minimum);
        State s = new(1, 0, 0, Stats.Durability, Stats.MaxCp, CanFree: true);
        Result End(Outcome outcome) => new(outcome, Math.Min(s.Q, Stats.Target), s.Step - 1,
            s.P, s.Cp, s.D, longest, Stopwatch.GetElapsedTime(start).TotalMilliseconds, heart, quick, observations, heart + quick + observations);
        Move[]? tail = null;
        while (s.Step <= Limit)
        {
            if (specialist) s.Special = new(5 - heart - quick - observations, observations < 3, heart == 0 && !s.Heart, quick == 0 && s.Inn == 0, 3 - observations);
            var rates = odds[(int)s.Condition];
            var plan = ReliableRotation.Choose(Macro, Recipe, Stats, s, Flags, true);
            if (plan == null && expert)
            {
                var reroll = rerolls[(int)s.Condition];
                plan = tuning is int profile
                    ? Expert.PlanStep(Stats, s, Minimum, rates, reroll, tail, streak, transitions: odds, rerolls: rerolls, tuning: profile)
                    : Expert.PlanStep(Stats, s, Minimum, rates, reroll, tail, streak, transitions: odds, rerolls: rerolls);
            }
            else if (plan == null)
            {
                plan = Solver.Solve(Stats, s, previous: tail);
                plan = Lookahead.Choose(Stats, s, plan, rates, Minimum);
                plan = Solver.PreserveStacks(Stats, s, plan);
                plan = Specialist.Improve(Stats, s, plan, rates, Minimum);
                plan = Completion.Ensure(Stats, s, plan, Minimum);
            }
            if (plan == null) return End(Outcome.Stalled);
            var skill = Solver.Skills[(int)plan.Moves[0] - 1];
            if (Specialist.CostsItem(skill.Id))
            {
                if (!s.Special.Can(skill.Id)) throw new Exception("Unavailable specialist skill");
                s.Combo = None;
                tail = null;
                switch (skill.Id)
                {
                    case HeartAndSoul: heart++; s.Heart = true; break;
                    case QuickInnovation: quick++; s.Inn = s.Condition == Condition.Primed ? 3 : 1; break;
                    case CarefulObservation:
                        observations++;
                        double reroll = extra.NextDouble();
                        var chances = rerolls[(int)s.Condition];
                        foreach (var c in ConditionBook.All)
                        {
                            if ((reroll -= chances[(int)c]) < 0) { s.Condition = c; break; }
                        }
                        break;
                }
                continue;
            }
            if (skill.Id == FinalAppraisal)
            {
                if (!plan.Recheck || !risk.Allowed(Stats, s, skill.Id))
                    throw new InvalidOperationException("Invalid Final Appraisal");
                s = ExpertRisk.WithAppraisal(s);
                tail = null;
                continue;
            }
            double rollAction = actions.NextDouble();
            State next = default;
            bool valid = ExpertRisk.Risk(skill.Id)
                ? plan.Recheck && risk.Allowed(Stats, s, skill.Id) &&
                  risk.Apply(Stats, s, skill.Id, rollAction, out next, out var needsBuff) && !needsBuff
                : Solver.Advance(Stats, s, skill, out next, replay: plan.FromRaphael);
            if (!valid)
                throw new InvalidOperationException($"Illegal {skill.Name} at seed {seed}, step {s.Step}");
            if (!Completion.Allowed(Stats, next, Minimum)) return End(Outcome.Blocked);
            int observed = Expert.CountWaits(s, next, streak);
            streak = plan.Moves[0] == Observe ? streak + 1 : 0;
            if (observed != streak) throw new InvalidOperationException("Observe tracking drift");
            longest = Math.Max(longest, streak);
            tail = plan.Moves[1..];
            double roll = random.NextDouble();
            foreach (var c in ConditionBook.All)
            {
                roll -= rates[(int)c];
                if (roll >= 0) continue;
                next.Condition = c;
                break;
            }
            s = next;
            if (s.P >= Stats.Goal) return End(Outcome.Success);
        }
        return End(Outcome.StepLimit);
    }
}
