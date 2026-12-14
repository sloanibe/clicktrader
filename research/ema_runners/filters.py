"""First entry selectivity. Preserve the original 8 EMA runner stream on every day."""

from dataclasses import replace

import pandas as pd

from research.pullback_runs.context import feature

from .build import OUT, log
from .data import load_all
from .engine import Model, play
from .study import mainset, summaries


def inspect(x):
    rows = []
    for i, d, ema in x.signals["scaled"]:
        z = x.bars[i]
        if z.minute >= 660:
            break
        f = feature(x.bars, i, d)
        test = {
            "two": f["opposing"] == 2,
            "direct": f["bars_since_peak"] == f["opposing"],
            "two_direct": f["opposing"] == 2 and f["bars_since_peak"] == 2,
            "thrust": f["peak_from24"] >= 3 * x.width,
            "slope8": f["ema8_rate"] > 0,
            "slope24": f["ema24_rate"] >= 0.75 * x.width / 7,
            "separation": f["sep"] >= x.width,
            "breakout": f["prior_break"] >= 2 * x.width,
            "close8": f["close8"] >= 0,
            "speed": f["sec20"] <= 300,
            "depth": f["pull_depth"] <= 2.5 * x.width,
            "body": z.body == d and x.bars[i - 1].body == x.bars[i - 2].body == -d,
        }
        rows.append(((i, d, ema), test))
    return rows


def alter(x, key, checks):
    sig = x.signals["scaled"]
    if key == "all":
        return x
    if key == "fast_only":
        init = next((t for t, features in checks if t[2] == 8), None)
    else:
        init = next(
            (
                t
                for t, features in checks
                if (t[2] == 8 and key.startswith("slow_")) or features[key.split("_", 1)[1]]
            ),
            None,
        )
    changed = [] if init is None else [init] + [t for t in sig if t[0] > init[0] and t[2] == 8]
    return replace(x, signals={"scaled": changed})


def compare(main):
    grid = []
    daily = []
    trades = []
    for w in [7, 8, 9, 10]:
        subs = [(x, inspect(x)) for x in main if x.width == w]
        cols = next(v[0][1].keys() for x, v in subs if v)
        tests = ["all", "fast_only"] + [scope + "_" + s for scope in ["slow", "both"] for s in cols]
        for key in tests:
            filtered = [alter(x, key, c) for x, c in subs]
            for guard in ["open", "budget4", "before11", "body"]:
                for stress in ["base", "worse", "extra", "delay", "fee", "retrace"]:
                    m = Model(restriction=guard, stress=stress)
                    rows = []
                    for x in filtered:
                        r, t = play(x, m)
                        rows.append(r)
                        if stress == "base" and w == 7:
                            daily.append(
                                dict(
                                    filter=key,
                                    guard=guard,
                                    initial=t[0]["ema"] if t else 0,
                                    signal=t[0]["signal"] if t else "",
                                    **r,
                                )
                            )
                            if guard == "open":
                                trades.extend(dict(filter=key, **s) for s in t)
                    for group, values in summaries(rows):
                        grid.append(
                            dict(
                                width=w, filter=key, guard=guard, stress=stress, group=group, **values
                            )
                        )
    df = pd.DataFrame(grid)
    df.to_csv(OUT / "filters.csv", index=False)
    pd.DataFrame(daily).to_csv(OUT / "filter_daily.csv", index=False)
    pd.DataFrame(trades).to_csv(OUT / "filter_trades.csv", index=False)
    log(
        "First-trade screen complete. Compared",
        len(tests),
        "first policies including the baseline and 8-only control.",
    )
    print(
        df.query('width==7 and guard=="open" and stress=="base" and group=="all"')
        .sort_values("net", ascending=False)[
            [
                "filter",
                "active",
                "wins",
                "recovered",
                "hit",
                "early",
                "first",
                "later",
                "net",
                "worst",
                "trough",
            ]
        ]
        .to_string(index=False)
    )


if __name__ == "__main__":
    compare(mainset(load_all()))
