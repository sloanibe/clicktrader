"""Create a standalone comparison of recorded and mechanical choices."""

import json
from collections import defaultdict

from .context import HERE, OUT, RECORDED, feature, load, log, old, read
from .entries import early_two, shape
from .focused import rule_sets
from .replay import Plan, resolve


def export(st, sets):
    # A small collection of separate replay attempts. Keep these distinct from
    # the single long discretionary log, including repeats of the same day.
    extra = []
    for stem in ["2026-12-06_223934", "2026-12-10_133634", "2026-12-11_180001"]:
        for x in read(next(RECORDED.parent.glob("ManualTrades_" + stem + "_*"))):
            if x["EntryTime"][:10] in st.days:
                extra.append((stem, x))
    sample = {x["time"]: x for x in read(OUT / "manual.csv") if int(x["included"])}
    main = [("main", x) for x in read(RECORDED) if x["EntryTime"] in sample]
    manual = defaultdict(list)
    extra_rows = []
    for src, x in main + extra:
        day = x["EntryTime"][:10]
        b = st.days[day]
        (i,) = [
            i
            for i, z in enumerate(b)
            if z.time == x["EntryTime"]
            and list(z[3:7])
            == [float(x[k]) * 4 for k in ("EntryOpen", "EntryHigh", "EntryLow", "EntryPrice")]
        ]
        d = 1 if x["Direction"] == "Long" else -1
        f = feature(b, i, d)
        if src != "main":
            extra_rows.append(
                dict(
                    source=src,
                    duplicate=int(x["EntryTime"] in sample),
                    **f,
                    lab=next((e for j, side, e in sets[day]["original"] if j == i and side == d), 0),
                    early_two=early_two(f),
                    shape=shape(f),
                    first_bracket=resolve(b, i, d, True, Plan())["net"],
                )
            )
        if (i, d) not in manual[day]:
            manual[day].append((i, d))
    old.write(OUT / "separate_logs.csv", extra_rows)
    # Group each executable trade stream separately. A recorded entry is assessed
    # in isolation so any later click can be reviewed under either exit.
    book = defaultdict(lambda: defaultdict(list))
    for r in read(OUT / "focused_trades.csv"):
        if int(r["risk"]) != 14:
            continue
        key = (r["rule"], r["guard"])
        label = {
            ("original", "open"): "Original 8 / 24",
            ("both_then_fast", "open"): "8 / 24 then 8",
            ("active8", "two"): "Selective 8",
            ("early_two", "open"): "Two-bar model",
        }.get(key)
        if not label or (label == "Two-bar model" and int(r["number"]) > 1):
            continue
        book[r["day"]][label].append((int(r["i"]), int(r["side"]), int(r["number"]), int(r["net"])))
    views = {}
    dec = []
    for day, b in sorted(st.days.items()):
        points = {}
        menus = defaultdict(list)

        def add(label, i, d, n, check=None, *, b=b, day=day, points=points, menus=menus):
            key = f"{i}/{d}"
            if key not in points:
                f = feature(b, i, d)
                r14 = resolve(b, i, d, True, Plan())
                r7 = resolve(b, i, d, True, Plan(risk=7))
                run = resolve(b, i, d, False, Plan())
                end = max(r14["j"], r7["j"], run["j"])
                bars = [
                    [z.time[11:19], z.o, z.h, z.l, z.c, round(z.f, 2), round(z.s, 2)]
                    for z in b[i - 110 : max(end + 2, i + 15)]
                ]
                keep = [
                    "time",
                    "bar",
                    "opposing",
                    "nearest",
                    "sep",
                    "bars_since_peak",
                    "prior_break",
                    "peak_from24",
                ]
                points[key] = dict(
                    **{k: f[k] for k in keep},
                    side=d,
                    bars=bars,
                    manual=sample.get(b[i].time, {}).get("side") == str(d),
                    lab=any(j == i and s == d for j, s, e in sets[day]["original"]),
                    two=any(j == i and s == d for j, s, e in sets[day]["early_two"]),
                    results=[
                        [r["net"], r["fill_bar"] - i, r["price_out"], r["reason"]]
                        for r in [r14, r7, run]
                    ],
                )
            if check is not None:
                assert points[key]["results"][0 if n == 1 else 2][0] == check
            menus[label].append([key, n])

        for i, d in sorted(manual[day]):
            lab = "Main log" if b[i].time in sample else "Separate replay"
            add(lab, i, d, len(menus[lab]) + 1)
        for lab, stream in book[day].items():
            for t in stream:
                add(lab, *t)
        if points:
            views[day] = {"points": points, "menus": menus}
        if "Main log" in menus:
            first = menus["Main log"][0][0]
            for label, rows in menus.items():
                if label in ["Separate replay", "8 / 24 then 8"]:
                    continue
                key = rows[0][0]
                p = points[key]
                dec.append(
                    {
                        "day": day,
                        "source": label,
                        "time": p["time"],
                        "direction": p["side"],
                        "picked_first": int(key == first),
                        "flags_manual": int(points[first]["two"])
                        if label == "Two-bar model"
                        else int(points[first]["lab"])
                        if label == "Original 8 / 24"
                        else "",
                        "net14": p["results"][0][0],
                        "net7": p["results"][1][0],
                        "opposing": p["opposing"],
                        "bars_since_peak": p["bars_since_peak"],
                        "nearest": p["nearest"],
                        "ema_gap": p["sep"],
                        "prior_break": p["prior_break"],
                    }
                )
    old.write(OUT / "decisions.csv", dec)
    assert sum(len(d["menus"].get("Main log", [])) for d in views.values()) == 126
    assert len([x for x in dec if x["source"] == "Two-bar model" and x["picked_first"]]) == 3
    scores = read(OUT / "focused.csv")
    rows = []
    for rule, guard, risk, title in [
        ("original", "open", 7, "8 or 24 · 7 stop"),
        ("original", "open", 14, "8 or 24 · 14 stop"),
        ("both_then_fast", "open", 14, "8 or 24 then 8"),
        ("both_then_fast", "budget", 14, "Same, 28 daily budget"),
        ("active8", "two", 14, "Selective 8 · one runner"),
        ("early_two", "first", 14, "Two-bar model · first only"),
    ]:
        group = {
            (r["group"], r["stress"]): r
            for r in scores
            if r["rule"] == rule and r["guard"] == guard and int(r["risk"]) == risk
        }
        for k in ("all", "ordinary", "review", "native", "rebuilt", "later"):
            rows.append(
                dict(
                    label=title,
                    **group[k, "base"],
                    extra=group[k, "extra"]["net"],
                    delay=group[k, "delay"]["net"],
                )
            )
    old.write(OUT / "summary.csv", rows)
    page = (
        (HERE / "review.html")
        .read_text()
        .replace("__DATA__", json.dumps([views, rows], separators=(",", ":")))
    )
    (OUT / "review.html").write_text(page)
    log(
        "Exported standalone comparison with",
        len(views),
        "sessions with signals and",
        len(dec),
        "paired first decisions.",
    )


if __name__ == "__main__":
    study, _ = load()
    export(study, rule_sets(study, json.loads((HERE / "cache/candidates.json").read_text())))
