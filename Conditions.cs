namespace CraftPivot;

// Stored as counts only. No character information or action history is needed.
[Serializable]
public sealed class RecipeHistory
{
    public int Recipe;
    public string Name = "";
    public int Flags;
    public bool Expert;
    public bool Trait;
    public int[] Regular = new int[121];
    public int[] Miracle = new int[121];
    public int[] Rerolls = new int[121];
    public int[] MiracleRerolls = new int[121];
    public int[] Activations = new int[121];
    internal bool SameSet(RecipeHistory other) => Flags == other.Flags && Expert == other.Expert && Trait == other.Trait;
    internal int[] Counts(int mode) => mode switch { 1 => Miracle, 2 => Activations, 3 => Rerolls, 4 => MiracleRerolls, _ => Regular };
}

record Odds(double[] Initial, int[] Observed, double[] Used, int Samples, int OtherSamples, bool Forced);

sealed class ConditionBook(List<RecipeHistory> history)
{
    internal static readonly Condition[] All = Enum.GetValues<Condition>();
    internal static bool Supported(int flags) => (flags & ~((1 << All.Length) - 1)) == 0;
    internal static bool EstimatedSet(RecipeHistory row) => row.Expert && !ExpertRates.ContainsKey(row.Flags);
    internal static string Confidence(Odds odds, bool learn)
    {
        if (!learn) return "Uncalibrated";
        int samples = odds.Samples + Math.Min(100, odds.OtherSamples);
        return samples switch { 0 => "Uncalibrated", < 100 => "Low confidence", < 500 => "Growing sample", _ => "Established sample" };
    }

    private RecipeHistory? last;
    private State prior;
    public int Unsaved { get; private set; }
    public void Saved() => Unsaved = 0;
    public void End() => last = null;

    public RecipeHistory Find(int id, string name, int flags, bool expert, bool trait)
    {
        var row = history.Find(x => x.Recipe == id && x.Flags == flags && x.Expert == expert && x.Trait == trait);
        if (row != null) return row;
        row = new() { Recipe = id, Name = name, Flags = flags, Expert = expert, Trait = trait };
        history.Add(row);
        return row;
    }

    public void See(RecipeHistory row, State s)
    {
        if (last == row)
        {
            bool activation = s.Step == prior.Step && !prior.MiracleActive && s.MiracleActive;
            bool next = s.Step == prior.Step + 1;
            bool reroll = s.Step == prior.Step && prior.Special.Stock == s.Special.Stock + 1 &&
                prior.Heart == s.Heart && prior.Inn == s.Inn && prior.MiracleActive == s.MiracleActive;
            // Do not infer the result of a missing step or a buff boundary we did not see.
            if (activation || reroll || (next && prior.MiracleActive == s.MiracleActive))
            {
                int mode = activation ? 2 : reroll ? (s.MiracleActive ? 4 : 3) : s.MiracleActive ? 1 : 0;
                row.Counts(mode)[11 * (int)prior.Condition + (int)s.Condition]++;
                Invalidate(mode, (int)prior.Condition);
                Unsaved++;
            }
        }
        last = row;
        prior = s;
    }

    static int ForcedNext(RecipeHistory row, int mode, int from)
    {
        if (mode is not (0 or 3) || from < 0) return -1;
        return (Condition)from switch
        {
            Condition.Excellent => (int)Condition.Poor,
            Condition.GoodOmen => (int)Condition.Good,
            Condition.Robust => (int)Condition.Sturdy,
            Condition.Good or Condition.Poor when !row.Expert => (int)Condition.Normal,
            _ => -1
        };
    }

    // Community measurements for expert sets, in condition enum order. Source in README.
    static readonly Dictionary<int, int[]> ExpertRates = new()
    {
        [115] = [46, 12, 0, 0, 15, 15, 12],
        [483] = [37, 12, 0, 0, 0, 15, 12, 12, 12],
        [499] = [30, 12, 0, 0, 13, 10, 10, 10, 15],
        [435] = [40, 12, 0, 0, 12, 12, 0, 12, 12],
        [995] = [32, 4, 0, 0, 0, 15, 10, 12, 15, 12],
        [627] = [42, 4, 0, 0, 15, 15, 12, 0, 0, 12],
        [1011] = [22, 12, 0, 0, 12, 12, 10, 10, 12, 10],
        [19] = [48, 12, 0, 0, 40],
        [67] = [48, 12, 0, 0, 0, 0, 40],
        [35] = [48, 12, 0, 0, 0, 40],
        [515] = [68, 2, 0, 0, 0, 0, 0, 0, 0, 30],
        [259] = [48, 12, 0, 0, 0, 0, 0, 0, 40],
        [131] = [48, 12, 0, 0, 0, 0, 0, 40],
        [1363] = [45, 12, 0, 0, 13, 0, 10, 0, 12, 0, 8],
        [1491] = [25, 17, 0, 0, 12, 0, 11, 15, 10, 0, 10],
        [243] = [30, 12, 0, 0, 19, 12, 15, 12],
        [1459] = [32, 12, 0, 0, 15, 10, 0, 12, 14, 0, 5],
        [1523] = [20, 12, 0, 0, 15, 8, 15, 10, 10, 0, 10]
    };

    static double[] Prior(RecipeHistory row, int mode, int forced)
    {
        var p = new double[11];
        if (forced >= 0) { p[forced] = 1; return p; }
        if (mode is not (0 or 3))
            foreach (int i in new[] { 1, 4, 5, 6, 7, 8 }) p[i] = 1;
        else if (!row.Expert) { p[0] = row.Trait ? 71 : 76; p[1] = row.Trait ? 25 : 20; p[2] = 4; }
        else if (ExpertRates.TryGetValue(row.Flags, out var weights))
            for (int i = 0; i < weights.Length; i++) p[i] = weights[i];
        else
            for (int i = 0; i < 11; i++) if (i != 3 && (row.Flags & (1 << i)) != 0) p[i] = 1;
        double total = p.Sum();
        if (total == 0) p[0] = 1;
        else for (int i = 0; i < 11; i++) p[i] /= total;
        return p;
    }

    // Framework thread only. Published arrays are immutable snapshots for solver workers.
    // Versions span recipes because related recipes contribute to each other's priors.
    private readonly Dictionary<(RecipeHistory, int, int, bool, bool), (long Version, Odds Value)> cache = new();
    private readonly long[,] versions = new long[5, All.Length + 1];

    private void Invalidate(int mode, int from)
    {
        versions[mode, from + 1]++;
        versions[mode, 0]++; // pooled random rolls
        if (mode is 0 or 1) Invalidate(mode + 3, from); // rerolls inherit these odds
    }

    internal Odds CachedRead(RecipeHistory row, int mode, int from, bool wholeSet = false, bool learn = true)
    {
        var key = (row, mode, from, wholeSet, learn);
        long version = versions[mode, from + 1];
        if (cache.TryGetValue(key, out var saved) && saved.Version == version) return saved.Value;
        var odds = Calculate(row, mode, from, wholeSet, learn, true);
        if (cache.Count >= 256 && !cache.ContainsKey(key)) cache.Clear();
        cache[key] = (version, odds);
        return odds;
    }

    public Odds Read(RecipeHistory row, int mode, int from, bool wholeSet = false, bool learn = true) =>
        Calculate(row, mode, from, wholeSet, learn, false);

    // from=-1 pools random rolls. Other recipes contribute at most 100 prior samples.
    private Odds Calculate(RecipeHistory row, int mode, int from, bool wholeSet, bool learn, bool cached)
    {
        int forced = ForcedNext(row, mode, from);
        var p = Prior(row, mode, forced);
        if (learn && mode is 3 or 4 && forced < 0)
            p = cached ? CachedRead(row, mode - 3, from, wholeSet).Used : Read(row, mode - 3, from, wholeSet).Used;
        var own = new int[11]; var others = new int[11];
        foreach (var h in history)
        {
            if (!row.SameSet(h)) continue;
            var dest = wholeSet || h == row ? own : others;
            var matrix = h.Counts(mode);
            for (int f = 0; f < 11; f++)
            {
                if (from >= 0 ? f != from : ForcedNext(row, mode, f) >= 0) continue;
                for (int i = 0; i < 11; i++)
                {
                    // A stale buff transition must not introduce conditions into an
                    // expert set that excludes them. Miracle has its own distribution.
                    if (row.Expert && mode is 0 or 3 && forced < 0 &&
                        (row.Flags & (1 << i)) == 0) continue;
                    dest[i] += matrix[11 * f + i];
                }
            }
        }
        int count = own.Sum(), external = others.Sum();
        var used = (double[])p.Clone();
        if (learn && forced < 0)
        {
            double scale = 100.0 / Math.Max(100, external);
            for (int i = 0; i < 11; i++)
                used[i] = (100 * p[i] + scale * others[i] + own[i]) / (100 + scale * external + count);
        }
        return new(p, own, used, count, external, forced >= 0);
    }
}
