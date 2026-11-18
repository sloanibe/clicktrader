#!/usr/bin/env python3
"""Compare cycle filters without modifying indicators or recalculating signals.

Input: default-settings RangeBarSlingshot replay from check_rangebar_slingshot.py.
Requires matplotlib. Selects the first recorded 06:30-13:00 short release with
60 preceding rows; selection never uses forward prices or trade outcomes.
"""
import argparse
import csv
from collections import deque
from datetime import datetime
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt


def ema(value, previous, period):
    return value if previous is None else previous + 2 / (period + 1) * (value - previous)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replay", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    history = deque(maxlen=60)
    closes = deque(maxlen=2)
    previous_time = current = longer = extra = None
    selected = None
    max_error = 0.0
    with args.replay.open(newline="") as source:
        for row in csv.DictReader(source):
            time = datetime.fromisoformat(row["Time"])
            gap = previous_time is None or time < previous_time or (time - previous_time).total_seconds() > 3600
            if gap:
                closes.clear()
                current = longer = extra = None
            close = float(row["Close"])
            # Default four-tick bars at a 0.25 tick: one price point per bar.
            displacement = (close - closes[0]) / 2 if len(closes) == 2 else 0
            raw = 100 * displacement / (1 + abs(displacement))
            current = ema(raw, current, 34)
            longer = ema(raw, longer, 68)
            extra = ema(current, extra, 8)
            max_error = max(max_error, abs(current - float(row["Cycle"])))
            row.update(extra=extra, longer=longer)
            if len(history) == 60 and row["Short"] == "True" and "06:30" <= time.strftime("%H:%M") < "13:00":
                selected = list(history) + [row]
                break
            history.append(row)
            closes.append(close)
            previous_time = time
    if selected is None:
        raise SystemExit("No qualifying short release found.")
    if max_error > 1e-8:
        raise SystemExit(f"Replay does not match default settings; max cycle error {max_error:g}")

    sample = selected[-29:]
    fig, axes = plt.subplots(3, 1, figsize=(12, 10), constrained_layout=True)
    colors = {"Cycle": "#bc3030", "longer": "#d48a00", "extra": "#3155b8"}
    labels = {"Cycle": "Current cycle: EMA(raw, 34)",
              "longer": "Longer single EMA(raw, 68)",
              "extra": "Additional smoothing: EMA(current cycle, 8)"}
    for key in ("Cycle", "longer", "extra"):
        axes[0].plot([float(r[key]) for r in sample], label=labels[key], color=colors[key], linewidth=2)
    axes[0].plot([float(r["Fast"]) for r in sample], color="#16833b", alpha=.6, label="Existing fast line")
    axes[0].set_title("Recorded four-tick range bars: first qualifying short release, 2026-08-04 07:22:36.560", fontsize=11)
    ticks = list(range(0, len(sample), 7))
    axes[0].set_xticks(ticks, [sample[i]["Time"][11:19] for i in ticks])
    axes[0].set_xlabel("Recorded bar timestamps; equal spacing per completed bar")
    axes[0].legend(fontsize=8, ncols=2)

    # Controlled input: trend acceleration, brief pullback, continuation, then
    # sustained reversal. Illustrates response only; not simulated trade P&L.
    raw_values = [-15.] * 40 + [-45.] * 30 + [35.] * 5 + [-35.] * 20 + [35.] * 80
    values = {"Cycle": [], "longer": [], "extra": []}
    current = longer = extra = None
    for raw in raw_values:
        current = ema(raw, current, 34)
        longer = ema(raw, longer, 68)
        extra = ema(current, extra, 8)
        for key, value in (("Cycle", current), ("longer", longer), ("extra", extra)):
            values[key].append(value)
    for axis, (start, stop, title) in zip(axes[1:], (
        (60, 90, "Controlled example: a five-bar countertrend momentum pulse"),
        (90, 140, "Controlled example: a sustained reversal exposes the delay"))):
        axis.plot(range(start, stop), raw_values[start:stop], color="#16833b", alpha=.5, linestyle="--", label="Raw momentum input")
        for key in values:
            axis.plot(range(start, stop), values[key][start:stop], color=colors[key], linewidth=2)
        axis.set_title(title, fontsize=11)
        axis.set_xlabel("Synthetic completed-bar number")
    axes[1].axvspan(70, 74, alpha=.1, color="#16833b")
    axes[2].axvline(95, color="#64748b", linestyle=":")
    axes[1].legend(fontsize=8)
    for axis in axes:
        axis.axhline(0, color="#64748b", linewidth=.8)
        axis.grid(alpha=.18)
        axis.set_ylabel("Momentum points")
        axis.spines[["top", "right"]].set_visible(False)
    fig.suptitle("Slingshot cycle investigation — research comparison only", fontsize=14)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(args.output, dpi=150)
    plt.close(fig)
    print(f"Recorded release: {selected[-1]['Time']}; cycle reproduction max error: {max_error:.3g}")
    for key in values:
        delay = next(i - 95 for i in range(95, len(raw_values)) if values[key][i] >= 0)
        print(f"{labels[key]}: sustained-reversal zero crossing {delay} bars after first reversal bar")
    print(args.output)


if __name__ == "__main__":
    main()
