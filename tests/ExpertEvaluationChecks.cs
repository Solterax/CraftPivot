using CraftPivot;

internal static class ExpertEvaluationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var recipe = new RecipeStats(100, 332, 346, 11250, 31520, 60, 791, true, true);
        var start = new State(1, 0, 0, 60, 791, CanFree: true);
        double[] odds = [.2, .12, 0, 0, .15, .08, .15, .1, .1, 0, .1];
        Plan? Pick(RecipeStats r, State s, double[] rates, int left = 150) =>
            ExpertEvaluation.Choose(r, s, 31500, rates, 0, left, false, true, true, default);

        var settings = new SolverOptions(Expert: true, MinimumQuality: 31500, ConditionFlags: 1523);
        check(CraftSolver.Default.Next(recipe, start, settings) is { Evaluated: false, Moves.Length: > 0 },
            "Standalone default uses Classic even alongside Neural Assist");
        check(NeuralAssist.Solver.Next(recipe, start, settings) is { Evaluated: true, Moves.Length: 1 },
            "Only explicit assisted entry uses model");
        check(NeuralAssist.Solver.Next(recipe with { Level = 99 }, start, settings) is { Evaluated: false },
            "Neural Assist falls back to Classic at lower levels");
        check(NeuralAssist.Solver.Next(recipe with { Target = 0, Goal = 100 }, start) is { Evaluated: false, Moves.Length: 1 },
            "Progress-only route bypasses advisor");
        check(typeof(CraftSolver).Assembly != typeof(NeuralAssist).Assembly &&
            typeof(CraftSolver).Assembly.GetManifestResourceNames().Length == 0 &&
            typeof(CraftSolver).Assembly.GetReferencedAssemblies().All(a => a.Name!.StartsWith("System.")),
            "No UI, model or external dependencies in standalone Solver");
        // The loader looks up trained input rows by name. A missing match silently drops weights.
        using (var model = new BinaryReader(typeof(NeuralAssist).Assembly.GetManifestResourceStream("CraftPivot.expert.net")!))
        {
            model.ReadBytes(20); // Magic, two layer widths and two scoring parameters.
            var stored = Enumerable.Range(0, model.ReadInt32())
                .Select(_ => (Name: model.ReadString(), Size: model.ReadInt32())).ToArray();
            var layout = PivotModel.Solver.Encoder.Layout;
            check(stored.Length == layout.Length && stored.Select(x => x.Name).Distinct().Count() == stored.Length &&
                  stored.All(x => x.Name.All(char.IsAsciiLetter) &&
                      layout.Any(b => b.Name == x.Name && b.Size == x.Size)),
                "Embedded English feature names and sizes match the encoder");
        }
        var sim = new SimulationInput(new MacroInput(38252, "Crumbling Aqueduct Resin", recipe, 776, 100, true, 5953, 5605, 0),
            31520, 31500, 1523, [[odds]], null, false, false, 0, 0, 0, 0, 0, 1, 123);
        var engine = new SimulationEngine();
        var classic = engine.Batch(sim);
        check(!sim.UseNeuralAssist && !ReferenceEquals(classic, engine.Batch(sim with { UseNeuralAssist = true })),
            "Switching assist modes resets cached simulation decisions");

        var first = Pick(recipe, start, odds);
        check(first is { Evaluated: true, Recheck: true, Moves.Length: 1 }, "Loaded expert weights and selected one move");
        check(Pick(recipe with { Level = 99 }, start, odds) == null, "Lower levels use established planner");
        check(Pick(recipe with { Target = 0 }, start, odds) == null, "Progress only bypasses model");
        check(Pick(recipe, start, odds, 1) == null, "Deadline bypasses model");
        check(Pick(recipe, start, [1]) == null && Pick(recipe, start, new double[11]) == null, "Invalid odds fall back");
        check(ExpertEvaluation.Choose(recipe with { Goal = 1000, Target = 3000, HqCap = 3000 },
            start, 0, odds, 0, 150, false, false, true, default) == null, "Routine HQ keeps existing planner");
        var late = start with { Step = 24, P = 11100, Q = 31520, D = 5, Cp = 0, CanFree = false };
        check(Pick(recipe, late, odds)?.End.P >= recipe.Goal, "Immediate progress at cap");
        var dual = late with { Q = 31499, Cp = 16, Condition = Condition.Pliant };
        check(Pick(recipe, dual, odds) is { Moves: [Move.Delicate], End.P: >= 11250, End.Q: >= 31520 },
            "Pliant Delicate finishes both objectives on the last durability");
        var miss = late with { Q = 31499, D = 15, Cp = 0, IQ = 1 };
        var attempt = Pick(recipe, miss, odds);
        check(attempt is { Moves: [Move.Hasty], Recheck: true } && attempt.End.D > 0 &&
            Completion.Immediate(recipe, attempt.End, 0) != null, "A final Hasty miss still leaves a finish");
        var locked = miss with { D = 5 };
        check(Pick(recipe, locked, odds) is { FinishStall: true, Moves: [Move.Basic] },
            "No fatal touch when a mandatory floor cannot be reached");
        check(ExpertEvaluation.Choose(recipe, locked, 31500, odds, 0, 150, false, true, false, default) == null,
            "Stall completion remains opt-in at execution time");
        foreach (var condition in Enum.GetValues<Condition>())
        {
            if ((int)condition >= odds.Length) continue;
            var state = start with { Step = 12, P = 4100, Q = 8500, D = 30, Cp = 480,
                IQ = 8, Condition = condition, Special = new Specialist(0, true, true, true) };
            var plan = Pick(recipe with { Manip = false }, state, odds);
            check(plan != null && !plan.Moves.Any(m => Specialist.CostsItem(m) ||
                m is Move.Manipulation or Move.Miracle or Move.Steady), $"Unavailable actions excluded on {condition}");
        }
    }
}
