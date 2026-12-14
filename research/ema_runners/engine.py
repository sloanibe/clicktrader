"""Matched single-contract replay. Entry eligibility uses completed bars."""

from dataclasses import dataclass

from research.pullback_runs.context import seconds


@dataclass(frozen=True)
class Model:
    geometry: str = "scaled"
    payoff: str = "fixed"
    stress: str = "base"
    restriction: str = "open"
    exit: str = "flip"
    risk: int = 0
    arm: int = 0
    lock: int = 2
    cushion: int = -1

    def goal(self, w):
        return w if self.payoff == "bar" else 7


def fill(x, i, d, first, m, before=0):
    b = x.bars
    goal = m.goal(x.width)
    shift = int(m.stress == "delay")
    start = i + 1 + shift
    if start >= len(b):
        return None
    # Higher costs with new net brackets vs holding existing chart orders.
    cost = 4 if m.stress in ("extra", "fee") else 3
    offset = 4 if m.stress == "extra" else 3
    entry = b[start].o + int(m.stress == "worse") * d
    risk = 2 * goal if first or m.risk == 0 else m.risk
    stop0 = offset - risk
    stop = stop0
    tp = goal + offset
    take = first or m.exit == "target"
    arm = m.arm or goal + 2
    # A recovery runner can protect the DAY goal after trading beyond it.
    floor = goal + cost - before

    def protect(move, stop):
        if move >= arm:
            stop = max(stop, m.lock)
        if m.cushion >= 0 and move >= floor + m.cushion:
            stop = max(stop, floor)
        return stop

    low = -cost
    count = 0

    def done(j, move, why):
        return {
            "j": j,
            "start": start,
            "entry": entry,
            "exit_px": entry + d * move,
            "net": move - cost,
            "reason": why,
            "low": min(low, move - cost),
            "end": b[j].time,
        }

    for j in range(start, len(b)):
        z = b[j]
        op = d * (z.o - entry)
        end = d * (z.c - entry)
        a, f = sorted((d * (z.h - entry), d * (z.l - entry)))
        if op <= stop:
            return done(j, op, "stop" if stop == stop0 else "protected")
        through = int(m.stress == "through")
        if take and op >= tp + through:
            return done(j, tp, "target")
        if not take:
            stop = protect(op, stop)
        if a <= stop:
            return done(j, stop, "stop" if stop == stop0 else "protected")
        low = min(low, a - cost)
        if take and f >= tp + through:
            return done(j, tp, "target")
        if j == len(b) - 1:
            return done(j, end, "bell")
        if take:
            continue
        stop = protect(f, stop)
        if end <= stop or (m.stress == "retrace" and a <= stop):
            return done(j, stop, "protected")
        count = count + 1 if z.body == -d else 0
        if m.exit == "flip":
            trigger = count >= 1 and end > 2
        elif m.exit == "two":
            trigger = count >= 2 and end > 2
        elif m.exit == "any":
            trigger = count >= 1
        elif m.exit == "color":
            trigger = z.color == -d and end > 2
        elif m.exit == "cross":
            trigger = d * (z.c - z.f) < 0 and end > 2
        elif m.exit == "net":
            trigger = count >= 1 and end > cost
        elif m.exit == "failed":
            trigger = (count >= 1 and end > 2) or d * (z.c - z.s) < 0
        else:
            raise ValueError(m.exit)
        if trigger:
            return done(j, d * (b[j + 1].o - entry), m.exit)
    raise RuntimeError("No exit")


def eligible(x, i, d, m, t, net):
    b = x.bars
    goal = m.goal(x.width)
    guard = m.restriction
    last = t[-1]
    lag = seconds(b[i]) - seconds(b[last["j"]])
    if guard == "open":
        return True
    if guard.startswith("budget"):
        cap = float(guard[6:]) * goal
        return net - (m.risk or 2 * goal) >= -cap
    if guard.startswith("cap"):
        return len(t) <= int(guard[3:])
    if guard.startswith("after"):
        return seconds(b[i]) - seconds(b[t[0]["j"]]) >= 60 * int(guard[5:])
    if guard.startswith("pause"):
        return last["net"] >= 0 or lag >= 60 * int(guard[5:])
    if guard.startswith("space"):
        return lag >= 60 * int(guard[5:])
    if guard.startswith("before"):
        return b[i].minute < 60 * int(guard[6:])
    if guard == "one_stop":
        return all(z["reason"] != "stop" for z in t[1:])
    if guard == "two_stops":
        return sum(z["reason"] == "stop" for z in t[1:]) < 2
    if guard == "new_side":
        return last["reason"] != "stop" or d != last["side"]
    if guard == "same":
        return d == t[0]["side"]
    if guard == "opposite":
        return d != t[0]["side"]
    if guard == "fresh":
        return any(z.color == -d and d * (z.f - z.s) <= 0 for z in b[last["j"] : i])
    if guard == "retest":
        return any(d * (z.c - z.s) <= 0 for z in b[last["j"] : i])
    if guard == "swing":
        return i - max(range(i - 1, i - 15, -1), key=lambda j: b[j].h if d == 1 else -b[j].l) == 2
    if guard == "body":
        return b[i].body == d and b[i - 1].body == b[i - 2].body == -d
    if guard == "second":
        return any(
            last["j"] < j < i and side == d and ema == 8 for j, side, ema in x.signals[m.geometry]
        )
    raise ValueError(guard)


def play(x, m, *, resolver=fill, prior_loss=None):
    net = low = 0
    t = []
    goal = m.goal(x.width)
    b = x.bars
    end = 600 if x.day == "2026-11-27" else 780
    hit = None
    if prior_loss is not None:
        assert prior_loss["net"] < 0
        t.append(prior_loss)
        net = prior_loss["net"]
        low = prior_loss["low"]
    for i, d, ema in x.signals[m.geometry]:
        first = not t
        if not first:
            if i <= t[-1]["j"] or ema != 8:
                continue
            if not eligible(x, i, d, m, t, net):
                continue
        if b[i].minute >= (min(660, end) if first else end):
            break
        if m.stress == "delay" and b[i + 1].minute >= (min(660, end) if first else end):
            break
        r = resolver(x, i, d, first, m, net)
        if r is None:
            break
        low = min(low, net + r["low"])
        net += r["net"]
        t.append(
            dict(
                day=x.day,
                width=x.width,
                source=x.source,
                number=len(t) + 1,
                i=i,
                side=d,
                bar=b[i].n,
                signal=b[i].time,
                ema=ema,
                cumulative=net,
                **r,
            )
        )
        # A fixed chart bracket hit still stops the day if the fee increased.
        if net >= goal:
            hit = seconds(b[r["j"]])
            break
        if first and r["net"] >= 0:
            break
    first_net = t[0]["net"] if t else 0
    runners = t[1:]
    return {
        "day": x.day,
        "width": x.width,
        "source": x.source,
        "goal": goal,
        "active": int(bool(t)),
        "idle": int(not t),
        "wins": int(bool(t) and t[0]["reason"] == "target"),
        "losses": int(first_net < 0),
        "recovered": int(hit is not None and first_net < 0),
        "hit": int(hit is not None),
        "early": int(hit is not None and hit <= 28800),
        "first": first_net,
        "runners": len(runners),
        "opportunity": int(bool(runners)),
        "later": sum(r["net"] for r in runners),
        "trades": len(t),
        "net": net,
        "low": low,
        "positive": int(net > 0),
        "negative": int(net < 0),
        "finish": hit,
    }, t


def metrics(rows):
    assert rows
    total = {
        k: sum(x[k] for x in rows)
        for k in [
            "active",
            "idle",
            "wins",
            "losses",
            "recovered",
            "hit",
            "early",
            "first",
            "runners",
            "opportunity",
            "later",
            "trades",
            "net",
            "positive",
            "negative",
        ]
    }
    return dict(
        days=len(rows),
        **total,
        worst=min(x["net"] for x in rows),
        trough=min(x["low"] for x in rows),
        best=max(x["net"] for x in rows),
    )
