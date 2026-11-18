#!/usr/bin/env python3
"""Plot the first causal channel selection after a date, without inspecting outcomes.

Requires matplotlib. Uses actual production-engine replay values. The selection
bar chooses a NEXT-bar target; the plotted channel keeps its existing history.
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
    parser.add_argument("--after", type=datetime.fromisoformat, default=datetime(2026, 8, 24))
    parser.add_argument("--direction", choices=("long", "short"), default="long")
    args = parser.parse_args()
    side = 1 if args.direction == "long" else -1
    before, chosen = deque(maxlen=55), None
    with args.replay.open(newline="") as source:
        for row in csv.DictReader(source):
            if chosen is None:
                qualifies = (len(before) == 55 and row["Ready"] == "True" and
                             datetime.fromisoformat(row["Time"]) >= args.after and
                             int(row["Direction"]) == side and row["SelectionChanged"] == "True" and
                             abs(float(row["NextTargetFactor"]) - 1) > .01)
                if qualifies:
                    chosen = list(before) + [row]
                else:
                    before.append(row)
            else:
                chosen.append(row)
                if len(chosen) == 106:
                    break
    if not chosen:
        raise SystemExit("No qualifying causal adaptation found")
    values = lambda key: [float(row[key]) for row in chosen]
    x = list(range(-55, len(chosen) - 55))
    o, h, l, c = (values(key) for key in ("Open", "High", "Low", "Close"))
    upper, lower, mid = (values(key) for key in ("Upper", "Lower", "Midpoint"))
    fig, (price, speed) = plt.subplots(2, 1, figsize=(13.5, 8), sharex=True,
                                      gridspec_kw={"height_ratios": [3.2, 1]})
    fig.set_facecolor("white")
    for ax in (price, speed):
        ax.set_facecolor("#f5f7fa")
        ax.grid(alpha=.18)
        ax.spines[["top", "right"]].set_visible(False)
        ax.axvline(0, color="#9ca3af", linewidth=1, linestyle=":")
    for i, position in enumerate(x):
        color = "#2563eb" if c[i] >= o[i] else "#dc2626"
        price.vlines(position, l[i], h[i], color=color, linewidth=.9)
        price.add_patch(Rectangle((position - .3, min(o[i], c[i])), .6,
                                  max(abs(c[i] - o[i]), .001), facecolor=color))
    price.fill_between(x, lower, upper, color="#93c5fd", alpha=.22)
    price.plot(x, upper, color="#1d4ed8", linewidth=1.6, label="Adaptive high")
    price.plot(x, lower, color="#dc2626", linewidth=1.6, label="Adaptive low")
    price.plot(x, mid, color="#111827", linewidth=2.2, label="24 midpoint EMA")
    price.plot(x, values("Fixed8Upper"), color="#64748b", linewidth=.9, linestyle="--", label="Fixed 8/8 channel")
    price.plot(x, values("Fixed8Lower"), color="#64748b", linewidth=.9, linestyle="--")
    price.set_title("HighLowMidpointOptimized — %s-side adaptation" % args.direction, loc="left", fontsize=14, pad=15)
    price.set_ylabel("Chart price")
    price.legend(loc="upper left", ncols=4, fontsize=8)
    speed.axhspan(4, 16, color="#dbeafe", alpha=.4)
    speed.plot(x, values("HighPeriod"), color="#7c3aed", linewidth=1.8, label="Effective channel period")
    speed.step(x, [8 * factor for factor in values("NextTargetFactor")], where="post",
               color="#64748b", linewidth=1, linestyle=":", label="Target for next bar")
    speed.axhline(8, color="#94a3b8", linewidth=.8, linestyle="--")
    speed.set_ylim(3.5, 16.5)
    speed.set_yticks([4, 8, 12, 16])
    speed.set_ylabel("EMA period")
    speed.set_xlabel("Range bars relative to selection at " + chosen[55]["Time"])
    speed.legend(loc="upper left", fontsize=8, ncols=2)
    fig.text(.085, .012, "First qualifying selection after %s; example selection does not use later outcomes. Current-bar lines can move live." % args.after.date(), fontsize=8, color="#475569")
    fig.tight_layout(rect=(0, .035, 1, 1))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(args.output, dpi=160)
    fig.savefig(args.output.with_suffix(".svg"))
    print("Plotted selection:", chosen[55]["Time"], "next target", 8 * float(chosen[55]["NextTargetFactor"]))


if __name__ == "__main__":
    main()
