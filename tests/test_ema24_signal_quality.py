"""Boundary checks for the offline reconstruction of the current 24 EMA rules."""
import sys
import unittest
from dataclasses import replace
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from optimize_ema24_signal_quality import Rule24, matches


def feature():
    return dict(body=2,tail=1,best8_7=18,best8_3=0,best8_1=0,
                slow_5=20,slow_3=0,slow_7=0,current8=20,current24=0,
                average_gap=2,current_gap=1,pen=-1,ordered=1,
                efficiency=.4,strict=False,counter=0,trend_before=0,mixed=0)


class Ema24QualityTests(unittest.TestCase):
    def test_current_strength_reduces_average_gap_minimum(self):
        f=feature()
        self.assertTrue(matches(f,Rule24()))
        f['current8']=19.999
        self.assertFalse(matches(f,Rule24()))
        f['average_gap']=3
        self.assertTrue(matches(f,Rule24()))

    def test_current_gap_is_not_the_baseline_average(self):
        f=feature()
        self.assertTrue(matches(f,Rule24()))
        self.assertFalse(matches(f,Rule24(gap_mode='current')))

    def test_contact_exact_one_tick_and_beyond(self):
        f=feature()
        self.assertTrue(matches(f,Rule24()))
        f['pen']=-1.00001
        self.assertFalse(matches(f,Rule24()))
        self.assertTrue(matches(f,Rule24(near=2)))

    def test_baseline_excludes_zero_body(self):
        f=feature();f['body']=0
        self.assertFalse(matches(f,Rule24()))
        self.assertTrue(matches(f,Rule24(allow_doji=True)))

    def test_recent_strength_is_not_current_strength_requirement(self):
        f=feature();f['average_gap']=3;f['current8']=-10
        self.assertTrue(matches(f,Rule24()))
        self.assertFalse(matches(f,Rule24(current8_min=0)))

    def test_slope_window_is_explicit(self):
        f=feature()
        self.assertTrue(matches(f,Rule24()))
        self.assertFalse(matches(f,Rule24(fast_window=3)))
        self.assertFalse(matches(f,Rule24(slow_window=3)))

    def test_extra_shape_filters_only_apply_when_requested(self):
        f=feature()
        self.assertFalse(matches(f,Rule24(tail_min=2)))
        self.assertFalse(matches(f,Rule24(pattern='strict')))
        self.assertFalse(matches(f,Rule24(ordered_bars=5)))
        self.assertFalse(matches(f,Rule24(efficiency=.5)))


if __name__=='__main__':unittest.main()
