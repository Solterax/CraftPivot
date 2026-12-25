using CraftPivot;
using static CraftPivot.Condition;

static class Codex
{
    internal static void Run(int count)
    {
        RecipeStats r = new(100, 315, 305, 10040, 21200, 70, 776, true, true);
        var macro = Raphael.Generate(Raphael.Locate(AppContext.BaseDirectory), new(37842, "Codex", r, 770, 100, false, 5933, 5585, 0), default).GetAwaiter().GetResult();
        State start = new(1, 0, 0, 70, 776, CanFree: true);
        Console.WriteLine($"{macro.Replay(r, start)} {macro.Moves.Sum(Timing.Seconds)}s");
        var rows = new string[count];
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 5 }, i =>
        {
            var random = new Random(91234 + i);
            State s = new(1, 0, 0, 70, 776, CanFree: true);
            Move[]? tail = null;
            var conditions = new Dictionary<int, Condition>();
            var trace = new List<string>();
            while (s.P < r.Goal && s.Step <= 60)
            {
                double[] odds = new double[11];
                if (s.Condition == Normal) { odds[0] = .71; odds[1] = .25; odds[2] = .04; }
                else odds[s.Condition == Excellent ? 3 : 0] = 1;
                var plan = Lookahead.Choose(r, s, Solver.Solve(r, s, previous: tail), odds);
                plan = Solver.PreserveStacks(r, s, plan);
                plan = Completion.Ensure(r, s, plan, 0);
                if (plan == null) break;
                var m = plan.Moves[0];
                tail = plan.Moves[1..];
                conditions[s.Step] = s.Condition;
                trace.Add($"{s.Condition}:{m}:{s.IQ}");
                if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) break;
                double roll = random.NextDouble();
                if (s.Condition == Normal) n.Condition = roll < .25 ? Good : roll < .29 ? Excellent : Normal;
                s = n;
            }
            // Extend the identical seeded rolls if the fixed macro needs more steps.
            while (s.Step <= macro.Moves.Length)
            {
                conditions[s.Step++] = s.Condition;
                double roll = random.NextDouble();
                s.Condition = s.Condition switch { Excellent => Poor, Normal => roll < .25 ? Good : roll < .29 ? Excellent : Normal, _ => Normal };
            }
            var simulated = macro.Replay(r, start, conditions);
            if (simulated.Error != null) throw new Exception(simulated.Error);
            rows[i] = $"{91234 + i},{Math.Min(r.Target, s.Q)},{s.P},{trace.Count},{simulated.End.Q},{simulated.Missing},{string.Join(' ', trace)}";
        });
        File.WriteAllLines("codex.csv", new[] { "Seed,Quality,Progress,Steps,Raphael,Missing,Route" }.Concat(rows));
    }
}
