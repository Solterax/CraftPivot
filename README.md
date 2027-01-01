# Craft Pivot

Craft Pivot recommends the next crafting action in Final Fantasy XIV. It recalculates after each step using your current condition, CP, durability and buffs. You can follow the advice manually, send one action or let Auto run the craft.

[Commands](#commands) · [Simulation](#simulate-a-recipe) · [Cosmic missions](#cosmic-missions) · [Expert recipes](#expert-recipes) · [Raphael](#raphael) · [IPC reference](IPC.md) · [Benchmarks](BENCHMARKS.md)

## Components in v0.20.63

- **Craft Pivot UI** is the root Dalamud project. It owns live reads, automation, repairs, extraction, consumables, batches, IPC, simulation, statistics and Raphael CLI access. The plugin identifier remains CraftPivot.
- **[Craft Pivot Solver](Solver/README.md)** is a standalone .NET library. Use this package alone for deterministic rules and condition-aware search. This is the default in the UI.
- **[Craft Pivot Neural Assist](NeuralAssist/README.md)** adds optional local model evaluation to Solver. Settings > Neural Assist switches live advice, simulation and forecasts together. Expanded expert search is a separate setting.

Build either library directly with dotnet pack on its project. Building the root project includes both libraries in the UI distribution. The release includes the plugin ZIP and separate library downloads for developers.

## Quick start

1. Add [Solterax's repository](https://raw.githubusercontent.com/Solterax/DalamudPlugins/main/pluginmaster.json) to Dalamud and install **Craft Pivot**.
2. Select a recipe in the standard or Cosmic crafting log. The panel opens automatically.
3. Try **Trial Synthesis** first. Follow the highlighted action or click **Use next step** to send it once.
4. To run the current synthesis automatically, click **Start Auto**. Auto is off by default.

> **To stop**, click **Stop Auto** or **Stop batch**, close the overlay or type `/craftpivot stop`. Collapsing the overlay keeps Auto running. Stopping cannot undo a request already sent to the game. Use only one action executor at a time.

## Commands

| Command | What it does |
| --- | --- |
| `/craftpivot` | Toggle settings or reopen the panel. |
| `/craftpivot log` | Copy this session’s most recent issue, or the latest batch or craft if no issue occurred. |
| `/craftpivot log current` | Copy the active or most recent batch or craft, even when an older issue exists. |
| `/craftpivot stop` | Stop Auto, preparation and future repeats. |
| `/craftpivot simulate 5000` | Simulate the selected recipe 5,000 times. |
| `/craftpivot simulate` | Show the simulator below Details for a selected recipe. |
| `/craftpivot simulate cancel` | Cancel a run and keep partial results. |
| `/craftpivot stats` | Open condition statistics. |
| `/craftpivot perf` | Open performance statistics. |
| `/craftpivot raphael` | Open the Raphael tab. |

## Troubleshooting a stopped craft

For a failed start or interrupted batch, run `/craftpivot log` even if synthesis never opened. The report retains the latest 96 batch events, including job changes, food and medicine, materia extraction, repairs and batch outcomes. A repair mismatch shows the expected and observed service and gear filter. Batch times start at the request. Synthesis times restart with each craft.

After a timeout, wait for the crafting window to settle, run `/craftpivot log`, and paste the text into a file to share. Check the recipe and UTC time in the first line. The timeout records the last step Craft Pivot saw at that moment. Later lines may show a different step. A true return from UseAction means the game accepted the request. Confirmation is recorded separately.

Logs include the last 192 events, with elapsed milliseconds, recipe and job, crafting state, solver choices, action requests, game responses, polling gaps and confirmations. The latest issue also retains up to 12 subsequent events and the final outcome if observed. Craft Pivot records its own requests and observed game states. It cannot attribute a later step to a particular manual input or another plugin.

Craft Pivot also writes batch and craft starts, action requests, outcomes, delays and errors to Dalamud and to `CraftLogs/CraftPivot.log` in its plugin configuration directory. The first step change after an issue is logged even if Auto stopped. The local log uses UTC timestamps and keeps up to five files of 5 MiB each, with `CraftPivot.1.log` as the newest archive.

Enable **Verbose crafting logs** in Settings for solver decisions, state changes, buffs, polling and confirmations. Dalamud may filter Debug entries. The dedicated file includes them whenever verbose logging is enabled. The clipboard reports work at either setting.

Reports stay local. The plugin overwrites `CraftLogs/last-batch.txt`, `CraftLogs/last-craft.txt` and `CraftLogs/last-issue.txt` in its Dalamud configuration directory. These files remain after unloading. Clipboard commands use the current session. No character names, chat history or account identifiers are collected.

## Start a craft or batch

Craft Pivot follows the normal or Cosmic crafting log. It opens on the right when space permits and switches to the left when there is more room there. During crafting, the compact panel follows the game’s synthesis window. The gear beside Close opens Settings. The Details button shares the action row with the manual or Auto controls. The game shows progress and quality, and Craft Pivot shows the next action. Expand **Details** for the forecast, condition odds, delineations and rotations. In **Settings**, the clock opens condition statistics and **Stats** opens session activity. Open **Details > Raphael rotation** for macro controls, steps and the last comparison. The section starts collapsed and loading a solution preserves your choice.

1. Select the recipe. **Start Crafting** fills unassigned quantities with NQ first and uses HQ only for the shortfall. Fully assigned rows keep your selections. Set the number of crafts with **-**, the quantity field, **+** or **Max**. The limit comes from the crafting log’s available attempts. The count resets when you change recipes or finish a batch.
2. Optionally enable **Use food and medicine** and choose both items from your inventory.
3. Enable **Start Auto with each craft** for automatic execution, or leave it off for manual play. This preference persists.
4. Click **Start Crafting** in the game log. Craft Pivot checks your buffs before synthesis and begins solving on step one.

**Job switching.** If the recipe needs another job, **Start Crafting** equips the first valid saved gearset for that job with its main tool available. Craft Pivot waits for the job change and rechecks the recipe before using supplies or starting synthesis. Browsing recipes leaves your gear alone. If the game disables Synthesize for the wrong job, use **Start Crafting** on the overlay.

**Synthesize button.** Craft Pivot replaces the standard Synthesize button while its controls are active in either crafting log. In the regular log, **QS** opens the game’s Quick Synthesis dialog. The batch controls sit between Trial Synthesis and Start Crafting. In the Cosmic Crafting Log, the quantity controls sit immediately left of Start Crafting. Trial Synthesis and QS are only available in the regular log. When the game disables Synthesize or the button cannot be identified, use **Start Crafting** on the overlay. Clear **Replace Synthesize with Start Crafting** in settings to keep the two buttons separate.

**Trial Synthesis.** Clicking the crafting log’s Trial Synthesis button switches to the required saved gearset before opening settings. This first click does not use items or begin a craft. Choose starting quality and the normal-condition option in the trial dialog. **Start Crafting** runs a trial using those settings, including repeats. Trial starts use the same Auto and supply preferences. Enabled food and medicine spend real items even during trials. After both buffs are active, Craft Pivot reopens the dialog and submits your saved trial settings automatically. No recipe ingredients are needed.

**Gear checks.** Open the gear beside **Start Auto with each craft** and look under **Before each craft**. Craft Pivot checks equipped gear after switching jobs and before using consumables on every start and repeat, including trials. Broken gear always blocks synthesis until repaired. Gear automation is off by default.

- **Repair gear** runs Repair All on equipped gear if any piece falls below **Minimum condition** (30% by default). Self-repair requires suitable dark matter and crafting job levels.
- **Use nearby NPC mender** spends gil for repairs. Craft Pivot looks for the nearest targetable mender within 60 yalms. If walking is needed, enable Mapping The Realm and vnavmesh. You stay at the mender after repair.
- **Extract materia** processes equipped pieces at 100% spiritbond. Unlock Materia Extraction and keep inventory space free.

Craft Pivot verifies condition and spiritbond changes before resuming the recipe. A failed check stops the batch and prints the reason in chat. Session and All time statistics include confirmed extractions and repair operations.

**Consumables.** Green means the selected effect is active. Red means it is inactive. Hover to check inventory. Craft Pivot remembers your selections and item quality across restarts. If **Use food and medicine** is enabled at batch start, Craft Pivot checks the selected buffs before each repeat. It reapplies only missing effects and waits for all selected buffs to be active before starting the next item. Missing stock stops the batch. An active HQ effect satisfies an NQ selection. Other buffs may be replaced. The plugin may close and reopen the log to leave crafting stance.

**Repeats.** Only confirmed successes advance the batch. If synthesis disappears before confirmation or the recipe disappears between repeats, Craft Pivot stops Auto and cancels the remaining crafts. Handing in, abandoning or changing a Cosmic mission cancels its batch, even when the same recipe is available again. The reason appears in chat. A changed recipe or unexpected HQ material mix, missing items, a failed or unconfirmed synthesis or a timeout stops the batch.

## Live advice and Auto

- Hover over the recommended action to see the current wait reason or the last Auto stop message.
- **Projected rotation** shows an estimate. Craft Pivot replans from the next live snapshot even if you choose a different action.
- **Use next step** requires a ready plan and idle Auto. It never queues the click for a later step. Wait for confirmation before clicking again.
- **Auto** waits for game availability, animation locks and fresh craft data. It stops on rejected or unconfirmed actions and ends with the synthesis.

### Quality and finishing

Set a personal quality target from 0% to 100%. If the target becomes unreachable, Craft Pivot still tries to finish. It checks immediate synthesis moves, then searches again with progress as the priority. Auto can switch to an available finish when an action stays unavailable.

**Progress only** automatically applies to ordinary recipes that cannot produce HQ items, such as housing furnishings. Collectables, Firmament crafts, Cosmic missions, expert recipes and recipes with mandatory quality keep quality planning by default. Turn on **Settings > Progress only** to force progress on every recipe. This bypasses quality rotations, including Raphael, in live advice, Auto, forecasts and simulations. Raphael remains available for comparisons. Your saved quality target returns when you turn the setting off.

**Warning** The game still enforces mandatory quality. Finishing below it fails the craft and stops the batch. Collectable rewards can also be reduced or lost.

**End craft if stalled** is on by default. When the solver returns no plan, Craft Pivot looks for a legal way to complete progress without spending duty charges or delineations. Auto executes it and manual mode shows the action for confirmation. Finishing below mandatory quality fails the craft and stops a batch. Clear the setting to leave stalled crafts for manual recovery. A solver error or temporary animation lock does not trigger this option.

When Byregot's Blessing would consume Inner Quiet before further touches, the solver also checks a finishing route that holds it. It keeps the stacks when that route projects at least as much capped quality without spending extra Stellar charges. An immediate cap can still take priority.

### Action timing

| Mode | Delay between Auto actions |
| --- | --- |
| **Fastest** (default) | Send as soon as the game allows. |
| **Custom interval** | Wait at least the configured interval, from 0 to 10,000 ms. |
| **Macro timing** | Wait two seconds for most buffs and three seconds for other actions. |

Game locks and confirmation always apply. Auto and **Use next step** check the expected buff and step before continuing. Material Miracle, Final Appraisal, Heart and Soul and Quick Innovation keep the current step. Specialist actions also require a confirmed delineation spend. If updates arrive separately, Craft Pivot allows one grace period for them to synchronise. It stops with a reason if confirmation is missing and never retries the same action automatically. Longer waits can reduce Material Miracle coverage. Single clicks are unaffected.

### Forecasted finish

Open **Details** during synthesis to simulate up to 100 continuations from your current step. Each sample takes the recommended action first, rolls for success and future conditions, and lets the solver adapt. The forecast includes current buffs, resources, remaining duty actions and available specialist abilities.

**Next action success** is the chance for the current move. **Completion chance** counts finishes meeting the recipe minimum. **Maximum quality chance** counts successful finishes reaching the full recipe cap. Both estimates use all samples shown, including failed attempts. Quality and remaining actions average successful finishes only. The count includes the next action and abilities that do not advance the step.

The last completed forecast stays visible until all 100 new samples are ready. Hover the sample count to see which step it came from. Condition odds and next-action success update as soon as they are known. Even 100 successes do not guarantee a finish. Changing steps or closing Details cancels the forecast. Auto continues independently.

## Simulate a recipe

Equip each crafting job briefly to save its stats. Craft Pivot records each job separately for the current character, including when you log in or reload the plugin. After gear, level or buff changes, it waits for stable readings before updating that job. The snapshot includes level, craftsmanship, control, maximum CP, tool bonus, Manipulation and specialist status.

Select a recipe, click **Simulate** beside the settings gear, enter 1 to 50,000 attempts and click **Run simulation**. Click **Simulate** again to hide the panel below **Details**. Hiding it keeps any simulation running. The simulator uses the recipe job's last snapshot even if another job is equipped. Check the displayed values and capture time. Food and medicine active at capture are already included. Re-equip the job to refresh older values.

**Balanced** automatically adjusts between one and three workers according to available processors and CPU load. Short batches and the dedicated Archaeological Extraction Resin calculation run sequentially. Concurrent simulations share that budget. Workers share matching calculations, and progress updates in small batches. Search depth stays the same.

Matching completed runs display **Cached** and retain their original seed. Hold **Shift** when clicking **Run simulation** to generate a fresh sample. The cache keeps up to eight completed samples in memory. Partial runs are excluded. IPC starts always request a fresh sample.

Each run keeps those stats fixed and uses the simulator’s **Starting quality** value (zero by default), available delineations and permitted duty charges. Starting quality is capped at the recipe’s HQ material limit and resets to zero when you select another recipe. The simulator checks a matching Raphael rotation when enabled. Live crafting uses current stats.

| Metric | How to read it |
| --- | --- |
| Success | Full progress and the mandatory quality minimum. |
| Target | Successful crafts reaching your configured target. |
| Maximum | Successful crafts reaching maximum quality. |

All rates use every attempt as the denominator. Averages include unfinished attempts. **Run details** shows resources, stats and failure counts. **Copy results** copies a summary. The next run replaces the in-memory results.

Simulation samples conditions and action outcomes in the background. Material Miracle coverage depends on the selected timing mode and is approximate. Simulation spends no items, sends no game actions and leaves condition learning and activity totals unchanged.

## Cosmic missions

Set per-craft limits for **Material Miracle** and **Stellar Steady Hand** under **Duty actions**. Sliders appear during an active Cosmic mission when the corresponding action is equipped and charged. Each defaults to one. Zero disables the action, including on the main recipe. Changing a limit stops Auto and refreshes the recommendation.

**Craft Pivot saves the last charge of each action for the main recipe.** With two charges and a limit of one, the precraft may use one. Retrying the precraft keeps the reserve. Auto and simulation follow the same rule.

Per-craft limits reset between syntheses. The mission's remaining charges still apply. Craft Pivot counts observed decreases, including manual uses. Reloading mid-craft loses the earlier count.

Outside the demanding expert setup, the solver tries lower Steady Hand budgets first. It saves charges when it can already meet the target. In the general solver, Miracle is a timed opportunity, recommended on a Normal step after the opener with at least five projected actions left, below target and outside a combo, Great Strides or Muscle Memory. Recheck after using it.

## Specialist actions

Enable **Use Crafter's Delineations** in `/craftpivot` to allow specialist advice and Auto spending. It defaults to off.

Each activation spends one delineation. With the appropriate soul crystal, inventory and game availability, the planner can consider Careful Observation up to three times, Heart and Soul once and Quick Innovation once per synthesis. A craft can spend up to five. It compares a paid option to the current projected finish and skips spending if the target is already forecast. Auto waits for inventory confirmation and any applicable buff. Specialist follow-ups are recalculated after activation.

## Preparing for game updates

The crafting log, simulations and live planner use the recipe table's own level ceiling for variable recipes. The action registry in Solver/Solver.cs keeps reference IDs, levels, potency upgrades, costs and timing together. New actions and effects still require implementation and verification.

In **Statistics > Conditions**, a new combination of known conditions starts with equal weights for allowed random outcomes. The confidence label describes sample size. It includes up to 100 related rolls, with thresholds at 100 and 500. Unknown condition bits block automatic starts, planning and simulations until the plugin supports their effects.

The [developer regression check](tests/Expansion/README.md) discovers expert profiles in the installed game data. It runs outside the game.

## Expert recipes

On expert recipes that exclude Pliant, such as Oizys Essentials, the solver skips speculative waits for discounted repairs. It can still Observe for active Manipulation, combos or finishing conditions. Learned regular steps and Careful Observation rerolls exclude impossible Pliant records. Material Miracle uses its separate condition distribution.

### How Craft Pivot selects a strategy

At level 98 and above, the demanding strategy applies when mandatory quality is at least 90% of the target and the recipe meets one of these profiles. Multipliers use your base progress and quality gains.

| Profile | Progress | Mandatory quality |
| --- | --- | --- |
| Standard demanding recipe | At least 20x | At least 66x |
| Up to 40 durability with no available, active or spent duty action | At least 19x | At least 54x |
| At least 60 durability with high quality requirements | Up to 6x | At least 80x |

Precrafts with only reserved charges qualify for the short durability profile. Craft Pivot checks for a complete finish before spending more turns on setup. On Good, Excellent, Pliant, Robust or Sturdy it can replace the remaining rotation with a shorter one that still meets mandatory quality.

For expert collectables with no mandatory quality, Craft Pivot uses the demanding planner at level 98 or higher when the selected quality target is at least 77 times base quality and progress is at least 23 times base progress. It checks both outcomes of risky actions for a way to finish. If quality falls short, it can still complete the craft.

When Pliant is absent, the planner can save Material Miracle until CP falls below 550. Stellar Steady Hand can switch from guaranteed Rapid Synthesis to touches if another Rapid would finish early. Near the end, Craft Pivot checks whether spending Inner Quiet or a delineation improves the chance of hitting the cap. This can take more steps. Your action delay and precraft reservations still apply.

Other recipes use the regular expert planner. The [Archaeological Extraction Resin preset](#archaeological-extraction-resin) keeps priority when applicable.

### How the planner handles risk

Centered can show a separate optional gamble with quality estimates for both outcomes. Demanding expert recipes can also use uncertain actions directly, including in Auto. The overlay shows their success chance.

The expert planner evaluates the likely response to the next condition, reserves progress resources and looks for buffed Byregot's Blessing finishes. It keeps a passing route when available. On demanding high-minimum recipes, the overlay labels the early progress reserve separately from a quality forecast. Only the next action is intended for use before replanning. The usual setup limit is four consecutive Observes. Selected demanding recipes can wait up to 10, 13 or 15 turns for a discounted repair when Pliant is possible and CP allows. A separate finishing combo can still use Observe. A missed personal target allows completion. A recipe's mandatory minimum still applies.

The setup opens with Reflect, uses Veneration for progress, and favors Tricks of the Trade while building Inner Quiet. During Innovation it can use Hasty Touch even at ten stacks. It can use surplus durability to build quality before committing to Byregot's Blessing. Misses still cost durability. The solver checks both outcomes of risky actions and confirms Final Appraisal separately to avoid premature completion.

Cosmic charges follow the configured limits. The planner can prepare Stellar Steady Hand with Veneration, use its guaranteed steps for Rapid Synthesis or touches, and activate Material Miracle on a Normal step while a large quality gap remains. Recommendations are recalculated after activation. After duty effects and charges are gone the planning search can compare alternatives using shared random trials. Specialist actions still require permission, stock and availability.

### Expanded expert search

This experimental setting defaults to off. It compares five strategies focused on progress, Inner Quiet, durability, conditions and specialist conservation.

It screens actions over 24 trials and keeps up to eight options for 128 trials each, increasing to 512 near the finish. Within 150 CP and one reliable synthesis of completion, it also searches a bounded set of finishing sequences and condition branches, including paid rerolls. It considers the chance of a useful Good, Pliant or durability-saving condition.

## Raphael

### Generate a rotation

Select any normal or Cosmic recipe with its crafting job equipped. Expand **Details > Raphael rotation** and click **Generate Raphael macro**, or enable **Generate Raphael on recipe change** in settings. Generation uses the local [Raphael CLI](https://github.com/KonaeAkira/raphael-rs) with current stats, maximum quality and ordinary actions. Craft Pivot looks for `raphael-cli.exe` beside its DLL and then in installed Provenance versions under XIVLauncher. Install the executable separately. Tested with CLI 0.2.2.

Open **Raphael** or `/craftpivot raphael` to set starting quality before generation (default zero), see the Normal forecast and copy English macro blocks of up to 15 lines. The overlay highlights the corresponding step of the fixed rotation.

### When Craft Pivot follows a macro

**Prefer guaranteed Raphael rotations** is enabled by default. When generating a normal recipe that reaches maximum quality on Normal but can miss on Poor, Craft Pivot also asks Raphael for an adversarial solution.

Each step checks the remaining rotation against the actual stats, CP, durability, condition and target. Auto, manual advice and **Use next step** use the Raphael actions only if every modeled branch finishes at or above the target. Otherwise Craft Pivot solves live.

When quality reaches the recipe maximum, Craft Pivot skips redundant quality actions and looks for a verified progress finish. It can also use Delicate Synthesis when one action fills both bars. Advice, Auto and simulation share this decision. The cached macro and Raphael comparison keep the original sequence.

No craft waits for generation. A late rotation can be used from the current step if the remainder passes the same check. Active Material Miracle, uncertain skills, unsupported condition sets or an inconclusive search keep the live solver in charge. Disable this option to compare without following the macro.

Craft Pivot keeps up to 256 validated rotations in the local plugin configuration directory. It checks the recipe, stats, unlocks, starting quality and reliability preference before reuse. When automatic generation is enabled, changes to these inputs trigger a new lookup. **Regenerate macro** bypasses the cache.

### Compare a finished craft

Start synthesis immediately. Raphael runs in the background while Craft Pivot solves and uses live actions. A comparison can arrive after the craft finishes.

Under **Details > Raphael rotation**, **Last comparison** shows step counts, quality scores and the difference beneath the rotation. Choose **Dismiss** to clear the current result or **Never show** to hide future summaries. Clear **Never show Raphael results** in settings to restore them. Open **Raphael** for the full comparison.

The comparison replays the fixed actions with actual initial quality, resources and the last condition seen at each step from step one. Rerolls and timed effects may have produced different conditions in a real macro run. Missing steps assume Normal or a forced transition and are labelled. A craft closed without a terminal snapshot remains unconfirmed.

The comparison is kept in memory for the matching recipe until replaced.

## Overlay and appearance

Use the gear for settings. Expand **Details** to access the clock for conditions and **Stats** for activity. Right-click the title bar to collapse or restore the overlay. Collapsing keeps Auto running. Closing the overlay stops Auto and hides it for the current craft. Use `/craftpivot` to reopen.

In **Appearance**, choose Dalamud blue, Iris, Ember or Sea glass. Preview your changes using the quality slider. Name custom themes, reset individual colours, and exchange themes with CC Daily Goal and Workshoppa using the clipboard. Save commits the palette and library. Cancel or close discards pending edits. The progress tracks move from red through gold to green near the target and turn pink on completion.

## Activity and performance

Open **Details > Stats** or `/craftpivot perf`. Session and All time show active manual and Auto duration, confirmed outcomes, maximum and average quality, steps, confirmed food and medicine use, Stellar actions, delineations and solver cost. Select one recipe or all recipes.

Performance compares up to the latest ten full successful crafts with the previous ten in a rolling 20-craft session sample. Use **Copy report** to copy the selected view.

Ctrl+click **Reset session** clears the current session and trends for all recipes. Lifetime totals and condition learning are retained.

Counts start with v0.4.0. Craft Pivot tracks standard synthesis windows that it can read. A closed window without a visible terminal state counts as unconfirmed. Trial results are separate.

Active time includes observed trial time, ignores gaps over two seconds between samples and stops counting after 30 seconds without an action or resource change. Solver costs cover completed planning jobs observed before the next snapshot. Results are local to the installation and include all characters. Background checkpoints merge new activity into `activity-totals.json` approximately every 30 seconds and flush on unload.

## Condition statistics

Open `/craftpivot stats` or click the clock in **Settings**. Follow the active craft or select a saved recipe, source and previous condition. Pool recipes to see a whole condition set. Starting odds, observed percentages, sample counts and adjusted odds are shown separately. Fixed transitions such as Excellent to Poor are excluded from the random roll totals. A dash means no samples yet.

Craft Pivot stores counts locally for regular steps, Material Miracle activation, Miracle steps and specialist rerolls inside and outside Miracle. The first step, skipped steps and ambiguous buff boundaries are excluded. Results are sampled from stable game snapshots, so very fast changes can be missed. Counts are saved at craft end, every 25 observations and on plugin unload.

Learning starts enabled. The prior has the weight of 100 observations. Other recipes with the same condition set, expert status and level band contribute up to 100 more. Personal recipe observations eventually dominate. Rerolls start with the adjusted step estimates, then build their own history. Turning off learning keeps collecting observations and reverts planning to the starting estimates. The solver compares acting now with Observe on eligible finishing routes and uses adjusted next-step odds in the resin endgame. Later steps remain estimates.

Normal recipe estimates use 25% Good from level 63 onward, 20% below it, and 4% Excellent. Miracle starts with equal weights for six outcomes. Expert priors use the [community measurements in Artisan](https://github.com/PunishXIV/Artisan/blob/516afcbaa5dd7434f029cf68791183c49da6e1aa/Artisan/CraftingLogic/State.cs#L61-L88). Unknown expert sets start with equal weights for eligible random conditions. These are estimates.

## Archaeological Extraction Resin

Use Carpenter 100 with the perfected Cosmic tool, 5,933 craftsmanship, 5,470 control and 649 CP before food. Apply HQ All i Pebre and HQ Cunning Craftsman's Tisane for 5,933 / 5,585 / 776. Set 100% quality and one Miracle. The specialized planner matches recipe 37987, base progress 315 and base quality 305 with enhanced Good. Unsupported states and setups use the general solver.

The opener aims for 7,182 / 7,200 progress, leaving a free Basic Synthesis finish. It takes spare Tricks of the Trade opportunities, activates Miracle around step 8 and compares projected quality under normal conditions with an estimate of condition opportunities. The preview pauses for Miracle. Unknown conditions in the preview are estimates.

## Model and limitations

Craft Pivot uses a bounded beam search and cannot guarantee an optimal rotation. It explores individual actions up to 55 steps ahead. It compares projected finishes by capped quality, charges saved, action count and remaining resources. It also checks the previous rotation against the new state. Good Omen, Robust and Excellent have explicit follow-ups. Other unknown conditions default to Normal. For example, with 10 Inner Quiet and Great Strides, Good can make an immediate Byregot's Blessing stronger than adding Innovation and losing Good.

The simulator covers common leveling and endgame actions. It tracks active Final Appraisal and can recommend it before a risky expert action that could finish too early. Enhanced Good is detected from the 1.75 multiplier in the English main-hand item description. A missing or changed description defaults to ordinary Good. Recipe scaling, action highlights, status timing and duty charges depend on the live game client. Verification so far has been offline.

## Development

Use .NET 10 and the Dalamud API 15 reference assemblies. Set `DALAMUD_HOME` to their directory if needed.

```sh
dotnet build -c Release
dotnet run --project tests -c Release
dotnet run --project tests/IpcSmoke -c Release
```

- [IPC v1 reference and C# example](IPC.md)
- [Offline benchmarks and reproduction commands](BENCHMARKS.md)

Technical references include [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs), [XIVAPI](https://v2.xivapi.com/), [Artisan](https://github.com/PunishXIV/Artisan) and the [expert crafting guide](https://www.icy-veins.com/ffxiv/expert-crafting).
