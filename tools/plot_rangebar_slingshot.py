#!/usr/bin/env python3
"""Plot first chronological raw-range release with 60 preceding replay bars.

Requires matplotlib. Selection does not use future trade outcomes.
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
    parser.add_argument("--direction", choices=("long", "short"), default="long")
    args = parser.parse_args()
    before, selected, after = deque(maxlen=60), None, 0
    trigger = "Long" if args.direction == "long" else "Short"
    with args.replay.open(newline="") as source:
        for row in csv.DictReader(source):
            if selected is None:
                if len(before) == 60 and row[trigger] == "True":
                    selected = list(before) + [row]
                else:
                    before.append(row)
            else:
                selected.append(row)
                after += 1
                if after == 35:
                    break
    if selected is None:
        raise SystemExit("No release with 60 preceding bars.")
    values = lambda key: [float(row[key]) for row in selected]
    o, h, l, c = (values(key) for key in ("Open", "High", "Low", "Close"))
    fast, cycle, ema8, ema24 = (values(key) for key in ("Fast", "Cycle", "Ema8", "Ema24"))
    for i, row in enumerate(selected):
        if row["Ready"] != "True":
            fast[i] = cycle[i] = float("nan")
    fig, (price, osc) = plt.subplots(2, 1, sharex=True, figsize=(13, 7.5),
                                   gridspec_kw={"height_ratios": [1.15, 1]})
    for ax in (price, osc):
        ax.set_facecolor("#f4f6f8")
        ax.grid(alpha=.18)
        ax.spines[["top", "right"]].set_visible(False)
    for i in range(len(selected)):
        color = "#2563eb" if c[i] >= o[i] else "#dc3545"
        price.vlines(i, l[i], h[i], color=color, linewidth=1)
        price.add_patch(Rectangle((i - .32, min(o[i], c[i])), .64,
                                  max(abs(c[i] - o[i]), .005), facecolor=color))
    price.plot(ema8, color="#c59a00", linewidth=1.5, label="8 EMA")
    price.plot(ema24, color="#111827", linewidth=2, label="24 EMA")
    price.autoscale_view()
    price.legend(loc="upper left", ncols=2, fontsize=9)
    price.set_ylabel("Chart price")
    price.set_title("Raw four-tick range bars and the indicator's close-based EMAs", loc="left", fontsize=11)
    osc.axhline(0, color="#64748b", linewidth=.8)
    for level in (-20, 20):
        osc.axhline(level, color="#ff00ff" if level > 0 else "#00ffff", linewidth=1.8)
    osc.plot(fast, color="#16a34a", linewidth=1.8, label="Fast price momentum")
    for i in range(1, len(cycle)):
        color = "#2563eb" if cycle[i] >= 8 else "#dc3545" if cycle[i] <= -8 else "#94a3b8"
        osc.plot([i - 1, i], cycle[i - 1:i + 1], color=color, linewidth=2.6)
    osc.plot([], [], color="#64748b", linewidth=2.6, label="Directional cycle (blue/red)")
    for key, level in (("LoadedLong", -20), ("LoadedShort", 20)):
        positions = [i for i, row in enumerate(selected) if row[key] == "True"]
        osc.scatter(positions, [level] * len(positions), color="#f59e0b", s=18, zorder=5,
                    label="Loaded" if key == "LoadedLong" else None)
    for key, color, marker, label in (("Long", "#2563eb", "^", "LONG release"),
                                     ("Short", "#dc3545", "v", "SHORT release"),
                                     ("ReturnLong", "#d4a000", "s", "Return to cycle"),
                                     ("ReturnShort", "#d4a000", "s", None)):
        positions = [i for i, row in enumerate(selected) if row[key] == "True"]
        osc.scatter(positions, [fast[i] for i in positions], color=color, marker=marker,
                    edgecolor="white", s=80 if key in ("Long", "Short") else 50,
                    zorder=6, label=label)
    osc.annotate(f"{trigger.upper()} release after EMA {selected[60]['EntryEma']} contact",
                 (60, fast[60]), xytext=(62, 66 if trigger == "Short" else -65), fontsize=9,
                 arrowprops={"arrowstyle": "->", "color": "#475569"}, color="#334155")
    osc.set_ylim(-80, 85)
    osc.set_ylabel("Range-normalized momentum")
    osc.legend(loc="upper left", ncols=3, fontsize=8, framealpha=.92)
    ticks = list(range(0, len(selected), 20))
    osc.set_xticks(ticks, [datetime.fromisoformat(selected[i]["Time"]).strftime("%H:%M:%S") for i in ticks])
    osc.set_xlabel("Range-bar positions; labels show chart time (Pacific)")
    fig.suptitle("RangeBar Slingshot", x=.07, ha="left", fontsize=18, fontweight="bold")
    fig.text(.07, .915, f"MESU26 · {selected[60]['Time'][:10]} · first chronological {args.direction} release after 60 bars · default inputs",
             fontsize=10, color="#475569")
    fig.text(.07, .02, "Calculation preview. EMA context included; fills and P&L untested. Gold marks oscillator convergence, not a measured profit.",
             fontsize=9, color="#475569")
    fig.tight_layout(rect=(.02, .045, .99, .91))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(args.output, dpi=160)
    fig.savefig(args.output.with_suffix(".svg"))
    svg = args.output.with_suffix(".svg")
    svg.write_text("\n".join(line.rstrip() for line in svg.read_text().splitlines()) + "\n")
    print(f"Preview: {args.output}; selected {args.direction} release {selected[60]['Time']}, EMA {selected[60]['EntryEma']}")


if __name__ == "__main__":
    main()
