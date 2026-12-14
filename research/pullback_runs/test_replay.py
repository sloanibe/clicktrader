"""Invariants for fixed net brackets, subsequent trades and the recorded data."""

import unittest
from dataclasses import replace

from .context import OUT, old, read
from .replay import Plan, resolve, session


def bar(o, c):
    hi = c if c > o else c + 7
    return old.Bar(1, "2026-11-02 07:00:00", 420, o, hi, hi - 7, c, 0, 0)


def reverse(z):
    return z._replace(o=-z.o, h=-z.l, l=-z.h, c=-z.c)


class Brackets(unittest.TestCase):
    def test_stop_distance_and_target(self):
        bars = [bar(94, 99), bar(100, 94), bar(93, 100), bar(101, 108), bar(109, 116)]
        for d, b in [(1, bars), (-1, list(map(reverse, bars)))]:
            r = resolve(b, 0, d, True, Plan())
            self.assertEqual(
                (r["start"], r["j"], r["net"], r["target"], r["stop_dist"]), (1, 4, 7, 10, 11)
            )
            t = resolve(b, 0, d, True, Plan(risk=7))
            self.assertEqual((t["j"], t["net"], t["stop_dist"]), (1, -7, 4))
            t = resolve(b, 0, d, True, Plan(chart_target=True, risk=10))
            self.assertEqual((t["net"], t["stop_dist"]), (-10, 7))

    def test_open_gap(self):
        b = [bar(94, 99), bar(100, 93), bar(87, 80)]
        self.assertEqual(resolve(b, 0, 1, True, Plan())["net"], -16)

    def test_runner(self):
        b = [
            bar(94, 99),
            bar(100, 107),
            bar(108, 115),
            bar(116, 123),
            bar(124, 131),
            bar(132, 125),
            bar(124, 117),
        ]
        for d, bars in [(1, b), (-1, list(map(reverse, b)))]:
            r = resolve(bars, 0, d, False, Plan())
            self.assertEqual((r["net"], r["reason"], r["j"]), (21, "flip", 5))
            self.assertEqual(r["fill_bar"], 6)
            self.assertEqual(resolve(bars, 0, d, True, Plan())["net"], 7)

    def test_protection(self):
        b = [bar(94, 99), bar(100, 107), bar(108, 109), bar(109, 102), bar(102, 95)]
        for protect, net in [("gross", -1), ("net", 0)]:
            r = resolve(b, 0, 1, False, Plan(protect=protect))
            self.assertEqual((r["reason"], r["net"]), ("protected", net))

    def test_no_overlapping_orders_budget_and_goal(self):
        b = [bar(94, 99)] * 15
        sig = [(i, 1, 8) for i in range(len(b) - 1)]

        def run(p, nets):
            def fill(day, i, d, first, plan):
                self.assertEqual(first, i == 0)
                v = nets[i // 3]
                return {"j": i + 2, "net": v, "low": min(-3, v)}

            return session("2026-11-02", b, sig, "example", p, fill)

        p = Plan()
        x, t = run(p, [-14, 21])
        self.assertEqual([r["i"] for r in t], [0, 3])
        self.assertEqual((x["net"], x["early"], x["recovered"]), (7, 1, 1))
        x, t = run(p, [-14, -1])
        self.assertEqual(x["trades"], 2)
        x, t = run(replace(p, guard="open"), [-14, -1, 25])
        self.assertEqual((x["trades"], x["net"]), (3, 10))
        self.assertEqual(run(p, [7])[0]["trades"], 1)


@unittest.skipUnless((OUT / "summary.csv").is_file(), "generate local research outputs first")
class Integrity(unittest.TestCase):
    def test_scored_days(self):
        rows = read(OUT / "focused_daily.csv")
        for x in rows:
            self.assertEqual(int(x["net"]), int(x["first"]) + int(x["runner_net"]))
            self.assertEqual(int(x["goal"]), int(int(x["net"]) >= 7))
            self.assertLessEqual(int(x["early"]), int(x["goal"]))
            if x["guard"] == "budget":
                self.assertGreaterEqual(int(x["low"]), -28)
            if x["guard"] == "two":
                self.assertLessEqual(int(x["trades"]), 2)
        for s in read(OUT / "summary.csv"):
            if s["group"] != "all":
                continue
            daily = [x for x in rows if all(s[k] == x[k] for k in ["rule", "guard", "risk"])]
            self.assertEqual(len({x["day"] for x in daily}), 58)
            for key in ("goal", "early", "trades", "active", "first", "runner_net", "net"):
                self.assertEqual(int(s[key]), sum(int(x[key]) for x in daily))

    def test_logged_first_entries(self):
        d = read(OUT / "decisions.csv")
        for src, n in [("Main log", 8), ("Two-bar model", 3), ("Original 8 / 24", 0)]:
            rows = [x for x in d if x["source"] == src]
            self.assertEqual(len(rows), 8)
            self.assertEqual(sum(int(x["picked_first"]) for x in rows), n)
        self.assertEqual(sum(int(x["included"]) for x in read(OUT / "manual.csv")), 126)

    def test_first_entry_and_runner_invariants(self):
        initial = {}
        ends = {}
        for x in read(OUT / "focused_trades.csv"):
            key = (x["day"], x["guard"], x["rule"], x["risk"])
            self.assertGreater(int(x["i"]), ends.get(key, -1))
            ends[key] = int(x["j"])
            if x["number"] == "1":
                q = x["day"], x["rule"]
                self.assertEqual(initial.setdefault(q, x["i"]), x["i"])
                self.assertEqual(float(x["target"]), 10)
            else:
                self.assertFalse(x["target"])
                if x["rule"] == "both_then_fast":
                    self.assertEqual(x["ema"], "8")
