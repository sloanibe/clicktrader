"""Past-only features for MES EMA pullback entries. Prices are in ticks."""

import csv
from collections import defaultdict
from datetime import datetime
from pathlib import Path

from tools import mes_session_study as old

HERE = Path(__file__).resolve().parent
OUT = HERE / "results"
OUT.mkdir(exist_ok=True)
NATIVE = Path("/mnt/c/rangebar_diagnostics/RangeBarDiagnostics_2026-12-09_235306.csv")
RECORDED = (
    NATIVE.parent
    / "manual_trades"
    / "ManualTrades_2026-12-09_232130_5fa93cb32e474ee09e4227f3ec0188a3.csv"
)
ARCHIVE = HERE.parents[1] / "analysis_output/mes_session_20261211"
SPECIAL = {"2026-11-20", "2026-12-09"}


def log(*args):
    s = datetime.now().strftime("%H:%M:%S") + "  " + " ".join(map(str, args))
    print(s, flush=True)
    with (OUT / "progress.log").open("a") as f:
        print(s, file=f)


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def load():
    days = {}
    for path in [HERE / "cache/jun7.csv", HERE / "cache/aug7.csv", NATIVE]:
        raw = old.load(path)
        days.update(old.sessions(raw))
    assert len(days) == 58 and all(len(b) > 121 for b in days.values())
    study = old.Study(days)
    prev = read(ARCHIVE / "trades.csv")
    before = [
        (t["day"], t["signal_time"], int(t["net_ticks"])) for t in prev if t["case"] == "lab-both"
    ]
    trades = []
    original = study.run(days, old.Rule(), old.Policy(), log=trades)
    after = [(t["day"], t["signal_time"], t["net_ticks"]) for t in trades]
    assert before == after, (len(before), len(after))
    log(
        "Verified original Lab ledger on",
        len(days),
        "days:",
        len(trades),
        "trades;",
        sum(d["net"] for d in original),
        "net ticks.",
    )
    return study, raw


def seconds(bar):
    s = bar.time
    return int(s[11:13]) * 3600 + int(s[14:16]) * 60 + float(s[17:])


def feature(b, i, d):
    z = b[i]

    def hi(j):
        return b[j].h if d == 1 else -b[j].l

    def lo(j):
        return b[j].l if d == 1 else -b[j].h

    def slope(j, key):
        return d * (getattr(b[j], key) - getattr(b[j - 3], key)) / 3

    k = 0
    while k < 14 and b[i - k - 1].color == -d:
        k += 1
    peak = max(range(i - 1, i - 15, -1), key=hi)
    sep = max(d * (b[j].f - b[j].s) for j in range(i - 6, i + 1))
    dist8 = lo(i) - d * z.f
    dist24 = lo(i) - d * z.s
    # Distance to the EMA at the adverse extreme of the signal bar.
    near = 8 if abs(dist8) < abs(dist24) else 24
    flip = z.color == d and k > 0
    above = d * (z.f - z.s) > 0
    pull = hi(peak) - min(lo(j) for j in range(peak, i + 1))
    speed = seconds(z) - seconds(b[i - 20]) if z.time[:10] == b[i - 20].time[:10] else 86400
    swing = hi(peak) - d * b[peak].s
    break_by = hi(peak) - max(map(hi, range(i - 110, i - 10)))
    run = 0
    while run < 100 and lo(i - run) > d * b[i - run].s:
        run += 1
    strength = slope(i, "s")
    fast = slope(i, "f")
    new_high = hi(peak) >= max(map(hi, range(peak - 12, peak)))
    prev = i - 1
    deep = min(dist24, lo(prev) - d * b[prev].s)
    side = 1 if d > 0 else -1
    return {
        "bar": z.n,
        "time": z.time,
        "side": side,
        "flip": int(flip),
        "aligned": int(above),
        "opposing": k,
        "body": abs(z.c - z.o),
        "bars_since_peak": i - peak,
        "above_24_bars": run,
        "gap8": round(dist8, 3),
        "gap24": round(dist24, 3),
        "nearest": near,
        "close8": round(d * (z.c - z.f), 3),
        "close24": round(d * (z.c - z.s), 3),
        "sep": round(d * (z.f - z.s), 3),
        "peak_sep": round(sep, 3),
        "ema8_rate": round(fast, 3),
        "ema24_rate": round(strength, 3),
        "peak_from24": round(swing, 3),
        "prior_break": break_by,
        "local_extreme": int(new_high),
        "pull_depth": pull,
        "sec20": round(speed, 3),
        "deep": round(deep, 3),
    }


def profile(study, raw):
    m = read(RECORDED)
    assert len(m) == 139 and all(x["Contract"] == "MESZ26" and x["RangeTicks"] == "7" for x in m)
    times = defaultdict(list)
    for i, z in enumerate(raw):
        times[z.time].append(i)
    samples = []
    dates = defaultdict(list)
    by_time = {}
    for r in m:
        match = [
            i
            for i in times[r["EntryTime"]]
            if tuple(raw[i][3:7])
            == tuple(
                int(float(r[k]) * 4) for k in ["EntryOpen", "EntryHigh", "EntryLow", "EntryPrice"]
            )
        ]
        assert len(match) == 1
        i = match[0]
        z = raw[i]
        day = z.time[:10]
        side = 1 if r["Direction"] == "Long" else -1
        s = old.signal(raw, i)
        keep = day in study.days and old.OPEN <= z.minute < old.CLOSE
        f = feature(raw, i, side)
        rec = dict(
            day=day,
            first=int(not dates[day]),
            included=int(keep),
            lab=s.lab if s and s.d == side else 0,
            recorded_exit=r["ExitTime"],
            **f,
        )
        samples.append(rec)
        dates[day].append(rec)
        assert len(times[z.time]) == 1 and z.time not in by_time
        by_time[z.time] = rec
    old.write(OUT / "manual.csv", samples)
    # No time after the last logged choice is treated as observed availability.
    other = []
    for day, chosen in dates.items():
        if day not in study.days:
            continue
        b = study.days[day]
        for i in range(120, len(b) - 1):
            z = b[i]
            if z.time > chosen[-1]["time"]:
                break
            if z.color == b[i - 1].color:
                continue
            s = old.signal(b, i)
            f = feature(b, i, z.color)
            lab = s.lab if s else 0
            pool = (
                f["aligned"]
                and f["ema24_rate"] > 0
                and 1 <= f["opposing"] <= 4
                and (
                    (abs(f["gap8"]) <= 5 and f["close8"] >= -1)
                    or (abs(f["gap24"]) <= 5 and f["close24"] >= -1)
                )
            )
            if not (pool or lab):
                continue
            match = by_time.get(z.time)
            if any(x["time"] < z.time <= x["recorded_exit"] for x in chosen):
                continue
            other.append(
                dict(
                    day=day,
                    lab=lab,
                    pool=int(pool),
                    chosen=int(bool(match and match["side"] == z.color)),
                    **f,
                )
            )
    old.write(OUT / "comparators.csv", other)
    log(
        "Matched",
        len(samples),
        "recorded entries. Complete-day regular session entries",
        sum(x["included"] for x in samples),
    )
    return samples, other


if __name__ == "__main__":
    st, raw = load()
    profile(st, raw)
