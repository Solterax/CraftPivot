# Craft Pivot IPC v1

[Back to Craft Pivot](README.md) · [C# example](#example-consumer) · [Live state](#live-state) · [Simulation results](#simulation-results)

Available since Craft Pivot 0.17.0. All nine calls are Dalamud functions under `CraftPivot.V1.`.

**Call on the framework thread.** Use a framework update or schedule work with `IFramework.RunOnFrameworkThread`.
Handle unavailable providers during startup, updates and unload. Catch IPC exceptions in the calling plugin and disable controls until the provider is available.

## Function reference

Prefix each name with `CraftPivot.V1.`. The return type is the last generic argument to `GetIpcSubscriber`.

| Function | Arguments | Returns | Purpose |
| --- | --- | --- | --- |
| `ApiVersion` | None | `int` | Returns `1`. |
| `GetState` | None | `string` | Read [live state](#live-state) as JSON. |
| `StartCrafting` | `uint recipeId`, `int count` | `bool` | Request 1–999 syntheses. The crafting log’s available attempts cap the batch. If the count is unavailable, Craft Pivot limits the batch to one. |
| `StartAuto` | `uint recipeId`, `int step` | `bool` | Enable Auto for the current synthesis. |
| `UseNextStep` | `uint recipeId`, `int step` | `bool` | Send one action and await game confirmation. |
| `Stop` | None | `bool` | Stop Auto, preparation and future repeats. |
| `StartSimulation` | `uint recipeId`, `int count` | `bool` | Start 1–50,000 trials. |
| `GetSimulation` | None | `string` | Read [simulation results](#simulation-results) as JSON. |
| `CancelSimulation` | None | `bool` | Request cancellation of a running simulation. |

### Calling rules

- **Recipe selection.** Pass the `Recipe` row ID. Both start commands for selected recipes require the matching recipe in the open standard or Cosmic crafting log. They leave the selection unchanged.
- **Crafting.** `StartCrafting` uses saved food, medicine and Auto preferences. It may spend items. If Auto is disabled, use `StartAuto` during synthesis or execute individual steps.
- **Live steps.** `StartAuto` and `UseNextStep` require idle Auto and a matching live step. Send `UseNextStep` only when `NextAction` is present. Some actions leave the step number unchanged. Never send actions repeatedly from a polling loop.
- **Confirmation.** A `true` result acknowledges a request. Check `LastResult` for the confirmed craft outcome. After `false`, refresh state before deciding whether to retry.
- **Shared work.** The overlay and IPC callers share one craft and one simulation. `Stop` and `CancelSimulation` affect that shared work and preserve saved settings. `Stop` cannot undo a sent action or abandon a synthesis.

## Example consumer

Start 100 simulated crafts for the expected recipe. Invoke this method once per request.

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

Poll `CraftPivot.V1.GetSimulation` on later updates until `Running` is false. Check `Error`, `Cancelled`, `RecipeId`, `Requested` and `Done` before using results. Never block the framework thread.

## Live state

`GetState` returns a JSON string. Unavailable values may be `null`.

| Fields | Meaning |
| --- | --- |
| `RecipeId`, `Crafting`, `Transitioning` | Selected or active recipe and synthesis state. Recipe ID is `0` when unavailable. |
| `Step`, `Condition` | Current step and condition name. Step is `0` without a live snapshot. |
| `Progress`, `Goal`, `Quality`, `Target` | Current progress and quality alongside their goals. |
| `Durability`, `Cp` | Remaining resources. |
| `Solving`, `Auto`, `Waiting` | Solver activity, continuous Auto and pending action confirmation. |
| `NextAction`, `Message` | Recommended action display name and current status. |
| `Batch` | Active batch with `RecipeId`, `Done`, `Total` and `UseAuto`. |
| `Duty` | `MainRecipe`, `Reserved` and usable `MaterialMiracle` and `StellarSteadyHand` counts after limits and reserves. |
| `LastResult` | Last observed outcome with `Sequence`, `RecipeId`, `Success`, `Quality`, `MaxQuality` and `Step`. |

Record `LastResult.Sequence` before starting. The counter resets on plugin reload and advances when Craft Pivot observes a terminal synthesis state. An interrupted or unobserved ending may leave it unchanged.

## Simulation results

`GetSimulation` returns a JSON string. Trials use current stats, active buffs and saved options without spending items.

| Fields | Meaning |
| --- | --- |
| `RecipeId`, `Requested`, `Done` | Recipe ID and trial counts requested and completed. |
| `Running`, `Cancelled`, `Error` | Worker status and any reported error. |
| `Success` | Completions meeting mandatory quality. |
| `Target`, `Max` | Successful crafts reaching the configured target or maximum quality, respectively. |
| `Steps`, `Delineations`, `Miracles`, `Steady` | Total steps and resources used. |
| `BelowMinimum` | Finished progress below mandatory quality. These are failed crafts. |
| `Blocked`, `Limited` | Attempts blocked by an invalid action or stopped at the simulation limit. |

Counts are cumulative for the run. Divide `Success`, `Target` or `Max` by `Done` when `Done > 0` to calculate rates.

## Offline verification

Set `DALAMUD_HOME` to the Dalamud reference directory and run from the repository root.

```sh
dotnet build -c Release
dotnet run -c Release --project tests/IpcSmoke
```

The smoke test uses in-memory call gates and the built DLL.
