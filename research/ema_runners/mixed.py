"""Separate chart widths for trade one and subsequent attempts, on paired dates."""

from bisect import bisect_right

import pandas as pd

from .build import OUT, log
from .data import load_all
from .engine import Model, play
from .study import mainset, summaries


def switch(a, b, m):
    # Use completion of the bar containing the stop as a conservative handoff.
    assert a.day == b.day and a.source == b.source and m.payoff == "fixed"
    result, t = play(a, m)
    if not result["losses"] or a.width == b.width:
        return result, t
    start = t[0]
    if a.events is None:
        j = bisect_right([z.time for z in b.bars], start["end"]) - 1
    else:
        j = bisect_right(b.events, a.events[start["j"]]) - 1
    r, book = play(b, m, prior_loss={**start, "j": j})
    for trade in book[1:]:
        assert trade["ema"] == 8 and trade["i"] > j
    return r, [start] + book[1:]


def mixed(main):
    by = {(x.day, x.width): x for x in main}
    grid = []
    daily = []
    for w1 in [7, 8, 9, 10]:
        for w2 in [7, 8, 9, 10]:
            dates = sorted(d for d, w in by if w == w1 and (d, w2) in by)
            for geometry in ["fixed", "scaled"]:
                for guard in ["open", "budget4"]:
                    for stress in ["base", "extra", "worse", "delay", "retrace", "fee"]:
                        spec = {
                            "first_width": w1,
                            "later_width": w2,
                            "geometry": geometry,
                            "guard": guard,
                            "stress": stress,
                        }
                        m = Model(geometry=geometry, restriction=guard, stress=stress)
                        rows = [switch(by[d, w1], by[d, w2], m)[0] for d in dates]
                        if stress == "base":
                            daily.extend(
                                {**spec, **{k: v for k, v in row.items() if k != "width"}}
                                for row in rows
                            )
                        for k, values in summaries(rows):
                            grid.append(dict(**spec, group=k, **values))
    df = pd.DataFrame(grid)
    df.to_csv(OUT / "mixed.csv", index=False)
    pd.DataFrame(daily).to_csv(OUT / "mixed_daily.csv", index=False)
    log(
        "Tested separate initial and runner bar sizes. Each handoff follows completion of the stopped bar."
    )
    print(
        df.query('group=="all" and stress=="base"')
        .pivot(index=["geometry", "guard", "first_width"], columns="later_width", values="net")
        .to_string()
    )


if __name__ == "__main__":
    mixed(mainset(load_all()))
