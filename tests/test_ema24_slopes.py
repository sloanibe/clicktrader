"""Slope units, causal windows, baseline controls and chronological selection."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from compare_ema8_failure_distances import BarrierResult
from study_ema24_slopes import SlopeRule,matches,add_features,choose


class EMA24SlopeTests(unittest.TestCase):
    def test_baseline_uses_average_not_current_or_best(self):
        f = dict(slow_5=20,current24=-10,current1=-2,recent_min=-15)
        self.assertTrue(matches(f,SlopeRule()))
        self.assertFalse(matches(f,SlopeRule(current3_min=0)))
        self.assertFalse(matches(f,SlopeRule(current1_min=0)))
        self.assertFalse(matches(f,SlopeRule(recent_min=0)))
        f['slow_5'] = 19.999999
        f['current24'] = 70
        self.assertFalse(matches(f,SlopeRule()))

    def test_thresholds_are_inclusive_and_joint_gates_both_apply(self):
        f = dict(slow_5=30,current24=25,current1=20,recent_min=15)
        self.assertTrue(matches(f,SlopeRule(30,25,20,15)))
        self.assertFalse(matches(f,SlopeRule(30.001,25,20,15)))
        self.assertFalse(matches(f,SlopeRule(30,25.001,20,15)))

    def test_tick_scaled_angles_and_reflection(self):
        rows = [dict(e24=100+.25*i) for i in range(20)]
        a = [dict(i=15,d=1)]
        b = [dict(i=15,d=-1)]
        add_features(a,rows)
        add_features(b,[dict(e24=-r['e24']) for r in rows])
        for key in ('current1','recent_min'):
            self.assertAlmostEqual(a[0][key],45)
            self.assertAlmostEqual(a[0][key],b[0][key])
        self.assertEqual(a[0]['current3_ticks_per_bar'],1)
        self.assertEqual(a[0]['current1_ticks_per_bar'],1)

    def test_future_values_do_not_change_features(self):
        rows = [dict(e24=100+.25*i) for i in range(20)]
        a,b = [dict(i=15,d=1)],[dict(i=15,d=1)]
        add_features(a,rows)
        add_features(b,rows+[dict(e24=10000),dict(e24=-1000)])
        self.assertEqual(a,b)

    def test_baseline_is_scored_on_matching_subset_of_discovery_universe(self):
        parts = dict(development=[f'd{i}' for i in range(16)],validation=[f'v{i}' for i in range(5)],test=['later'])
        fs = []
        for days in (parts['development'],parts['validation'],parts['test']):
            for day in days:
                for i in range(10):
                    fs.append(dict(session=day,slow_5=30 if i<5 else 10,
                        current24=25,current1=20,recent_min=15,
                        outcome=BarrierResult(i,'TARGET' if i<5 else 'STOP')))
        rules = [SlopeRule(0),SlopeRule(20),SlopeRule(30)]
        _,a,_ = choose(fs,parts,rules)
        self.assertEqual(a['validation_scores']['baseline']['signals'],25)
        self.assertEqual(a['validation_scores']['baseline']['success_rate'],1)
        for f in fs:
            if f['session'] == 'later':
                f['outcome'] = BarrierResult(0,'STOP' if f['slow_5']>=20 else 'TARGET')
        _,b,_ = choose(fs,parts,rules)
        self.assertEqual(a,b)

    def test_higher_average_threshold_only_removes_entries(self):
        fs = [dict(slow_5=n) for n in range(90)]
        sets = [{f['slow_5'] for f in fs if matches(f,SlopeRule(t))} for t in (20,30,40)]
        self.assertTrue(sets[2] < sets[1] < sets[0])


if __name__ == '__main__':
    unittest.main()
