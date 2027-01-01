# Craft Pivot Neural Assist

Optional local evaluation for Craft Pivot Solver on .NET 10. Install CraftPivot.NeuralAssist and its matching CraftPivot.Solver dependency from the same package source. No Dalamud plugin, network service or external model file is required.

Use the same recipe, state and settings as in the Solver example, then call this entry point.

```csharp
var plan = CraftPivot.NeuralAssist.Solver.Next(recipe, state, options);
```

The planner falls back to Classic on unsupported recipes and unavailable evaluations. Calling CraftSolver.Default always uses Classic, even if this assembly is present. The embedded evaluation model and adapted inference sources are attributed in ExpertModel/NOTICE.md and ExpertModel/LICENSE.txt.
