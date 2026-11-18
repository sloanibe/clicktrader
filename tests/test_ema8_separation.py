"""Separation thresholds retain the existing half-bar floor and current gap."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from study_ema8_separation import GapRule,matches


class SeparationTests(unittest.TestCase):
    def test_current_four_tick_minimum_is_inclusive(self):
        self.assertTrue(matches(dict(gap=4),GapRule()))
        self.assertFalse(matches(dict(gap=3.999),GapRule()))

    def test_half_bar_floor_survives_lower_input(self):
        self.assertFalse(matches(dict(gap=2.999),GapRule(1)))
        self.assertTrue(matches(dict(gap=3),GapRule(1)))

    def test_upper_band_boundary_is_exclusive(self):
        self.assertTrue(matches(dict(gap=5),GapRule(5,8)))
        self.assertTrue(matches(dict(gap=7.999),GapRule(5,8)))
        self.assertFalse(matches(dict(gap=8),GapRule(5,8)))

    def test_fractional_ema_gap_is_not_rounded_to_price_tick(self):
        self.assertTrue(matches(dict(gap=4.5),GapRule(4.5)))
        self.assertFalse(matches(dict(gap=4.499),GapRule(4.5)))

    def test_uses_current_gap_not_average(self):
        self.assertFalse(matches(dict(gap=3.9,average_gap=10),GapRule()))
        self.assertTrue(matches(dict(gap=4.1,average_gap=0),GapRule()))


if __name__=='__main__':unittest.main()
