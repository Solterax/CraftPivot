# Craft Pivot

A live crafting advisor for Dalamud API 15. Install Craft Pivot from [Solterax's repository](https://raw.githubusercontent.com/Solterax/DalamudPlugins/main/pluginmaster.json). Type `/craftpivot` to open settings. The panel appears during synthesis by default. Try Trial Synthesis first. You press the actions yourself.

## How to use it

- Set a quality target from 0 to 100 percent. The solver respects the recipe's required quality as a minimum target. A below-target warning means the forecast can fall short and the craft may fail.
- Read the highlighted next action. Expand Projected rotation to see the rest of the estimate. The next live snapshot supersedes the estimate even when you use a different action.
- Set separate per-craft recommendation limits for Material Miracle and Stellar Steady Hand. Each defaults to one. Zero disables recommendations. Available uses are capped by current charges. Spending is counted from observed charge decreases, including manual uses. Reloading mid-craft loses the earlier count. Limits reset each craft even when the mission shares charges across crafts.
- The solver tries lower Steady Hand budgets first. It saves charges when it can already meet the target. Miracle is a timed opportunity, recommended on a Normal step after the opener with at least five projected actions left, below target and outside a combo, Great Strides or Muscle Memory. Recheck after using it.
- Centered can show a separate optional gamble with quality estimates for both outcomes. The main plan only uses uncertain actions under Stellar Steady Hand.

## Model and limitations

This is an independent bounded beam search, not an optimality guarantee. It explores individual actions up to 55 steps ahead. It compares projected finishes by capped quality, charges saved, action count and remaining resources. It also checks the previous rotation against the new state. Good Omen, Robust and Excellent have explicit follow-ups. Other unknown conditions default to Normal. For example, with 10 Inner Quiet and Great Strides, Good can make an immediate Byregot's Blessing stronger than adding Innovation and losing Good.

The simulator covers common leveling and endgame actions. It reads active Heart and Soul and Final Appraisal but does not plan their activation or specialist consumables. Enhanced Good is estimated from tool level and rarity. Recipe scaling, action highlights, status timing and duty charges depend on the live game client. Experimental release tested offline only. No action execution or macro queue.

## Development

Use .NET 10 and Dalamud API 15 reference assemblies. Set DALAMUD_HOME to their directory if needed. Run `dotnet build -c Release` and `dotnet run --project tests -c Release`. Tests exercise the standalone simulator and search without launching the game.

Technical references include [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs), [XIVAPI](https://v2.xivapi.com/), [Artisan](https://github.com/PunishXIV/Artisan) and the [expert crafting guide](https://www.icy-veins.com/ffxiv/expert-crafting).
