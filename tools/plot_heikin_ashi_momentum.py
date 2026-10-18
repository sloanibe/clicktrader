#!/usr/bin/env python3
"""Plot the first chronological timing candidate after 50 replay bars.

Requires matplotlib. Input is the CSV from check_heikin_ashi_momentum.py.
Selection uses chronology, never future trade outcomes or a favorable trend.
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
    args = parser.parse_args()
    before, selected, after = deque(maxlen=50), None, 0
    with args.replay.open(newline="") as source:
        for row in csv.DictReader(source):
            if selected is None:
                if len(before) == 50 and row["Long"] == "True":
                    selected = list(before) + [row]
                else:
                    before.append(row)
            else:
                selected.append(row)
                after += 1
                if after == 40:
                    break
    if selected is None:
        raise SystemExit("No timing candidate with 50 preceding bars.")
    values = lambda key: [float(r[key]) for r in selected]
    o, h, l, c = (values(key) for key in ("Open", "High", "Low", "Close"))
    m, s = values("Momentum"), values("Signal")
    # Match the indicator: warm-up bars have no visible oscillator values.
    for i, row in enumerate(selected):
        if row["Ready"] != "True":
            m[i] = s[i] = float("nan")
    fig, (price, osc) = plt.subplots(2, 1, sharex=True, figsize=(13, 7.5),
                                   gridspec_kw={"height_ratios": [1.25, 1]})
    for ax in (price, osc):
        ax.set_facecolor("#f4f6f8")
        ax.grid(alpha=.18)
        ax.spines[["top", "right"]].set_visible(False)
    for i in range(len(selected)):
        color = "#2463eb" if c[i] >= o[i] else "#dc3545"
        price.vlines(i, l[i], h[i], color=color, linewidth=1)
        price.add_patch(Rectangle((i - .32, min(o[i], c[i])), .64,
                                  max(abs(c[i] - o[i]), .005), facecolor=color))
    price.autoscale_view()
    price.set_ylabel("Synthetic HA price")
    price.set_title("Two-second HeikinAshi candles", loc="left", fontsize=11)
    colors = ["#94a3b8" if abs(x) <= 15 else "#93b4ee" if x > 0 else "#e8a4ab" for x in m]
    osc.bar(range(len(m)), m, color=colors, width=.8, alpha=.7)
    osc.axhspan(-15, 15, color="#64748b", alpha=.08)
    osc.axhline(0, color="#64748b", linewidth=.7)
    for level in (20, -20):
        osc.axhline(level, color="#15803d" if level > 0 else "#b91c1c", linewidth=.8, linestyle="--")
    osc.plot(m, color="#2563eb", linewidth=1.8, label="Momentum")
    osc.plot(s, color="#c28b00", linewidth=1.6, label="Signal")
    armed = [i for i, r in enumerate(selected) if r["ArmedLong"] == "True"]
    longs = [i for i, r in enumerate(selected) if r["Long"] == "True"]
    osc.scatter(armed, [15] * len(armed), color="#f59e0b", s=22, zorder=5, label="Pause armed")
    osc.scatter(longs, [m[i] for i in longs], color="#16a34a", edgecolor="white", s=75,
                zorder=6, label="LONG timing")
    osc.annotate("First selected recovery", (50, m[50]), xytext=(52, 68),
                 arrowprops={"arrowstyle": "->", "color": "#166534"}, color="#166534", fontsize=9)
    osc.set_ylim(-80, 85)
    osc.set_ylabel("Body momentum")
    osc.legend(loc="lower left", ncols=4, fontsize=9, framealpha=.95)
    ticks = list(range(0, len(selected), 15))
    osc.set_xticks(ticks, [datetime.fromisoformat(selected[i]["Time"]).strftime("%H:%M:%S") for i in ticks])
    osc.set_xlabel("Chart time (Pacific)")
    fig.suptitle("RangeBar-HeikinAshi Momentum", x=.07, ha="left", fontsize=17, fontweight="bold")
    date = selected[50]["Time"][:10]
    fig.text(.07, .915, f"MESU26 · {date} · first chronological candidate after 50 bars · default inputs", fontsize=10, color="#475569")
    fig.text(.07, .02, "Calculation preview only. Range-chart EMA eligibility and trade outcomes have not been evaluated.", fontsize=10, color="#475569")
    fig.tight_layout(rect=(.02, .045, .99, .91))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(args.output, dpi=160)
    fig.savefig(args.output.with_suffix(".svg"))
    svg = args.output.with_suffix(".svg")
    svg.write_text("\n".join(line.rstrip() for line in svg.read_text().splitlines()) + "\n")
    print(f"Preview: {args.output}; selected recovery {selected[50]['Time']}")


if __name__ == "__main__":
    main()
