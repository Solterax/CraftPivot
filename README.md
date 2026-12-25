# Craft Pivot

A live crafting advisor for Dalamud API 15. Install Craft Pivot from [Solterax's repository](https://raw.githubusercontent.com/Solterax/DalamudPlugins/main/pluginmaster.json). Type `/craftpivot` to open settings. The panel appears during synthesis by default. Try Trial Synthesis first. Use manual advice or click **Start Auto for this craft**. Auto defaults to off and ends with the synthesis. Use **Stop Auto** or `/craftpivot stop` to cancel. Auto waits for action availability, animation locks and a fresh snapshot. It stops on rejection or unconfirmed actions. It never starts another craft or consumes food or medicine.

## How to use it

- Set a quality target from 0 to 100 percent. The solver respects the recipe's required quality as a minimum target. A below-target warning means the forecast can fall short and the craft may fail.
- Read the highlighted next action. Expand Projected rotation to see the rest of the estimate. The next live snapshot supersedes the estimate even when you use a different action.
- Set separate per-craft recommendation limits for Material Miracle and Stellar Steady Hand. Each defaults to one. Zero disables recommendations. Available uses are capped by current charges. Spending is counted from observed charge decreases, including manual uses. Reloading mid-craft loses the earlier count. Limits reset each craft even when the mission shares charges across crafts.
- The solver tries lower Steady Hand budgets first. It saves charges when it can already meet the target. In the general solver, Miracle is a timed opportunity, recommended on a Normal step after the opener with at least five projected actions left, below target and outside a combo, Great Strides or Muscle Memory. Recheck after using it.
- Centered can show a separate optional gamble with quality estimates for both outcomes. The main plan only uses uncertain actions under Stellar Steady Hand.

## Archaeological Extraction Resin

Use Carpenter 100 with the perfected Cosmic tool, 5,933 craftsmanship, 5,470 control and 649 CP before food. Apply HQ All i Pebre and HQ Cunning Craftsman's Tisane for 5,933 / 5,585 / 776. Set 100% quality and one Miracle. The specialized planner matches recipe 37987, base progress 315 and base quality 305 with enhanced Good. Unsupported states and setups use the general solver.

The opener aims for 7,182 / 7,200 progress, leaving a free Basic Synthesis finish. It takes spare Tricks of the Trade opportunities, activates Miracle around step 8 and compares projected quality under normal conditions with an estimate of condition opportunities. The preview pauses for Miracle. Unknown conditions in the preview are estimates.

### Offline experiment

Across 5,000 matched seeds, the corrected general solver capped quality 87.46% of the time. The specialized strategy capped 97.64% at three seconds per action and 98.50% with estimated animation lengths. In 10,000 fresh simulations with estimated animations, all crafts finished and 9,813 capped quality. These figures are specific to the setup and model. Live results can differ.

Reproduce the fresh simulation with `dotnet run -c Release --project tests -- 10000 800000 0`. Arguments are count, initial seed and number of Miracle steps. Zero models 45 seconds with 1.25 seconds for buffs and 2.5 seconds for other actions. The model samples six equally likely Miracle conditions, then 25% Good and 4% Excellent from Normal. It does not include latency, frame timing or solver overhead. The model uses a single Miracle per craft and no specialist actions.

## Model and limitations

This is an independent bounded beam search, not an optimality guarantee. It explores individual actions up to 55 steps ahead. It compares projected finishes by capped quality, charges saved, action count and remaining resources. It also checks the previous rotation against the new state. Good Omen, Robust and Excellent have explicit follow-ups. Other unknown conditions default to Normal. For example, with 10 Inner Quiet and Great Strides, Good can make an immediate Byregot's Blessing stronger than adding Innovation and losing Good.

The simulator covers common leveling and endgame actions. It reads active Heart and Soul and Final Appraisal but does not plan their activation or specialist consumables. Enhanced Good is estimated from tool level and rarity. Recipe scaling, action highlights, status timing and duty charges depend on the live game client. Experimental release tested offline only. Auto can finish below your requested target. It checks recipe requirements separately. Do not run another action executor at the same time.

## Development

Use .NET 10 and Dalamud API 15 reference assemblies. Set DALAMUD_HOME to their directory if needed. Run `dotnet build -c Release` and `dotnet run --project tests -c Release`. Tests exercise the standalone simulator and search without launching the game.

Technical references include [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs), [XIVAPI](https://v2.xivapi.com/), [Artisan](https://github.com/PunishXIV/Artisan) and the [expert crafting guide](https://www.icy-veins.com/ffxiv/expert-crafting).

