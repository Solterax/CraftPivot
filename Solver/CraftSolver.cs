namespace CraftPivot;

/// <summary>Recipe-specific planning settings. Flags follow the bit positions of Condition.</summary>
public sealed record SolverOptions(bool Expert = false, int MinimumQuality = 0, int ConditionFlags = 15,
    bool ExpandedSearch = false, bool EndCraftIfStalled = true, bool ResinStrategy = false);

/// <summary>Immutable entry point for planning from an observed crafting state.</summary>
public sealed class CraftSolver
{
    internal delegate Plan? Advisor(RecipeStats recipe, State state, int minimum, double[] normalOdds,
        int miracleMs, int actionsLeft, bool expanded, bool expert, bool finishStalls, CancellationToken token);

    private readonly Advisor? advisor;
    public static CraftSolver Default { get; } = new();
    public CraftSolver() { }
    internal CraftSolver(Advisor advisor) => this.advisor = advisor;

    public static int BaseProgress(int craftsmanship, int divider, int modifier, int level, int recipeLevel) =>
        RecipeRules.BaseGain(craftsmanship, divider, 2, modifier, level, recipeLevel);

    public static int BaseQuality(int control, int divider, int modifier, int level, int recipeLevel) =>
        RecipeRules.BaseGain(control, divider, 35, modifier, level, recipeLevel);

    public static string ActionName(Move move) => move == Move.None ? "None" : Solver.Name(move);

    /// <summary>Plan again after each action. Only the first move is a recommendation for this state.</summary>
    public Plan? Next(RecipeStats recipe, State state, SolverOptions? options = null, Move[]? previous = null,
        int waits = 0, int actionsLeft = int.MaxValue, int miracleMs = 0, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        options ??= new();
        if (recipe.BaseP <= 0 || recipe.Goal <= 0 || recipe.Target < 0 ||
            recipe.Target > 0 && recipe.BaseQ <= 0 || recipe.Durability <= 0 || recipe.MaxCp < 0)
            throw new ArgumentOutOfRangeException(nameof(recipe));
        if (state.P >= recipe.Goal || state.D <= 0 || actionsLeft <= 0) return null;
        if (state.Step < 1 || state.Cp < 0 || !Enum.IsDefined(state.Condition))
            throw new ArgumentOutOfRangeException(nameof(state));
        if (recipe.Target == 0) return Solver.ProgressRoute(recipe, state, 0, token);
        if (!ConditionBook.Supported(options.ConditionFlags) || (options.ConditionFlags & 1) == 0 ||
            options.MinimumQuality < 0 || options.MinimumQuality > recipe.Target)
            throw new ArgumentOutOfRangeException(nameof(options));

        var book = new ConditionBook([]);
        var row = book.Find(0, "", options.ConditionFlags, options.Expert, recipe.Level >= 63);
        double[] Odds(int mode, Condition c) => book.Read(row, mode, (int)c, learn: false).Used;
        int source = state.MiracleActive ? 1 : 0;
        var odds = Odds(source, state.Condition);
        bool canReroll = state.Special.Can(Move.CarefulObservation);
        bool hard = options.Expert && !options.ResinStrategy && ExpertRisk.Eligible(recipe, state, options.MinimumQuality);
        var plan = Recommend(recipe, state, options.MinimumQuality, odds,
            canReroll ? Odds(source + 3, state.Condition) : odds, previous, waits, token,
            options.ResinStrategy, hard ? ConditionBook.All.Select(c => Odds(source, c)).ToArray() : null,
            hard && canReroll ? ConditionBook.All.Select(c => Odds(source + 3, c)).ToArray() : null,
            options.ExpandedSearch, actionsLeft, options.ConditionFlags, options.Expert, options.EndCraftIfStalled,
            Odds(0, Condition.Normal), miracleMs, out _);
        if (!options.Expert && plan?.Evaluated != true)
            plan = Completion.BeforeDeadline(recipe, state, plan, options.MinimumQuality, actionsLeft, token);
        return Completion.OnStall(recipe, state, plan, options.EndCraftIfStalled, token, options.MinimumQuality);
    }

    internal Plan? Recommend(RecipeStats r, State s, int minimum, double[] odds, double[] rerollOdds,
        Move[]? previous, int waits, CancellationToken token, bool resin, double[][]? transitions,
        double[][]? rerolls, bool expanded, int actionsLeft, int flags, bool expert, bool finishStalls,
        double[]? normal, int miracleMs, out bool share)
    {
        share = false;
        if (!resin && normal != null && advisor?.Invoke(r, s, minimum, normal, miracleMs, actionsLeft,
                expanded, expert, finishStalls, token) is { } assisted)
            return FinishGuard.Protect(r, s, assisted, minimum, previous, finishStalls, token);
        if (expert)
            return FinishGuard.Protect(r, s, Expert.PlanStep(r, s, minimum, odds, rerollOdds, previous, waits, token, resin, transitions,
                rerolls, expanded ? 0 : ExpertRisk.Classic, actionsLeft, flags), minimum, previous, finishStalls, token);
        var plan = (resin ? Resin.Project(r, s, token, odds) : null) ?? Solver.Solve(r, s, token, previous);
        plan = Lookahead.Choose(r, s, plan, odds, minimum);
        plan = Solver.PreserveStacks(r, s, plan, token);
        var ordinary = plan;
        plan = Specialist.Improve(r, s, plan, rerollOdds, minimum);
        share = ReferenceEquals(ordinary, plan) && (r.HqCap <= 0 || r.Durability < 60);
        return Completion.Ensure(r, s, plan, minimum, token);
    }
}
