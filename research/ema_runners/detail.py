"""Stability and day-by-day analysis on the selected, previously viewed sessions."""

from dataclasses import replace

import pandas as pd

from research.pullback_runs.context import feature

from .build import OUT, log
from .data import load_all
from .engine import Model, play
from .filters import alter, inspect
from .study import mainset, summaries


def detail(main):
    rows = []
    trades = []
    grid = []
    effects = []
    sub = [x for x in main if x.width == 7]
    policies = [
        ("original", "all", Model()),
        ("fixed_again", "all", Model(exit="target")),
        ("body", "both_body", Model()),
        ("two", "slow_two", Model()),
        ("pace", "both_speed", Model()),
        ("budget", "all", Model(restriction="budget4")),
        ("two_budget", "slow_two", Model(restriction="budget4")),
        ("body_budget", "both_body", Model(restriction="budget4")),
        ("body_fixed", "both_body", Model(exit="target")),
        ("body_runners", "both_body", Model(restriction="body")),
        ("before11", "all", Model(restriction="before11")),
    ]
    for key in ["all", "both_body"]:
        for cushion in [1, 3, 7]:
            policies.append((key + "_floor" + str(cushion), key, Model(cushion=cushion)))
    # One-factor checks of neighboring paces and body definitions.
    for n in [180, 240, 360, 420, 480, 600]:
        policies.append(("pace" + str(n), n, Model()))
    prepared = [(x, inspect(x)) for x in sub]
    for name, key, m in policies:
        filtered = []
        for x, c in prepared:
            if isinstance(key, int):
                c = [(s, {"speed": feature(x.bars, s[0], s[1])["sec20"] <= key}) for s, f in c]
                f = alter(x, "both_speed", c)
            else:
                f = alter(x, key, c)
            filtered.append(f)
        for stress in ["base", "delay", "worse", "extra", "fee", "through", "retrace"]:
            days = []
            for x in filtered:
                r, t = play(x, replace(m, stress=stress))
                days.append(r)
                if stress == "base":
                    rows.append(
                        dict(
                            policy=name,
                            **r,
                            initial=t[0]["ema"] if t else 0,
                            first_time=t[0]["signal"] if t else "",
                            path=" ".join(str(z["net"]) for z in t),
                        )
                    )
                    for z in t:
                        v = feature(x.bars, z["i"], z["side"])
                        trades.append(
                            dict(
                                policy=name,
                                **z,
                                entry_price=z["entry"] / 4,
                                exit_price=z["exit_px"] / 4,
                                opposing=v["opposing"],
                                body=v["body"],
                                pace=v["sec20"],
                            )
                        )
            for group, values in summaries(days):
                grid.append(dict(policy=name, stress=stress, group=group, **values))
    daily = pd.DataFrame(rows)
    full = pd.DataFrame(grid)
    full.to_csv(OUT / "policies.csv", index=False)
    daily.to_csv(OUT / "days.csv", index=False)
    pd.DataFrame(trades).to_csv(OUT / "ledger.csv", index=False)
    df = daily.pivot(index="day", columns="policy", values="net")
    paired = df[["original", "fixed_again", "body", "pace", "two", "body_budget", "budget"]].copy()
    paired["runner_effect"] = df.original - df.fixed_again
    paired["body_effect"] = df.body - df.original
    paired["pace_effect"] = df.pace - df.original
    paired.to_csv(OUT / "paired.csv")
    for method, base in [
        ("original", None),
        ("body", None),
        ("pace", None),
        ("original", "fixed_again"),
        ("body", "original"),
        ("body", "body_fixed"),
        ("pace", "original"),
        ("two", "original"),
    ]:
        diff = df[method] - (df[base] if base else 0)
        effects.append(
            {
                "policy": method,
                "compare": base or "zero",
                "total": diff.sum(),
                "higher": (diff > 0).sum(),
                "equal": (diff == 0).sum(),
                "lower": (diff < 0).sum(),
                "biggest_day": diff.idxmax(),
                "biggest": diff.max(),
                "smallest": diff.min(),
                "without_best": diff.sum() - diff.max(),
                "without_worst": diff.sum() - diff.min(),
                "without_best_three": diff.sum() - diff.nlargest(3).sum(),
            }
        )
    pd.DataFrame(effects).to_csv(OUT / "influence.csv", index=False)
    log(
        "Completed comparisons on 56 dates. Recorded every first trade, runner, no-trade day and day-level difference."
    )
    print(
        full.query('group=="all" and stress=="base"')[
            [
                "policy",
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
        ].to_string(index=False)
    )
    print(pd.DataFrame(effects).to_string(index=False))


if __name__ == "__main__":
    detail(mainset(load_all()))
