"""Execution and causality checks for the offline EMA8 research engine."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
from optimize_ema8_bounce import Outcome, Rule, evaluate_outcome, matches, selected_trades


def bar(o=100, h=100, l=100, c=100):
    return dict(o=o, h=h, l=l, c=c)


class OutcomeTests(unittest.TestCase):
    def test_entry_bar_extremes_are_never_fills(self):
        rows = [bar(h=150, l=50), bar(h=101, l=99, c=100.25)]
        result = evaluate_outcome(rows, 0, 1, 1)
        self.assertEqual((result.reason, result.ticks), ('SESSION_CLOSE', 1))

    def test_target_long_and_short(self):
        self.assertEqual(evaluate_outcome([bar(),bar(h=101.5)],0,1,1).reason,'TARGET')
        self.assertEqual(evaluate_outcome([bar(),bar(l=98.5)],0,-1,1).ticks,6)

    def test_stop_long_and_short(self):
        self.assertEqual(evaluate_outcome([bar(),bar(l=97)],0,1,1).ticks,-12)
        self.assertEqual(evaluate_outcome([bar(),bar(h=103)],0,-1,1).reason,'STOP')

    def test_both_touched_is_ambiguous(self):
        result=evaluate_outcome([bar(),bar(h=102,l=96)],0,1,1)
        self.assertTrue(result.ambiguous)
        self.assertEqual(result.ticks,-12)

    def test_opening_gap_is_sequenced_before_extremes(self):
        result=evaluate_outcome([bar(),bar(o=96,h=102,l=96,c=100)],0,1,1)
        self.assertEqual((result.reason,result.ticks),('STOP_GAP',-16))
        self.assertFalse(result.ambiguous)

    def test_no_twelve_bar_horizon(self):
        rows=[bar() for _ in range(25)]+[bar(h=101.5)]
        self.assertEqual(evaluate_outcome(rows,0,1,25).exit_index,25)

    def test_session_boundary_is_hard(self):
        rows=[bar(),bar(c=99.5),bar(h=110)]
        result=evaluate_outcome(rows,0,1,1)
        self.assertEqual((result.reason,result.ticks),('SESSION_CLOSE',-2))


def feature(i=0, exit_index=1, minute=390):
    return dict(i=i,session='day',gap=5,s8=45,s24=45,pen=2,
                strict=True,counter=2,trend_before=2,mixed=2,
                displacement=1,tail=.5,recovery=1,current8=20,
                efficiency=.4,minute=minute,outcome=Outcome(exit_index,'TARGET',6))


class SelectionTests(unittest.TestCase):
    def test_entry_window_boundaries(self):
        rule=Rule()
        self.assertFalse(matches(feature(minute=389),rule))
        self.assertTrue(matches(feature(minute=390),rule))
        self.assertTrue(matches(feature(minute=839),rule))
        self.assertFalse(matches(feature(minute=840),rule))
        self.assertFalse(matches(feature(minute=1200),rule))

    def test_one_position_and_exit_bar_close_reentry(self):
        fs=[feature(0,3),feature(1,2),feature(3,4)]
        seq=selected_trades(fs,Rule(),{'day'})
        independent=selected_trades(fs,Rule(),{'day'},False)
        self.assertEqual([f['i'] for f in seq],[0,3])
        self.assertEqual(len(independent),3)

    def test_baseline_half_tick_rounding(self):
        f=feature();f['pen']=4.7
        self.assertTrue(matches(f,Rule(baseline=True)))
        self.assertFalse(matches(f,Rule()))
        f['pen']=4.8
        self.assertFalse(matches(f,Rule(baseline=True)))

    def test_no_50_ema_feature_needed(self):
        self.assertTrue(matches(feature(),Rule()))


if __name__=='__main__':unittest.main()
