"""Reconstruct comparable bars and retain the confirming ask for execution checks."""

from datetime import datetime
from pathlib import Path

import numpy as np
from numba import njit

ROOT = Path(__file__).resolve().parent
CACHE = ROOT / "cache"
OUT = ROOT / "results"
for folder in [CACHE, OUT]:
    folder.mkdir(exist_ok=True)
FILES = {
    "jun": Path("/mnt/c/Users/Mark/Desktop/tick_data/MESU26-Tick-Ask.csv"),
    "aug": Path.home() / "tick_data/MESU26-Tick-Ask-2.csv",
}


def log(*args):
    v = datetime.now().strftime("%H:%M:%S") + "  " + " ".join(map(str, args))
    print(v, flush=True)
    with (OUT / "progress.log").open("a") as f:
        print(v, file=f)


@njit(cache=True)
def integer(a, i):
    value = 0
    while i < len(a) and 48 <= a[i] <= 57:
        value = 10 * value + a[i] - 48
        i += 1
    return value, i


@njit(cache=True)
def tape(a):
    i = 0
    while a[i] != 10:
        i += 1
    i += 1
    # Keep the first update of each second and every change in ask.
    data = np.empty((len(a) // 24 + 1, 3), dtype=np.int32)
    n = 0
    updates = 0
    while i < len(a):
        m, i = integer(a, i)
        d, i = integer(a, i + 1)
        y, i = integer(a, i + 1)
        hr, i = integer(a, i + 1)
        mi, i = integer(a, i + 1)
        sec, i = integer(a, i + 1)
        p, i = integer(a, i + 1)
        p *= 4
        if a[i] == 46:
            start = i + 1
            cents, i = integer(a, start)
            if i - start == 1:
                cents *= 10
            assert cents % 25 == 0 and cents < 100
            p += cents // 25
        assert a[i] == 44 and y == 2026 and 20000 < p < 40000
        while i < len(a) and a[i] != 10:
            i += 1
        i += 1
        updates += 1
        day = y * 10000 + m * 100 + d
        t = hr * 3600 + mi * 60 + sec
        if n and data[n - 1, 0] == day:
            assert data[n - 1, 1] <= t
            if data[n - 1, 1] == t and data[n - 1, 2] == p:
                continue
        assert n < len(data)
        data[n, 0], data[n, 1], data[n, 2] = day, t, p
        n += 1
    return data[:n], updates


@njit(cache=True)
def make_bars(prices, width):
    # Match the prior chart builder, including the session reset at 15:00 PT.
    rows = np.empty((500000, 7), dtype=np.int64)
    n = 0
    session = -1
    o = h = l = 0
    for j in range(len(prices)):
        day, t, p = prices[j]
        if not j or (t >= 54000 and day != session):
            o = h = l = p
            session = day
        while p > l + width or p < h - width:
            up = p > l + width
            c = l + width if up else h - width
            assert n < len(rows)
            rows[n, 0] = day
            rows[n, 1] = t
            rows[n, 2] = o
            rows[n, 3] = c if up else h
            rows[n, 4] = l if up else c
            rows[n, 5] = c
            rows[n, 6] = j
            n += 1
            o = h = l = c + (1 if up else -1)
        h = max(h, p)
        l = min(l, p)
    return rows[:n]


def build():
    for label, file in FILES.items():
        dest = CACHE / (label + ".npy")
        if not dest.exists():
            a = np.memmap(file, mode="r", dtype=np.uint8)
            prices, count = tape(a)
            log(label, count, "ask updates;", len(prices), "time or price changes.")
            np.save(dest, prices)
            del prices, a
        prices = np.load(dest, mmap_mode="r")
        for w in (7, 8, 9, 10):
            bars = make_bars(prices, w)
            np.save(CACHE / f"{label}{w}.npy", bars)
            log(label, w, "ticks:", len(bars), "bars")


if __name__ == "__main__":
    build()
