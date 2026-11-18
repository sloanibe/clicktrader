"""Tail filters must measure the rejection wick, excluding the candle body."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from test_ema8_tail_filters import rejection_tail_ticks,select_tail


class TailSizeTests(unittest.TestCase):
    def test_long_uses_lower_wick_in_ticks(self):
        self.assertEqual(rejection_tail_ticks(dict(o=100,c=101,h=101,l=99),1),4)

    def test_short_uses_upper_wick_in_ticks(self):
        self.assertEqual(rejection_tail_ticks(dict(o=100,c=99,h=100.75,l=99),-1),3)

    def test_body_is_excluded_from_tail(self):
        self.assertEqual(rejection_tail_ticks(dict(o=101,c=100,h=101,l=99),1),4)
        self.assertEqual(rejection_tail_ticks(dict(o=99,c=100,h=100.75,l=99),-1),3)

    def test_zero_body_retains_full_rejection_tail(self):
        self.assertEqual(rejection_tail_ticks(dict(o=100,c=100,h=100,l=98.5),1),6)

    def test_minimum_is_inclusive_and_sets_are_nested(self):
        rows=[dict(tail_ticks=i) for i in range(7)]
        self.assertEqual([r['tail_ticks'] for r in select_tail(rows,2)],[2,3,4,5,6])
        self.assertEqual([r['tail_ticks'] for r in select_tail(rows,6)],[6])
        self.assertEqual(select_tail(rows,0),rows)


if __name__=='__main__':unittest.main()
