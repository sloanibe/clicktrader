"""Regression and guard tests on the generated research outputs."""

import unittest
from types import SimpleNamespace

import pandas as pd

from research.pullback_runs.context import SPECIAL, old

from .build import OUT
from .engine import Model, fill


class Orders(unittest.TestCase):
    def test_daily_floor_and_exit(self):
        def bar(o, c):
            h = c if c > o else c + 7
            return old.Bar(1, "2026-11-02 07:00:00", 420, o, h, h - 7, c, 0, 0)

        sample = SimpleNamespace(
            width=7,
            bars=[
                bar(94, 99),
                bar(100, 107),
                bar(108, 115),
                bar(116, 123),
                bar(124, 129),
                bar(130, 123),
                bar(122, 115),
            ],
        )
        # With -14 already realized, a +24 chart exit yields +7 for the day.
        a = fill(sample, 0, 1, False, Model(cushion=3), -14)
        self.assertEqual((a["net"], a["reason"]), (21, "protected"))
        b = fill(sample, 0, 1, False, Model(), -14)
        self.assertEqual((b["net"], b["reason"]), (19, "flip"))
        self.assertEqual(fill(sample, 0, 1, True, Model(cushion=3))["net"], 7)


@unittest.skipUnless((OUT / "policies.csv").exists(), "regenerate local tables first")
class Results(unittest.TestCase):
    def test_dates(self):
        for file in OUT.glob("*.csv"):
            if file.name == "set_aside.csv":
                continue
            s = file.read_text()
            for day in SPECIAL:
                self.assertFalse(day in s, file.name)
        ref = pd.read_csv(OUT / "set_aside.csv")
        self.assertEqual(set(ref.day), SPECIAL)
        dates = pd.read_csv(OUT / "size_daily.csv").groupby("width").day.unique()
        self.assertEqual(len(dates[7]), 56)
        self.assertEqual(len(dates[10]), 32)
        for w in [8, 9]:
            self.assertEqual(set(dates[w]), set(dates[7]))
        self.assertTrue(set(dates[10]) < set(dates[7]))

    def test_ledger(self):
        a = pd.read_csv(OUT / "days.csv")
        t = pd.read_csv(OUT / "ledger.csv")
        self.assertTrue((t.query("number>1").ema == 8).all())
        self.assertTrue((a.net == a["first"] + a.later).all())
        self.assertTrue((a.query('policy.str.endswith("budget")', engine="python").low >= -28).all())
        self.assertTrue((a.hit == (a.net >= 7)).all())
        self.assertTrue((a.early <= a.hit).all())
        self.assertTrue((a.groupby("policy").day.nunique() == 56).all())
        for (_, _), trades in t.groupby(["policy", "day"]):
            self.assertEqual(trades.net.cumsum().tolist(), trades.cumulative.tolist())
            self.assertTrue((trades.i.iloc[1:] > trades.j.shift().iloc[1:]).all())
            self.assertTrue((trades.cumulative.iloc[:-1] < 7).all())

    def test_handoff_and_aggregation(self):
        a = pd.read_csv(OUT / "sizes.csv")
        b = pd.read_csv(OUT / "mixed.csv")
        for w in range(7, 11):
            one = a[(a.width == w) & (a.payoff == "fixed")].rename(columns={"restriction": "guard"})
            same = b[(b.first_width == w) & (b.later_width == w)]
            both = one.merge(same, on=["geometry", "guard", "stress", "group"])
            self.assertEqual(len(both), len(same))
            self.assertTrue((both.net_x == both.net_y).all())
        v = pd.read_csv(OUT / "paired.csv")
        self.assertEqual((v.original.sum(), v.fixed_again.sum()), (180, 21))
        self.assertEqual(v.runner_effect.sum() - v.runner_effect.max(), 71)

    def test_quote_consistency(self):
        q = pd.read_csv(OUT / "ask_check.csv")
        a = q.query("width==7 and payoff=='fixed' and stress=='base' and filter=='all'")
        self.assertEqual((a.net.item(), a.hit.item()), (-21, 13))
