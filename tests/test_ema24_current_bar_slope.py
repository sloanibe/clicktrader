"""One-bar slope replaces the average gate, with causal model selection."""
import sys
import math
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from compare_ema8_failure_distances import BarrierResult
from study_ema24_current_bar_slope import CurrentRule,matches,choose
from study_ema8_lengths import ema


class CurrentBarSlopeTests(unittest.TestCase):
    def test_single_interval_ema_slope_tracks_close_distance(self):
        closes = [100+math.sin(i/3) for i in range(100)]
        values = ema(closes,24)
        for i in range(1,len(closes)):
            self.assertAlmostEqual(values[i]-values[i-1],2*(closes[i]-values[i])/23,places=11)
        self.assertLess(math.degrees(math.atan(12/23)),28)
        self.assertLess(math.degrees(math.atan(14/23)),32)

    def test_replacement_removes_average_including_negative_average(self):
        f = dict(current1=25,slow_5=-10,current24=-20)
        self.assertTrue(matches(f,CurrentRule(25)))
        self.assertFalse(matches(f,CurrentRule(None,20)))
        self.assertFalse(matches(f,CurrentRule(25,20)))

    def test_original_control_has_no_added_current_bar_gate(self):
        f = dict(current1=-1,slow_5=20)
        self.assertTrue(matches(f,CurrentRule(None,20)))
        self.assertFalse(matches(f,CurrentRule(0)))
        self.assertTrue(matches(f,CurrentRule(None,None)))

    def test_half_degree_boundary_is_inclusive(self):
        f = dict(current1=27.5,slow_5=0)
        self.assertTrue(matches(f,CurrentRule(27.5)))
        self.assertFalse(matches(f,CurrentRule(27.500001)))

    def test_averaged_context_does_not_change_current_only_membership(self):
        a = dict(current1=20,slow_5=-40,current24=-30)
        b = dict(current1=20,slow_5=70,current24=60)
        self.assertEqual(matches(a,CurrentRule(20)),matches(b,CurrentRule(20)))

    def test_selection_ignores_later_outcomes_and_retains_original_control(self):
        parts = dict(development=[f'd{i}' for i in range(16)],validation=[f'v{i}' for i in range(5)],test=['later'])
        fs = []
        for days in parts.values():
            for day in days:
                for i in range(10):
                    fs.append(dict(session=day,current1=10 if i<5 else 5,slow_5=30 if i<5 else 10,
                        outcome=BarrierResult(i,'TARGET' if i<5 else 'STOP')))
        rules = [CurrentRule(0),CurrentRule(7.5),CurrentRule(15)]
        _,a,_ = choose(fs,parts,rules)
        self.assertEqual(a['validation_scores']['baseline']['signals'],25)
        self.assertIsNone(a['rules']['selected_replacement']['average_min'])
        self.assertEqual(a['rules']['selected_replacement']['minimum'],7.5)
        for f in fs:
            if f['session'] == 'later':
                f['outcome'] = BarrierResult(0,'STOP')
        _,b,_ = choose(fs,parts,rules)
        self.assertEqual(a,b)


if __name__ == '__main__':
    unittest.main()
