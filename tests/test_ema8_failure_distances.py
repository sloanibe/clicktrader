"""Changing the failure barrier must preserve the success level and entry time."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from compare_ema8_failure_distances import classify


def bar(o=100,h=100,l=100,c=100):return dict(o=o,h=h,l=l,c=c)


class FailureDistanceTests(unittest.TestCase):
    def test_tighter_failure_can_reject_an_original_success(self):
        rows=[bar(),bar(l=99),bar(h=101.5)]
        self.assertEqual(classify(rows,0,1,2,3).reason,'STOP')
        self.assertEqual(classify(rows,0,1,2,12).reason,'TARGET')

    def test_target_remains_six_ticks(self):
        rows=[bar(),bar(h=100.75),bar(h=101.5)]
        result=classify(rows,0,1,2,3)
        self.assertEqual((result.reason,result.exit_index),('TARGET',2))

    def test_short_mirror(self):
        rows=[bar(),bar(h=101),bar(l=98.5)]
        self.assertEqual(classify(rows,0,-1,2,3).reason,'STOP')
        self.assertEqual(classify(rows,0,-1,2,12).reason,'TARGET')

    def test_entry_extremes_are_excluded(self):
        self.assertEqual(classify([bar(h=110,l=90),bar(c=100.25)],0,1,1,3).reason,'SESSION_CLOSE')

    def test_opening_gap_is_known_before_other_extremes(self):
        result=classify([bar(),bar(o=99,h=102,l=99)],0,1,1,3)
        self.assertEqual(result.reason,'STOP_GAP')
        self.assertFalse(result.ambiguous)

    def test_unsequenced_double_touch_is_flagged(self):
        result=classify([bar(),bar(h=102,l=98)],0,1,1,3)
        self.assertTrue(result.ambiguous)
        self.assertEqual(result.reason,'AMBIGUOUS_STOP_FIRST')

    def test_session_close_is_hard_boundary(self):
        rows=[bar(),bar(c=100.25),bar(h=102)]
        self.assertEqual(classify(rows,0,1,1,3).reason,'SESSION_CLOSE')

    def test_nonpositive_barriers_rejected(self):
        with self.assertRaises(ValueError):classify([bar()],0,1,0,0)

    def test_twelve_tick_target_does_not_stop_at_six(self):
        rows=[bar(),bar(h=101.5,c=101.5),bar(o=101.5,h=103,c=103)]
        self.assertEqual(classify(rows,0,1,2,12,target_ticks=6).exit_index,1)
        self.assertEqual(classify(rows,0,1,2,12,target_ticks=12).exit_index,2)

    def test_original_target_can_become_failure_with_larger_target(self):
        rows=[bar(),bar(h=101.5,c=101),bar(o=101,h=101,l=97,c=97)]
        self.assertEqual(classify(rows,0,1,2,12,target_ticks=6).reason,'TARGET')
        self.assertEqual(classify(rows,0,1,2,12,target_ticks=12).reason,'STOP')

    def test_larger_target_can_remain_unresolved_at_close(self):
        rows=[bar(),bar(h=101.5,c=101.5)]
        self.assertEqual(classify(rows,0,1,1,12,target_ticks=6).reason,'TARGET')
        self.assertEqual(classify(rows,0,1,1,12,target_ticks=12).reason,'SESSION_CLOSE')


if __name__=='__main__':unittest.main()
