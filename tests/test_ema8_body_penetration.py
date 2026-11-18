"""Body overlap must distinguish adverse recovery, wick touch and true crossing."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from study_ema8_slopes_body import Rule,body_overlap,matches


class BodyPenetrationTests(unittest.TestCase):
    def test_long_fraction_uses_body_not_full_range(self):
        b=body_overlap(100,101,100.25,1,1.5)
        self.assertEqual(b['adverse_fraction'],.25)
        self.assertEqual(b['trend_fraction'],.75)
        self.assertAlmostEqual(b['adverse_range_fraction'],1/6)
        self.assertTrue(b['body_crosses'])

    def test_short_mirrors_long(self):
        b=body_overlap(101,100,100.75,-1,1.5)
        self.assertEqual(b['adverse_fraction'],.25)
        self.assertEqual(b['trend_fraction'],.75)
        self.assertTrue(b['body_crosses'])

    def test_wholly_trend_side_body_is_not_a_crossing(self):
        b=body_overlap(100,101,99.75,1)
        self.assertEqual(b['trend_fraction'],1)
        self.assertEqual(b['adverse_fraction'],0)
        self.assertFalse(b['body_crosses'])

    def test_doji_fraction_is_undefined(self):
        b=body_overlap(100,100,99.75,1)
        self.assertIsNone(b['adverse_fraction'])
        self.assertIsNone(b['trend_fraction'])

    def test_touching_body_edge_is_not_straddling(self):
        b=body_overlap(100,101,100,1)
        self.assertEqual(b['trend_fraction'],1)
        self.assertFalse(b['body_crosses'])

    def test_crossing_filter_rejects_wholly_trend_side_body(self):
        f=dict(best8=50,best24=50,**body_overlap(100,101,99.75,1))
        self.assertTrue(matches(f,Rule(body_mode='trend',body_min=.75)))
        self.assertFalse(matches(f,Rule(body_mode='trend_cross',body_min=.75)))

    def test_slopes_vary_independently(self):
        f=dict(best8=50,best24=30,current8=25,current24=10,**body_overlap(100,101,100.25,1))
        self.assertFalse(matches(f,Rule()))
        self.assertTrue(matches(f,Rule(slow_min=20)))
        self.assertTrue(matches(f,Rule(fast_mode='current',fast_min=20,slow_min=20)))


if __name__=='__main__':unittest.main()
