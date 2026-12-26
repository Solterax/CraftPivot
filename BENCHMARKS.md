# Craft Pivot benchmarks

[Back to Craft Pivot](README.md) · [Build and test](README.md#development)

Run these commands from the repository root. Results depend on the specified stats, condition model and seeds.
Live performance may differ.

## Crumbling Aqueduct Resin

These results use default search, specialist actions and a 31,520 planning target. In-game non-HQ recipes can use the mandatory threshold of 31,500 as their target.

The v0.19.0 baseline and v0.19.1 both reached the minimum in 4,834 of 5,000 specialist simulations (96.68%) and maximum quality in 4,787 (95.74%). They averaged 63.92 steps and 0.26 delineations per attempt.

Run `dotnet run -c Release --project tests -- simulation` for the frozen 5,000-craft comparison. To test cached condition probabilities against fresh calculations, run `dotnet run -c Release --project tests -- odds "path/to/CraftPivot.json"`. This reads the History section, adds synthetic observations in memory and times two expert probability tables per step. It leaves the configuration file unchanged.

### Reproduce the first batch

```sh
dotnet run -c Release --project tests -- expert 1000 28670000 classic 6 batch1.csv
```

The remaining four batches start at 28671000, 28672000, 28673000 and 28674000. Use a separate output file for each batch.

The simulation starts at zero quality with 5,953 craftsmanship, 5,605 control, 791 CP and enhanced Good.

The specialist benchmark allows up to five delineations per craft and no duty actions. It samples a fixed distribution derived from the expert prior and 51 observed transitions from two trial crafts. The solver receives the same distribution. This measures performance under that model only. Live rates may differ. The benchmark checks the cached Raphael macro before each decision.

### Compare search modes

Run expanded search on seeds 640000 through 640899.

```sh
dotnet run -c Release --project tests -- expert 900 640000 specialist 6 results.csv
```

Replace `specialist` with `classic` for the default or `new` for expanded search without specialist actions.

`dotnet run -c Release --project tests -- tune` compares three threshold profiles and validates the best challenger on independent seeds. It uses 200 attempts and prints its recommendation without changing live settings.

For a comparison with the original pre-expert solver, use `expert 1000 100000 both 6 results.csv`. The benchmark limits each run to 2,000 total attempts.

## Courtly Lover's Codex

Install the [Raphael CLI](https://github.com/KonaeAkira/raphael-rs) to compare Courtly Lover's Codex on matched rolls from zero quality.

```sh
dotnet run -c Release --project tests -- codex 1000
```

The level 100 Alchemist uses 5,933 craftsmanship, 5,585 control, 776 CP and enhanced Good. The model uses 25% Good and 4% Excellent from Normal and no specialist actions. The seeded rolls extend to the longer rotation.

## Archaeological Extraction Resin

### Historical results from v0.2.0

Across 5,000 matched seeds, the corrected general solver capped quality 87.46% of the time. The specialized strategy capped 97.64% at three seconds per action and 98.50% with estimated animation lengths. In 10,000 fresh simulations with estimated animations, all crafts finished and 9,813 capped quality. These figures are specific to the setup and model. Live results can differ.

Run the fixed-odds benchmark without live learning or specialist actions.

```sh
dotnet run -c Release --project tests -- 10000 800000 0
```

Arguments are count, initial seed and number of Miracle steps. Zero models 45 seconds with 1.25 seconds for buffs and 2.5 seconds for other actions. The model samples six equally likely Miracle conditions, then 25% Good and 4% Excellent from Normal. It does not include latency, frame timing or solver overhead. The model uses a single Miracle per craft and no specialist actions.
