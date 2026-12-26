# Craft Pivot

[Dalamud IPC v1 reference and C# example](IPC.md)

A live crafting advisor for Dalamud API 15. Install Craft Pivot from [Solterax's repository](https://raw.githubusercontent.com/Solterax/DalamudPlugins/main/pluginmaster.json). Type `/craftpivot` to open settings. The panel opens when you select a recipe in the standard or Cosmic crafting log. It shows recipe details before synthesis and stays open for live advice during the craft. The gear lets you turn automatic display off. Try Trial Synthesis first. Use manual advice or click **Start Auto**. Auto defaults to off and ends with the synthesis. Use **Stop Auto** or `/craftpivot stop` to cancel. Auto waits for action availability, animation locks and a fresh snapshot. It stops on rejection or unconfirmed actions. Only **Start Crafting** can begin a batch or use your selected consumables.

## Simulate a recipe

Equip the recipe's crafting job, select it in the normal or Cosmic crafting log and press **Simulate** beside **Craft X times**. Choose 1 to 50,000 attempts and click **Run simulation**. You can also use `/craftpivot simulate 5000`. Use `/craftpivot simulate` to see the last run or `/craftpivot simulate cancel` to stop and retain partial results.

Each attempt starts with your current stats, active buffs, the starting quality set in the Raphael tab (zero by default), the same available delineations and the same permitted duty charges. Activate food and medicine first if you want their effects included. A matching Raphael rotation is checked if available and enabled. The solver samples condition estimates and action outcomes on a background worker. Material Miracle coverage is approximate and depends on your timing setting. Simulation never sends actions, spends items, teaches the condition model or changes real crafting totals.

Success requires full progress and the recipe's mandatory quality. Target and maximum quality rates count successful crafts only, divided by all attempts. Averages include unfinished attempts. Use **Run details** for resources, stats and failure counts, or **Copy results** for a text summary. The in-memory summary is replaced on the next run.

## Starting a craft or batch

1. Select the recipe and assign the materials in the normal or Cosmic crafting log. Set **Craft X times** to the number of syntheses, from 1 to 999. The count resets to one when the batch ends.
2. Optionally enable **Use food and medicine** and choose both from the crafting consumables in your bags. Selections and item quality persist across crafts and restarts. A matching active HQ effect also satisfies an NQ selection. Other buffs may be replaced. The plugin checks stock before using either item, waits for both matching effects and checks them again before each repeat. It may close and reopen the log to leave crafting stance.
3. Click **Start Crafting**. Live solving begins on step one. Enable **Start Auto with each craft** to have Craft Pivot execute suggestions in this and subsequent batches. Leave it off to use actions yourself. Raphael runs independently.
4. Only a confirmed successful synthesis advances the batch. A changed recipe or HQ material mix, missing items, failed or unconfirmed synthesis, or timeout stops the sequence. Use **Stop batch**, **Stop Auto**, close the overlay or type /craftpivot stop to cancel future actions. This cannot undo an item or synthesis already sent to the game.

## How to use it

- Set a quality target from 0 to 100 percent. Craft Pivot keeps improving quality while it has a finishing route. If it cannot reach your target, it still finishes. When the main search loses a route, it checks immediate synthesis moves, then searches again prioritising progress. Auto can switch to a game-ready finish if an action remains unavailable. Use next step only attempts the displayed move. A mandatory recipe minimum still applies. If no reliable finish is available, the plugin does not force a failed synthesis.
- When Auto is off, **Use next step** attempts the displayed action once. It requires an active synthesis and a ready plan. It never queues the click for a later step. Wait for confirmation before using it again.
- The **Next step** line shows the solver stage, action confirmation, animation lock, configured delay or other blocker. A timeout keeps the last reason visible. Hover over a shortened message for the full text.
- Read the highlighted next action. Expand Projected rotation to see the rest of the estimate. The next live snapshot supersedes the estimate even when you use a different action.
- Set per-craft limits for Material Miracle and Stellar Steady Hand on the main panel under **Duty actions**. Changing a limit stops Auto and requests fresh advice. Each slider is shown only during an active Cosmic mission with the corresponding duty action equipped and charged. Each defaults to one. Zero disables recommendations. Available uses are capped by current charges. Spending is counted from observed charge decreases, including manual uses. Reloading mid-craft loses the earlier count. Limits reset each craft even when the mission shares charges across crafts.
- On Cosmic precrafts, the last charge of each duty action is saved automatically for the main recipe. With two charges and a limit of one, the precraft may use one. Retrying a precraft keeps the reserve. Set the limit to at least one to allow use on the main recipe. The simulator and Auto use the same limits.
- Outside the demanding expert setup, the solver tries lower Steady Hand budgets first. It saves charges when it can already meet the target. In the general solver, Miracle is a timed opportunity, recommended on a Normal step after the opener with at least five projected actions left, below target and outside a combo, Great Strides or Muscle Memory. Recheck after using it.
- Centered can show a separate optional gamble with quality estimates for both outcomes. Demanding expert recipes can also use uncertain actions directly, including in Auto. The overlay shows their success chance.

## Raphael and Auto timing

Select any normal or Cosmic recipe with its crafting job equipped. Click **Generate Raphael macro**, or enable **Generate Raphael on recipe change** in settings. Generation uses the local [Raphael CLI](https://github.com/KonaeAkira/raphael-rs) with current stats, maximum quality and ordinary actions. Craft Pivot looks for `raphael-cli.exe` beside its DLL and then in installed Provenance versions under XIVLauncher. The executable is separate. Tested with CLI 0.2.2.

Open **Raphael** or `/craftpivot raphael` to set starting quality before generation (default zero), see the Normal forecast and copy English macro blocks of up to 15 lines. The overlay highlights the corresponding step of the fixed rotation. **Prefer guaranteed Raphael rotations** is enabled by default. When generating a normal recipe that reaches maximum quality on Normal but can miss on Poor, Craft Pivot also asks Raphael for an adversarial solution. Each step checks the remaining rotation against the actual stats, CP, durability, condition and target. Auto, manual advice and **Use next step** use the Raphael actions only if every modeled branch finishes at or above the target. Otherwise Craft Pivot solves live. No craft waits for generation. A late rotation can be used from the current step if the remainder passes the same check. Active Material Miracle, uncertain skills, unsupported condition sets or an inconclusive search keep the live solver in charge. Disable this option to compare without following the macro. Craft Pivot keeps up to 256 validated rotations in the local plugin configuration directory. It checks the recipe, stats, unlocks, starting quality and reliability preference before reuse. When automatic generation is enabled, changes to these inputs trigger a new lookup. **Regenerate macro** bypasses the cache.

Start synthesis immediately. Raphael runs in the background while Craft Pivot solves and uses live actions. A comparison can arrive after the craft finishes. A compact result window shows each step count alongside its quality score and the quality difference. It stays open across crafts and updates in place. Close it with X to dismiss the current result. Tick **Never show** to hide it across restarts. Clear **Never show Raphael results** in settings to restore it. Open **Raphael** for the full comparison. The comparison replays the fixed actions with actual initial quality, resources and the last condition seen at each step from step one. Rerolls and timed effects may have produced different conditions in a real macro run. Missing steps assume Normal or a forced transition and are labelled. A craft closed without a terminal snapshot remains unconfirmed. The comparison is kept in memory for the matching recipe until replaced.

Auto timing defaults to **Fastest**. **Custom interval** sets a minimum of 0 to 10,000 ms between sends. **Macro timing** follows Raphael waits of two seconds for most buffs and three seconds otherwise. Game locks and confirmation always apply. Extra time may reduce Material Miracle coverage. Single clicks are unaffected.

When Byregot's Blessing would consume Inner Quiet before further touches, the solver also checks a finishing route that holds it. It keeps the stacks when that route projects at least as much capped quality without spending extra Stellar charges. An immediate cap can still take priority.

Run `dotnet run -c Release --project tests -- codex 1000` with the CLI installed to compare Courtly Lover's Codex on matched rolls from zero quality. The level 100 Alchemist uses 5,933 craftsmanship, 5,585 control, 776 CP and enhanced Good. The model uses 25% Good and 4% Excellent from Normal and no specialist actions. The seeded rolls extend to the longer rotation.

## Overlay and appearance

Use the gear for settings, the clock for conditions and **Stats** for activity. Right-click the title bar to collapse or restore the overlay. Collapsing keeps Auto running. Closing the overlay stops Auto and hides it for the current craft. Use `/craftpivot` to reopen.

In **Appearance**, choose Dalamud blue, Iris, Ember or Sea glass. Preview your changes using the quality slider. Name custom themes, reset individual colours, and exchange themes with CC Daily Goal and Workshoppa using the clipboard. Save commits the palette and library. Cancel or close discards pending edits. The progress tracks move from red through gold to green near the target and turn pink on completion.

## Activity and performance

Open **Stats** or `/craftpivot perf`. Session and All time show active manual and Auto duration, confirmed outcomes, maximum and average quality, steps, confirmed food and medicine use, Stellar actions, delineations and solver cost. Select one recipe or all recipes. Performance compares up to the latest ten full successful crafts with the previous ten in a rolling 20-craft session sample. Use **Copy report** to copy the selected view. Ctrl+click **Reset session** clears the current session and trends for all recipes. Lifetime totals and condition learning are retained.

Counts start with v0.4.0. Craft Pivot tracks standard synthesis windows that it can read. A closed window without a visible terminal state counts as unconfirmed. Trial results are separate. Active time includes observed trial time, ignores gaps over two seconds between samples and stops counting after 30 seconds without an action or resource change. Solver costs cover completed planning jobs observed before the next snapshot. Results are local to the installation and include all characters. Background checkpoints merge new activity into `activity-totals.json` approximately every 30 seconds and flush on unload.

## Condition statistics

Open `/craftpivot stats` or click **Condition statistics**. Follow the active craft or select a saved recipe, source and previous condition. Pool recipes to see a whole condition set. Starting odds, observed percentages, sample counts and adjusted odds are shown separately. Fixed transitions such as Excellent to Poor are excluded from the random roll totals. A dash means no samples yet.

Craft Pivot stores counts locally for regular steps, Material Miracle activation, Miracle steps and specialist rerolls inside and outside Miracle. The first step, skipped steps and ambiguous buff boundaries are excluded. Results are sampled from stable game snapshots, so very fast changes can be missed. Counts are saved at craft end, every 25 observations and on plugin unload.

Learning starts enabled. The prior has the weight of 100 observations. Other recipes with the same condition set, expert status and level band contribute up to 100 more. Personal recipe observations eventually dominate. Rerolls start with the adjusted step estimates, then build their own history. Turning off learning keeps collecting observations and reverts planning to the starting estimates. The solver compares acting now with Observe on eligible finishing routes and uses adjusted next-step odds in the resin endgame. Later steps remain estimates.

Normal recipe estimates use 25% Good from level 63 onward, 20% below it, and 4% Excellent. Miracle starts with equal weights for six outcomes. Expert priors use the [community measurements in Artisan](https://github.com/PunishXIV/Artisan/blob/516afcbaa5dd7434f029cf68791183c49da6e1aa/Artisan/CraftingLogic/State.cs#L61-L88). Unknown expert sets start with equal weights for eligible random conditions. These are estimates.

## Specialist actions

Enable **Use Crafter's Delineations** in `/craftpivot` to allow specialist advice and Auto spending. It defaults to off. Each activation spends one delineation. With the appropriate soul crystal, inventory and game availability, the planner can consider Careful Observation up to three times, Heart and Soul once and Quick Innovation once per synthesis. A craft can spend up to five. It compares a paid option to the current projected finish and skips spending if the target is already forecast. Auto waits for inventory confirmation and any applicable buff. Specialist follow-ups are recalculated after activation.

## Expert recipes

On expert recipes that exclude Pliant, such as Oizys Essentials, the solver skips speculative waits for discounted repairs. It can still Observe for active Manipulation, combos or finishing conditions. Learned regular steps and Careful Observation rerolls exclude impossible Pliant records. Material Miracle uses its separate condition distribution.

Demanding expert recipes at level 98 and above normally need at least 66 times base quality, 90% of the target and 20 times base progress to activate the setup. At 35 durability or less, the quality threshold falls to 60 times base quality if no duty action is usable or has been spent. This includes a precraft with only reserved charges. The planner uses Primed Manipulation, favors Rapid Synthesis on Centered and can turn Observe into a discounted Advanced Touch.

The expert planner evaluates the likely response to the next condition, reserves progress resources and looks for buffed Byregot's Blessing finishes. It keeps a passing route when available. On demanding high-minimum recipes, the overlay labels the early progress reserve separately from a quality forecast. Only the next action is intended for use before replanning. The setup policy stops adding speculative Observes after four in a row. A separate finishing combo can still use Observe. A missed personal target allows completion. A recipe's mandatory minimum still applies.

Craft Pivot selects the demanding expert strategy using your effective progress and quality gains. It applies at level 98 or above when required progress is at least 20 base progress gains and mandatory quality is at least 70 base quality gains and 90% of the target. It works across jobs and CP values with or without specialist actions. Lower requirements and optional quality goals retain the regular expert planner. The dedicated Archaeological Extraction Resin preset keeps its existing priority.

The setup opens with Reflect, uses Veneration for progress, and favors Tricks of the Trade while building Inner Quiet. During Innovation it can use Hasty Touch even at ten stacks. It can use surplus durability to build quality before committing to Byregot's Blessing. Misses still cost durability. The solver checks both outcomes of risky actions and confirms Final Appraisal separately to avoid premature completion.

Cosmic charges follow the configured limits. The planner can prepare Stellar Steady Hand with Veneration, use its guaranteed steps for Rapid Synthesis or touches, and activate Material Miracle on a Normal step while a large quality gap remains. Recommendations are recalculated after activation. After duty effects and charges are gone the planning search can compare alternatives using shared random trials. Specialist actions still require permission, stock and availability.

**Expanded expert search (experimental)** is available in Settings and defaults to off. It compares five strategies focused on progress, Inner Quiet, durability, conditions and specialist conservation. It screens actions over 24 trials and keeps up to eight options for 128 trials each, increasing to 512 near the finish. Within 150 CP and one reliable synthesis of completion, it also searches a bounded set of finishing sequences and condition branches, including paid rerolls. It considers the chance of a useful Good, Pliant or durability-saving condition.

**Crumbling Aqueduct Resin benchmark.** The following results use default search, specialist actions and a 31,520 planning target. In-game non-HQ recipes can use the mandatory threshold of 31,500 as their target.

In 5,000 offline specialist simulations, 4,822 reached the minimum (96.44%) and 4,806 reached maximum quality (96.12%). The solver averaged 71.12 steps and 0.36 delineations per attempt. To reproduce the first batch, run `dotnet run -c Release --project tests -- expert 1000 28670000 classic 6 batch1.csv`. The remaining four batches start at 28671000, 28672000, 28673000 and 28674000. Use a separate output file for each batch.

The simulation starts at zero quality with 5,953 craftsmanship, 5,605 control, 791 CP and enhanced Good. The specialist benchmark allows up to five delineations per craft and no duty actions. It samples a fixed distribution derived from the expert prior and 51 observed transitions from two trial crafts. The solver receives the same distribution. This measures performance under that model only. Live rates may differ. The benchmark checks the cached Raphael macro before each decision.

Run `dotnet run -c Release --project tests -- expert 900 640000 specialist 6 results.csv` for expanded search on seeds 640000 through 640899. Replace `specialist` with `classic` for the default or `new` for expanded search without specialist actions. `dotnet run -c Release --project tests -- tune` compares three threshold profiles and validates the best challenger on independent seeds. It uses 200 attempts and prints its recommendation without changing live settings. For a comparison with the original pre-expert solver, use `expert 1000 100000 both 6 results.csv`. The benchmark limits each run to 2,000 total attempts.

## Archaeological Extraction Resin

Use Carpenter 100 with the perfected Cosmic tool, 5,933 craftsmanship, 5,470 control and 649 CP before food. Apply HQ All i Pebre and HQ Cunning Craftsman's Tisane for 5,933 / 5,585 / 776. Set 100% quality and one Miracle. The specialized planner matches recipe 37987, base progress 315 and base quality 305 with enhanced Good. Unsupported states and setups use the general solver.

The opener aims for 7,182 / 7,200 progress, leaving a free Basic Synthesis finish. It takes spare Tricks of the Trade opportunities, activates Miracle around step 8 and compares projected quality under normal conditions with an estimate of condition opportunities. The preview pauses for Miracle. Unknown conditions in the preview are estimates.

### Version 0.2.0 offline experiment

Across 5,000 matched seeds, the corrected general solver capped quality 87.46% of the time. The specialized strategy capped 97.64% at three seconds per action and 98.50% with estimated animation lengths. In 10,000 fresh simulations with estimated animations, all crafts finished and 9,813 capped quality. These figures are specific to the setup and model. Live results can differ.

Run the fixed-odds benchmark without the live learning and specialist layers with `dotnet run -c Release --project tests -- 10000 800000 0`. Arguments are count, initial seed and number of Miracle steps. Zero models 45 seconds with 1.25 seconds for buffs and 2.5 seconds for other actions. The model samples six equally likely Miracle conditions, then 25% Good and 4% Excellent from Normal. It does not include latency, frame timing or solver overhead. The model uses a single Miracle per craft and no specialist actions.

## Model and limitations

This is an independent bounded beam search, not an optimality guarantee. It explores individual actions up to 55 steps ahead. It compares projected finishes by capped quality, charges saved, action count and remaining resources. It also checks the previous rotation against the new state. Good Omen, Robust and Excellent have explicit follow-ups. Other unknown conditions default to Normal. For example, with 10 Inner Quiet and Great Strides, Good can make an immediate Byregot's Blessing stronger than adding Innovation and losing Good.

The simulator covers common leveling and endgame actions. It reads active Final Appraisal but does not plan its activation. Enhanced Good is estimated from tool level and rarity. Recipe scaling, action highlights, status timing and duty charges depend on the live game client. Experimental release tested offline only. Auto can finish below your requested target. It checks recipe requirements separately. Do not run another action executor at the same time.

## Development

Use .NET 10 and Dalamud API 15 reference assemblies. Set DALAMUD_HOME to their directory if needed. Run `dotnet build -c Release` and `dotnet run --project tests -c Release`. Tests exercise the standalone simulator and search without launching the game.

Technical references include [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs), [XIVAPI](https://v2.xivapi.com/), [Artisan](https://github.com/PunishXIV/Artisan) and the [expert crafting guide](https://www.icy-veins.com/ffxiv/expert-crafting).
