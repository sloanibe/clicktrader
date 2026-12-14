"""One fixed first bracket followed by same-size EMA pullback runners."""

import json
from dataclasses import dataclass, replace
from functools import lru_cache

import pandas as pd

from .context import HERE, OUT, SPECIAL, load, log, seconds


@dataclass(frozen=True)
class Plan:
    risk: int = 14  # first loss including assumed costs
    runner_risk: int = 14
    exit: str = "flip"
    guard: str = "budget"  # cannot put the day below -28 on a planned stop
    stress: str = "base"
    chart_stop: bool = False
    morning: bool = False
    protect: str = "gross"
    chart_target: bool = False  # first bracket quoted in chart ticks

    @property
    def cost(self):
        return 4 if self.stress in ("extra", "both") else 3


def resolve(b, i, d, first, p):
    # Net distances are expressed in ticks relative to the chart entry.
    # Market exits on a signal use the following open. Protective stops
    # and resting first targets can fill intrabar. Stop gets priority.
    cost = p.cost
    start = i + 1 + int(p.stress == "delay")
    if start >= len(b):
        return None
    entry = b[start].o
    stop = -14 if p.chart_stop else cost - (p.risk if first else p.runner_risk)
    stop0 = stop
    protection = cost if p.protect == "net" else 2

    def trail(move, current):
        if p.protect == "trail":
            return max(current, min(2, move - 14))
        return max(current, protection) if move >= 9 else current

    tp = 7 if first and p.chart_target else 7 + cost
    limit = first or p.exit == "target"
    through = int(p.stress in ("through", "both"))
    low = -cost
    opposites = 0

    def close(k, move, why):
        return {
            "start": start,
            # The next open shares the decision bar's boundary timestamp.
            # j controls signal eligibility, fill_bar identifies the price source.
            "j": k,
            "fill_bar": k + int(why in ("flip", "ema8", "two")),
            "entry": entry / 4,
            "price_out": (entry + d * move) / 4,
            "net": move - cost,
            "reason": why,
            "low": min(low, move - cost),
            "stop_dist": -stop0,
            "target": tp if limit else None,
        }

    for j in range(start, len(b)):
        z = b[j]
        op = d * (z.o - entry)
        end = d * (z.c - entry)
        adverse, fav = sorted([d * (z.h - entry), d * (z.l - entry)])
        if op <= stop:
            return close(j, op, "stop" if stop == stop0 else "protected")
        if limit and op >= tp + through:
            return close(j, tp, "target")
        if not limit:
            stop = trail(op, stop)
        if adverse <= stop:
            return close(j, stop, "stop" if stop == stop0 else "protected")
        low = min(low, adverse - cost)
        if limit and fav >= tp + through:
            return close(j, tp, "target")
        if j == len(b) - 1:
            return close(j, end, "bell")
        if limit:
            continue
        # Original runner protects gross breakeven after a +7 move on the exit
        # quote. Using a fixed 9 chart ticks also in stress keeps orders comparable.
        stop = trail(fav, stop)
        if end <= stop:
            return close(j, stop, "protected")
        opposite = z.body == -d
        opposites = opposites + 1 if opposite else 0
        if p.exit == "flip":
            trigger = opposite
        elif p.exit == "two":
            trigger = opposites >= 2
        elif p.exit == "ema8":
            trigger = d * (z.c - z.f) < 0
        else:
            raise ValueError(p.exit)
        if trigger and end > 2:
            return close(j, d * (b[j + 1].o - entry), p.exit)
    raise AssertionError("unclosed trade")


def session(day, b, sig, rule, p, resolve_one):
    ledger = []
    net = worst = 0
    last = -1
    goal = None
    close = 600 if day == "2026-11-27" else 780
    for i, d, ema in sig:
        first = not ledger
        policy = p
        if net >= 7 or (ledger and ledger[0]["net"] >= 0):
            break
        if not first:
            if p.guard == "first" or (p.guard == "two" and len(ledger) >= 2):
                break
            planned = 14 + p.cost if p.chart_stop else p.runner_risk
            if p.guard == "budget" and net - planned < -28:
                break
            if p.guard == "remaining":
                room = min(planned, 28 + net)
                if room < 7:
                    break
                policy = replace(p, runner_risk=room)
        limit = min(660, close) if first or p.morning else close
        if i <= last or b[i].minute < 390:
            continue
        if b[i].minute >= limit:
            break
        if p.stress == "delay" and (i + 1 >= len(b) or b[i + 1].minute >= limit):
            break
        r = resolve_one(day, i, d, first, policy)
        if r is None:
            break
        last = r["j"]
        worst = min(worst, net + r["low"])
        net += r["net"]
        if net >= 7:
            goal = seconds(b[last])
        ledger.append(
            dict(
                day=day,
                method=rule,
                number=len(ledger) + 1,
                ema=ema,
                side=d,
                i=i,
                bar=b[i].n,
                time=b[i].time,
                exit_time=b[last].time,
                cumulative=net,
                day_low=worst,
                **r,
            )
        )
    initial = ledger[0]["net"] if ledger else 0
    return {
        "day": day,
        "method": rule,
        "active": int(bool(ledger)),
        "first": initial,
        "win": int(initial >= 7),
        "first_loss": int(initial < 0),
        "recovered": int(initial < 0 and net >= 7),
        "goal": int(net >= 7),
        "early": int(goal is not None and goal <= 8 * 3600),
        "finish": goal,
        "trades": len(ledger),
        "net": net,
        "runner_net": net - initial,
        "low": worst,
        "positive": int(net > 0),
        "negative": int(net < 0),
    }, ledger


def summary(rows):
    rows = sorted(rows, key=lambda r: r["day"])

    def total(k):
        return sum(x[k] for x in rows)

    curve = peak = draw = 0
    for x in rows:
        draw = max(draw, peak - curve - x["low"])
        curve += x["net"]
        peak = max(curve, peak)
    return dict(
        days=len(rows),
        **{
            k: total(k)
            for k in [
                "active",
                "win",
                "first_loss",
                "recovered",
                "goal",
                "early",
                "trades",
                "first",
                "runner_net",
                "net",
                "positive",
                "negative",
            ]
        },
        worst=min(x["net"] for x in rows),
        low=min(x["low"] for x in rows),
        drawdown=draw,
    )


def subset(day):
    if day in SPECIAL:
        return "review"
    if day < "2026-11":
        return "rebuilt"
    if day <= "2026-11-12":
        return "logged"
    return "later"


def run(study, sets):
    @lru_cache(None)
    def result(day, i, d, first, p):
        return resolve(study.days[day], i, d, first, p)

    plans = [
        ("first_only", Plan(guard="first")),
        ("fixed_again", Plan(exit="target")),
        ("uncapped", Plan(guard="open")),
        ("one_runner", Plan(guard="two")),
        ("flip", Plan()),
        ("two", Plan(exit="two")),
        ("ema8", Plan(exit="ema8")),
        ("chart14", Plan(chart_stop=True, guard="two")),
        ("morning", Plan(morning=True)),
    ]
    cases = []
    for risk in [14, 7]:
        for name, p in plans:
            if p.chart_stop and risk != 14:
                continue
            cases.append((name, replace(p, risk=risk)))
        for runner in ("flip", "two", "ema8"):
            for stress in ("through", "extra", "both", "delay"):
                cases.append((runner, Plan(risk=risk, exit=runner, stress=stress)))
    grid = []
    days = []
    trades = []
    for method in ["original", "fast", "slow", "shape", "learned", "selective", "recorded"]:
        for name, p in cases:
            rows = []
            tag = {"method": method, "plan": name, "risk": p.risk, "stress": p.stress}
            for day, b in study.days.items():
                if method not in sets[day]:
                    continue
                row, ledger = session(day, b, sets[day][method], method, p, result)
                rows.append(row)
                days.append({**tag, "group": subset(day), **row})
                if p.stress == "base":
                    trades.extend({**tag, "group": subset(day), **t} for t in ledger)
            for group in ["all", "ordinary", "native", "review", "rebuilt", "logged", "later"]:
                chosen = [
                    r
                    for r in rows
                    if group == "all"
                    or group == subset(r["day"])
                    or (group == "ordinary" and r["day"] not in SPECIAL)
                    or (group == "native" and r["day"] >= "2026-11" and r["day"] not in SPECIAL)
                ]
                if chosen:
                    grid.append({**tag, "group": group, **summary(chosen)})
        log("Replayed", method, "on eligible sessions, first targets and separate runner rules.")
    pd.DataFrame(grid).to_csv(OUT / "scorecard.csv", index=False)
    pd.DataFrame(days).to_csv(OUT / "daily.csv", index=False)
    pd.DataFrame(trades).to_csv(OUT / "trades.csv", index=False)
    return pd.DataFrame(grid)


if __name__ == "__main__":
    st, _ = load()
    signals = json.loads((HERE / "cache" / "candidates.json").read_text())
    z = run(st, signals)
    print(
        z.query(
            "stress=='base' & plan=='flip' & group in ('ordinary','all','logged','later')"
        ).to_string(index=False)
    )
