"""Stochastic formula, causal windows, mirrored rules and model selection."""
import math
import sys
import unittest
from dataclasses import replace
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from compare_ema8_failure_distances import BarrierResult
from study_ema8_stochastic import (StochRule,stochastic,reference_at,sma,
    populate_features,matches,shortlist,complexity)


class StochasticTests(unittest.TestCase):
    def test_known_sma_smoothing_fixture(self):
        k,d = stochastic([10]*5,[0]*5,[2,4,6,8,10],2,3,2)
        self.assertEqual(k,[None,None,None,60,80])
        self.assertEqual(d,[None,None,None,None,70])

    def test_rolling_extremes_expire(self):
        h,l,c = [10,20,13,14,15],[0,1,2,3,4],[5,10,11,12,13]
        k,_ = stochastic(h,l,c,3,1,1)
        self.assertAlmostEqual(k[-1],100*11/13)
        self.assertEqual(k[:2],[None,None])

    def test_flat_window_and_invalid_parameters(self):
        self.assertEqual(stochastic([7]*8,[7]*8,[7]*8,3,1,1)[0][-1],50)
        for args in (([],[],[],0),([1],[],[1],1),([2],[0],[3],1),([2],[0],[1],1,0)):
            with self.assertRaises(ValueError):
                stochastic(*args)
        with self.assertRaises(ValueError):
            sma([1],0)

    def test_direct_window_reference(self):
        c = [100+math.sin(i/3)+math.cos(i/7) for i in range(100)]
        h,l = [p+.8 for p in c],[p-.7 for p in c]
        for n,ks,ds in ((5,1,3),(14,3,3),(28,5,3),(9,3,5)):
            k,d = stochastic(h,l,c,n,ks,ds)
            for i in range(40,100):
                a,b = reference_at(h,l,c,i,n,ks,ds)
                self.assertAlmostEqual(k[i],a,places=10)
                self.assertAlmostEqual(d[i],b,places=10)

    def test_no_future_prices_affect_past(self):
        c = [100+math.sin(i/3) for i in range(80)]
        h,l = [p+.8 for p in c],[p-.7 for p in c]
        a = stochastic(h,l,c,14,3,3)
        b = stochastic(h+[10001,1],l+[9999,-1],c+[10000,0],14,3,3)
        self.assertEqual(a[0],b[0][:80])
        self.assertEqual(a[1],b[1][:80])

    def test_price_reflection_mirrors_long_short(self):
        c = [100+math.sin(i/3) for i in range(100)]
        h,l = [p+.8 for p in c],[p-.7 for p in c]
        a = stochastic(h,l,c,14,3,3)
        b = stochastic([-p for p in l],[-p for p in h],[-p for p in c],14,3,3)
        long,short = [dict(i=90,d=1)],[dict(i=90,d=-1)]
        populate_features(long,{(14,3,3):a})
        populate_features(short,{(14,3,3):b})
        for key,value in long[0]['stoch'][(14,3,3)].items():
            self.assertAlmostEqual(value,short[0]['stoch'][(14,3,3)][key],places=10)

    def test_dip_window_excludes_current(self):
        k = [80]*50+[10]
        fs = [dict(i=50,d=1)]
        populate_features(fs,{(14,3,3):(k,k)})
        self.assertEqual(fs[0]['stoch'][(14,3,3)]['recent_low_5'],80)

    def test_confirmation_boundaries_and_cross_events(self):
        x = dict(k=60,d=59,previous=49,previous_d=50,older=51,
                 delta_3=2,recent_low_5=20)
        f = dict(stoch={(14,3,3):x})
        self.assertTrue(matches(f,StochRule(minimum=60,maximum=60,above_d=True,momentum_bars=3,momentum_points=2)))
        self.assertTrue(matches(f,StochRule(family='cross_d')))
        self.assertTrue(matches(f,StochRule(family='crossback',minimum=50)))
        self.assertTrue(matches(f,StochRule(family='turn')))
        self.assertTrue(matches(f,StochRule(family='dip_reclaim',minimum=50,dip_level=20)))
        x['previous_d'] = 48
        self.assertFalse(matches(f,StochRule(family='cross_d')))
        x['delta_3'] = 1e-14
        self.assertFalse(matches(f,StochRule(momentum_bars=3)))
        x['d'] = 60
        self.assertFalse(matches(f,StochRule(above_d=True)))

    def test_later_outcomes_do_not_select_rules(self):
        parts = dict(development=[f'd{i}' for i in range(16)],validation=[f'v{i}' for i in range(5)],test=['later'])
        fs = []
        for days,n in ((parts['development'],160),(parts['validation'],50),(parts['test'],40)):
            for i in range(n):
                fs.append(dict(session=days[i%len(days)],keep=i%2 == 0,
                    outcome=BarrierResult(i,'TARGET' if i%2 == 0 else 'STOP')))
        match = lambda f,p:p.family == 'none' or f['keep']
        rules = [StochRule(minimum=60)]
        a = shortlist(fs,parts,rules,match,complexity,StochRule(family='none'))[1]
        for f in fs:
            if f['session'] == 'later':
                f['outcome'] = BarrierResult(0,'STOP')
        b = shortlist(fs,parts,rules,match,complexity,StochRule(family='none'))[1]
        self.assertEqual(a,b)
        self.assertNotEqual(a['selected'],'baseline')


if __name__ == '__main__':
    unittest.main()
