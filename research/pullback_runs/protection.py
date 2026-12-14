"""Sensitivity of the two original entry families to runner protection."""

import json
from functools import lru_cache
from itertools import product

import pandas as pd

from .context import HERE, OUT, SPECIAL, load, log
from .focused import rule_sets
from .replay import Plan, resolve, session, subset, summary


def compare(st, sets):
    @lru_cache(None)
    def cached(day, i, d, first, p):
        return resolve(st.days[day], i, d, first, p)

    grid = []
    daily = []
    ledger = []
    for method in ["original", "both_then_fast", "active8", "recorded"]:
        for guard, prot, stress in product(
            ["open", "budget", "remaining"],
            ["gross", "net", "trail"],
            ["base", "through", "extra", "both", "delay"],
        ):
            p = Plan(guard=guard, protect=prot, stress=stress)
            tag = {"method": method, "guard": guard, "protect": prot, "stress": stress}
            rows = []
            for day, b in st.days.items():
                if method not in sets[day]:
                    continue
                x, t = session(day, b, sets[day][method], method, p, cached)
                rows.append(x)
                if guard != "open":
                    assert x["low"] >= -28
                if stress == "base":
                    daily.append({**tag, **x})
                    ledger.extend({**tag, **z} for z in t)
            for group in ["all", "ordinary", "later", "native", "review", "rebuilt"]:
                sub = [
                    x
                    for x in rows
                    if group == "all"
                    or subset(x["day"]) == group
                    or (group == "ordinary" and x["day"] not in SPECIAL)
                    or (group == "native" and x["day"] >= "2026-11" and x["day"] not in SPECIAL)
                ]
                if sub:
                    grid.append({**tag, "group": group, **summary(sub)})
    df = pd.DataFrame(grid)
    df.to_csv(OUT / "protection.csv", index=False)
    pd.DataFrame(daily).to_csv(OUT / "protection_daily.csv", index=False)
    pd.DataFrame(ledger).to_csv(OUT / "protection_trades.csv", index=False)
    log("Checked daily loss budget, remaining risk, and runner breakeven or trail settings.")
    print(
        df.query('stress=="base"')
        .pivot(index=["method", "guard", "protect"], columns="group", values="net")
        .to_string()
    )


if __name__ == "__main__":
    study, _ = load()
    compare(study, rule_sets(study, json.loads((HERE / "cache/candidates.json").read_text())))
