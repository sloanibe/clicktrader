"""Wilder ADX seeds, directional movement and causal confirmation rules."""
import math
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from study_ema8_adx import (ADXRule,adx_dmi,adx_reference,movements,populate_features,matches)


class ADXTests(unittest.TestCase):
    def test_known_nontrivial_wilder_fixture(self):
        h,l,c = [10,12,11,14,13,15],[8,9,7,10,8,12],[9,11,8,13,9,14]
        s = adx_dmi(h,l,c,2)
        self.assertEqual(s['adx'][:3],[None,None,None])
        self.assertAlmostEqual(s['plus'][2],100/3.5)
        self.assertAlmostEqual(s['minus'][2],100/3.5)
        self.assertAlmostEqual(s['dx'][3],60)
        self.assertAlmostEqual(s['adx'][3],30)
        self.assertAlmostEqual(s['adx'][4],20+5/9)
        self.assertAlmostEqual(s['adx'][5],((20+5/9)+100*7/17)/2)

    def test_trending_and_flat(self):
        c = list(range(10,60))
        s = adx_dmi([p+1 for p in c],[p-1 for p in c],c,14)
        self.assertEqual(s['adx'][27],100)
        self.assertEqual(s['plus'][-1],50)
        self.assertEqual(s['minus'][-1],0)
        flat = adx_dmi([10]*50,[10]*50,[10]*50,14)
        self.assertEqual(flat['adx'][-1],0)
        self.assertEqual(flat['plus'][-1],0)

    def test_competing_movement_ties_and_inside_bars(self):
        tr,p,m = movements([10,12,11],[8,6,7],[9,9,9])
        self.assertEqual(p,[0,0])
        self.assertEqual(m,[0,0])
        self.assertEqual(tr,[6,4])

    def test_true_range_includes_prior_close(self):
        tr,p,m = movements([11,20],[9,19],[10,19.5])
        self.assertEqual(tr,[10])
        self.assertEqual(p,[9])
        self.assertEqual(m,[0])

    def test_first_adx_has_two_smoothing_stages(self):
        c = list(range(20))
        s = adx_dmi([x+1 for x in c],[x-1 for x in c],c,7)
        self.assertEqual(s['adx'][:13],[None]*13)
        self.assertEqual(s['adx'][13],100)
        self.assertEqual(s['dx'][:7],[None]*7)

    def test_no_future_prices_affect_past(self):
        c = [100+math.sin(i/3) for i in range(100)]
        h,l = [x+.8 for x in c],[x-.7 for x in c]
        a = adx_dmi(h,l,c,14)
        b = adx_dmi(h+[10001,1],l+[9999,-1],c+[10000,0],14)
        for key in a:
            self.assertEqual(a[key],b[key][:100])

    def test_independent_reference(self):
        c = [100+math.sin(i/3)+math.cos(i/11) for i in range(300)]
        h,l = [x+.8 for x in c],[x-.7 for x in c]
        for n in (5,14,28):
            a,b = adx_dmi(h,l,c,n),adx_reference(h,l,c,n)
            for key in a:
                for x,y in zip(a[key],b[key]):
                    if x is not None:
                        self.assertAlmostEqual(x,y,places=9)

    def test_reflection_preserves_strength_and_mirrors_direction(self):
        c = [100+math.sin(i/3) for i in range(200)]
        h,l = [x+.8 for x in c],[x-.7 for x in c]
        a = adx_dmi(h,l,c,14)
        b = adx_dmi([-x for x in l],[-x for x in h],[-x for x in c],14)
        long,short = [dict(i=180,d=1)],[dict(i=180,d=-1)]
        populate_features(long,{14:a})
        populate_features(short,{14:b})
        for key in ('value','previous','change_1','change_3','lead','di_change_1'):
            self.assertAlmostEqual(long[0]['adx'][14][key],short[0]['adx'][14][key],places=10)

    def test_strength_without_direction_and_minimum_boundaries(self):
        x = dict(value=25,lead=-20,change_3=2)
        f = dict(adx={14:x})
        self.assertTrue(matches(f,ADXRule(minimum=25,maximum=25,change_bars=3,change_points=2)))
        self.assertFalse(matches(f,ADXRule(di_minimum=0)))
        x['lead'] = 5
        self.assertTrue(matches(f,ADXRule(di_minimum=5)))
        x['lead'] = 0
        self.assertFalse(matches(f,ADXRule(di_minimum=0)))

    def test_falling_strength_and_float_noise(self):
        f = dict(adx={14:dict(value=25,change_1=-2)})
        self.assertTrue(matches(f,ADXRule(change_bars=1,change_sign=-1,change_points=2)))
        self.assertFalse(matches(f,ADXRule(change_bars=1)))
        f['adx'][14]['change_1'] = 1e-14
        self.assertFalse(matches(f,ADXRule(change_bars=1)))

    def test_turn_and_cross_conditions(self):
        x = dict(value=25,previous=24,older=26,lead=3,previous_lead=-1)
        f = dict(adx={14:x})
        self.assertTrue(matches(f,ADXRule(family='turn_up')))
        self.assertTrue(matches(f,ADXRule(family='cross_adx',minimum=25)))
        self.assertTrue(matches(f,ADXRule(family='di_cross',di_minimum=0)))
        x['previous_lead'] = 1
        self.assertFalse(matches(f,ADXRule(family='di_cross',di_minimum=0)))
        x['di_change_3'] = -1
        self.assertFalse(matches(f,ADXRule(di_change_bars=3)))

    def test_invalid_inputs(self):
        for args in (([],[],[],0),([1],[],[1],1),([1],[0],[2],1)):
            with self.assertRaises(ValueError):
                adx_dmi(*args)


if __name__ == '__main__':
    unittest.main()
