namespace CraftPivot;

public enum Condition { Normal, Good, Excellent, Poor, Centered, Sturdy, Pliant, Malleable, Primed, GoodOmen, Robust }
public enum Move { None, Basic, Careful, Groundwork, PrudentSynth, Intensive, Muscle, Rapid, Reflect, Touch, Standard, Advanced, Refined, Precise, Prep, Prudent, Finesse, Blessing, Delicate, Hasty, Daring, Innovation, Strides, Veneration, Mend, FullMend, Manipulation, Waste, WasteII, Observe, Perfection, Steady, Miracle, Tricks, Eye, CarefulObservation, HeartAndSoul, QuickInnovation, FinalAppraisal }
readonly record struct Skill(Move Id, string Name, int Level, int Cp, int Dur = 0, int Progress = 0, int Quality = 0,
    uint ActionId = 0, int Seconds = 3, int Upgrade = 0, int BeforeUpgrade = 0)
{
    internal int ProgressAt(int level) => level < Upgrade ? BeforeUpgrade : Progress;
}
public readonly record struct RecipeStats(int Level, int BaseP, int BaseQ, int Goal, int Target, int Durability, int MaxCp, bool EnhancedGood, bool Manip, bool Eye = false)
{
    // Zero for collectables, mission items and recipes with a mandatory floor.
    public int HqCap { get; init; }
    internal bool PreferSpeed { get; init; }
}

static class HqChance
{
    // Quality percentage is floored before the nonlinear conversion. Apply per outcome.
    internal static int Percent(int quality, int cap)
    {
        if (cap <= 0) return 0;
        ReadOnlySpan<byte> rates = [
            1,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,6,6,6,6,7,7,7,7,8,8,8,
            9,9,9,10,10,10,11,11,11,12,12,12,13,13,13,14,14,14,15,15,15,16,16,17,
            17,17,18,18,18,19,19,20,20,21,22,23,24,26,28,31,34,38,42,47,52,58,64,68,
            71,74,76,78,80,81,82,83,84,85,86,87,88,89,90,91,92,94,96,98,100];
        return rates[(int)Math.Clamp(100L * quality / cap, 0, 100)];
    }
}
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

public record struct State(int Step, int P, int Q, int D, int Cp, Condition Condition = Condition.Normal,
    int IQ = 0, Move Combo = Move.None, int Inn = 0, int GS = 0, int Ven = 0, int MM = 0,
    int Waste = 0, int Manip = 0, int Appraisal = 0, bool Free = false, bool CanFree = false,
    int Steady = 0, int Charges = 0, bool Expedience = false, bool Heart = false, int Miracles = 0, bool MiracleActive = false, Specialist Special = default, bool DutyUsed = false)
{
    // Hash only the fields that vary most within one layer. Equality still compares the full state.
    public override readonly int GetHashCode() => HashCode.Combine(P, Q, D, Cp, IQ, Inn, Manip, Combo);
}
public record Plan(Move[] Moves, State End, string? Alternative = null, bool FromRaphael = false, bool ProgressReserve = false, bool Recheck = false, bool FinishStall = false, bool Evaluated = false);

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
    public static bool Advance(RecipeStats r, State s, in Skill a, out State n, bool replay = false) =>
        AdvanceCore(r, s, a, out n, replay);

    // Search parents are immutable during expansion. Avoid copying both structs per edge.
    private static bool AdvanceCore(in RecipeStats r, in State s, in Skill a, out State n, bool replay)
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

    private static double Rank(in RecipeStats r, in State s, double targetUnits)
    {
        double resources = s.Cp / 24.0 + s.D / 10.0 + s.Manip * .46 + s.Waste * .32 + (s.Free ? 1.7 : 0)
            + s.Steady * .85 + s.Ven * .25 + (s.MM > 0 ? 3 : 0);
        double quality = Math.Min(s.Q, r.Target) / (double)r.BaseQ;
        double potential = s.IQ * .55 + s.Inn * .62 + (s.GS > 0 ? 3.5 : 0) + (s.Combo != Move.None ? .45 : 0);
        return resources * 1.45 + Math.Min(targetUnits, quality + potential)
            + Math.Min(r.Goal, s.P) / (double)r.BaseP * .68;
    }

    // Try dropping redundant actions from a guaranteed finish. A durability-free
    // Finesse can also remove the need for Perfection or a repair. Bound the
    // subsequence search and only keep a shorter, fully simulated finish.
    private static Plan TrimFinish(RecipeStats r, State start, Plan plan)
    {
        if (start.IQ < 6 || plan.Moves.Length is < 3 or > 11) return plan;
        var path = plan.Moves;
        Span<Move> scratch = stackalloc Move[path.Length];
        var best = plan;
        Visit(start, 0, 0, scratch, false);
        return best;

        void Visit(State state, int index, int count, Span<Move> buffer, bool usedFinesse)
        {
            if (index >= path.Length || count + 1 >= best.Moves.Length) return;
            if (state.Q >= r.Target && Completion.Immediate(r, state, r.Target) is { } done)
            {
                best = new([.. buffer[..count], .. done.Moves], done.End);
                return;
            }
            if (state.Q < r.Target && state.P + 3 * r.BaseP >= r.Goal &&
                Advance(r, state, Definition(Move.Delicate), out var last) && last.P >= r.Goal && last.Q >= r.Target)
            {
                best = new([.. buffer[..count], Move.Delicate], last);
                return;
            }
            var move = path[index];
            if (move != Move.Blessing) Visit(state, index + 1, count, buffer, usedFinesse);
            if (count + 1 >= best.Moves.Length) return;
            if (!usedFinesse && state.IQ == 10 && move == Move.Prep &&
                Advance(r, state, Definition(Move.Finesse), out var free))
            {
                buffer[count] = Move.Finesse;
                Visit(free, index + 1, count + 1, buffer, true);
            }
            if (!Advance(r, state, Definition(move), out var next)) return;
            buffer[count] = move;
            if (next.P < r.Goal)
                Visit(next, index + 1, count + 1, buffer, usedFinesse);
            else if (next.Q >= r.Target && count + 1 < best.Moves.Length)
                best = new(buffer[..(count + 1)].ToArray(), next);
        }
    }

    private static Plan? Compress(RecipeStats r, State s, Plan plan)
    {
        // Try one action in place of several. Commit only after replaying every remaining action.
        for (int skip = Math.Min(5, plan.Moves.Length); skip >= 2; skip--)
        {
            foreach (ref readonly var skill in Skills.AsSpan())
            {
                if (skill.Progress == 0 && skill.Quality == 0 || !Advance(r, s, skill, out var end)) continue;
                int j = skip;
                while (j < plan.Moves.Length && end.P < r.Goal &&
                    Advance(r, end, Definition(plan.Moves[j]), out var next))
                {
                    end = next;
                    j++;
                }
                if (end.P >= r.Goal && end.Q >= r.Target)
                    return new([skill.Id, .. plan.Moves.AsSpan(skip, j - skip)], end);
            }
        }
        return null;
    }

    private static double FastRank(in RecipeStats r, in State s, double targetUnits)
    {
        double effective = s.D / 10.0 + s.Manip * .49 + s.Waste * .57 + (s.Free ? 1.9 : 0);
        double quality = s.Q / (double)r.BaseQ + s.IQ * .86 + s.Inn * .7 + (s.GS > 0 ? 3.8 : 0);
        return Math.Min(targetUnits, quality) + s.P / (double)r.BaseP * .92 + s.Cp / (r.Durability <= 50 ? 62.0 : 50.0) +
            effective * (r.Durability <= 50 ? .98 : 1.22) + s.Ven * .35 + (s.MM > 0 ? 3.5 : 0);
    }

    private static bool TightHq(RecipeStats r) =>
        r.HqCap > 0 && r.Target == r.HqCap && r.Level >= 100 && !r.Eye && r.Manip &&
        r.Durability is >= 35 and < 45 && r.MaxCp is >= 700 and < 750 &&
        r.Goal > 18 * r.BaseP && r.Goal <= 19 * r.BaseP &&
        r.Target >= 48 * r.BaseQ && r.Target <= 51 * r.BaseQ;

    // Seed the beam with a protected touch chain on short crafts or a
    // Veneration burst when progress is expensive. Only resume a matching,
    // legal suffix. A new condition can always reopen the decision.
    private static Plan? HqOpening(RecipeStats r, State start, Plan? previous, CancellationToken token)
    {
        if (r.Level < 100 || r.Eye || r.Target != r.HqCap || start.Step is < 1 or > 8 ||
            start.Q >= r.Target || start.Heart || start.Steady > 0) return null;
        bool shortCraft = r.Durability is >= 35 and < 45 && r.MaxCp >= 750 &&
            r.Goal > 18 * r.BaseP && r.Goal <= 19 * r.BaseP && r.Target <= 51 * r.BaseQ;
        // With less CP, overlap durability buffs for the progress burst.
        // Take an immediate Precise Touch on a favorable roll after Reflect.
        bool tight = start.CanFree && TightHq(r);
        bool precise = tight && start.P == 0 && (start.Step == 2 && start.IQ == 2 &&
            start.Condition is Condition.Good or Condition.Excellent || start.Step > 2 && start.IQ == 4);
        bool longCraft = r.Durability >= 70 && r.MaxCp >= 700 && r.Goal >= 29 * r.BaseP &&
            r.Target >= 60 * r.BaseQ;
        if (!tight && !shortCraft && !longCraft) return null;
        ReadOnlySpan<Move> moves = precise
            ? [Move.Reflect, Move.Precise, Move.Manipulation, Move.WasteII, Move.Veneration]
            : tight ? [Move.Reflect, Move.Manipulation, Move.WasteII, Move.Innovation, Move.Delicate]
            : shortCraft
            ? [Move.Reflect, Move.Manipulation, Move.WasteII, Move.Innovation, Move.Prep, Move.Prep, Move.Prep, Move.Prep]
            : [Move.Muscle, Move.Veneration, Move.Groundwork, Move.Perfection, Move.Groundwork, Move.Groundwork, Move.Prudent];
        int first = precise ? 2 : 1;
        if (start.Step > first)
        {
            if (start.Step > moves.Length || previous == null ||
                !previous.Moves.AsSpan().StartsWith(moves[(start.Step - 1)..])) return null;
            if (shortCraft && previous.End.Q >= r.Target && start.Condition == Condition.Good) return previous;
            return start.Condition == Condition.Normal && (!shortCraft || previous.End.Q >= r.Target) ? previous : null;
        }
        if (!precise && (start.Q != 0 || !start.CanFree || previous != null || start.Condition != Condition.Normal)) return null;
        moves = moves[(first - 1)..];
        var state = start;
        foreach (var m in moves)
        {
            if (!Advance(r, state, Definition(m), out var next)) return null;
            state = next;
        }
        var finish = Search(r, state, token);
        if (finish == null || shortCraft && finish.End.Q < r.Target) return null;
        if (precise && previous != null && previous.End.Q >= r.Target &&
            (finish.End.Q < r.Target || moves.Length + finish.Moves.Length >= previous.Moves.Length)) return null;
        return new([.. moves, .. finish.Moves], finish.End);
    }

    // Spend Waste Not II on both Delicate Syntheses and all four touches.
    // Test the actual level, CP, progress breakpoints and quality before use.
    private static Plan? CompactOpening(RecipeStats r, State s)
    {
        if (s.Step != 1 || s.Condition != Condition.Normal || s.Q != 0 || s.Heart || s.Steady > 0 ||
            !s.CanFree || r.Eye || r.Target != r.HqCap || r.Level < 100 || !r.Manip ||
            r.Durability is < 35 or > 45 || r.Target < 44 * r.BaseQ || r.Goal <= r.BaseP * 16.5 || r.Goal > r.BaseP * 18.3) return null;
        ReadOnlySpan<Move> first = [Move.Muscle, Move.Manipulation, Move.Veneration, Move.WasteII, Move.Groundwork,
            Move.Delicate, Move.Delicate, Move.Innovation, Move.Prep, Move.Prep, Move.Prep, Move.Prep, Move.Mend];
        ReadOnlySpan<Move> finishers = [Move.Careful, Move.Delicate];
        foreach (var m in finishers)
        {
            var route = Replay(r, s, [.. first, Move.Strides, Move.Innovation, Move.Prep, Move.Strides, Move.Blessing, m]);
            if (route != null && route.End.Q >= r.Target) return route;
        }
        var longer = Replay(r, s, [.. first, Move.Perfection, Move.Strides, Move.Innovation,
            Move.Prep, Move.Prep, Move.Strides, Move.Blessing, Move.Careful]);
        return longer != null && longer.End.Q >= r.Target ? longer : null;
    }

    public static Plan? Solve(RecipeStats r, State start, CancellationToken token = default, Move[]? previous = null)
    {
        // Compare charge budgets in order. A free finish that hits target wins immediately.
        Plan? best = Replay(r, start, previous);
        if (r.HqCap > 0 && r.Target > 0 && start.Charges == 0 && start.Miracles == 0)
        {
            if (best == null && CompactOpening(r, start) is { } compact) return compact;
            if (HqOpening(r, start, best, token) is { } opening) return opening;
            bool capped = best != null && best.End.Q >= r.Target;
            bool favorable = start.Condition is Condition.Excellent or Condition.Good;
            bool small = r.Durability <= 50;
            if (capped) best = TrimFinish(r, start, best!);
            if ((small && start.Step == 1) || (favorable && (small || capped)))
            {
                var fast = Search(r with { PreferSpeed = true }, start, token);
                if (fast != null && fast.End.Q >= r.Target && (!capped || fast.Moves.Length < best!.Moves.Length))
                {
                    if (!small) return fast;
                    best = fast;
                    capped = true;
                }
            }
            if (r.Durability >= 60 && capped && start.Special.Stock == 0 &&
                start.Condition == Condition.Normal && best!.Moves.Length >= 5 &&
                Search(r with { PreferSpeed = true }, start, token) is { } longSpeed &&
                longSpeed.End.Q >= r.Target && longSpeed.Moves.Length < best.Moves.Length)
                best = longSpeed;
            if (small && favorable && start.Step > 1)
            {
                var alt = Search(r, start, token, conserve: true);
                if (alt != null && alt.End.Q >= r.Target && (!capped || alt.Moves.Length < best!.Moves.Length))
                {
                    best = alt;
                    capped = true;
                }
            }
            if (capped && best!.Moves.Length > 1)
            {
                if (Completion.Immediate(r, start, r.Target) is { } win) return win;
                if (Compress(r, start, best) is { } shorter) return shorter;
                if (start.Condition == Condition.Normal) return best;
            }
        }
        // Long HQ crafts often need more CP than a deterministic plan can spend.
        // On a favorable roll, verify a complete route after cashing in the condition.
        if (r.HqCap > 0 && r.Durability >= 60 && r.Goal >= 24 * r.BaseP &&
            start.Step > 1 && start.Q < r.Target && start.Step < 80 &&
            (best == null || best.End.Q < r.Target))
        {
            // A second-step touch leaves Muscle Memory active for the next synthesis.
            if (start.Step == 2 && start.MM > 0 && start.Ven == 0 && start.D >= 60 && start.Cp >= 230 &&
                start.Special.Stock == 0 && start.Condition is Condition.Good or Condition.Excellent &&
                Advance(r, start, Definition(Move.Precise), out var stacked) &&
                Search(r, stacked, token) is { } stackedRoute &&
                (best == null || stackedRoute.End.Q >= best.End.Q - 4 * r.BaseQ))
                return new([Move.Precise, .. stackedRoute.Moves], stackedRoute.End);
            if (start.Condition is Condition.Good or Condition.Excellent && start.Cp >= 80)
            {
                var move = FavorableHqAction(r, start);
                if (move != Move.None && Advance(r, start, Definition(move), out var next) &&
                    next.P < r.Goal && Search(r, next, token) is { } route &&
                    (best == null || route.End.Q >= best.End.Q - 4 * r.BaseQ))
                    return new([move, .. route.Moves], route.End);
            }
        }
        // Replay only while building stacks. Re-evaluate the finish at high IQ.
        if (r.HqCap > 0 && r.Durability >= 60 && start.Condition == Condition.Normal && start.Step > 1 &&
            !start.Heart && best != null && start.Cp > 150 && start.IQ < 9 && r.MaxCp < 750 && start.Q < r.Target)
            return best;
        if (r.HqCap > 0 && start.Heart && start.Ven > 0 && start.MM == 0 &&
            Advance(r, start, Definition(Move.Intensive), out var boosted) && boosted.P < r.Goal &&
            Search(r, boosted, token) is { } strong)
            return new([Move.Intensive, .. strong.Moves], strong.End);
        if (r.HqCap > 0 && start.Heart && start.Condition == Condition.Normal && start.GS == 0 &&
            start.Cp <= r.MaxCp - 20 && Advance(r, start, Definition(Move.Tricks), out var refunded) &&
            Search(r, refunded, token) is { } funded && (best == null || funded.End.Q >= best.End.Q))
            return new([Move.Tricks, .. funded.Moves], funded.End);
        // A verified, capped tail on an uneventful step needs no second beam.
        // Replan on new conditions, available duty skills and at the finish.
        if (best != null && best.End.Q >= r.Target && best.Moves.Length > 2 &&
            start.Condition == Condition.Normal && start.Charges == 0 && start.Miracles == 0 &&
            start.Step > 1 && start.Q < r.Target && !start.Heart && start.Steady == 0)
            return best;
        for (int cap = 0; cap <= start.Charges; cap++)
        {
            var candidate = Search(r, start with { Charges = cap }, token);
            if (candidate == null) continue;
            var end = candidate.End with { Charges = candidate.End.Charges + start.Charges - cap };
            if (best == null || Value(r, end, candidate.Moves.Length) > Value(r, best.End, best.Moves.Length))
                best = candidate with { End = end };
            if (end.Q >= r.Target) break;
        }
        // When the normal beam misses, try a resource-weighted beam. Keep the
        // original route unless the alternate actually delivers a better finish.
        // Revisit a projected shortfall once the early touches have built Inner Quiet.
        if (best != null && best.End.Q < r.Target &&
            (start.Step <= 3 && start.IQ < 6 || start.IQ >= 4 && TightHq(r)) &&
            // Keep the wider opener for hard floors and scarce CP. On moderate
            // progress requirements the main search already covers the setup.
            (r.Goal >= 24 * r.BaseP || r.Durability <= 40 || r.MaxCp < 750 ||
             r.Target >= 75 * r.BaseQ || start.Step == 1 ||
             // Medium-durability crafts with a duty charge benefit from comparing repair routes.
             r.Durability < 50 && (start.Charges > 0 || start.Steady > 0 || start.DutyUsed)) &&
            // Keep the original quality-first opener on long, resource-tight rotations.
            !(r.HqCap == 0 && r.Durability >= 60 && r.Goal >= 24 * r.BaseP && r.Target >= 68 * r.BaseQ && r.MaxCp < 750))
        {
            var alternative = Search(r, start, token, conserve: true);
            if (alternative != null && Value(r, alternative.End, alternative.Moves.Length) >
                Value(r, best.End, best.Moves.Length)) best = alternative;
        }
        if (best == null) return null;
        // A Good or Excellent Precise Touch can build two stacks and leave
        // enough CP for later buffs. Require a legal finishing suffix.
        if (r.HqCap > 0 && start.Condition is Condition.Good or Condition.Excellent &&
            best.End.Q < r.Target && start.IQ < 9 && start.MM == 0 &&
            best.Moves.Length > 1 && best.Moves[0] != Move.Precise)
        {
            var precise = Replay(r, start, [Move.Precise, .. best.Moves.AsSpan(1)]);
            if (precise != null && precise.End.Q > best.End.Q) best = precise;
        }
        // A timed random condition cannot be represented by a fixed sequence.
        if (start.Miracles > 0 && !start.MiracleActive && start.Step > 1 && start.Condition == Condition.Normal &&
            start.Combo == Move.None && start.GS == 0 && start.MM == 0 && best.Moves.Length >= 5 && best.End.Q < r.Target)
            return new([Move.Miracle], start);
        if (SolverCache.Current == null && start.Condition == Condition.Centered && start.Steady == 0 && best.End.Q < r.Target && start.D > 10)
            best = best with { Alternative = CenteredOption(r, start, best, token) };
        return best;
    }

    private static Move FavorableHqAction(RecipeStats r, State s)
    {
        int left = r.Goal - s.P;
        if (s.Condition == Condition.Good)
        {
            if (s.Ven > 0 && left > 6 * r.BaseP) return Move.Intensive;
            if (s.IQ >= 8 && s.GS == 0 && s.Inn == 0 && s.MM == 0 && left > 4 * r.BaseP)
                return Move.Intensive;
        }
        bool canTouch = s.MM == 0 && s.D > 10 && s.GS == 0;
        if (canTouch && s.IQ < 10 && s.Cp >= 230) return Move.Precise;
        if (s.Condition == Condition.Good && s.Cp <= r.MaxCp - 20 && s.GS == 0 && s.MM == 0 &&
            (s.Inn == 0 || s.IQ < 7 && s.Combo == Move.None) && s.Ven == 0)
            return Move.Tricks;
        return canTouch ? Move.Precise : Move.None;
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
        (r.HqCap > 0 && r.Target > 0
            ? HqChance.Percent(Math.Min(s.Q, r.Target), r.HqCap) * 1000000000.0 + Math.Min(s.Q, r.Target) * 1000.0
            : Math.Min(s.Q, r.Target) * 1000000.0) + s.Charges * 10000 - depth * 100 + s.Cp * .05 + s.D * .1;

    internal static Plan? Forecast(RecipeStats r, State s, CancellationToken token) => Search(r, s, token);

    internal static Plan? Recover(RecipeStats r, State s, int minimum, CancellationToken token)
    {
        if (minimum <= 0 || s.Q >= minimum || s.D <= 0 || s.P >= r.Goal) return null;
        // Try a wider search with no new duty charges or paid actions.
        var route = Search(r with { Target = minimum }, s with { Charges = 0 }, token, conserve: true);
        return route != null && route.End.Q >= minimum
            ? route with { End = route.End with { Charges = s.Charges } } : null;
    }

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

    private static Plan? Search(RecipeStats r, State start, CancellationToken token, bool rescue = false, bool hold = false, bool conserve = false)
    {
        if (SolverCache.Current is not { } batch) return Find(r, start, token, rescue, hold, conserve);
        // This tree excludes all paid actions. Special is carried unchanged by Advance.
        // Keep Heart, condition, charges, and every other action-affecting field in the key.
        // Only the opener is step-specific. Timed Miracle and specialist actions
        // are outside this search. Restore caller metadata on every returned route.
        var key = (r, State: start with { Special = default, Step = Math.Min(start.Step, 2),
            Miracles = 0, MiracleActive = false, DutyUsed = false }, rescue, hold, conserve);
        var memo = batch.Searches;
        if (!memo.Claim(key, token, out var plan))
        {
            try { plan = Find(r, key.State, token, rescue, hold, conserve); }
            catch { memo.Abort(key); throw; }
            memo.Store(key, plan);
        }
        if (plan == null || start == key.State) return plan;
        return plan with { End = plan.End with { Special = start.Special,
            Step = start.Step + plan.Moves.Length, Miracles = start.Miracles,
            MiracleActive = start.MiracleActive, DutyUsed = start.DutyUsed || plan.End.DutyUsed } };
    }

    // A client rejection is specific to this snapshot. Bypass cached tails,
    // macros and special openers. Verify a complete route without paid actions.
    internal static Plan? Alternative(RecipeStats r, State start, ulong excluded, int minimum, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (start.P >= r.Goal || start.D <= 0 || minimum > r.Target) return null;
        var safe = start with { Charges = 0, Miracles = 0 };
        var route = Find(r, safe, token, r.Target == 0, false, false, excluded);
        if (r.Target > 0 && (route == null || route.End.Q < r.Target))
        {
            var other = Find(r, safe, token, false, false, true, excluded);
            if (other != null && (route == null || Value(r, other.End, other.Moves.Length) >
                Value(r, route.End, route.Moves.Length))) route = other;
        }
        if (route == null || route.End.Q < minimum)
            route = Find(r with { Target = minimum }, safe, token, true, false, true, excluded);
        if (route == null || route.End.Q < minimum) return null;
        return Replay(r, start, route.Moves);
    }

    private static Plan? Find(RecipeStats r, State start, CancellationToken token, bool rescue, bool hold, bool conserve, ulong excluded = 0)
    {
        if (!Idle.TryPop(out var workspace)) workspace = new Workspace();
        try { return SearchCore(workspace, r, start, token, rescue, hold, conserve, excluded); }
        finally
        {
            workspace.Clear();
            if (workspace.Seen.EnsureCapacity(0) <= 16384 && Idle.Count < 6) Idle.Push(workspace);
        }
    }

    private static Plan? SearchCore(Workspace workspace, RecipeStats r, State start, CancellationToken token, bool rescue, bool hold, bool conserve, ulong excluded)
    {
        var frontier = workspace.Frontier;
        var bands = workspace.Bands;
        var seen = workspace.Seen;
        frontier.Add(workspace.Rent().Set(start, null, Move.None, 0));
        // Availability is a property of the observed step. Later steps may
        // need the same skill, particularly Basic Synthesis at low levels.
        if (hold) excluded |= 1UL << (int)Move.Blessing;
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
        bool longHq = !r.PreferSpeed && r.HqCap > 0 && r.Durability >= 60;
        int width = conserve ? 40 : 24;
        double targetUnits = r.Target / (double)r.BaseQ;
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
                    // Preserve scarce early CP for the discounted touch chain.
                    if (longHq && !rescue && a.Id == Move.Delicate && parent.S.IQ < 6 && parent.S.Inn == 0 &&
                        parent.S.Cp >= 250 && parent.S.Condition == Condition.Normal) continue;
                    if (a.Quality > 0 && a.Progress == 0 && parent.S.Q >= r.Target) continue;
                    if (a.Cp > budget && (budget < 18 || a.Id is not (Move.Standard or Move.Advanced))) continue;
                    if (depth == 1 && (excluded & (1UL << (int)a.Id)) != 0) continue;
                    if (rescue && parent.S.Q >= r.Target && (a.Quality > 0 || a.Id is Move.Innovation or Move.Strides or Move.Eye)) continue;
                    // Once a cap is secured only other finishes at this depth can improve it.
                    if (a.Progress == 0 && (depth == 55 || best != null && best.S.Q >= r.Target)) continue;
                    if (!AdvanceCore(r, parent.S, a, out var s, false)) continue;
                    if (s.P >= r.Goal)
                    {
                        double score = Value(r, s, depth);
                        if (best == null || score > best.Score) best = (best ?? workspace.Rent()).Set(s, parent, a.Id, score);
                        continue;
                    }
                    if (depth == 55 || best != null && best.S.Q >= r.Target) continue;
                    var band = bands[10 * s.P / r.Goal + (s.IQ == 0 && s.Q > start.Q ? 10 : s.GS > 0 ? 20 : 0)];
                    var rank = r.PreferSpeed ? FastRank(r, s, targetUnits) : Rank(r, s, targetUnits);
                    if (longHq)
                        rank += s.IQ * .7 + s.Inn * .25 + s.Cp / 38.0 + s.Manip * .25 + s.P / (double)r.BaseP * .45 +
                            (s.Combo == Move.Standard ? .8 : 0) + (s.MM > 0 ? 2 : 0);
                    if (conserve)
                        rank += s.Cp / 54.0 + s.D / 20.0 + s.Manip * .24 + s.IQ * .32 +
                            (s.Free ? .85 : 0) + (s.GS > 0 && s.IQ >= 8 ? 1 : 0);
                    if (rescue) rank += 4.0 * s.P / r.BaseP;
                    if (band.Count >= width && band.Peek().Score >= rank || !seen.Add(s)) continue;
                    // An evicted node at this depth has no children yet.
                    var child = band.Count >= width ? band.Dequeue() : workspace.Rent();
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
