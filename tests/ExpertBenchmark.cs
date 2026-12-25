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
        int Cp, int D, int MaxObserveStreak, double Milliseconds);

    internal static void Run(int count, int seed = 20000, bool newOnly = false,
        int maxDegree = 3, string? csvPath = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (count > (newOnly ? 2000 : 1000)) throw new ArgumentOutOfRangeException(nameof(count), "Limit runs to 2,000 total attempts.");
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
        Console.WriteLine($"{Macro.Input.Name}, {count} seeds starting at {seed}, no duty or specialist actions");
        using var csv = csvPath == null ? null : new StreamWriter(csvPath);
        csv?.WriteLine("Policy,Seed,Steps,Quality,Progress,Outcome,CP,D,MaxObserveStreak,Milliseconds");
        foreach (bool expert in newOnly ? new[] { true } : new[] { false, true })
        {
            string policy = expert ? "Expert" : "Baseline";
            var results = new Result[count];
            int done = 0;
            var clock = Stopwatch.StartNew();
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = maxDegree }, i =>
            {
                results[i] = Simulate(checked(seed + i), expert, odds);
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
                        $"{policy},{seed + i},{x.Steps},{x.Quality},{x.Progress},{x.Outcome},{x.Cp},{x.D},{x.MaxObserveStreak},{x.Milliseconds:F3}"));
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

    private static Result Simulate(int seed, bool expert, double[][] odds)
    {
        var start = Stopwatch.GetTimestamp();
        int streak = 0, longest = 0;
        var random = new Random(seed);
        var actions = new Random(seed ^ 0x3769a234);
        var risk = new ExpertRisk(Minimum);
        State s = new(1, 0, 0, Stats.Durability, Stats.MaxCp, CanFree: true);
        Result End(Outcome outcome) => new(outcome, Math.Min(s.Q, Stats.Target), s.Step - 1,
            s.P, s.Cp, s.D, longest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        Move[]? tail = null;
        while (s.Step <= Limit)
        {
            var rates = odds[(int)s.Condition];
            var plan = ReliableRotation.Check(Macro, Recipe, Stats, s, Flags, true);
            if (plan == null && expert) plan = Expert.PlanStep(Stats, s, Minimum, rates, rates, tail, streak, transitions: odds);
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
