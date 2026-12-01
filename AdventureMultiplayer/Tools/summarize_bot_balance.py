"""Build a balance report from five completed Unity bot heats."""
import argparse
import json
import re
import shutil
import statistics
from collections import defaultdict
from pathlib import Path


def load_heats(root):
    heats = [json.loads(p.read_text(encoding="utf-8-sig"))
             for p in sorted(root.glob("heat-*-summary.json"))]
    if len(heats) != 5 or any(h["status"] in ("running", "interrupted") for h in heats):
        raise ValueError("All five heats must be complete before reporting")
    return heats


def aggregate(heats):
    rows = defaultdict(list)
    for heat in heats:
        finishes = []
        for bot in heat["bots"]:
            match = re.search(r"FINISHED in ([\d.]+)s", bot.get("finishEvent") or "")
            seconds = float(match[1]) if match else None
            if bool(match) != bot["finished"]:
                raise ValueError("Finish event and result disagree")
            s = bot["snapshot"]
            row = dict(heat=heat["heat"], slot=bot["slot"], character=bot["character"],
                       botId=s["botId"], seconds=seconds, deaths=s["deaths"],
                       recoveries=s["recoveries"], status=heat["status"], win=False)
            rows[bot["character"]].append(row)
            if seconds is not None:
                finishes.append(row)
        if finishes:
            min(finishes, key=lambda r: r["seconds"])["win"] = True
    summary = {}
    for name, runs in rows.items():
        if len(runs) != 3 or sorted(r["slot"] for r in runs) != [1, 2, 3]:
            raise ValueError(f"{name} must run from each slot once")
        times = [r["seconds"] for r in runs if r["seconds"] is not None]
        summary[name] = dict(starts=len(runs), finished=len(times),
                             wins=sum(r["win"] for r in runs),
                             median=statistics.median(times) if times else None,
                             deaths=sum(r["deaths"] for r in runs),
                             recoveries=sum(r["recoveries"] for r in runs))
    return rows, summary


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("root", type=Path)
    parser.add_argument("--baseline", type=Path, required=True)
    args = parser.parse_args()
    heats = load_heats(args.root)
    rows, summary = aggregate(heats)
    _, baseline = aggregate(load_heats(args.baseline))
    names = ["Gale", "Blaze", "Bolt", "Bruno", "Spike"]
    recordings = []
    states, inputs = defaultdict(set), defaultdict(set)
    for heat in heats:
        source = Path(heat["diagnosticsPath"])
        target = args.root / f"heat-{heat['heat']}-actions.jsonl"
        if source.resolve() != target.resolve():
            shutil.copyfile(source, target)
        count = 0
        with target.open(encoding="utf-8-sig") as stream:
            for line in stream:
                if line.strip():
                    event = json.loads(line)
                    snapshot = event.get("snapshot") or {}
                    if snapshot.get("botId"):
                        states[snapshot["character"]].add(snapshot["controllerState"])
                        inputs[snapshot["character"]].add(snapshot["inputs"])
                    count += 1
        recordings.append(dict(heat=heat["heat"], records=count, file=target.name))
    result = dict(summary=summary, baseline=baseline, runs=rows, recordings=recordings,
                  observedControllerStates={k: sorted(v) for k, v in states.items()},
                  observedInputs={k: sorted(v) for k, v in inputs.items()},
                  errors=[e for h in heats for e in h["errors"]],
                  loggingErrors=[h["loggingError"] for h in heats if h.get("loggingError")])
    (args.root / "balance-results.json").write_text(
        json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    lines = ["# DeathRunL1 balance update", "",
             "Five heats, 15 starts: each character ran from every bot slot once. "
             "Medium difficulty, zero per-bot variance, seeds 1100 + heat index at GO, "
             "three bots and one idle host. Normal recovery and 30-second post-winner results deadline. "
             "Current saved prefab stats were used without runtime stat overrides. "
             "No gameplay stats were changed during testing.", "",
             "## Current results", "",
             "| Character | Finished | Wins | Median finish* | Deaths | Recoveries |",
             "|---|---:|---:|---:|---:|---:|"]
    for name in names:
        s = summary[name]
        median = f"{s['median']:.1f} s" if s["median"] is not None else "—"
        lines.append(f"| [{name}]({name}-all-heats.txt) | {s['finished']}/3 | "
                     f"{s['wins']} | {median} | {s['deaths']} | {s['recoveries']} |")
    lines += ["", "*Completed runs only; DNF runs are excluded from finish-time medians. "
              "A fast winner leaves the remaining bots only 30 seconds, so completion rates also reflect the race deadline.",
              "", "## Comparison with the original screening", "",
              f"Baseline: [{args.baseline.name}](../{args.baseline.name}/balance-report.md).", "",
              "| Character | Finishes: old → current | Median: old → current | Deaths: old → current | Recoveries: old → current |",
              "|---|---:|---:|---:|---:|"]
    for name in names:
        a, b = baseline[name], summary[name]
        def duration(v):
            return f"{v:.1f} s" if v is not None else "—"
        lines.append(f"| {name} | {a['finished']}/3 → {b['finished']}/3 | "
                     f"{duration(a['median'])} → {duration(b['median'])} | "
                     f"{a['deaths']} → {b['deaths']} | {a['recoveries']} → {b['recoveries']} |")
    for label, field in [("Finishes", "finished"), ("Deaths", "deaths"), ("Recoveries", "recoveries")]:
        lines.append(f"\n{label}: {sum(s[field] for s in baseline.values())} → "
                     f"{sum(s[field] for s in summary.values())}.")
    lines += ["", "## Per-heat results", "",
              "| Heat | Character | Slot | Result | Deaths | Recoveries |",
              "|---|---|---:|---|---:|---:|"]
    for row in sorted([r for runs in rows.values() for r in runs], key=lambda r: (r["heat"], r["slot"])):
        finish = f"{row['seconds']:.1f} s" if row["seconds"] is not None else f"DNF: {row['status']}"
        lines.append(f"| {row['heat']} | {row['character']} | {row['slot']} | {finish} | "
                     f"{row['deaths']} | {row['recoveries']} |")
    lines += ["", "## Observed ability evidence", ""]
    for name, prefab, state in [("Gale", "LilyBot", "GlidingPlayerState"),
                                ("Blaze", "BlazeBot", "DashPlayerState"),
                                ("Bruno", "BrunoBot", "BrunoRollingState")]:
        observed = "observed" if state in states[prefab] else "not observed"
        lines.append(f"- {name}: `{state}` {observed} in recorded snapshots.")
    sprint = any("Run held" in value for value in inputs["BoltBot"])
    lines.append(f"- Bolt: sprint input {'observed' if sprint else 'not observed'}; held input alone does not establish sustained sprint speed.")
    lines += ["- Spike: snapshots do not expose the jump counter, so they cannot confirm a second airborne jump. "
              "The combined logs retain any DoubleJump route plans; plans alone do not prove execution.",
              "", "## Testing limits", "",
              "Three starts per character are a screening sample. Shared RNG consumption, physics timing, "
              "hazard phases and differing three-character lineups affect outcomes even with the same seeds and slots. "
              "Changes since baseline include bot navigation, collision prediction, Gale's prefab stats correction "
              "and Bolt's jump velocity increase from 13.5 to 15; differences cannot be attributed to stats alone. "
              "Bot results do not establish human character balance or the full value of abilities that bots rarely use.", "",
              f"Captured runtime errors: {len(result['errors'])}. Logging errors: {len(result['loggingErrors'])}. "
              f"All {len(recordings)} copied JSONL recordings were parsed successfully.", "",
              "## Logs", "",
              "Each character link above opens its combined event log. Per-heat summaries, timelines and captured "
              "stats are in this directory. Open `heat-N-actions.jsonl` through "
              "**Tools > RC > Bot Diagnostics > Open saved recording...** for detailed actions and reactions."]
    (args.root / "balance-report.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    for name in names:
        parts = []
        for row in sorted(rows[name], key=lambda r: r["heat"]):
            timeline = (args.root / f"heat-{row['heat']}-timeline.txt").read_text(encoding="utf-8-sig")
            parts += [f"Heat {row['heat']}, slot {row['slot']}"]
            parts += [line for line in timeline.splitlines() if f"Bot {row['botId']} " in line]
        (args.root / f"{name}-all-heats.txt").write_text("\n".join(parts) + "\n", encoding="utf-8")
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
