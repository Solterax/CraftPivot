# Craft Pivot IPC v1

Available since Craft Pivot 0.17.0. Use the Dalamud plugin interface on the framework thread.
Call from a framework update or schedule with IFramework.RunOnFrameworkThread. Handle an unavailable provider
during startup, plugin updates and unload. All gates are functions, including Stop and CancelSimulation.

## Example consumer

```csharp
using Dalamud.Plugin;
using System.Text.Json;

static bool TrySimulateSelected(IDalamudPluginInterface pi, uint expectedRecipe)
{
    const string api = "CraftPivot.V1.";
    if (pi.GetIpcSubscriber<int>(api + "ApiVersion").InvokeFunc() != 1) return false;
    using var state = JsonDocument.Parse(pi.GetIpcSubscriber<string>(api + "GetState").InvokeFunc());
    var root = state.RootElement;
    if (root.GetProperty("Crafting").GetBoolean() ||
        root.GetProperty("RecipeId").GetUInt32() != expectedRecipe) return false;
    return pi.GetIpcSubscriber<uint, int, bool>(api + "StartSimulation")
        .InvokeFunc(expectedRecipe, 100);
}
```

Call once when requested. Poll `CraftPivot.V1.GetSimulation` on later updates until
`Running` is false. Check `Error`, `Cancelled`, `RecipeId`, `Requested` and `Done`
before using results. Never block the framework thread. Catch Dalamud IPC exceptions
at your integration boundary and disable controls until the provider is available.

## Function reference

Prefix each name with `CraftPivot.V1.`. The return type is the last generic argument to GetIpcSubscriber.

| Name | Arguments | Returns |
| --- | --- | --- |
| ApiVersion | none | int, currently 1 |
| GetState | none | string, JSON snapshot |
| StartCrafting | uint recipeId, int count | bool, accepted preparation for 1 to 999 syntheses |
| StartAuto | uint recipeId, int step | bool, enabled Auto for this live craft |
| UseNextStep | uint recipeId, int step | bool, action sent and awaiting confirmation |
| Stop | none | bool, stops Auto and cancels pending preparation and repeats |
| StartSimulation | uint recipeId, int count | bool, accepted 1 to 50,000 trials |
| GetSimulation | none | string, JSON snapshot |
| CancelSimulation | none | bool, cancellation requested for a running simulation |

Use the Recipe row ID, not an item ID. StartCrafting and StartSimulation require a matching
selection in the open normal or Cosmic crafting log. Neither opens the log or changes recipes.
StartCrafting may consume food and medicine and uses the saved Auto preference. If Auto is disabled,
use StartAuto during synthesis or execute individual steps. A true return acknowledges the request.
Check LastResult for a confirmed outcome. Stop cannot undo a sent action or abandon a synthesis.

StartAuto and UseNextStep require the matching live step and idle Auto. Only send UseNextStep when
NextAction is present. If a call returns false, refresh state before deciding whether to retry.
Some actions leave the step number unchanged. Never repeatedly invoke an action in a polling loop.
The overlay, IPC and other callers share one craft and one simulation. Stop and CancelSimulation
apply to the shared work. Neither one changes saved settings.

## JSON fields

GetState includes RecipeId (0 when unavailable), Crafting, Transitioning, Step (0 without a live snapshot),
Condition, Progress, Goal, Quality, Target, Durability, Cp, Solving, Auto, Waiting, NextAction
(display name), Message, Batch, Duty and LastResult. Missing values may be null.
Batch contains RecipeId, Done, Total and UseAuto. Duty contains MainRecipe, Reserved,
MaterialMiracle and StellarSteadyHand. Counts reflect usable charges under the per-craft limit
and the automatic precraft reserve. LastResult contains Sequence, RecipeId, Success, Quality,
MaxQuality and Step. Compare Sequence against its value before starting. It resets on plugin reload
and advances only when a terminal synthesis state is observed. An interrupted or unobserved ending
may leave LastResult unchanged.

GetSimulation includes RecipeId, Requested, Running, Cancelled, Error, Done, Success, Target, Max,
Steps, Delineations, Miracles, Steady, Blocked and Limited. All counts are cumulative.
Success counts completions meeting mandatory quality. Target and Max count successful crafts
at the configured target and at maximum quality. Divide each by Done for rates when Done is positive.
The simulator uses current stats, active buffs and saved options without spending items.

## Offline verification

Build CraftPivot in Release mode with DALAMUD_HOME set, then run
`dotnet run -c Release --project tests/IpcSmoke`. This uses in-memory call gates and the built DLL.
