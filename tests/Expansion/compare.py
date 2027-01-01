"""Scan the local client and compare a trusted Git revision with the working solver."""
import argparse
import csv
import hashlib
import os
import sys
import html
import json
import re
import shutil
import subprocess
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
LABELS = ["Previous Version", "Current Version", "Artisan"]


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def run(*args):
    subprocess.run(list(map(str, args)), cwd=HERE, check=True)


def build(folder, previous=False):
    run("dotnet", "build", folder / "Expansion.csproj", "-c", "Release",
        "-p:Previous=" + str(previous).lower(), "--verbosity", "quiet")
    return folder / "bin/Release/net10.0/Expansion.dll"


def load(file, profiles, expected):
    results = {}
    with file.open(encoding="utf-8-sig") as src:
        for row in csv.DictReader(src):
            key = int(row["id"]), int(row["seed"])
            if key not in expected or key in results:
                raise ValueError(f"Unexpected or duplicate attempt {key} in {file}")
            profile = profiles[key[0]]
            q, steps, items, mi, sh = (int(row[k]) for k in ("quality","steps","items","miracle","steady"))
            win = row["result"] == "Success"
            if not (0 <= q <= profile["Q"] and (not win or q >= profile["Minimum"]) and
                    0 <= steps <= 110 and 0 <= items <= 5 and 0 <= mi <= profile["Miracles"] and
                    0 <= sh <= profile["Steady"]):
                raise ValueError(f"Invalid result for {key} in {file}")
            results[key] = (win, q, steps, items, mi, sh)
    if results.keys() != expected:
        raise ValueError(f"Missing trials in {file}")
    return results


def report(out, profiles, runs, versions, details):
    def stats(run, keys):
        if run is None:
            return None
        n = len(keys)
        w, q, steps, items, mi, sh = map(sum, zip(*(run[k] for k in keys)))
        maximum = sum(run[k][0] and run[k][1] == profiles[k[0]]["Q"] for k in keys)
        return dict(n=n, success=w, max=maximum, failed=n-w, quality=q/n, steps=steps/n,
                    items=items/n, stepsPerWin=steps/w if w else None, itemsPerWin=items/w if w else None,
                    free=sum(run[k][3] == 0 for k in keys), miracle=mi/n, steady=sh/n)

    rows = []
    with (out / "summary.csv").open("w", newline="", encoding="utf-8") as file:
        writer = csv.writer(file)
        for i in [0, *profiles]:
            keys = [k for k in runs[0] if not i or k[0] == i]
            values = [stats(run, keys) for run in runs]
            name = profiles[i]["Name"] if i else "Overall"
            if not i:
                writer.writerow(["Recipe", "ID", "Solver", "Version", *values[0]])
            for side, version, result in zip(LABELS, versions, values):
                writer.writerow([name, i, side, version, *(result.values() if result else [])])
            rows.append(dict(recipe=name, id=i, values=values,
                             estimated=any(profiles[k[0]]["Estimated"] for k in keys),
                             delta=values[1]["steps"]-values[0]["steps"],
                             lost=sum(runs[0][k][0] and not runs[1][k][0] for k in keys),
                             gained=sum(not runs[0][k][0] and runs[1][k][0] for k in keys)))
    data = json.dumps([LABELS, versions, [rows]], allow_nan=False).replace("<", r"\u003c")
    caption = f"{len(profiles)} profiles · {len(runs[0])//len(profiles):,} matched attempts per profile"
    page = (HERE / "report.html").read_text(encoding="utf-8")
    page = page.replace("@@caption@@", caption).replace("@@details@@", html.escape(details)).replace("@@data@@", data)
    (out / "results.html").write_text(page, encoding="utf-8")
    print(out / "results.html")


def restore_sources(folder, revision):
    root = folder.parent.parent
    project = folder/"Expansion.csproj"
    text = project.read_text()
    tracked = set(git("ls-tree", "-r", "--name-only", revision).decode().splitlines())
    if "Solver/CraftPivot.Solver.csproj" in tracked:
        # Keep the project references relative to the extracted historical tree.
        deps = [n for n in tracked if n.startswith(("Solver/", "NeuralAssist/")) and
                n.endswith((".cs", ".csproj", ".net", ".txt", ".md"))]
    else:
        classic = "Solver Expert ExpertRisk ExpertClose ExpertFinish Completion Conditions Lookahead ReliableRotation Resin Specialist"
        includes = ";".join("../../"+name+".cs" for name in classic.split())
        text = re.sub(r"<ProjectReference [^>]+/>", "", text)
        extra = '<Import Project="../../ExpertModel.props" />' if "ExpertModel.props" in tracked else ""
        text = text.replace("</Project>", f'<ItemGroup><Compile Include="{includes}" /></ItemGroup>{extra}</Project>')
        project.write_text(text)
        deps = [n for n in tracked if n.startswith("ExpertModel/") or n in ("ExpertModel.props","ExpertEvaluation.cs")]
    for name in set(re.findall(r"\.\./\.\./(\w+\.cs)", text)) | set(deps):
        if name == "SimulationEngine.cs" and name not in tracked:
            continue
        dest = root/name
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(git("show", revision+":"+name))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path, help="Local game folder containing sqpack and ffxivgame.ver")
    parser.add_argument("--previous", required=True, help="Trusted local Git revision")
    parser.add_argument("--artisan", type=Path, help="Optional trusted Artisan benchmark adapter DLL")
    parser.add_argument("--artisan-version")
    parser.add_argument("--count", type=int, default=500)
    parser.add_argument("--limit", type=int, default=15)
    parser.add_argument("--seed", type=int, default=25963000)
    parser.add_argument("--stats", type=int, nargs=3, default=[5953,5605,791])
    parser.add_argument("--output", type=Path, default=HERE / "bin/reports")
    parser.add_argument("--force", action="store_true")
    if sys.argv[1:] == ["--on-update"]:
        config = json.loads((HERE / "local.json").read_text())
        version = (Path(config["game"]) / "ffxivgame.ver").read_text().strip()
        marker = HERE / "bin/last-client.txt"
        if marker.exists() and marker.read_text() == version:
            return
        os.environ.setdefault("DALAMUD_HOME", config["dalamud"])
        args = parser.parse_args([config["game"], *config["arguments"]])
    else:
        marker = None
        args = parser.parse_args()
    if not (1 <= args.count <= 2000 and 1 <= args.limit <= 100 and min(args.stats)>0
            and 0 <= args.seed < 2**31-args.count):
        parser.error("Use positive stats, 1-2000 trials, 1-100 profiles and a nonnegative 32-bit seed.")
    if bool(args.artisan) != bool(args.artisan_version):
        parser.error("Supply both the Artisan adapter and its version or omit both.")
    revision = git("rev-parse","--verify","--end-of-options",args.previous+"^{commit}").decode().strip()
    version = (args.game / "ffxivgame.ver").read_text().strip()
    inputs = sorted(ROOT.glob("*.cs")) + [HERE/name for name in ("Expansion.csproj","Program.cs","compare.py","report.html")]
    inputs += sorted((ROOT/"Solver").glob("*.cs")) + sorted((ROOT/"NeuralAssist").glob("*.cs"))
    inputs += sorted((ROOT/"NeuralAssist"/"ExpertModel").glob("*.cs")) + [ROOT/"NeuralAssist"/"ExpertModel"/"expert.net"]
    if args.artisan:
        inputs += [args.artisan]
        settings = args.artisan.with_name("settings.json")
        if settings.exists():
            inputs.append(settings)
    digest = hashlib.sha256()
    for path in inputs:
        digest.update(path.read_bytes())
    current = re.search(r"<Version>(.*?)</Version>", (ROOT / "CraftPivot.csproj").read_text())[1]
    digest.update(str((version,revision,current,args.seed,args.stats,args.limit,args.count,args.artisan_version)).encode())
    out = args.output.resolve() / (re.sub(r"[^0-9A-Za-z.-]", "_", version)+"-"+digest.hexdigest()[:12])
    if not args.force and (out/"results.html").is_file():
        print("Inputs unchanged", out/"results.html")
        if marker:
            marker.write_text(version)
        return
    out.mkdir(parents=True, exist_ok=True)
    (out/"results.html").unlink(missing_ok=True)
    source = out/"profiles.json"
    runner = build(HERE)
    run("dotnet",runner,"scan",args.game.resolve()/"sqpack",source,args.limit,*args.stats)
    profiles = {x["Id"]: x for x in json.loads(source.read_text())}
    level = next(iter(profiles.values()))["Level"]
    expected = {(i,s) for i in profiles for s in range(args.seed,args.seed+args.count)}
    runs = []
    with tempfile.TemporaryDirectory() as temp:
        folder = Path(temp)/"tests/Expansion"
        folder.mkdir(parents=True)
        for file in ("Program.cs","Expansion.csproj"):
            shutil.copyfile(HERE/file,folder/file)
        restore_sources(folder, revision)
        for label, dll in zip(("previous","current","artisan"),
                              (build(folder,True),runner,args.artisan.resolve() if args.artisan else None)):
            if not dll:
                runs.append(None)
                continue
            filename = out/(label+".csv")
            filename.unlink(missing_ok=True)
            print(label,flush=True)
            run("dotnet",dll,*([] if label=="artisan" else ["run"]),source,filename,args.seed,args.count)
            runs.append(load(filename, profiles, expected))
    versions = [args.previous+" "+revision[:8], "Craft Pivot "+current, args.artisan_version or "Unavailable"]
    details = (f"Game {version} · Level {level} specialist · Craftsmanship, control and CP {args.stats} · "
               f"First seed {args.seed}. Enhanced Good and Manipulation enabled. Zero starting quality. "
               "Up to five delineations per craft. The selected profiles exclude unavailable stats and unsupported mechanics.")
    report(out,profiles,runs,versions,details)
    if marker:
        marker.write_text(version)


if __name__ == "__main__":
    main()
