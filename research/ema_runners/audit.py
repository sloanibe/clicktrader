"""Follow the time-ordered ask updates on the reconstructed portion."""

import pandas as pd

from .build import OUT, log
from .data import load_all
from .engine import Model, metrics, play
from .filters import alter, inspect


def tape_fill(x, i, d, first, m, before=0):
    # The chart signal is available at event i, the ask breaking the bar.
    # Synthetic chart opens may differ from that price after gaps.
    b, e, a = x.bars, x.events, x.tape
    q = int(e[i])
    start = q
    if m.stress == "second":
        t = a[q, 1]
        while q <= e[-1] and a[q, 1] == t:
            q += 1
    if q > e[-1]:
        return None
    entry = int(a[q, 2])
    g = m.goal(x.width)
    stop0 = 3 - 2 * g
    stop = stop0
    low = -3

    def done(j, move, why):
        return {
            "start": i + 1,
            "j": j,
            "entry": entry,
            "exit_px": entry + d * move,
            "net": move - 3,
            "reason": why,
            "low": min(low, move - 3),
            "end": b[j].time,
            "slip": d * (entry - b[i + 1].o),
            "event": start,
        }

    q += 1
    for j in range(i + 1, len(b)):
        if e[j] < q:
            continue
        while q <= e[j]:
            move = d * (int(a[q, 2]) - entry)
            low = min(low, move - 3)
            if move <= stop:
                return done(j, move, "stop" if stop == stop0 else "protected")
            if first and move >= g + 3 + int(m.stress == "through"):
                return done(j, g + 3, "target")
            if not first and move >= g + 2:
                stop = max(stop, 2)
            if not first and m.cushion >= 0 and move >= g + 3 - before + m.cushion:
                stop = max(stop, g + 3 - before)
            q += 1
        if not first and b[j].body == -d and d * (b[j].c - entry) > 2:
            return done(j, move, "flip")
    return done(len(b) - 1, d * (int(a[e[-1], 2]) - entry), "bell")


def audit(samples):
    grid = []
    trades = []
    for w in [7, 8, 9, 10]:
        base = [x for x in samples if x.width == w and x.source == "ask"]
        for key, guard in [
            ("all", "open"),
            ("slow_two", "budget4"),
            ("both_speed", "before11"),
            ("both_body", "before11"),
        ]:
            subs = [alter(x, key, inspect(x)) for x in base]
            for payoff in ["fixed", "bar"]:
                for stress in ["base", "through", "second"]:
                    m = Model(payoff=payoff, stress=stress, restriction=guard)
                    spec = {
                        "width": w,
                        "filter": key,
                        "guard": guard,
                        "payoff": payoff,
                        "stress": stress,
                    }
                    records = []
                    book = []
                    for x in subs:
                        r, t = play(x, m, resolver=tape_fill)
                        records.append(r)
                        book.extend(t)
                    trades.extend({**spec, **t} for t in book)
                    grid.append(
                        dict(**spec, changed=sum(z["slip"] != 0 for z in book), **metrics(records))
                    )
    pd.DataFrame(trades).to_csv(OUT / "ask_trades.csv", index=False)
    tab = pd.DataFrame(grid)
    tab.to_csv(OUT / "ask_check.csv", index=False)
    log("Confirmed fills directly against the reconstructed sample’s ask updates at all four widths.")
    print(
        tab.query('payoff=="fixed" and (width==7 or filter=="all")')[
            ["width", "filter", "guard", "stress", "changed", "wins", "hit", "later", "net"]
        ].to_string(index=False)
    )


if __name__ == "__main__":
    audit(load_all())
