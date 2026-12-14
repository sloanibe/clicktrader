"""Follow-up on selectivity, first entry versus runner eligibility, and runner value."""

import json
from functools import lru_cache

import pandas as pd

from .context import HERE, OUT, RECORDED, SPECIAL, feature, load, log, old, read
from .replay import Plan, resolve, session, subset, summary


def rule_sets(st, sets):
    # Preexisting 8-EMA rule with a pace gate, plus the two-to-three bar version.
    # Two simple restrictions based on the logged shape. No date-specific skips.
    for day, b in st.days.items():
        s = sets[day]
        for k, r in [
            ("active8", old.Rule("near", 8, angle=30, count=3, pace=300)),
            ("paced8", old.Rule("lab", 8, pace=300)),
        ]:
            s[k] = [(z.i, z.d, 8) for z in st.signals[day] if r.accepts(z)]
        clean = []
        for i, d, ema in s["original"]:
            f = feature(b, i, d)
            if f["opposing"] == f["bars_since_peak"] and f["opposing"] in (2, 3):
                clean.append((i, d, ema))
        s["clean"] = clean
        s["two_only"] = [t for t in clean if feature(b, t[0], t[1])["opposing"] == 2]
        # The first and subsequent streams can differ, but both stay trend following.
        for k, first, runner in [
            ("fast_then_both", "fast", "original"),
            ("both_then_fast", "original", "fast"),
            ("active_then_both", "active8", "original"),
            ("both_then_active", "original", "active8"),
            ("active_then_fast", "active8", "fast"),
            ("two_then_fast", "early_two", "fast"),
            ("clean_then_both", "clean", "original"),
        ]:
            initial = s[first][:1]
            s[k] = initial + [v for v in s[runner] if initial and v[0] > initial[0][0]]
    return sets


def focused(st, sets):
    @lru_cache(None)
    def cached(day, i, d, first, p):
        return resolve(st.days[day], i, d, first, p)

    grid = []
    days = []
    book = []
    for name in [
        "original",
        "fast",
        "clean",
        "two_only",
        "paced8",
        "active8",
        "fast_then_both",
        "both_then_fast",
        "active_then_both",
        "clean_then_both",
        "active_then_fast",
        "both_then_active",
        "early_two",
        "two_then_fast",
    ]:
        for guard in ["open", "budget", "two", "first"]:
            for risk in [14, 7]:
                for stress in ["base", "through", "extra", "delay", "both"]:
                    p = Plan(guard=guard, risk=risk, stress=stress)
                    spec = {"rule": name, "guard": guard, "risk": risk, "stress": stress}
                    rows = []
                    for day, b in st.days.items():
                        x, t = session(day, b, sets[day][name], name, p, cached)
                        rows.append(x)
                        if stress == "base":
                            days.append(dict(**spec, group=subset(day), **x))
                            if guard != "first":
                                book.extend({**spec, **trade} for trade in t)
                    for group in ["ordinary", "review", "later", "rebuilt", "all", "native"]:
                        include = [
                            r
                            for r in rows
                            if group == "all"
                            or group == subset(r["day"])
                            or (group == "ordinary" and r["day"] not in SPECIAL)
                            or (
                                group == "native"
                                and r["day"] >= "2026-11"
                                and r["day"] not in SPECIAL
                            )
                        ]
                        grid.append(dict(**spec, group=group, **summary(include)))
    df = pd.DataFrame(grid)
    df.to_csv(OUT / "focused.csv", index=False)
    pd.DataFrame(days).to_csv(OUT / "focused_daily.csv", index=False)
    pd.DataFrame(book).to_csv(OUT / "focused_trades.csv", index=False)
    log("Compared first-trade and later-trade selectivity for EMA pullbacks with four risk policies.")
    print(
        df.query("risk==14 & stress=='base' & group=='ordinary' & guard=='open'").to_string(
            index=False
        )
    )
    print(
        df.query("risk==14 & stress=='base' & guard in ('open','budget')")
        .pivot(index=["rule", "guard"], columns="group", values="net")
        .to_string()
    )
    return df


def manual_checks(st, sets):
    samples = []
    manual = pd.read_csv(OUT / "manual.csv").query("included==1").set_index("time")
    for day, b in st.days.items():
        if "recorded" not in sets[day]:
            continue
        for idx, (i, d, ema) in enumerate(sets[day]["recorded"]):
            f = manual.loc[b[i].time]
            assert f.side == d and f.bar == b[i].n
            row = {
                "day": day,
                "first": idx == 0,
                "signal": b[i].time,
                "dir": d,
                "ema": ema,
                "aligned_flip": bool(f.flip and f.aligned),
                "lab": f.lab,
                "clean": f.opposing == f.bars_since_peak,
                "opposing": f.opposing,
            }
            for kind in ["target", "flip", "two", "ema8"]:
                row[kind] = resolve(b, i, d, False, Plan(exit=kind))["net"]
            samples.append(row)
    individual = pd.DataFrame(samples)
    individual.to_csv(OUT / "isolated_entries.csv", index=False)
    g = individual[~individual["first"]]
    note = g.groupby("day")[["target", "flip", "two", "ema8"]].sum()
    print(note)
    print("Isolated followups", g[["target", "flip", "two", "ema8"]].describe())
    log(
        "Isolated results of",
        len(g),
        "logged later entries. Not necessarily taken after losses. Fixed exits",
        g.target.sum(),
        "ticks; open exits",
        g.flip.sum(),
        "ticks; max",
        g.flip.max(),
    )
    # Separate sample of the disputed day, excluded from fitting and profiling.
    nov = "2026-11-20"
    external = [
        x
        for x in read(next(RECORDED.parent.glob("ManualTrades_2026-12-11_180001_*.csv")))
        if x["EntryTime"][:10] == nov
    ]
    b = st.days[nov]
    assert len(external) == 2
    x = min(external, key=lambda r: r["EntryTime"])
    i = next(i for i, v in enumerate(b) if v.time == x["EntryTime"])
    assert [b[i].o, b[i].h, b[i].l, b[i].c] == [
        float(x[k]) * 4 for k in ("EntryOpen", "EntryHigh", "EntryLow", "EntryPrice")
    ]
    assert x["Direction"] == "Long"
    refs = [(nov, "Separate manual log", i, 1)]
    for day in sorted(SPECIAL):
        for k in ("original", "shape", "active8"):
            if sets[day][k]:
                j, d, _ = sets[day][k][0]
                refs.append((day, k, j, d))
    records = []
    for day, name, i, d in refs:
        b = st.days[day]
        r = resolve(b, i, d, True, Plan())
        records.append(
            dict(day=day, method=name, i=i, **feature(b, i, d), **r, exit_time=b[r["j"]].time)
        )
    pd.DataFrame(records).to_csv(OUT / "exceptions.csv", index=False)
    log("Separately matched Nov 20 manual entry and first mechanical signal after fixing rules.")


if __name__ == "__main__":
    st, _ = load()
    s = rule_sets(st, json.loads((HERE / "cache" / "candidates.json").read_text()))
    focused(st, s)
    manual_checks(st, s)
