# Client update regression checks

Run from the repository root with Python 3.10+, Git, .NET 10 and a matching Dalamud SDK. Point DALAMUD_HOME at the folder containing Lumina.dll and Lumina.Excel.dll. Use a trusted local revision of Craft Pivot with the same simulation API. The runner compiles that revision in a temporary directory.

```powershell
python tests/Expansion/compare.py "D:/Games/FF14/game" --previous 2b43534 --count 500 --limit 15 --stats 5953 5605 791
```

The stats are a level 100 example in craftsmanship, control and CP order. Replace them with the buffed stats for the new cap. The test assumes a specialist with enhanced Good, Manipulation, zero starting quality and five delineations. It reserves the last Cosmic charge for the final mission recipe. Each supported main craft receives one use of its mission action.

The scan reads the highest usable level from RecipeLevelTable and selects expert recipes at that level with mandatory quality. It ranks progress divided by base progress plus mandatory quality divided by base quality plus 0.6 times the difference between 80 and starting durability. This is a screening heuristic. The inventory includes blocked rows and duplicate variants. Only distinct eligible profiles enter the sample. Inspect the inventory after a patch, especially new duty actions, level requirements and condition sets.

Reports in `tests/Expansion/bin/reports` include a standalone HTML comparison, summary CSV, per-seed outcomes and input snapshots. Both versions use the current condition model for external draws. Estimates for unfamiliar sets remain provisional. Matching inputs reuse the report unless you pass `--force`. The default is 500 attempts per profile, with a limit of 2,000. Use a different `--seed` for independent validation.

## Optional Artisan adapter

Pass `--artisan PATH_TO_DLL --artisan-version VERSION` for a trusted local .NET adapter. Artisan code is separate. Without one, the report marks Artisan unavailable. The adapter receives the profiles JSON path, result CSV path, first seed and attempt count in that order. Use the supplied rates, stats, base gains and budgets. Match Simulation.Attempt's independent random streams. Emit exactly one row per recipe and seed with header `id,seed,result,quality,steps,items,miracle,steady`. Use `Success` only for full progress and mandatory quality. Internal Artisan lookahead can vary. Check the adapter against new game mechanics before interpreting results.

## First test build after a patch

Create an untracked `tests/Expansion/local.json` using local paths. The test project checks ffxivgame.ver after a build and runs the comparison once per changed version. Add the optional adapter arguments to the array if available. No game process or scheduled task is required.

```json
{
  "game": "D:/Games/FF14/game",
  "dalamud": "D:/path/to/Dalamud",
  "arguments": ["--previous", "2b43534", "--count", "500", "--limit", "15"]
}
```

Run the manual command after changing stats or the baseline within the same patch. Use `-p:SkipExpansion=true` to skip the update check for a build. A successful comparison records the client version. A failed one retries on the next test build. Check the lost-success count in the report. An unchanged result cannot validate unimplemented abilities or changes to game formulas.
