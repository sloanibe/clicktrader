"""Vary the initial stop on the same first signals. Audit chart vs net ticks."""

import json
from functools import lru_cache

import pandas as pd

from .context import HERE, OUT, SPECIAL, load, log
from .focused import rule_sets
from .replay import Plan, resolve, session, summary


def check(st, sets):
    @lru_cache(None)
    def cached(day, i, d, first, p):
        return resolve(st.days[day], i, d, first, p)

    results = []
    paired = []
    for name in ["original", "both_then_fast", "active8", "recorded"]:
        for basis in ["net", "chart"]:
            # Chart target of seven yields four net. It ends a winning day even
            # though it cannot reach the seven NET goal on the first trade.
            for dist in range(7, 17) if basis == "net" else [7, 14, 16]:
                for guard in ["first", "two", "budget", "open"]:
                    if basis == "chart" and guard != "first":
                        continue
                    chart = basis == "chart"
                    p = Plan(guard=guard, risk=dist + 3 * chart, chart_target=chart)
                    tag = {"rule": name, "basis": basis, "stop": dist, "guard": guard}
                    rows = []
                    for day, b in st.days.items():
                        if name not in sets[day]:
                            continue
                        x, t = session(day, b, sets[day][name], name, p, cached)
                        rows.append(x)
                        if guard == "first" and t:
                            paired.append({**tag, **t[0]})
                    for group in ["all", "ordinary", "review"]:
                        sub = [
                            x
                            for x in rows
                            if group == "all" or (x["day"] in SPECIAL) == (group == "review")
                        ]
                        if sub:
                            results.append(
                                {
                                    **tag,
                                    "group": group,
                                    "first_targets": sum(x["first"] > 0 for x in sub),
                                    **summary(sub),
                                }
                            )
    df = pd.DataFrame(results)
    df.to_csv(OUT / "distances.csv", index=False)
    first = pd.DataFrame(paired)
    first.to_csv(OUT / "paired.csv", index=False)
    assert first.groupby(["rule", "day"]).i.nunique().max() == 1
    log("Same first signals verified for all stop distances. Compared chart and after-cost brackets.")
    print(
        df.query('group=="all" and rule=="original" and guard=="first"')[
            ["basis", "stop", "active", "first_targets", "first"]
        ].to_string(index=False)
    )
    print(
        df.query('group=="all" and basis=="net" and guard in ("open","two","budget")')
        .pivot(index=["rule", "guard"], columns="stop", values="net")
        .to_string()
    )


if __name__ == "__main__":
    st, _ = load()
    check(st, rule_sets(st, json.loads((HERE / "cache/candidates.json").read_text())))
