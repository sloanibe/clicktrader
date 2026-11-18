#!/usr/bin/env python3
"""Preview the first chronological experimental release with 100 preceding bars.

Requires matplotlib. Event selection never uses forward prices or outcomes.
"""
import argparse
import csv
from collections import deque
from datetime import datetime
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import Rectangle


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replay", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--direction", choices=("long", "short"), default="short")
    parser.add_argument("--compare-nested", action="store_true", help="Overlay the previous v1 green calculation")
    parser.add_argument("--source-note", default="", help="Explicit provenance, e.g. quote-only experimental source")
    args = parser.parse_args()
    before, selected, after = deque(maxlen=100), None, 0
    trigger = "Long" if args.direction == "long" else "Short"
    with args.replay.open(newline="") as source:
        for row in csv.DictReader(source):
            if selected is None:
                if row.get("CycleMode") == "3" and row["Ready"] != "True":
                    before.clear()
                    continue
                if len(before) == 100 and row[trigger] == "True":
                    selected = list(before) + [row]
                else:
                    before.append(row)
            else:
                selected.append(row)
                after += 1
                if after == 40:
                    break
    if selected is None:
        raise SystemExit("No release with 100 preceding bars.")
    slow_clock = selected[100].get("CycleMode") == "3"
    numbers = lambda key: [float(row[key]) for row in selected]
    o, h, l, c = (numbers(k) for k in ("Open", "High", "Low", "Close"))
    fast, cycle, reference, slope = (numbers(k) for k in ("Fast", "Cycle", "Reference", "Slope"))
    nested = numbers("NestedFast") if args.compare_nested else None
    for i, row in enumerate(selected):
        if row["Ready"] != "True":
            cycle[i] = reference[i] = float("nan")
        if row["FastReady"] != "True":
            fast[i] = float("nan")
            if nested is not None:
                nested[i] = float("nan")
    fig, (price, osc) = plt.subplots(2, 1, sharex=True, figsize=(14, 8),
                                   gridspec_kw={"height_ratios": [1, 1.15]})
    for ax in (price, osc):
        ax.set_facecolor("#f4f6f8")
        ax.grid(alpha=.18)
        ax.spines[["top", "right"]].set_visible(False)
    for i in range(len(selected)):
        color = "#2563eb" if c[i] >= o[i] else "#dc3545"
        price.vlines(i, l[i], h[i], color=color, linewidth=1)
        price.add_patch(Rectangle((i - .32, min(o[i], c[i])), .64,
                                  max(abs(c[i] - o[i]), .005), facecolor=color))
    price.autoscale_view()
    price.set_ylabel("Calculated HA price" if slow_clock else "HA chart price")
    price.set_title("Two-second HeikinAshi source bars", loc="left", fontsize=11)
    osc.axhline(0, color="#64748b", linewidth=.8)
    osc.axhline(20, color="#00008b", linewidth=2.4, label="+20 / -20 pullback levels")
    osc.axhline(-20, color="#8b0000", linewidth=2.4)
    if not slow_clock:
        osc.plot(reference, color="#8b4513", linewidth=1.1, alpha=.8, label="Slow stochastic reference")
    if nested is not None:
        osc.plot(nested, color="#64748b", linewidth=1.2, linestyle="--", alpha=.8,
                 label="Previous v1 green: nested stochastic")
    osc.plot(fast, color="#16a34a", linewidth=1.6, label="Original HA body momentum")
    for i in range(1, len(cycle)):
        color = "#2563eb" if slope[i] > .1 else "#dc3545" if slope[i] < -.1 else "#94a3b8"
        osc.plot([i - 1, i], cycle[i - 1:i + 1], color=color, linewidth=2.6,
                 drawstyle="steps-post" if slow_clock else "default")
    cycle_label = "Completed 10s HA body momentum" if slow_clock else "Band-pass cycle"
    osc.plot([], [], color="#64748b", linewidth=2.6, label=cycle_label + ": blue rising, red falling, gray flat")
    for key, level in (("LoadedLong", -20), ("LoadedShort", 20)):
        positions = [i for i, row in enumerate(selected) if row[key] == "True"]
        osc.scatter(positions, [level] * len(positions), color="#f59e0b", s=20, zorder=5,
                    label="Loaded" if key == "LoadedLong" else None)
    for key, color, marker, label in (("Long", "#2563eb", "^", "LONG release"),
                                     ("Short", "#dc3545", "v", "SHORT release"),
                                     ("ReturnLong", "#d4a000", "s", "Return to cycle"),
                                     ("ReturnShort", "#d4a000", "s", None)):
        positions = [i for i, row in enumerate(selected) if row[key] == "True"]
        osc.scatter(positions, [fast[i] for i in positions], color=color, marker=marker,
                    edgecolor="white", s=75 if key in ("Long", "Short") else 45,
                    zorder=6, label=label)
    for ax in (price, osc):
        ax.axvline(100, color="#64748b", linewidth=.8, linestyle=":")
    osc.set_ylim(-108, 108)
    osc.set_ylabel("Signed oscillator points")
    osc.legend(loc="lower left", ncols=3, fontsize=8, framealpha=.95)
    ticks = list(range(0, len(selected), 20))
    osc.set_xticks(ticks, [datetime.fromisoformat(selected[i]["Time"]).strftime("%H:%M:%S") for i in ticks])
    osc.set_xlabel("Recorded chart time; equal spacing per bar")
    title = "10-second HA experiment v4" if slow_clock else "band-pass experiment v3"
    fig.suptitle("HeikinAshi-CFRN Slingshot — " + title, x=.07, ha="left", fontsize=18, fontweight="bold")
    fig.text(.07, .92, f"{selected[100]['Time']} · first chronological {args.direction} release after 100 preceding bars · default inputs",
             fontsize=10, color="#475569")
    if args.source_note:
        fig.text(.07, .89, args.source_note, fontsize=9, color="#92400e")
    fig.text(.07, .02, "Calculation preview; not a MultiCharts screenshot. Range-chart EMA eligibility and P&L untested. CFRN formula unverified.",
             fontsize=9, color="#475569")
    fig.tight_layout(rect=(.02, .045, .99, .91))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(args.output, dpi=150)
    svg = args.output.with_suffix(".svg")
    fig.savefig(svg)
    svg.write_text("\n".join(line.rstrip() for line in svg.read_text().splitlines()) + "\n")
    plt.close(fig)
    print(f"Selected {trigger.upper()}: {selected[100]['Time']}; {args.output}")


if __name__ == "__main__":
    main()
