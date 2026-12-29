# Craft Pivot IPC v1

[Back to Craft Pivot](README.md) · [C# example](#example-consumer) · [Live state](#live-state) · [Simulation results](#simulation-results)

The original API shipped in 0.17.0. Version 0.20.35 adds `IsBusy`, `SetConsumables` and `SetDutyLimits` under the same `CraftPivot.V1.` prefix. Check provider availability on older installations.

**Call on the framework thread.** Use a framework update or schedule work with `IFramework.RunOnFrameworkThread`.
Handle unavailable providers during startup, updates and unload. Catch IPC exceptions in the calling plugin and disable controls until the provider is available.

## Function reference

Prefix each name with `CraftPivot.V1.`. The return type is the last generic argument to `GetIpcSubscriber`.

| Function | Arguments | Returns | Purpose |
| --- | --- | --- | --- |
| `ApiVersion` | None | `int` | Returns `1`. |
| `GetState` | None | `string` | Read [live state](#live-state) as JSON. |
| `IsBusy` | None | `bool` | True during preparation, maintenance, synthesis, Auto, transitions, batch pauses or an active simulation. |
| `SetConsumables` | `bool enabled`, `uint food`, `uint medicine` | `bool` | Save both selections and toggle their use. Pass zero to retain an existing selection. |
| `SetDutyLimits` | `int materialMiracle`, `int stellarSteadyHand` | `bool` | Save each per-craft limit from 0 to 5. Zero disables the action. Mission reserves still apply. |
| `StartCrafting` | `uint recipeId`, `int count` | `bool` | Request 1–999 syntheses. The crafting log’s available attempts cap the batch. If the count is unavailable, Craft Pivot limits the batch to one. |
| `StartCraftingWithOptions` | `uint recipeId`, `int count`, `string optionsJson` | `bool` | Same recipe and count checks with [batch-only overrides](#batch-only-overrides). |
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

## Batch-only overrides

Available in 0.20.36. `ApiVersion` stays at **1**. Probe the new subscriber with `HasFunction`. If it is unavailable, avoid silently falling back to saved settings when the batch requires overrides.

```csharp
using Dalamud.Plugin;
using System.Text.Json;

static bool TryIceBatch(IDalamudPluginInterface pi, uint recipeId, int count, bool? progressOnly = null)
{
    var start = pi.GetIpcSubscriber<uint, int, string, bool>("CraftPivot.V1.StartCraftingWithOptions");
    if (!start.HasFunction) return false;
    var options = JsonSerializer.Serialize(new
    {
        MaxMaterialMiracle = 1,
        MaxStellarSteadyHand = 0,
        MinStepsBeforeMiracle = 5,
        ProgressOnly = progressOnly,
        FoodId = 0u,
        MedicineId = 0u,
        UseAuto = true
    });
    return start.InvokeFunc(recipeId, count, options);
}
```

Pass a JSON object. Every field is optional. Missing and null fields inherit the saved setting. An empty object behaves like `StartCrafting`. Malformed JSON, unknown fields, invalid types and out-of-range values return false. Overrides last until completion, cancellation or interruption and never write plugin settings.

| Field | Type | Behaviour |
| --- | --- | --- |
| `MaxMaterialMiracle` | `int?` | 0 to 5 per craft. Zero disables it. |
| `MaxStellarSteadyHand` | `int?` | 0 to 5 per craft. Zero disables it. Both limits respect remaining charges and mission reserves. |
| `MinStepsBeforeMiracle` | `int?` | Nonnegative completed steps per craft. Five permits the first use at step 6. Defaults to zero. |
| `ProgressOnly` | `bool?` | True skips quality. False restores normal recipe rules, including automatic progress only for ordinary non-HQ items. A mandatory minimum still determines actual success. |
| `FoodId`, `MedicineId` | `uint?` | Raw Item row IDs below 1,000,000. Positive IDs enable that slot for this batch. Zero skips that slot even when saved supplies are enabled. |
| `FoodHq`, `MedicineHq` | `bool?` | True selects HQ, false selects NQ. Omit to use the saved quality flag for the slot. |
| `UseAuto` | `bool?` | Start continuous Auto on each synthesis in this batch. False leaves individual actions to the caller or user. |

If ICE handles both consumables, send both IDs as zero. Sending only `FoodId` as zero leaves medicine at its saved setting. This differs from the persistent `SetConsumables` call below.

**Polling**. `Batch` stays present between repeats and becomes null after the final confirmed craft, a failure, cancellation or an early stop. Do not wait for a final object with equal counts. A null batch alone does not establish success. Check `LastResult.Sequence`, `LastResult.Success` and `Message`. Stopping a batch during synthesis can leave the character crafting. `Auto` reports continuous Auto currently running, including waits for action confirmation. It is false for single-step actions and between crafts. `Batch.UseAuto` is the effective preference for this batch.

## Start a batch

Both setters change the same persistent preferences as the UI. Each call validates both arguments before saving and returns false while busy. Successful changes remain saved even if a later call fails. Read `GetState().Settings` from the JSON before changing preferences if you plan to restore them after the batch.

Use the Item row ID for NQ or add 1,000,000 for HQ. Enabling supplies requires both valid selections. Inventory is checked during preparation. To disable both while keeping the saved items, call `SetConsumables(false, 0u, 0u)`.

```csharp
using Dalamud.Plugin;

static bool TryBatch(IDalamudPluginInterface pi, uint recipeId, uint food, uint medicine, int count)
{
    const string api = "CraftPivot.V1.";
    if (count is < 1 or > 999 || pi.GetIpcSubscriber<bool>(api + "IsBusy").InvokeFunc())
        return false;
    if (!pi.GetIpcSubscriber<bool, uint, uint, bool>(api + "SetConsumables")
        .InvokeFunc(true, food, medicine)) return false;
    // Allow one Material Miracle and two Stellar Steady Hand uses per craft.
    if (!pi.GetIpcSubscriber<int, int, bool>(api + "SetDutyLimits").InvokeFunc(1, 2))
        return false;
    return pi.GetIpcSubscriber<uint, int, bool>(api + "StartCrafting").InvokeFunc(recipeId, count);
}
```

Read `Batch.Total` for the accepted count and `Batch.Done` for completed attempts. An idle plugin can still lack a selected recipe. Check the return value of each call.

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
| `IsBusy` | Same value as the standalone busy query. |
| `Settings` | Saved `UseSupplies`, `Food`, `Medicine`, `MaterialMiracle` and `StellarSteadyHand`. |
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
