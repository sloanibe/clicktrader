#!/usr/bin/env python3
"""Compare production cycle candidates on causal, price-defined excursions.

Requires matplotlib. Input is the v3 C# replay. Selection uses past/current
price and the unchanged green only; next-five-bar response is measured later.
No trade outcomes or profitability calculations are used.
"""
import argparse
import csv
import json
import math
from collections import deque
from datetime import datetime
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

CANDIDATES = ("Stochastic", "BandPass", "BandPass120", "Tsi")
LABELS = {"Stochastic": "Previous stochastic cycle", "BandPass": "Band-pass 80 (new default)",
          "BandPass120": "Band-pass 120", "Tsi": "TSI 40/20"}


def compare(path):
    price, changes, fasts = deque(maxlen=80), deque(maxlen=79), deque(maxlen=20)
    curves = {key: deque(maxlen=3) for key in CANDIDATES}
    stats = {key: dict(initially_aligned=0, continued_slope=0, no_opposing_turn=0) for key in CANDIDATES}
    pending, before = [], deque(maxlen=130)
    previous_time = previous_close = previous_fast = None
    observations, cooldown, events, bars = 0, -100, 0, 0
    selected, remaining = None, 0
    for i, row in enumerate(csv.DictReader(path.open(newline=""))):
        bars += 1
        time = datetime.fromisoformat(row["Time"])
        close, fast = float(row["Close"]), float(row["Fast"])
        fresh = previous_time is None or time < previous_time or (time - previous_time).total_seconds() > 30
        if fresh:
            price.clear(); changes.clear(); fasts.clear(); pending.clear(); before.clear()
            for q in curves.values():
                q.clear()
            observations = 0
            # Stop the preview at a later gap; actual chart lines are hidden
            # during the following reset/warmup rather than drawn through it.
            if selected is not None:
                remaining = 0
        step = 0 if fresh else abs(close - previous_close)
        slopes = {key: (float(row[key]) - curves[key][0]) / 3 if len(curves[key]) == 3 else 0
                  for key in CANDIDATES}
        for key in CANDIDATES:
            curves[key].append(float(row[key]))
        for event in list(pending):
            direction = event["direction"]
            for key in CANDIDATES:
                event["holds"][key] &= direction * slopes[key] > .1
                event["nonopposing"][key] &= direction * slopes[key] >= -.1
            event["age"] += 1
            if event["age"] == 5:
                events += 1
                for key in CANDIDATES:
                    aligned = event["aligned"][key]
                    stats[key]["initially_aligned"] += aligned
                    stats[key]["continued_slope"] += aligned and event["holds"][key]
                    stats[key]["no_opposing_turn"] += aligned and event["nonopposing"][key]
                pending.remove(event)
        if selected is not None and remaining > 0:
            selected.append(row); remaining -= 1
        # Every candidate has >= 3 periods of burn-in, including period 120.
        # Eighty-bar price direction/efficiency is independent of cycle values.
        if observations >= 363 and len(price) == 80 and i - cooldown >= 15:
            net, path_length = close - price[0], sum(changes) + step
            direction = 1 if net > 0 else -1
            excursion = (abs(net) >= 2 and path_length > 0 and abs(net) / path_length >= .3 and
                         direction * fast < -20 and direction * previous_fast >= -20 and
                         max(direction * x for x in fasts) >= 20)
            if excursion:
                pending.append(dict(direction=direction, age=0,
                    aligned={key: direction * slopes[key] > .1 for key in CANDIDATES},
                    holds={key: True for key in CANDIDATES}, nonopposing={key: True for key in CANDIDATES}))
                cooldown = i
                if direction == -1 and selected is None and len(before) == 130:
                    selected = list(before) + [row]; remaining = 60
        before.append(row)
        price.append(close); changes.append(step); fasts.append(fast)
        previous_time, previous_close, previous_fast = time, close, fast
        observations += 1
    for result in stats.values():
        aligned = result["initially_aligned"]
        result["initial_alignment_percent"] = round(100 * aligned / events, 2) if events else None
        result["continued_slope_percent_of_aligned"] = round(100 * result["continued_slope"] / aligned, 2) if aligned else None
        result["no_opposing_turn_percent_of_aligned"] = round(100 * result["no_opposing_turn"] / aligned, 2) if aligned else None
    return dict(bars=bars, completed_excursions=events, horizon_bars=5, slope_deadband=.1,
                candidates=stats, interpretation="Descriptive response analysis, not trades or out-of-sample validation."), selected


def save_figure(fig, path):
    fig.savefig(path, dpi=150)
    svg = path.with_suffix(".svg")
    fig.savefig(svg)
    svg.write_text("\n".join(line.rstrip() for line in svg.read_text().splitlines()) + "\n")
    plt.close(fig)


def plot_recorded(rows, path):
    if rows is None:
        raise SystemExit("No qualifying recorded short-side excursion.")
    fig, axes = plt.subplots(4, 1, figsize=(14, 11), sharex=True, constrained_layout=True)
    axes[0].plot([float(r["Close"]) for r in rows], color="#334155", linewidth=1.2)
    axes[0].fill_between(range(len(rows)), [float(r["Low"]) for r in rows],
                         [float(r["High"]) for r in rows], color="#cbd5e1", alpha=.45)
    axes[0].set_ylabel("HA price")
    axes[0].set_title("First chronological short-side excursion under the fixed price/green selection rules", fontsize=11)
    for axis, key in zip(axes[1:], ("Stochastic", "BandPass", "Tsi")):
        axis.plot([float(r["Fast"]) for r in rows], color="#16a34a", linewidth=1.2, label="Unchanged original green")
        ready = {"Stochastic": "StochasticReady", "BandPass": "BandPassReady", "Tsi": "TsiReady"}[key]
        y = [float(r[key]) if r[ready] == "True" else float("nan") for r in rows]
        for i in range(1, len(y)):
            slope = (y[i] - y[max(0, i - 3)]) / min(3, i)
            color = "#2563eb" if slope > .1 else "#dc3545" if slope < -.1 else "#94a3b8"
            axis.plot([i - 1, i], y[i - 1:i + 1], color=color, linewidth=2.3)
        axis.plot([], [], color="#64748b", linewidth=2.3, label=LABELS[key])
        if key == "BandPass":
            axis.plot([float(r["BandPass120"]) for r in rows], color="#a855f7", linewidth=1, alpha=.75, label="120-bar comparison")
        axis.axhline(20, color="#00008b", linewidth=1.4)
        axis.axhline(-20, color="#8b0000", linewidth=1.4)
        axis.set_ylim(-105, 105)
        axis.legend(loc="upper left", fontsize=8, ncols=3)
        axis.set_ylabel("Signed points")
    for axis in axes:
        axis.axvline(130, color="#334155", linestyle=":", linewidth=1)
        axis.axvspan(130, 135, color="#f59e0b", alpha=.09)
        axis.grid(alpha=.15)
        axis.spines[["top", "right"]].set_visible(False)
    ticks = list(range(0, len(rows), 25))
    axes[-1].set_xticks(ticks, [rows[i]["Time"][11:19] for i in ticks])
    axes[-1].set_xlabel("Recorded time; shaded region = five bars after excursion; equal spacing per bar")
    fig.suptitle(f"HeikinAshi-CFRN Slingshot: cycle response comparison\n{rows[130]['Time']} — selected without future outcomes", fontsize=14)
    save_figure(fig, path)


def controlled_response(path):
    prices = [100 - .015 * i + 3 * math.sin(2 * math.pi * i / 80) + .3 * math.sin(2 * math.pi * i / 8)
              for i in range(600)]
    prices += [prices[-1] + .15 * (i + 1) for i in range(100)]
    states = {}
    for period in (80, 120):
        gamma = 1 / math.cos(4 * math.pi * .15 / period)
        states[period] = [0., 0., math.cos(2 * math.pi / period), gamma - math.sqrt(gamma * gamma - 1)]
    series = {"BandPass": [], "BandPass120": [], "Tsi": []}
    x1 = x2 = prices[0]
    m1 = m2 = a1 = a2 = 0.
    for c in prices:
        change = c - x1
        m1 += 2 / 41 * (change - m1); a1 += 2 / 41 * (abs(change) - a1)
        m2 += 2 / 21 * (m1 - m2); a2 += 2 / 21 * (a1 - a2)
        series["Tsi"].append(100 * m2 / a2 if a2 > .25e-9 else 0)
        for period, s in states.items():
            bp = .5 * (1 - s[3]) * (c - x2) + s[2] * (1 + s[3]) * s[0] - s[3] * s[1]
            s[1], s[0] = s[0], bp
            series["BandPass" if period == 80 else "BandPass120"].append(100 * bp / (2 + abs(bp)))
        x2, x1 = x1, c
    delays = {}
    for key, values in series.items():
        # Earliest start of five consecutive rising three-bar slopes.
        rising = [(values[i] - values[i - 3]) / 3 > .1 for i in range(3, len(values))]
        start = next((i for i in range(600, len(values) - 4) if all(rising[i - 3:i + 2])), None)
        delays[key] = None if start is None else start - 600
    fig, (price, osc) = plt.subplots(2, 1, figsize=(12, 6), sharex=True, constrained_layout=True)
    indices = range(520, 670)
    price.plot(indices, prices[520:670], color="#334155")
    price.set_ylabel("Controlled price input")
    for key, color in (("BandPass", "#dc3545"), ("BandPass120", "#a855f7"), ("Tsi", "#2563eb")):
        osc.plot(indices, series[key][520:670], color=color, label=LABELS[key])
    for axis in (price, osc):
        axis.axvline(600, color="#334155", linestyle=":")
        axis.grid(alpha=.15)
    osc.axhline(0, color="#94a3b8", linewidth=.8)
    osc.legend(fontsize=8)
    osc.set_xlabel("Synthetic bar number; sustained upward reversal starts at bar 600")
    osc.set_ylabel("Signed cycle points")
    fig.suptitle("Controlled reversal response — illustrative input, not a trading backtest")
    save_figure(fig, path)
    return delays


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replay", type=Path)
    parser.add_argument("output", type=Path, help="Output PNG path; JSON, SVG and reversal preview accompany it")
    args = parser.parse_args()
    args.output.parent.mkdir(parents=True, exist_ok=True)
    report, rows = compare(args.replay)
    report["synthetic_reversal_rising_slope_delay_bars"] = controlled_response(args.output.with_name(args.output.stem + "_reversal.png"))
    report["recorded_preview_excursion"] = rows[130]["Time"] if rows else None
    plot_recorded(rows, args.output)
    args.output.with_suffix(".json").write_text(json.dumps(report, indent=2) + "\n")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
