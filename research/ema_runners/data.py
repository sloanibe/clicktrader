"""Audit sessions and form unscaled and range-normalized pullback signals."""

from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import pandas as pd

from research.pullback_runs.context import OUT as PRIOR
from research.pullback_runs.context import SPECIAL, old, seconds

from .build import CACHE, OUT, log

NATIVE = {
    4: "2026-09-13_231440",
    5: "2026-09-13_122732",
    6: "2026-11-12_090802",
    7: "2026-12-09_235306",
    8: "2026-12-09_222603",
    9: "2026-12-10_225715",
}


@dataclass
class Sample:
    day: str
    source: str
    width: int
    bars: list
    signals: dict
    events: object = None
    tape: object = None


def native(w):
    file = Path("/mnt/c/rangebar_diagnostics") / f"RangeBarDiagnostics_{NATIVE[w]}.csv"
    df = pd.read_csv(file, usecols=range(11))
    assert df.Contract.eq("MESU26" if w <= 5 else "MESZ26").all()
    assert df.RangeTicks.mode().iloc[0] == w
    return [
        old.Bar(
            n,
            t,
            int(t[11:13]) * 60 + int(t[14:16]),
            round(o * 4),
            round(h * 4),
            round(l * 4),
            round(c * 4),
            fast * 4,
            slow * 4,
        )
        for _, n, t, o, h, l, c, _, _, fast, slow in df.itertuples(index=False, name=None)
    ]


def rebuilt(label, w):
    rows = np.load(CACHE / f"{label}{w}.npy")
    a = np.load(CACHE / f"{label}.npy", mmap_mode="r")
    bars = []
    for n, (dt, sec, o, h, l, c, j) in enumerate(rows.tolist(), 1):
        d = str(dt)
        t = f"{d[:4]}-{d[4:6]}-{d[6:]} {sec // 3600:02}:{sec // 60 % 60:02}:{sec % 60:02}"
        fast = bars[-1].f + (c - bars[-1].f) * 2 / 9 if bars else c
        slow = bars[-1].s + (c - bars[-1].s) * 2 / 25 if bars else c
        bars.append(old.Bar(n, t, sec // 60, o, h, l, c, fast, slow))
    return bars, rows[:, 6].copy(), a


def signals(b, w):
    # Express prices in equivalent seven-tick bars before applying legacy gates.
    # Translate first to preserve numerical precision.
    def norm(x):
        return (x - b[0].o) * 7 / w

    normalized = (
        [old.Bar(z.n, z.time, z.minute, *[norm(v) for v in z[3:]]) for z in b] if w != 7 else b
    )

    def pick(bars):
        return [
            (i, s.d, s.lab)
            for i in range(120, len(bars) - 1)
            if bars[i].color != bars[i - 1].color and (s := old.signal(bars, i)) and s.lab
        ]

    fixed = pick(b)
    return {"fixed": fixed, "scaled": pick(normalized) if w != 7 else fixed}


def load_all():
    coverage = []
    samples = []
    parked = []

    def add(b, w, source, events=None, tape=None):
        by_day = defaultdict(list)
        for i, z in enumerate(b):
            day = z.time[:10]
            if 390 <= z.minute < (600 if day == "2026-11-27" else 780):
                by_day[day].append(i)
        for day, ids in by_day.items():
            if day in SPECIAL:
                parked.append(
                    {
                        "day": day,
                        "source": source,
                        "width": w,
                        "bars": len(ids),
                        "reason": "Set aside for separate review",
                    }
                )
                continue
            end = 36000 if day == "2026-11-27" else 46800
            start, last = ids[0], ids[-1]
            st, fin = seconds(b[start]), seconds(b[last])
            gap = max((seconds(b[j]) - seconds(b[j - 1]) for j in ids[1:]), default=0)
            quotes_gap = None
            if tape is not None:
                dt = int(day.replace("-", ""))
                v = tape[np.searchsorted(tape[:, 0], dt) : np.searchsorted(tape[:, 0], dt + 1), 1]
                v = v[(v >= 23400) & (v < end)]
                quotes_gap = int(np.diff(v).max())
            problem = ""
            if day in old.EXCLUDE:
                problem = old.EXCLUDE[day]
            elif (
                start < 120
                or st > 23580
                or fin < end - 360
                or last + 1 >= len(b)
                or b[last + 1].time[:10] != day
            ):
                problem = "incomplete"
            elif (quotes_gap if quotes_gap is not None else gap) > 900:
                problem = "gap"
            elif any(b[i].h - b[i].l != w or b[i].c not in (b[i].l, b[i].h) for i in ids):
                problem = "bad bar"
            elif any(b[j].n != b[j - 1].n + 1 or b[j].time < b[j - 1].time for j in ids[1:]):
                problem = "unsequenced"
            coverage.append(
                {
                    "width": w,
                    "source": source,
                    "day": day,
                    "bars": len(ids),
                    "first": st,
                    "last": fin,
                    "max_gap": round(gap, 3),
                    "quote_gap": quotes_gap,
                    "exclusion": problem,
                }
            )
            if problem:
                continue
            sl = slice(start - 120, last + 2)
            bars = b[sl]
            samples.append(
                Sample(
                    day,
                    source,
                    w,
                    bars,
                    signals(bars, w),
                    None if events is None else events[sl],
                    tape,
                )
            )

    for w in range(7, 11):
        for label in ("jun", "aug"):
            bars, events, tape = rebuilt(label, w)
            add(bars, w, "ask", events, tape)
    for w in (7, 8, 9, 4, 5, 6):
        add(native(w), w, "native")
    assert not any(x.day in SPECIAL for x in samples)
    pd.DataFrame(parked).to_csv(OUT / "set_aside.csv", index=False)
    df = pd.DataFrame(coverage)
    df.to_csv(OUT / "coverage.csv", index=False)
    all_days = {
        (src, w): {x.day for x in samples if x.source == src and x.width == w}
        for src, w in {(x.source, x.width) for x in samples}
    }
    for src, ws in [("ask", [7, 8, 9, 10]), ("native", [7, 8, 9])]:
        common = set.intersection(*(all_days[src, w] for w in ws))
        log(
            src,
            "shared sessions",
            len(common),
            "per size",
            [(w, len(all_days[src, w]), sorted(all_days[src, w] - common)) for w in ws],
        )
    ref = pd.read_csv(PRIOR / "focused_daily.csv").query(
        'rule=="both_then_fast" and risk==14 and guard=="open"'
    )
    assert all_days["ask", 7] | all_days["native", 7] == set(ref.day) - SPECIAL
    return samples


if __name__ == "__main__":
    load_all()
