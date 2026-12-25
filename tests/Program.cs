using CraftPivot;
using static CraftPivot.Move;
using static CraftPivot.Condition;

if (args.Length == 3) { ResinSimulation.Run(args); return; }
var r = new RecipeStats(100, 100, 100, 120, 5000, 70, 710, false, true);
int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    count++;
}
State Step(State s, Move a)
{
    Check(Solver.Advance(r, s, Solver.Skills[(int)a - 1], out var n), a.ToString());
    return n;
}
Plan Run(State s)
{
    var t = System.Diagnostics.Stopwatch.StartNew();
    var plan = Solver.Solve(r, s) ?? throw new Exception("No plan");
    Console.WriteLine($"{t.ElapsedMilliseconds}ms  {plan.End.Q}   {string.Join(" ", plan.Moves)}");
    if (plan.Moves[0] != Miracle)
    {
        foreach (var m in plan.Moves) s = Step(s, m);
        Check(s.P >= r.Goal && s == plan.End, "replay");
    }
    return plan;
}
foreach (var skill in Solver.Skills) Check(Solver.Name(skill.Id) == skill.Name, "index");
var burst = new State(12, 0, 0, 20, 42, Good, 10, Touch, GS: 2);
Check(Run(burst).Moves[0] == Blessing, "early blessing");
Check(Run(burst with { Condition = Normal }).Moves[0] == Innovation, "wait for innovation");
Check(Run(burst with { IQ = 0, Cp = 18, Condition = Normal }).Moves[0] == Standard, "combo");
Check(Run(burst with { IQ = 0, Cp = 18 }).Moves[0] == Precise, "break combo");
Check(Step(burst, Blessing).Q == 1800, "Good");
Check(Step(burst with { Condition = Excellent }, Blessing).Condition == Poor, "poor");
Check(Step(burst with { Condition = GoodOmen }, Innovation).Condition == Good, "omen");
Check(Step(burst with { Condition = Robust }, Touch) is { D: 15, Condition: Sturdy }, "robust");
Check(Step(burst with { Condition = Primed }, Innovation).Inn == 6, "primed");
Check(Step(burst with { Condition = Pliant }, Prudent).Cp == 29, "pliant");
Check(Step(burst with { Condition = Malleable }, Basic).P == 180, "malleable");
Check(Step(Step(burst with { D = 30 }, Standard), Advanced).Cp == 6, "discount");
Check(Step(burst with { IQ = 1 }, Refined).IQ == 3, "refined");
Check(Step(burst with { D = 5 }, Basic).P == 120, "zero durability finish");
Check(!Solver.Advance(r, burst with { D = 5, Manip = 4 }, Solver.Skills[(int)Touch - 1], out _), "no rescue");
var centered = Run(new State(5, 0, 0, 20, 0, Centered));
Check(centered.Moves[0] == Basic && centered.Alternative?.Contains("85%") == true, "optional centered");
Check(Run(new(2, 0, 0, 10, 0, Charges: 3)).End.Charges == 3, "conserve charges");
Check(Solver.Solve(r, burst, previous: [Innovation, Blessing, Basic])!.Moves[0] == Blessing, "replan over stale route");
Check(Solver.Solve(r with { Eye = true }, new(1, 0, 0, 40, 250))!.Moves[0] == Eye, "trained eye");
Check(Step(burst with { MM = 2 }, Basic).P == 240, "Muscle Memory doubles progress");
Check(Step(burst with { MM = 2, Ven = 2 }, Basic).P == 300, "additive progress buffs");
var budget = new Budget();
Check(budget.Available(3, 1) == 1 && budget.Available(2, 1) == 0 && budget.Available(2, 2) == 1 && budget.Available(1, 2) == 0, "limits");
budget.Reset();
Check(budget.Available(1, 5) == 1 && budget.Available(1, 0) == 0, "reset");
r = r with { Goal = 1000 };
var hard = new State(3, 0, 0, 20, 0, Charges: 1);
Check(Run(hard).Moves[0] == Steady, "steady");
Check(Solver.Solve(r, hard with { Charges = 0 }) == null, "no gamble");
var mid = new State(4, 300, 0, 60, 220, Miracles: 1);
Check(Run(mid).Moves[0] == Miracle, "miracle");
Check(Run(mid with { MiracleActive = true }).Moves[0] != Miracle, "no refresh");
r = r with { Goal = 8600, Target = 18000, BaseP = 280, BaseQ = 270 };
Run(new(1, 0, 0, 70, 710, CanFree: true));
Run(new(1, 0, 0, 70, 710, CanFree: true, Charges: 2));
var gate = new AutoGate();
Check(!gate.Running, "off by default");
gate.Start(12, 0);
Check(gate.Ready(burst, 5), "armed");
gate.Sent(Innovation, 100);
Check(!gate.Ready(burst, 250), "no duplicate");
Check(gate.Ready(burst with { Step = 13 }, 350), "step confirmed");
gate.Sent(Miracle, 400);
Check(!gate.Ready(burst with { Step = 13 }, 500), "wait for miracle");
Check(gate.Ready(burst with { Step = 13, MiracleActive = true }, 600), "miracle confirmed");
gate.Sent(Blessing, 650);
Check(!gate.Ready(burst with { Step = 13 }, 9000) && !gate.Running, "timeout");
gate.Start(12, 0);
Check(!gate.Ready(burst with { Step = 14 }, 50) && !gate.Running, "stop on unexpected step");
gate.Start(12, 0);
gate.Stop();
Check(!gate.Ready(burst, 100), "manual stop");
ConditionChecks.Run(Check);
ActivityChecks.Run(Check);
ContextChecks.Run(Check);
CompletionChecks.Run(Check);
Console.WriteLine($"{count} checks passed.");
