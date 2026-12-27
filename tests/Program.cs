using CraftPivot;
using static CraftPivot.Move;
using static CraftPivot.Condition;

if (args is ["odds", var historyPath]) { ConditionCacheChecks.Profile(historyPath); return; }
if (args is ["simulation"]) { ExpertBenchmark.SimulationChecks(5000); return; }
if (args is ["tune"]) { ExpertBenchmark.Tune(); return; }
if (args is ["expert", var samples, var seed, var mode, var workers, var path])
{
    ExpertBenchmark.Run(int.Parse(samples), int.Parse(seed), mode is "new" or "specialist" or "classic", int.Parse(workers), path, mode is "specialist" or "classic", mode == "classic");
    return;
}
if (args is ["reliable"]) { ReliableChecks.Cli(); return; }
if (args.Length == 2 && args[0] == "codex") { Codex.Run(int.Parse(args[1])); return; }
if (args.Length == 3) { ResinSimulation.Run(args); return; }
ExpertChecks.Run();
ExpertBenchmark.SimulationChecks(10);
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
Check(budget.Available(3, 1) == 1 && budget.Available(null, 1) == 0 && budget.Used == 0 &&
    budget.Available(3, 1) == 1 && budget.Available(null, 1) == 0 &&
    budget.Available(2, 1) == 0 && budget.Used == 1, "missing duty charge samples");
budget.Reset();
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
gate.Sent(Innovation, 100, delay: 2000);
Check(!gate.Ready(burst, 300) && gate.Message.Contains("Confirming Innovation"), "identify unconfirmed action");
Check(!gate.Ready(burst with { Step = 13 }, 1100) && gate.Message.Contains("Action delay") && gate.Message.Contains("left"), "delay countdown after confirmation");
Check(gate.Ready(burst with { Step = 13 }, 2100) && gate.Message.Length == 0, "clear elapsed wait");
gate.Pause("Animation lock");
Check(gate.Message == "Animation lock" && gate.Ready(burst with { Step = 13 }, 2150) && gate.Message.Length == 0, "clear transient blocker");
gate.Pause("Game has an action queued");
Check(!gate.Ready(burst with { Step = 13 }, 12500) && gate.Message.Contains("timed out") && gate.Message.Contains("queued"), "keep timeout cause");
gate.Start(12, 0);
Check(gate.Message.Length == 0, "restart clears old reason");
gate.Sent(Blessing, 50);
Check(!gate.Ready(burst, 9000) && gate.Message.Contains("Byregot") && gate.Message.Contains("not confirmed"), "timeout names missing action");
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
gate.Start(12, 0);
gate.Sent(Innovation, 100, delay: Timing.Delay(Innovation, 2, 0));
Check(!gate.Ready(burst with { Step = 13 }, 200) && !gate.Ready(burst with { Step = 13 }, 2099) && gate.Ready(burst with { Step = 13 }, 2100), "macro waits after send");
Check(Timing.Delay(Blessing, 2, 0) == 3000 && Timing.Delay(Touch, 1, 3456) == 3456 && Timing.Delay(Touch, 0, 5000) == 0, "timing presets");
gate.Sent(Touch, 2200, delay: 10000);
Check(!gate.Ready(burst with { Step = 14 }, 2400) && gate.Ready(burst with { Step = 14 }, 12201), "long custom interval");
Check(Raphael.Parse("\"[WasteNot2, MasterMend, ByregotsBlessing]\"").SequenceEqual(new[] { WasteII, Mend, Blessing }), "CLI aliases");
var recipe = new RecipeStats(100, 100, 100, 120, 350, 70, 710, true, true);
var macro = new Raphael(new(3, "Test", recipe, 770, 100, false, 5900, 5500, 0), [Reflect, Innovation, Touch, Basic]);
var result = macro.Replay(recipe, new(1, 0, 0, 70, 710), new() { [1] = Good, [2] = Primed, [3] = Sturdy });
Check(result.Error == null && result.End.Q == 350 && result.End.P == 120 && result.End.D == 45 && result.End.Inn == 4 && result.Missing == 1, "replay after cap and missing steps");
Check(macro.Parts.Single().Contains("/ac \"Innovation\" <wait.2>"), "macro copy");
Check((macro with { Moves = Enumerable.Repeat(Basic, 16).ToArray() }).Parts.Length == 2, "15 line split");
Check(macro.Replay(recipe, new(1, 0, 0, 70, 0)).Error != null, "illegal replay");
Check(result.Steps == 4, "include finishing step and estimated conditions");
Check((macro with { Moves = [Basic, Basic] }).Replay(recipe, new(1, 0, 0, 70, 710)).Steps == 1, "stop counting at early finish");
Check(macro.Replay(recipe, new(1, 0, 0, 70, 0)).Steps == null, "no completed count for failed replay");
Check(Raphael.DeferGeneration(3, 0, null, null, true), "debounce recipe browsing");
Check(!Raphael.DeferGeneration(3, 0, null, 3, true), "start Raphael immediately on synthesis");
Check(Raphael.DeferGeneration(3, 3, null, 3, false), "keep in-flight solve when synthesis starts");
var stacks = new State(12, 0, 0, 40, 120, Normal, 10, Inn: 4);
var low = Solver.Replay(recipe with { Target = 5000 }, stacks, [Blessing, Touch, Basic])!;
Check(Solver.PreserveStacks(recipe with { Target = 5000 }, stacks, low)!.End.Q > low.End.Q, "hold for stronger finish");
Check(Solver.PreserveStacks(recipe, stacks, low) == low, "use Blessing when it caps");
ConditionChecks.Run(Check);
ExpansionChecks.Run(Check);
ActivityChecks.Run(Check);
ContextChecks.Run(Check);
SnapshotChecks.Run(Check);
SimulationEngineChecks.Run(Check);
{
    var forecastRecipe = r with { Goal = 450, Target = 1000 };
    var initial = new State(4, 0, 100, 50, 350, Good);
    Check(new ExpertRisk(0).Apply(forecastRecipe, initial, Hasty, 0, out var hit, out _), "forecast Hasty hit");
    var risky = new Plan([Hasty], hit, Recheck: true);
    var estimate = FinishForecast.Estimate(forecastRecipe, initial, risky, default);
    Check(estimate is { Actions: > 1 } && estimate.Value.Quality > hit.Q, "forecast beyond one risky move");
    var complete = new Plan([Basic], hit with { P = forecastRecipe.Goal });
    Check(FinishForecast.Estimate(forecastRecipe, initial, complete, default) == new FinishForecast(hit.Q, 1),
        "complete forecast includes final action");
    Check(FinishForecast.Estimate(forecastRecipe, initial, complete with { ProgressReserve = true }, default)
        is { Actions: > 1 }, "progress reserve replans from its first action");
    Check(FinishForecast.Estimate(forecastRecipe, initial, risky with { End = hit with { D = 0 } }, default) == null,
        "an unfinished action is never reported as a finish");
    foreach (var m in new[] { Miracle, CarefulObservation })
        Check(FinishForecast.Estimate(forecastRecipe, initial, new Plan([m], initial), default) is { Actions: > 1 },
            "forecast beyond a condition change");
}
PreparationChecks.Run(Check);
ReliableChecks.Run(Check);
CacheChecks.Run(Check);
CompletionChecks.Run(Check);
Console.WriteLine($"{count} checks passed.");
