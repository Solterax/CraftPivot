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

internal static class Simulation
{
    // A single immutable input owns this tree. The parent identifies the full
    // preceding decision path, including the carried plan, without copying it.
    private sealed class Openings
    {
        internal readonly Dictionary<(int Parent, State State, int Waits), (int Id, Plan Plan)> Nodes = new();
    }

    internal const int MaxCount = 50000;
    internal static void Run(SimulationInput input, Action<TrialTotals> publish, CancellationToken token)
    {
        if (input.Count is < 1 or > MaxCount) throw new ArgumentOutOfRangeException(nameof(input.Count));
        var totals = new TrialTotals();
        var cache = input.Count > 1 ? new Openings() : null;
        for (int i = 0; i < input.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            totals = totals.Add(Attempt(input, input.Seed + i, token, cache), input);
            publish(totals);
        }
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

    private static Trial Attempt(SimulationInput input, int seed, CancellationToken token, Openings? cache)
    {
        int parent = 0;
        var recipe = input.Recipe;
        var r = recipe.Stats with { Target = input.Target };
        var s = new State(1, 0, recipe.Initial, r.Durability, r.MaxCp, CanFree: Solver.Unlocked(Move.Perfection, r.Level),
            Miracles: input.Miracles, Charges: input.Charges);
        var random = new Random(seed);
        var actions = new Random(seed ^ 0x3769a234);
        var extra = new Random(seed ^ 0x7842af33);
        int waits = 0, heart = 0, quick = 0, observations = 0, remainingMs = 0;
        var risk = new ExpertRisk(recipe.Expert ? ExpertRisk.Objective(r, input.Minimum) : input.Minimum);
        Move[]? tail = null;
        Trial End(TrialOutcome outcome) => new(outcome, Math.Min(s.Q, recipe.Stats.Target), s.Step - 1,
            heart, quick, observations, input.Miracles - s.Miracles, input.Charges - s.Charges);
        for (int actionsUsed = 0; actionsUsed < 150 && s.Step <= 110; actionsUsed++)
        {
            token.ThrowIfCancellationRequested();
            if (input.SpecialistEnabled)
                s.Special = new(input.Stock - heart - quick - observations, observations < 3 && Solver.Unlocked(Move.CarefulObservation, r.Level),
                    heart == 0 && !s.Heart && Solver.Unlocked(Move.HeartAndSoul, r.Level), quick == 0 && s.Inn == 0 && Solver.Unlocked(Move.QuickInnovation, r.Level), 3 - observations);
            int c = (int)s.Condition;
            var rates = input.Rates[s.MiracleActive ? 1 : 0];
            var rerolls = input.Rates[s.MiracleActive ? 4 : 3];
            bool resin = recipe.Id == 37987 && input.Miracles == 1;
            Plan? plan;
            var key = (parent, s, waits);
            bool opening = cache != null && parent >= 0 && actionsUsed < 8;
            if (opening && cache!.Nodes.TryGetValue(key, out var saved))
            {
                (parent, plan) = saved;
            }
            else
            {
                plan = ReliableRotation.Choose(input.Rotation, recipe.Id, r, s, input.Flags, recipe.Expert, token);
                if (plan == null && recipe.Expert)
                {
                    bool hard = !resin && ExpertRisk.Eligible(r, s, input.Minimum);
                    bool reroll = s.Special.Can(CarefulObservation);
                    plan = Expert.PlanStep(r, s, input.Minimum, rates[c], reroll ? rerolls[c] : rates[c], tail, waits,
                        token, resin, hard ? rates : null, hard && reroll ? rerolls : null,
                        input.Expanded ? 0 : ExpertRisk.Classic);
                }
                else if (plan == null)
                {
                    plan = (resin ? Resin.Project(r, s, token, rates[c]) : null) ?? Solver.Solve(r, s, token, tail);
                    plan = Lookahead.Choose(r, s, plan, rates[c], input.Minimum);
                    plan = Solver.PreserveStacks(r, s, plan, token);
                    plan = Specialist.Improve(r, s, plan, rerolls[c], input.Minimum);
                    plan = Completion.Ensure(r, s, plan, input.Minimum, token);
                }
                plan = Completion.OnStall(r, s, plan, input.EndCraftIfStalled, token);
                if (opening && cache!.Nodes.Count < 1024 && plan != null)
                {
                    parent = cache.Nodes.Count + 1;
                    cache.Nodes.Add(key, (parent, plan));
                }
                else parent = -1;
            }
            if (plan == null || plan.Moves.Length == 0) return End(TrialOutcome.Stalled);
            var move = plan.Moves[0];
            tail = null;
            if (move == Miracle)
            {
                if (s.Miracles < 1 || s.MiracleActive) return End(TrialOutcome.Blocked);
                s.Miracles--;
                s.DutyUsed = true;
                s.Combo = None;
                s.MiracleActive = true;
                s.Condition = Draw(input.Rates[2][c], extra);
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
                if (move == CarefulObservation) { observations++; s.Condition = Draw(rerolls[c], extra); }
                s.MiracleActive = remainingMs > 0;
                continue;
            }
            if (move == FinalAppraisal)
            {
                if (!plan.Recheck || !risk.Allowed(r, s, move)) return End(TrialOutcome.Blocked);
                s = ExpertRisk.WithAppraisal(s);
                s.MiracleActive = remainingMs > 0;
                continue;
            }
            double roll = actions.NextDouble();
            State next = default;
            bool valid = ExpertRisk.Risk(move) && s.Steady == 0
                ? plan.Recheck && risk.Allowed(r, s, move) &&
                  risk.Apply(r, s, move, roll, out next, out var needsBuff) && !needsBuff
                : Solver.Advance(r, s, Solver.Skills[(int)move - 1], out next, replay: plan.FromRaphael);
            if (!valid || !Completion.Allowed(r, next, plan.FinishStall ? 0 : input.Minimum)) return End(TrialOutcome.Blocked);
            if (move == Eye) next.Q = recipe.Stats.Target;
            waits = Expert.CountWaits(s, next, waits);
            tail = plan.Moves[1..];
            next.MiracleActive = remainingMs > 0;
            next.Condition = Draw(input.Rates[next.MiracleActive ? 1 : 0][c], random);
            s = next;
            if (s.P >= r.Goal) return End(s.Q >= input.Minimum ? TrialOutcome.Success : TrialOutcome.BelowMinimum);
        }
        return End(TrialOutcome.Limit);
    }
}
