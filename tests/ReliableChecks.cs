using CraftPivot;
using static CraftPivot.Move;

static class ReliableChecks
{
    internal static void Run(Action<bool, string> check)
    {
        RecipeStats r = new(100, 100, 100, 120, 500, 70, 710, false, true);
        State first = new(1, 0, 0, 70, 710, CanFree: true);
        Raphael macro = new(new(3, "Test", r, 770, 100, false, 5900, 5500, 0), [Reflect, Innovation, Blessing, Basic]);
        Plan? Pick(RecipeStats stats, State s) => ReliableRotation.Check(macro, 3, stats, s, 15, false);
        check(macro.Replay(r, first).End.Q == 500 && Pick(r, first) == null, "reject Normal cap lost to Excellent then Poor");
        check(Pick(r with { Target = 426 }, first) is { FromRaphael: true, End.Q: 426 }, "exact worst-case quality accepted");
        check(Pick(r with { Target = 427 }, first) == null, "one point below target rejected");
        check(Pick(r, first with { Q = 74 })?.Moves[0] == Reflect, "live starting quality closes gap");
        check(Pick(r, first with { Q = 74, Cp = 20 }) == null, "insufficient CP");
        check(Pick(r, first with { Q = 74, D = 20 }) == null, "insufficient durability");
        check(Pick(r, first with { Q = 74, MiracleActive = true }) == null, "unmodeled miracle");
        check(ReliableRotation.Check(macro, 4, r, first with { Q = 74 }, 15, false) == null, "wrong recipe");
        State live = new(3, 0, 300, 20, 24, Condition.Normal, IQ: 2, Inn: 4);
        check(Pick(r, live)?.Moves.SequenceEqual(new[] { Blessing, Basic }) == true, "safe late suffix");
        check(Pick(r, live with { Condition = Condition.Poor }) == null, "reject unsafe live suffix");
        check(Pick(r, live with { IQ = 0 }) == null, "manual action invalidated suffix");
        var expert = macro with { Moves = [Observe, Basic, Touch, Basic] };
        var e = r with { Goal = 180, Target = 100 };
        check(ReliableRotation.Check(expert, 3, e, first, 19, true) != null, "verified expert route");
        check(ReliableRotation.Check(expert, 3, e, first, 131, true) == null, "early Malleable progress would lose quality");
        check(ReliableRotation.Check(macro with { Moves = [Rapid] }, 3, r, first with { Q = 500, Steady = 3 }, 15, false) == null, "no uncertain moves");
        check(ReliableRotation.Check(macro with { Moves = [Basic, Basic] }, 3, r, first with { Q = 500 }, 15, false)?.Moves.Length == 1, "stop on finish");
    }

    internal static void Cli()
    {
        RecipeStats r = new(100, 315, 305, 1800, 3400, 60, 776, true, true);
        MacroInput input = new(1, "Test", r, 770, 100, false, 5933, 5585, 0);
        State first = new(1, 0, 0, 60, 776, CanFree: true);
        var exe = Raphael.Locate(AppContext.BaseDirectory);
        foreach (bool prefer in new[] { false, true })
        {
            var dir = Directory.CreateTempSubdirectory("CraftPivot-cli-");
            Raphael m;
            try
            {
                var original = new RaphaelCache(dir.FullName).Resolve(input, prefer, false,
                    () => Raphael.Generate(exe, input, default, prefer), default, Console.WriteLine).GetAwaiter().GetResult();
                m = new RaphaelCache(dir.FullName).Resolve(input, prefer, false,
                    () => throw new Exception("Cache miss on second request"), default, Console.WriteLine).GetAwaiter().GetResult();
                if (!m.Cached || !original.Moves.SequenceEqual(m.Moves)) throw new Exception("Rotation mismatch");
            }
            finally { dir.Delete(true); }
            var plan = ReliableRotation.Check(m, 1, r, first, 15, false);
            Console.WriteLine($"{string.Join(' ', m.Moves)} guaranteed={plan != null}");
            if (prefer && plan == null) throw new Exception("No reliable CLI result");
        }
    }
}
