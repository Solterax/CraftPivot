using static CraftPivot.Move;
using static CraftPivot.Condition;
namespace CraftPivot;

static class ExpertFinish
{
    // Compare the remaining ways to build quality and hold the final progress action.
    private static readonly Move[][] Touches = [
        [], [Precise], [Tricks], [Prep], [Advanced], [Finesse], [Prudent], [Touch], [Delicate],
        [Standard], [Standard, Advanced], [Touch, Standard], [Touch, Standard, Advanced],
        [Observe, Advanced], [Observe, Advanced, Prep], [Prep, Prep], [Prep, Finesse], [Prep, Prudent],
        [Precise, Prep], [Precise, Observe, Advanced], [Tricks, Prep], [Tricks, Observe, Advanced],
        [Innovation, Prep], [Innovation, Observe, Advanced], [Innovation, Prep, Touch], [Innovation, Touch, Prep],
        [Innovation, Observe, Advanced, Touch], [Innovation, Prep, Observe, Advanced],
        [Innovation, Observe, Advanced, Prep], [Innovation, Touch, Standard, Prep],
        [Innovation, Prudent, Prep], [Innovation, Prudent, Observe, Advanced],
        [Innovation, Observe, Advanced, Prudent], [Innovation, Finesse, Prep], [Innovation, Prep, Prudent],
        [Innovation, Touch, Standard], [Innovation, Touch, Standard, Advanced],
        [Innovation, Prep, Prep], [Innovation, Finesse], [Innovation, Delicate],
        [Innovation, Prep, Finesse], [Strides, Innovation, Prep], [Strides, Innovation, Advanced],
        [Strides, Innovation, Observe, Advanced], [Strides, Prep], [Strides, Advanced]
    ];
    private static readonly Move[][] Buffs = [
        [], [Strides], [Innovation], [Strides, Innovation], [Innovation, Strides],
        [Observe], [Observe, Strides], [Observe, Innovation], [Observe, Strides, Innovation],
        [Strides, Observe], [Innovation, Observe], [Basic], [Careful], [Basic, Strides],
        [Strides, Basic], [Careful, Strides], [Strides, Careful]
    ];
    private static readonly Move[][] Finish = [
        [Basic], [Careful], [PrudentSynth], [Groundwork], [Delicate], [Veneration, Basic],
        [Veneration, Careful], [Basic, Basic], [Careful, Basic], [Careful, Careful], [Perfection, Groundwork],
        [Groundwork, Basic], [Groundwork, Careful], [Veneration, Groundwork]
    ];

    private static bool Apply(RecipeStats r, State start, Move[] moves, out State end)
    {
        end = start;
        foreach (var m in moves)
        {
            if (!Solver.Advance(r, end, Solver.Skills[(int)m - 1], out var n)) return false;
            end = n;
        }
        return true;
    }

    internal static Plan? Improve(RecipeStats r, State s, Plan plan, int threshold, double[] odds, CancellationToken token)
    {
        if (s.IQ != 10 || s.Cp < 12 || s.Cp > 200 || s.Heart || s.Step >= 90 || s.MiracleActive || s.Steady > 0 ||
            plan.End.Q >= threshold || plan.End.P < r.Goal || s.Q + 50 * r.BaseQ < threshold) return null;
        var blessing = Solver.Skills[(int)Blessing - 1];
        (bool Pass, bool Next, double Score) best = (false, false, double.NegativeInfinity);
        Move[]? route = null;
        foreach (var setup in Touches)
        {
            token.ThrowIfCancellationRequested();
            if (!Apply(r, s, setup, out var after)) continue;
            foreach (var buffs in Buffs)
            {
                if (!Apply(r, after, buffs, out var ready) || !Solver.Advance(r, ready, blessing, out var spent)) continue;
                // Only score a potential Good here. Replay uses the real condition.
                int extra = 0;
                if (ready.Step > s.Step && (odds[(int)Good] > 0 || ready.Step > s.Step + 1) &&
                    Solver.Advance(r, ready with { Condition = Good }, blessing, out var favorable))
                    extra = favorable.Q - spent.Q;
                if (spent.Q + extra + 2 * r.BaseQ < threshold) continue;
                foreach (var finish in Finish)
                {
                    if (!Apply(r, spent, finish, out var end) || end.P < r.Goal || end.Q + extra < threshold) continue;
                    bool passes = end.Q >= threshold;
                    int chances = Math.Min(Math.Min(ready.Inn, ready.GS) - 1, end.Cp / 7);
                    double value = end.Cp + .5 * end.D + .7 * end.Q;
                    if (!passes) value += Math.Max(0, chances) * 2000;
                    var score = (passes, !passes && ready.Step == s.Step + 1, value);
                    if (score.CompareTo(best) <= 0) continue;
                    best = score;
                    route = [.. setup, .. buffs, Blessing, .. finish];
                }
            }
        }
        if (route == null || route.SequenceEqual(plan.Moves)) return null;
        // Keep an existing fully buffed finish unless we can pass or open
        // a chance to meet the threshold on the very next step.
        if (!best.Pass && !best.Next)
        {
            var current = s;
            foreach (var m in plan.Moves)
            {
                if (m == Blessing)
                {
                    if (current.GS > 0 && current.Inn > 0) return null;
                    break;
                }
                if (!Solver.Advance(r, current, Solver.Skills[(int)m - 1], out var next)) break;
                current = next;
            }
        }
        return Solver.Replay(r, s, route);
    }
}
