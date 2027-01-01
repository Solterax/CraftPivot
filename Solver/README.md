# Craft Pivot Solver

A standalone .NET 10 crafting planner. The package depends only on the .NET runtime. It does not access the game, load a model, read files, manage an inventory, invoke a CLI or execute actions.

Reference CraftPivot.Solver.csproj, install the local NuGet package, or reference CraftPivot.Solver.dll. You only need one of these.

```csharp
using CraftPivot;

var recipe = new RecipeStats(Level: 100, BaseP: 332, BaseQ: 346,
    Goal: 11250, Target: 31520, Durability: 60, MaxCp: 791,
    EnhancedGood: true, Manip: true);
var state = new State(Step: 1, P: 0, Q: 0, D: 60, Cp: 791, CanFree: true,
    Special: new Specialist(5, true, true, true, Enabled: true));
var options = new SolverOptions(Expert: true, MinimumQuality: 31500, ConditionFlags: 1523);
var plan = CraftSolver.Default.Next(recipe, state, options);
if (plan is { Moves.Length: > 0 })
    Console.WriteLine(CraftSolver.ActionName(plan.Moves[0]));
```

Supply effective stats including any specialist equipment and consumables exactly once. BaseP and BaseQ are per-recipe gains at 100% efficiency. CraftSolver.BaseProgress and BaseQuality accept the effective stat, recipe divider, modifier, player level and recipe level.

Use the current condition, remaining CP and durability, active buffs, actual skill permissions, remaining specialist stock and duty charges. The default state has no specialist or duty actions. Set CanFree only when Trained Perfection is available. Set Target to zero for progress only. A nonzero minimum is the mandatory success floor. ConditionFlags uses one bit per Condition enum value. Supply the actual expert mask to avoid assuming unavailable conditions.

After acting, call Next again with the observed state. Plan.End is a projection and can represent the miss branch. A null result means no recommendation. The caller owns action execution, game data and action confirmation. Pass a cancellation token to bound long searches. No plugin is required.
