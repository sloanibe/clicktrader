"""Compared runner rules, always using the same 8/24 first trigger."""

from dataclasses import replace

import pandas as pd

from .build import OUT, log
from .engine import Model, play
from .study import check, load_all, mainset, summaries


def plans():
    # One-factor contrasts before any combinations. Keep risk at or below 14.
    guards = [
        "open",
        "budget4",
        "budget5",
        "budget6",
        "cap1",
        "cap2",
        "cap3",
        "cap4",
        "cap5",
        "one_stop",
        "two_stops",
        "same",
        "opposite",
        "new_side",
        "fresh",
        "retest",
        "swing",
        "body",
        "second",
        "before8",
        "before9",
        "before10",
        "before11",
        "before12",
    ]
    guards += [prefix + str(n) for prefix in ["after", "pause", "space"] for n in [5, 15, 30, 45, 60]]
    for g in guards:
        yield g, Model(restriction=g)
    for k in ["target", "any", "color", "cross", "two", "net", "failed"]:
        yield "exit_" + k, Model(exit=k)
    for n in [7, 8, 9, 10, 11, 12, 13]:
        yield "risk" + str(n), Model(risk=n)
    for n in [7, 8, 10, 11, 12, 14, 16, 18, 21, 28, 100000]:
        yield "arm" + str(n), Model(arm=n)
    for n in [0, 1, 3, 4, 5]:
        yield "lock" + str(n), Model(lock=n)


def evaluate(main, choices, name="runner"):
    grid = []
    daily = []
    trades = []
    first = {}
    for w in [7, 8, 9, 10]:
        subs = [x for x in main if x.width == w]
        for variant, m in choices:
            for stress in ["base", "worse", "extra", "fee", "delay", "retrace"]:
                rows = []
                for x in subs:
                    a, t = play(x, replace(m, stress=stress))
                    init = t[0] if t else None
                    assert first.setdefault((w, stress, x.day), init) == init
                    rows.append(a)
                    if stress == "base":
                        daily.append(dict(variant=variant, **a))
                        if w == 7:
                            trades.extend(dict(variant=variant, **r) for r in t[1:])
                for k, values in summaries(rows):
                    grid.append(dict(width=w, variant=variant, group=k, stress=stress, **values))
    df = pd.DataFrame(grid)
    df.to_csv(OUT / (name + ".csv"), index=False)
    pd.DataFrame(daily).to_csv(OUT / (name + "_daily.csv"), index=False)
    pd.DataFrame(trades).to_csv(OUT / (name + "_trades.csv"), index=False)
    log(
        "Compared",
        len(choices),
        "runner policies at each width. First trades verified for all six fill scenarios.",
    )
    return df


if __name__ == "__main__":
    main = mainset(load_all())
    check(main)
    df = evaluate(main, list(plans()))
    print(
        df.query('width==7 and group=="all" and stress=="base"')
        .nlargest(14, "net")
        .to_string(index=False)
    )
