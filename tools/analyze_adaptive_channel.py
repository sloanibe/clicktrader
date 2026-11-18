#!/usr/bin/env python3
"""Evaluate completed adaptive-channel encounters, separately from the live algorithm.

Forward bars are used ONLY here to measure outcomes after a contact. They are
never supplied to the production indicator. No entries, fills, costs or P&L
are simulated. Both OHLC barriers hit in one bar is counted as adverse.
"""
import argparse
import csv
from collections import Counter
from datetime import datetime
import hashlib
import json
from pathlib import Path

MODES = {"adaptive": "", "fixed_8": "Fixed8", "fixed_4": "Fixed4", "fixed_16": "Fixed16"}


def analyze(path, split, horizon=3, reward=1.0, risk=1.0):
    stats = {part: {mode: Counter() for mode in MODES} for part in ("earlier", "later")}
    pending = {mode: [] for mode in MODES}
    last_touch = {mode: -1000000 for mode in MODES}
    bars, switches, factors = Counter(), Counter(), {"earlier": [], "later": []}
    previous = first = final = None
    dropped = Counter()
    with path.open(newline="") as source:
        for sequence, row in enumerate(csv.DictReader(source)):
            when = datetime.fromisoformat(row["Time"])
            if first is None:
                first = when
            final = when
            part = "earlier" if when < split else "later"
            number = int(row["Bar"])
            gap = previous is not None and (number != previous[0] + 1 or (when - previous[1]).total_seconds() > 3600)
            if gap:
                for mode in MODES:
                    dropped[mode] += len(pending[mode])
                    pending[mode].clear()
                    last_touch[mode] = -1000000
            high, low = float(row["High"]), float(row["Low"])
            for mode, prefix in MODES.items():
                remaining = []
                for event in pending[mode]:
                    if event["result"] == "pending":
                        adverse = low <= event["entry"] - risk * event["range"] if event["side"] > 0 else high >= event["entry"] + risk * event["range"]
                        favorable = high >= event["entry"] + reward * event["range"] if event["side"] > 0 else low <= event["entry"] - reward * event["range"]
                        if adverse:
                            event["result"] = "adverse"
                        elif favorable:
                            event["result"] = "favorable"
                    if sequence - event["born"] >= horizon:
                        bucket = stats[event["part"]][mode]
                        result = "unresolved" if event["result"] == "pending" else event["result"]
                        bucket[result] += 1
                        bucket["long" if event["side"] > 0 else "short"] += 1
                    else:
                        remaining.append(event)
                pending[mode] = remaining
                touch = row[prefix + "LongTouch"] == "True" or row[prefix + "ShortTouch"] == "True"
                deep = row[prefix + "DeepTouch"] == "True"
                if (touch or deep) and sequence - last_touch[mode] >= horizon:
                    pending[mode].append(dict(born=sequence, part=part, side=int(row["Direction"]),
                                              entry=float(row["Close"]), range=float(row["Range"]),
                                              result="deep" if deep else "pending"))
                    last_touch[mode] = sequence
            if row["Ready"] == "True":
                bars[part] += 1
                factors[part].append(float(row["Factor"]))
                switches[part] += row["SelectionChanged"] == "True"
            previous = number, when
    for part in stats:
        for mode, bucket in stats[part].items():
            good = sum(bucket[key] for key in ("favorable", "adverse", "unresolved"))
            all_contacts = good + bucket["deep"]
            bucket["inside_contacts"] = good
            bucket["favorable_pct_of_inside"] = round(100 * bucket["favorable"] / good, 3) if good else None
            bucket["deep_pct_of_encounters"] = round(100 * bucket["deep"] / all_contacts, 3) if all_contacts else None
            bucket["favorable_per_1000_ready_bars"] = round(1000 * bucket["favorable"] / bars[part], 4) if bars[part] else None
            bucket["utility"] = bucket["favorable"] - bucket["adverse"] - .25 * bucket["unresolved"] - .5 * bucket["deep"]
    return dict(first=str(first), last=str(final), split=str(split), ready_bars=dict(bars),
                selection_changes=dict(switches), mean_effective_period={part: round(8 * sum(values) / len(values), 3) if values else None for part, values in factors.items()},
                stats=stats, excluded_at_gaps=dict(dropped), excluded_at_end={mode: len(events) for mode, events in pending.items()})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--split", type=datetime.fromisoformat, default=datetime(2026, 8, 24))
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--horizon", type=int, default=3)
    parser.add_argument("--source-data", type=Path, nargs="+", help="Original diagnostic files, in replay order, for provenance")
    args = parser.parse_args()
    if args.horizon < 1:
        parser.error("Horizon must be positive")
    if args.source_data and len(args.source_data) != len(args.replays):
        parser.error("Supply one source-data file per replay, in the same order")
    root = Path(__file__).resolve().parents[1]
    result = {"engine_sha256": hashlib.sha256((root / "HighLowMidpointOptimized.cs").read_bytes()).hexdigest(),
              "horizon": args.horizon, "reward_ranges": 1, "risk_ranges": 1,
              "caveats": ["Previously used chart exports; descriptive chronological split, not an untouched holdout.",
                          "OHLC encounters, not executable trades or profit estimates.",
                          "Entire-bar double hits scored adverse; full outcome windows required.",
                          "Defaults were fixed before examining these replay outcomes."],
              "datasets": {str(path): analyze(path, args.split, args.horizon) for path in args.replays}}
    if args.source_data:
        for replay, source in zip(args.replays, args.source_data):
            result["datasets"][str(replay)]["source"] = dict(path=str(source), bytes=source.stat().st_size,
                sha256=hashlib.sha256(source.read_bytes()).hexdigest())
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + "\n")
    for name, data in result["datasets"].items():
        print(name, "mean periods", data["mean_effective_period"], "switches", data["selection_changes"])
        for part, modes in data["stats"].items():
            for mode, counts in modes.items():
                print(part, mode, "inside", counts["inside_contacts"], "favorable%", counts["favorable_pct_of_inside"],
                      "favorable/1000", counts["favorable_per_1000_ready_bars"], "deep%", counts["deep_pct_of_encounters"], "utility", counts["utility"])


if __name__ == "__main__":
    main()
