"""Run from a dedicated directory with unique.json and optional history.json."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import uuid

root = Path(__file__).resolve().parent
sys.path.append(str(root.parents[2]))  # Shared dashboard tools on the benchmark host.
try:
    from simulation_dashboard import dashboard
except ModuleNotFoundError:
    from local_dashboard import dashboard


def read(name, default):
    path = Path(name)
    return json.loads(path.read_bytes()) if path.exists() else default


def save(name, value):
    tmp = Path(name + ".tmp")
    tmp.write_text(value, encoding="utf-8")
    os.replace(tmp, name)


def snapshot(args, recipes, history, started):
    data = read("checkpoint.json", {})
    rows = data.get("Rows", {})
    groups = []
    work = []
    done = 0
    for prefix, label in (("S", "Specialist"), ("N", "Non-specialist")):
        stats = dict(attempts=0, success=0, max=0, steps=0)
        items = []
        for x in recipes:
            key = prefix + str(x["Id"])
            saved = rows.get(key, {})
            t = saved.get("Totals", {})
            n = t.get("Done", 0)
            done += n
            items.append([x["Name"] + " #" + str(x["Id"]), n, args.count])
            for k, field in zip(stats, ("Done", "Success", "Max", "Steps")):
                stats[k] += t.get(field, 0)
            weight = (6 if x["Expert"] else 1) * (1 + x["P"]/5000 + x["Q"]/15000)
            weight /= 1 + x["Steady"] + x["Miracles"]
            work.append((weight, history.get(key), saved.get("Seconds", 0), n))
        groups.append(dict(solver="Craft Pivot " + args.version, profile=label, recipes=items, stats=stats))

    state = dict(title="Level 100 simulator", groups=groups, slug=args.slug,
                 started=started, changed=int(Path("checkpoint.json").stat().st_mtime*1000) if data else started)
    if done:
        # Calibrate missing history from observed seconds per unit of recipe work.
        wall = data["Wall"]
        seconds = sum(s for w, h, s, n in work)
        scale = seconds / sum(w*n for w, h, s, n in work)
        left = sum((args.count-n) * (s/n if n else h or w*scale) for w, h, s, n in work)
        cache = data["Cache"]
        state["performance"] = dict(rate=done/wall, wall=wall, cpu=data["Cpu"],
            heap=data["Heap"]/1048576, eta=left*wall/seconds, hits=cache["Hits"],
            misses=cache["Misses"], waits=cache["Waits"])
    save("snapshot.json", json.dumps(state))
    html, complete = dashboard(state["title"], groups, performance=state.get("performance"))
    save("Live-progress.html", html)
    return complete


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("slug")
    parser.add_argument("--count", type=int, default=10000)
    parser.add_argument("--seed", type=int, default=91400000)
    parser.add_argument("--workers", type=int, default=min(6, max(1, (os.cpu_count() or 2)//2)))
    parser.add_argument("--local", action="store_true")
    parser.add_argument("--prepare", action="store_true")
    args = parser.parse_args()
    import xml.etree.ElementTree as ET
    args.version = "v" + ET.parse(root.parents[1]/"CraftPivot.csproj").findtext(".//Version").removesuffix(".0")
    recipes = read("unique.json", [])
    history = read("history.json", {})
    started = read("snapshot.json", {}).get("started", int(time.time()*1000))
    dll = root/"bin/Release/net10.0/Batch.dll"
    if not recipes or not dll.exists():
        raise SystemExit("Build Batch.csproj and provide unique.json first")
    if not args.local:
        from host_dashboard import publish, read as load
        from threading import Thread
    if args.prepare and not Path("inputs.json").exists():
        snapshot(args, recipes, history, started)
        return
    if args.prepare:
        raise SystemExit("Prepared runs resume directly without --prepare")
    publisher = None
    for attempt in range(3):
        with open("worker.log", "a", encoding="utf-8") as log:
            nonce = uuid.uuid4().hex
            proc = subprocess.Popen(["dotnet", str(dll), str(args.count), str(args.seed), str(args.workers), args.version, nonce],
                stdout=log, stderr=subprocess.STDOUT,
                creationflags=subprocess.BELOW_NORMAL_PRIORITY_CLASS if os.name == "nt" else 0)
            try:
                while proc.poll() is None:
                    if Path("ready.txt").exists() and Path("ready.txt").read_text() == nonce:
                        snapshot(args, recipes, history, started)
                        if not args.local and publisher is None:
                            publisher = Thread(target=publish, args=(lambda: load(Path("snapshot.json")),), daemon=True)
                            publisher.start()
                    time.sleep(2)
            finally:
                if proc.poll() is None:
                    proc.terminate()
                    proc.wait()
        if proc.returncode == 0:
            if not snapshot(args, recipes, history, started):
                raise SystemExit("Missing results")
            if publisher is not None:
                publisher.join()
            elif not args.local:
                publish(lambda: load(Path("snapshot.json")))
            return
        time.sleep(2)
    raise SystemExit("Worker stopped three times. See worker.log")


if __name__ == "__main__":
    main()
