namespace CraftPivot;

enum Condition { Normal, Good, Excellent, Poor, Centered, Sturdy, Pliant, Malleable, Primed, GoodOmen, Robust }
enum Move { None, Basic, Careful, Groundwork, PrudentSynth, Intensive, Muscle, Rapid, Reflect, Touch, Standard, Advanced, Refined, Precise, Prep, Prudent, Finesse, Blessing, Delicate, Hasty, Daring, Innovation, Strides, Veneration, Mend, FullMend, Manipulation, Waste, WasteII, Observe, Perfection, Steady, Miracle, Tricks, Eye, CarefulObservation, HeartAndSoul, QuickInnovation, FinalAppraisal }
readonly record struct Skill(Move Id, string Name, int Level, int Cp, int Dur = 0, int Progress = 0, int Quality = 0,
    uint ActionId = 0, int Seconds = 3, int Upgrade = 0, int BeforeUpgrade = 0)
{
    internal int ProgressAt(int level) => level < Upgrade ? BeforeUpgrade : Progress;
}
readonly record struct RecipeStats(int Level, int BaseP, int BaseQ, int Goal, int Target, int Durability, int MaxCp, bool EnhancedGood, bool Manip, bool Eye = false);
static class RecipeRules
{
    internal static bool Scales(bool variable, int playerLevel, int recipeLevel) =>
        variable && playerLevel > 0 && playerLevel < recipeLevel;

    internal static int BaseGain(int stat, int divider, int offset, int modifier, int level, int recipeLevel) =>
        divider <= 0 ? 0 : (int)((stat * 10.0 / divider + offset) * (level <= recipeLevel ? modifier / 100.0 : 1));

    // The effect is in the English item text. Rarity and equip level also match replicas.
    internal static bool EnhancedGood(string description) =>
        description.Contains("1.75 times higher than normal when material condition is Good", StringComparison.OrdinalIgnoreCase);
}

record struct State(int Step, int P, int Q, int D, int Cp, Condition Condition = Condition.Normal,
    int IQ = 0, Move Combo = Move.None, int Inn = 0, int GS = 0, int Ven = 0, int MM = 0,
    int Waste = 0, int Manip = 0, int Appraisal = 0, bool Free = false, bool CanFree = false,
    int Steady = 0, int Charges = 0, bool Expedience = false, bool Heart = false, int Miracles = 0, bool MiracleActive = false, Specialist Special = default, bool DutyUsed = false)
{
    // Hash only the fields that vary most within one layer. Equality still compares the full state.
    public override readonly int GetHashCode() => HashCode.Combine(P, Q, D, Cp, IQ, Inn, Manip, Combo);
}
record Plan(Move[] Moves, State End, string? Alternative = null, bool FromRaphael = false, bool ProgressReserve = false, bool Recheck = false, bool FinishStall = false);

static class Solver
{
    internal static readonly Skill[] Skills = [
        new(Move.Basic,"Basic Synthesis",1,0,10,120, ActionId: 100001, Upgrade: 31, BeforeUpgrade: 100),
        new(Move.Careful,"Careful Synthesis",62,7,10,180, ActionId: 100203, Upgrade: 82, BeforeUpgrade: 150),
        new(Move.Groundwork,"Groundwork",72,18,20,360, ActionId: 100403, Upgrade: 86, BeforeUpgrade: 300),
        new(Move.PrudentSynth,"Prudent Synthesis",88,18,5,180, ActionId: 100427),
        new(Move.Intensive,"Intensive Synthesis",78,6,10,400, ActionId: 100315),
        new(Move.Muscle,"Muscle Memory",54,6,10,300, ActionId: 100379),
        new(Move.Rapid,"Rapid Synthesis",9,0,10,500, ActionId: 100363, Upgrade: 63, BeforeUpgrade: 250),
        new(Move.Reflect,"Reflect",69,6,10,0,300, ActionId: 100387),
        new(Move.Touch,"Basic Touch",5,18,10,0,100, ActionId: 100002),
        new(Move.Standard,"Standard Touch",18,32,10,0,125, ActionId: 100004),
        new(Move.Advanced,"Advanced Touch",68,46,10,0,150, ActionId: 100411),
        new(Move.Refined,"Refined Touch",92,24,10,0,100, ActionId: 100443),
        new(Move.Precise,"Precise Touch",53,18,10,0,150, ActionId: 100128),
        new(Move.Prep,"Preparatory Touch",71,40,20,0,200, ActionId: 100299),
        new(Move.Prudent,"Prudent Touch",66,25,5,0,100, ActionId: 100227),
        new(Move.Finesse,"Trained Finesse",90,32,0,0,100, ActionId: 100435),
        new(Move.Blessing,"Byregot's Blessing",50,24,10,0,100, ActionId: 100339),
        new(Move.Delicate,"Delicate Synthesis",76,32,10,150,100, ActionId: 100323, Upgrade: 94, BeforeUpgrade: 100),
        new(Move.Hasty,"Hasty Touch",9,0,10,0,100, ActionId: 100355),
        new(Move.Daring,"Daring Touch",96,0,10,0,150, ActionId: 100451),
        new(Move.Innovation,"Innovation",26,18, ActionId: 19004, Seconds: 2),
        new(Move.Strides,"Great Strides",21,32, ActionId: 260, Seconds: 2),
        new(Move.Veneration,"Veneration",15,18, ActionId: 19297, Seconds: 2),
        new(Move.Mend,"Master's Mend",7,88, ActionId: 100003),
        new(Move.FullMend,"Immaculate Mend",98,112, ActionId: 100467),
        new(Move.Manipulation,"Manipulation",65,96, ActionId: 4574, Seconds: 2),
        new(Move.Waste,"Waste Not",15,56, ActionId: 4631, Seconds: 2),
        new(Move.WasteII,"Waste Not II",47,98, ActionId: 4639, Seconds: 2),
        new(Move.Observe,"Observe",13,7, ActionId: 100010),
        new(Move.Perfection,"Trained Perfection",100,0, ActionId: 100475),
        new(Move.Steady,"Stellar Steady Hand",90,0, ActionId: 46843, Seconds: 2),
        new(Move.Miracle,"Material Miracle",90,0, ActionId: 41269),
        new(Move.Tricks,"Tricks of the Trade",13,0, ActionId: 100371),
        new(Move.Eye,"Trained Eye",80,250, ActionId: 100283),
        new(Move.CarefulObservation,"Careful Observation",55,0, ActionId: 100395),
        new(Move.HeartAndSoul,"Heart and Soul",86,0, ActionId: 100419),
        new(Move.QuickInnovation,"Quick Innovation",96,0, ActionId: 100459),
        new(Move.FinalAppraisal,"Final Appraisal",42,1, ActionId: 19012, Seconds: 2)
    ];
    // IDs use Carpenter as the reference job. FindAction resolves the other jobs.
    private static Skill Definition(Move m) => Skills[(int)m - 1];
    internal static uint ActionId(Move m) => m == Move.None ? 0 : Definition(m).ActionId;
    internal static bool Unlocked(Move m, int level) => m != Move.None && level >= Definition(m).Level;
    public static string Name(Move m) => Definition(m).Name;
    public static bool Advance(RecipeStats r, State s, in Skill a, out State n, bool replay = false)
    {
        n = s;
        var m = a.Id;
        var c = s.Condition;
        bool good = c is Condition.Good or Condition.Excellent;
        if (a.Level > r.Level || s.D <= 0 || s.P >= r.Goal || (m switch
        {
            Move.Eye => !r.Eye || s.Step != 1 || s.Q >= r.Target,
            Move.Muscle or Move.Reflect => s.Step != 1,
            Move.Precise or Move.Intensive or Move.Tricks => !good && !s.Heart,
            Move.Blessing => s.IQ == 0,
            Move.Finesse => s.IQ != 10,
            Move.Prudent or Move.PrudentSynth => s.Waste > 0,
            Move.Hasty or Move.Rapid => s.Steady == 0,
            Move.Daring => !s.Expedience || s.Steady == 0,
            Move.Manipulation => !r.Manip || !replay && s.Manip > 1,
            Move.Perfection => !s.CanFree || s.Free,
            Move.Steady => s.Steady > 0 || s.Charges == 0,
            Move.Miracle or Move.CarefulObservation or Move.HeartAndSoul or Move.QuickInnovation or Move.FinalAppraisal => true, // Timed, handled by the live policy.
            _ when replay => false,
            Move.Mend or Move.FullMend => s.D >= r.Durability,
            Move.Waste or Move.WasteII => s.Waste > 1,
            Move.Innovation => s.Inn > 1 || s.Q >= r.Target,
            Move.Strides => s.GS > 0 || s.Q >= r.Target,
            Move.Veneration => s.Ven > 1,
            _ => false
        })) return false;

        bool discount = m == Move.Standard && s.Combo == Move.Touch ||
                        m == Move.Advanced && s.Combo is Move.Standard or Move.Observe;
        int cp = discount ? 18 : a.Cp;
        if (c == Condition.Pliant) cp = (cp + 1) / 2;
        if (cp > s.Cp) return false;
        n.Cp = Math.Min(r.MaxCp, s.Cp - cp + (m == Move.Tricks ? 20 : 0));
        int d = s.Free ? 0 : a.Dur;
        if (s.Waste > 0) d = (d + 1) / 2;
        if (c is Condition.Sturdy or Condition.Robust) d = (d + 1) / 2;
        if (a.Dur > 0) n.Free = false;
        if (m == Move.Perfection) { n.CanFree = false; n.Free = true; }
        int p = a.ProgressAt(r.Level);
        if (m == Move.Groundwork && s.D < d) p /= 2;
        int q = m == Move.Blessing ? 100 + s.IQ * 20 : a.Quality;
        if (!replay && q > 0 && s.Q >= r.Target && p == 0) return false;
        int bonus = c == Condition.Primed ? 2 : 0;
        int Tick(int t) => Math.Max(0, t - 1);
        n.P += (int)((long)r.BaseP * p * (2 + (s.Ven > 0 ? 1 : 0) + (s.MM > 0 ? 2 : 0)) * (c == Condition.Malleable ? 3 : 2) / 400);
        n.Appraisal = Tick(s.Appraisal);
        if (n.P >= r.Goal && s.Appraisal > 0) { n.P = r.Goal - 1; n.Appraisal = 0; }
        int factor = c switch { Condition.Excellent => 16, Condition.Poor => 2, Condition.Good => r.EnhancedGood ? 7 : 6, _ => 4 };
        n.Q += (int)((long)r.BaseQ * q * (10 + s.IQ) * (2 + (s.Inn > 0 ? 1 : 0) + (s.GS > 0 ? 2 : 0)) * factor / 8000);
        if (m == Move.Eye) n.Q = r.Target;
        if (q > 0 && r.Level >= 11)
        {
            bool two = m is Move.Precise or Move.Reflect or Move.Prep || m == Move.Refined && s.Combo == Move.Touch;
            n.IQ = m == Move.Blessing ? 0 : Math.Min(10, s.IQ + (two ? 2 : 1));
        }
        n.D -= d;
        if (n.D <= 0 && n.P < r.Goal) return false;
        if (m == Move.Mend) n.D += 30;
        if (m == Move.FullMend) n.D = r.Durability;
        if (s.Manip > 0 && m != Move.Manipulation && n.P < r.Goal) n.D += 5;
        n.D = Math.Min(n.D, r.Durability);
        n.Inn = m == Move.Innovation ? 4 + bonus : Tick(s.Inn);
        n.GS = m == Move.Strides ? 3 + bonus : q > 0 ? 0 : Tick(s.GS);
        n.MM = m == Move.Muscle ? 5 + bonus : p > 0 ? 0 : Tick(s.MM);
        n.Ven = m == Move.Veneration ? 4 + bonus : Tick(s.Ven);
        n.Waste = m == Move.Waste ? 4 + bonus : m == Move.WasteII ? 8 + bonus : Tick(s.Waste);
        n.Manip = m == Move.Manipulation ? 8 + bonus : Tick(s.Manip);
        n.Steady = m == Move.Steady ? 3 : Tick(s.Steady);
        if (m == Move.Steady) { n.Charges--; n.DutyUsed = true; }
        n.Expedience = m == Move.Hasty && Unlocked(Move.Daring, r.Level);
        if (!good && m is Move.Precise or Move.Intensive or Move.Tricks) n.Heart = false;
        n.Combo = m is Move.Touch or Move.Observe or Move.Standard ? m : Move.None;
        n.Condition = c switch
        {
            Condition.GoodOmen => Condition.Good,
            Condition.Excellent => Condition.Poor,
            Condition.Robust => Condition.Sturdy,
            _ => Condition.Normal
        };
        n.Step++;
        return true;
    }

    // Keep progress bands separate so quality-heavy branches cannot crowd out finishing routes.
    private sealed class Node
    {
        public State S;
        public Node? Parent;
        public Move Action;
        public double Score;
        public Node Set(State state, Node? parent, Move action, double score)
        {
            S = state;
            Parent = parent;
            Action = action;
            Score = score;
            return this;
        }
    }

    // Only the active search owns this workspace. Do not retain oversized node graphs.
    private static readonly System.Collections.Concurrent.ConcurrentStack<Workspace> Idle = new();
    private sealed class Workspace
    {
        public readonly Skill[] Choices = new Skill[Skills.Length];
        public readonly List<Node> Frontier = new();
        public readonly PriorityQueue<Node, double>[] Bands = Enumerable.Range(0, 30)
            .Select(_ => new PriorityQueue<Node, double>()).ToArray();
        public readonly HashSet<State> Seen = new();
        private readonly List<Node> pool = new();
        private int used;
        public Node Rent()
        {
            if (used == 8192) return new Node();
            if (used == pool.Count) pool.Add(new Node());
            return pool[used++];
        }
        public void Clear()
        {
            for (int i = 0; i < used; i++) pool[i].Parent = null;
            used = 0;
            Frontier.Clear();
            Seen.Clear();
            foreach (var band in Bands) band.Clear();
        }
    }

    private static double Rank(RecipeStats r, State s)
    {
        double resources = s.Cp / 24.0 + s.D / 10.0 + s.Manip * .46 + s.Waste * .32 + (s.Free ? 1.7 : 0)
            + s.Steady * .85 + s.Ven * .25 + (s.MM > 0 ? 3 : 0);
        double quality = Math.Min(s.Q, r.Target) / (double)r.BaseQ;
        double potential = s.IQ * .55 + s.Inn * .62 + (s.GS > 0 ? 3.5 : 0) + (s.Combo != Move.None ? .45 : 0);
        return resources * 1.45 + Math.Min(r.Target / (double)r.BaseQ, quality + potential)
            + Math.Min(r.Goal, s.P) / (double)r.BaseP * .68;
    }

    public static Plan? Solve(RecipeStats r, State start, CancellationToken token = default, Move[]? previous = null)
    {
        // Compare charge budgets in order. A free finish that hits target wins immediately.
        Plan? best = Replay(r, start, previous);
        for (int cap = 0; cap <= start.Charges; cap++)
        {
            var candidate = Search(r, start with { Charges = cap }, token);
            if (candidate == null) continue;
            var end = candidate.End with { Charges = candidate.End.Charges + start.Charges - cap };
            if (best == null || Value(r, end, candidate.Moves.Length) > Value(r, best.End, best.Moves.Length))
                best = candidate with { End = end };
            if (end.Q >= r.Target) break;
        }
        if (best == null) return null;
        // A timed random condition cannot be represented by a fixed sequence.
        if (start.Miracles > 0 && !start.MiracleActive && start.Step > 1 && start.Condition == Condition.Normal &&
            start.Combo == Move.None && start.GS == 0 && start.MM == 0 && best.Moves.Length >= 5 && best.End.Q < r.Target)
            return new([Move.Miracle], start);
        if (SimulationBatch.Active == null && start.Condition == Condition.Centered && start.Steady == 0 && best.End.Q < r.Target && start.D > 10)
            best = best with { Alternative = CenteredOption(r, start, best, token) };
        return best;
    }

    // Only show a gamble as a separate option when even the miss has a finishing route.
    private static string? CenteredOption(RecipeStats r, State s, Plan safe, CancellationToken token)
    {
        double high = safe.End.Q;
        string? hint = null;
        foreach (var m in new[] { Move.Hasty, Move.Daring, Move.Rapid })
        {
            if (!Advance(r, s with { Steady = 1 }, Skills[(int)m - 1], out var hit)) continue;
            var miss = hit with { P = s.P, Q = s.Q, IQ = s.IQ, Expedience = false, Appraisal = Math.Max(0, s.Appraisal - 1) };
            if (hit.P >= r.Goal) continue;
            var success = Search(r, hit, token);
            var failure = Search(r, miss, token);
            if (success == null || failure == null) continue;
            int chance = m == Move.Rapid ? 75 : 85;
            double expected = (chance * Math.Min(r.Target, success.End.Q) + (100 - chance) * Math.Min(r.Target, failure.End.Q)) / 100.0;
            if (expected <= high) continue;
            high = expected;
            hint = $"Optional {Name(m)} ({chance}%)   Hit {Math.Min(r.Target, success.End.Q)} / Miss {Math.Min(r.Target, failure.End.Q)}";
        }
        return hint;
    }

    internal static Plan? Replay(RecipeStats r, State s, Move[]? moves)
    {
        if (moves == null) return null;
        for (int i = 0; i < moves.Length; i++)
        {
            if (!Advance(r, s, Skills[(int)moves[i] - 1], out var n)) return null;
            if (n.P >= r.Goal) return new(i + 1 == moves.Length ? moves : moves[..(i + 1)], n);
            s = n;
        }
        return null;
    }

    private static double Value(RecipeStats r, State s, int depth) =>
        Math.Min(s.Q, r.Target) * 1000000.0 + s.Charges * 10000 - depth * 100 + s.Cp * .05 + s.D * .1;

    internal static Plan? Forecast(RecipeStats r, State s, CancellationToken token) => Search(r, s, token);

    internal static Plan? ProgressRoute(RecipeStats r, State start, int minimum, CancellationToken token)
    {
        var route = Search(r with { Target = minimum }, start, token, true);
        return route != null && route.End.Q >= minimum ? route : null;
    }

    internal static Plan? PreserveStacks(RecipeStats r, State s, Plan? plan, CancellationToken token = default)
    {
        if (plan == null || plan.Moves.Length < 2 || plan.Moves[0] != Move.Blessing ||
            !plan.Moves.Skip(1).Any(a => Skills[(int)a - 1].Quality > 0) ||
            !Advance(r, s, Skills[(int)Move.Blessing - 1], out var next) || next.Q >= r.Target) return plan;
        var alt = Search(r, s, token, hold: true);
        return alt != null && alt.End.Q >= Math.Min(r.Target, plan.End.Q) && alt.End.Charges >= plan.End.Charges ? alt : plan;
    }

    private static Plan? Search(RecipeStats r, State start, CancellationToken token, bool rescue = false, bool hold = false)
    {
        if (SimulationBatch.Active is not { } batch) return Find(r, start, token, rescue, hold);
        // This tree excludes all paid actions. Special is carried unchanged by Advance.
        // Keep Heart, condition, charges, and every other action-affecting field in the key.
        var key = (r, State: start with { Special = default }, rescue, hold);
        var memo = batch.Engine.Searches;
        if (!memo.Claim(key, token, out var plan))
        {
            try { plan = Find(r, key.State, token, rescue, hold); }
            catch { memo.Abort(key); throw; }
            memo.Store(key, plan);
        }
        return plan == null || start.Special == default ? plan :
            plan with { End = plan.End with { Special = start.Special } };
    }

    private static Plan? Find(RecipeStats r, State start, CancellationToken token, bool rescue, bool hold)
    {
        if (!Idle.TryPop(out var workspace)) workspace = new Workspace();
        try { return SearchCore(workspace, r, start, token, rescue, hold); }
        finally
        {
            workspace.Clear();
            if (workspace.Seen.EnsureCapacity(0) <= 16384 && Idle.Count < 6) Idle.Push(workspace);
        }
    }

    private static Plan? SearchCore(Workspace workspace, RecipeStats r, State start, CancellationToken token, bool rescue, bool hold)
    {
        var frontier = workspace.Frontier;
        var bands = workspace.Bands;
        var seen = workspace.Seen;
        frontier.Add(workspace.Rent().Set(start, null, Move.None, 0));
        Span<Skill> choices = workspace.Choices;
        int length = 0;
        foreach (var skill in Skills)
        {
            if (r.Level < skill.Level || skill.Id switch
            {
                Move.FinalAppraisal or Move.HeartAndSoul or Move.QuickInnovation or Move.CarefulObservation or Move.Miracle => true,
                Move.Eye => start.Step != 1 || !r.Eye,
                Move.Reflect or Move.Muscle => start.Step != 1,
                Move.Manipulation => !r.Manip,
                Move.Perfection => !start.CanFree,
                Move.Steady => start.Charges == 0,
                Move.Rapid or Move.Hasty or Move.Daring => start.Steady == 0 && start.Charges == 0,
                Move.Tricks or Move.Precise or Move.Intensive => !start.Heart && start.Condition is not (Condition.Good or Condition.Excellent or Condition.GoodOmen),
                _ => false
            }) continue;
            choices[length++] = skill;
        }
        choices = choices[..length];
        Node? best = null;
        for (int depth = 1; depth <= 55 && frontier.Count > 0; depth++)
        {
            token.ThrowIfCancellationRequested();
            seen.Clear();
            foreach (var parent in frontier)
            {
                // Rule out unaffordable moves before copying a full search state.
                // Pliant halves cost, and combos can lower Standard/Advanced to 18.
                int budget = parent.S.Cp * (parent.S.Condition == Condition.Pliant ? 2 : 1);
                foreach (ref readonly var a in choices)
                {
                    if (a.Cp > budget && (budget < 18 || a.Id is not (Move.Standard or Move.Advanced))) continue;
                    if (hold && depth == 1 && a.Id == Move.Blessing) continue;
                    if (rescue && parent.S.Q >= r.Target && (a.Quality > 0 || a.Id is Move.Innovation or Move.Strides or Move.Eye)) continue;
                    if (!Advance(r, parent.S, a, out var s)) continue;
                    if (s.P >= r.Goal)
                    {
                        double score = Value(r, s, depth);
                        if (best == null || score > best.Score) best = (best ?? workspace.Rent()).Set(s, parent, a.Id, score);
                        continue;
                    }
                    if (depth == 55 || best != null && best.S.Q >= r.Target) continue;
                    var band = bands[10 * s.P / r.Goal + (s.IQ == 0 && s.Q > start.Q ? 10 : s.GS > 0 ? 20 : 0)];
                    var rank = Rank(r, s);
                    if (rescue) rank += 4.0 * s.P / r.BaseP;
                    if (band.Count >= 24 && band.Peek().Score >= rank || !seen.Add(s)) continue;
                    // An evicted node at this depth has no children yet.
                    var child = band.Count >= 24 ? band.Dequeue() : workspace.Rent();
                    band.Enqueue(child.Set(s, parent, a.Id, rank), rank);
                }
            }
            if (best != null && best.S.Q >= r.Target) break;
            frontier.Clear();
            foreach (var band in bands)
                while (band.TryDequeue(out var node, out _)) frontier.Add(node);
        }
        if (best == null) return null;
        int count = 0;
        for (var node = best; node.Parent != null; node = node.Parent) count++;
        var path = new Move[count];
        for (var node = best; node.Parent != null; node = node.Parent) path[--count] = node.Action;
        return new(path, best.S);
    }
}

sealed class Budget
{
    private int? previous;
    public int Used { get; private set; }
    public void Reset() { previous = null; Used = 0; }
    public int Available(int? observed, int limit)
    {
        // Missing mission data cannot confirm a charge was spent.
        if (observed is not int count) return 0;
        Used += Math.Max(0, (previous ?? count) - count);
        previous = count;
        return Math.Min(count, Math.Max(0, limit - Used));
    }
}
