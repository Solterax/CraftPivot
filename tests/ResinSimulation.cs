using CraftPivot;
using static CraftPivot.Condition;
static class ResinSimulation
{
    // One timing unit equals 1.25s when using animation estimates.
    public static void Run(string[] args)
    {
        var r = new RecipeStats(100, 315, 305, 7200, 24100, 80, 776, true, true);
        Condition[] pool = [Good, Centered, Sturdy, Pliant, Malleable, Primed];
        int count = int.Parse(args[0]), seed = int.Parse(args[1]), duration = int.Parse(args[2]);
        var policy = "integrated";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rows = new string[count];
        var qs = new int[count];
        string prefix = $"{policy}-{seed}-{count}-{duration}";
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            var rng = new Random(seed + i);
            var rolls = Enumerable.Range(0, 100).Select(_ => rng.NextDouble()).ToArray();
            var miracle = Enumerable.Range(0, 50).Select(_ => pool[rng.Next(6)]).ToArray();
            State s = new(1, 0, 0, 80, r.MaxCp, CanFree: true, Miracles: 1);
            int mm = 0, left = 0, steps = 0, used = 0;

            var lines = new List<string>();
            while (s.P < r.Goal && steps < 70)
            {
                var m = Resin.Project(r, s)?.Moves[0] ?? throw new Exception("Missing forecast");
                lines.Add($"{s.Condition}:{m}");
                if (m == Move.Miracle)
                {
                    if (mm != 0) throw new Exception();
                    mm = s.Step; left = duration == 0 ? 36 : duration;
                    s = s with { Miracles = 0, MiracleActive = true, Condition = miracle[0], Combo = Move.None };

                    continue;
                }
                if (m == Move.None || !Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n)) break;
                steps++;
                if (left > 0) used++;
                left = Math.Max(0, left - (duration != 0 || m is Move.Strides or Move.Innovation or Move.Veneration ? 1 : 2));
                double roll = rolls[steps];
                var c = left > 0 ? miracle[used] : s.Condition switch { Excellent => Poor, Normal => roll < .25 ? Good : roll < .29 ? Excellent : Normal, _ => Normal };
                s = n with { Condition = c, MiracleActive = left > 0 };
            }
            int q = qs[i] = s.P >= 7200 && mm != 0 ? Math.Min(24100, s.Q) : 0;
            rows[i] = $"{seed + i},{q},{steps},{mm},{s.Cp},{s.D},{s.P},{used},{string.Join(' ', lines)}";

        });
        File.WriteAllLines(prefix + ".csv", new[] { "Seed,Quality,Steps,MiracleBeforeStep,CPLeft,Durability,Progress,ActiveSteps,Route" }.Concat(rows));
        Array.Sort(qs);
        Console.WriteLine($"{prefix} mean {qs.Average():F1} min {qs[0]} p05 {qs[count / 20]} median {qs[count / 2]} maxed {qs.Count(x => x == 24100) * 100.0 / count:F2}% failed {qs.Count(x => x == 0)} time {watch.Elapsed.TotalSeconds:F2}");

    }
}
