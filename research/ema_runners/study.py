"""Predefined comparisons. The 7-tick ledger is checked before scoring other sizes."""

from dataclasses import asdict
from itertools import product

import pandas as pd

from research.pullback_runs.context import SPECIAL

from .build import OUT, log
from .data import PRIOR, load_all
from .engine import Model, metrics, play


def check(samples):
    prior = pd.read_csv(PRIOR / "focused_trades.csv").query(
        'rule=="both_then_fast" and guard=="open" and risk==14'
    )
    prior = prior[~prior.day.isin(SPECIAL)]
    ref = prior[["day", "time", "side", "ema", "net", "cumulative"]].to_records(index=False).tolist()
    new = [
        (t["day"], t["signal"], t["side"], t["ema"], t["net"], t["cumulative"])
        for x in samples
        if x.width == 7
        for t in play(x, Model())[1]
    ]
    assert sorted(new) == sorted(ref)
    log(
        "Matched all", len(new), "prior 7-tick trades by signal, side, EMA, profit and running total."
    )


def mainset(samples):
    dates = {x.day for x in samples if x.width == 7}
    main = [x for x in samples if x.width >= 7 and x.day in dates]
    for w in range(7, 11):
        assert {x.day for x in main if x.width == w} == {
            x.day for x in main if x.width == 7 and (w != 10 or x.source == "ask")
        }
    return main


def summaries(rows):
    assert all(x["day"] not in SPECIAL for x in rows)
    groups = {
        "all": rows,
        "ask": [x for x in rows if x["source"] == "ask"],
        "native": [x for x in rows if x["source"] == "native"],
    }
    return [(k, metrics(a)) for k, a in groups.items() if a]


def comparison(main):
    points = []
    daily = []
    book = []
    for w in range(7, 11):
        subs = [x for x in main if x.width == w]
        for shape, payoff, guard, stress in product(
            ("scaled", "fixed"),
            ("fixed", "bar"),
            ("open", "budget4"),
            ("base", "extra", "delay", "worse", "through", "fee", "retrace"),
        ):
            m = Model(geometry=shape, payoff=payoff, restriction=guard, stress=stress)
            spec = asdict(m)
            days = []
            for x in subs:
                a, t = play(x, m)
                days.append(a)
                daily.append({**spec, **a})
                if stress == "base":
                    book.extend({**spec, **r} for r in t)
            for group, vals in summaries(days):
                points.append(dict(width=w, **spec, group=group, **vals))
    pd.DataFrame(daily).to_csv(OUT / "size_daily.csv", index=False)
    pd.DataFrame(book).to_csv(OUT / "size_trades.csv", index=False)
    df = pd.DataFrame(points)
    df.to_csv(OUT / "sizes.csv", index=False)
    log("Matched comparisons for fixed and scaled geometry, goals and guards complete.")
    print(
        df.query(
            "geometry=='scaled' and restriction=='open' and stress=='base' and group in ['all','native','ask']"
        )
        .drop(columns=["arm", "lock", "risk", "geometry", "restriction", "stress", "exit"])
        .to_string(index=False)
    )


def other(samples):
    extras = []
    for w in [4, 5, 6, 9]:
        ds = [x for x in samples if x.width == w and (w != 9 or x.day == "2026-12-10")]
        for payoff in ["fixed", "bar"]:
            rows = [play(x, Model(payoff=payoff))[0] for x in ds]
            extras.append(
                dict(width=w, payoff=payoff, start=ds[0].day, end=ds[-1].day, **metrics(rows))
            )
    pd.DataFrame(extras).to_csv(OUT / "unmatched.csv", index=False)


if __name__ == "__main__":
    samples = load_all()
    check(samples)
    comparison(mainset(samples))
    other(samples)
