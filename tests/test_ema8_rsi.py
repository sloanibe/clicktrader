"""RSI research math, causality, symmetry and confirmation-rule boundaries."""
import math
import sys
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tools'))
from study_ema8_rsi import RSIRule,matches,populate_rsi_features,rsi_net_absolute_reference,wilder_rsi


class RSITests(unittest.TestCase):
    def test_known_wilder_initial_value(self):
        prices=[44.34,44.09,44.15,43.61,44.33,44.83,45.10,45.42,45.84,46.08,45.89,46.03,45.61,46.28,46.28]
        values=wilder_rsi(prices,14)
        self.assertTrue(all(v is None for v in values[:14]))
        self.assertAlmostEqual(values[14],70.4641350211,places=8)

    def test_rising_falling_and_flat(self):
        self.assertEqual(wilder_rsi(list(range(50)),14)[-1],100)
        self.assertEqual(wilder_rsi(list(range(50,0,-1)),14)[-1],0)
        self.assertEqual(wilder_rsi([100]*50,14)[-1],50)

    def test_future_prices_do_not_change_past_values(self):
        prices=[100+math.sin(i/3) for i in range(100)]
        self.assertEqual(wilder_rsi(prices,14),wilder_rsi(prices+[200,20,300],14)[:100])

    def test_independent_formulation_and_price_scale(self):
        prices=[100+math.sin(i/3)+math.cos(i/7) for i in range(300)]
        a=wilder_rsi(prices,14);b=rsi_net_absolute_reference(prices,14)
        c=wilder_rsi([2*p+100 for p in prices],14)
        for x,y,z in zip(a[14:],b[14:],c[14:]):
            self.assertAlmostEqual(x,y,places=9)
            self.assertAlmostEqual(x,z,places=9)

    def test_long_short_confirmation_symmetry(self):
        values=[50+i/20 for i in range(301)]
        a=[dict(i=300,d=1)];b=[dict(i=300,d=-1)]
        populate_rsi_features(a,[],{14:values})
        populate_rsi_features(b,[],{14:[100-v for v in values]})
        p=RSIRule(14,minimum=60,maximum=80,momentum_bars=1,mean_bars=3)
        self.assertEqual(a[0]['aligned_14'],b[0]['aligned_14'])
        self.assertTrue(matches(a[0],p));self.assertTrue(matches(b[0],p))

    def test_zero_momentum_requires_actual_rise(self):
        f=dict(aligned_14=60,delta_14_1=0)
        self.assertFalse(matches(f,RSIRule(momentum_bars=1)))
        f['delta_14_1']=1e-14
        self.assertFalse(matches(f,RSIRule(momentum_bars=1)))
        f['delta_14_1']=.01
        self.assertTrue(matches(f,RSIRule(momentum_bars=1)))

    def test_crossback_and_dip_are_past_only_conditions(self):
        f=dict(aligned_14=55,previous_14=49,older_14=50,recent_low_14_5=42)
        self.assertTrue(matches(f,RSIRule(family='crossback',minimum=50)))
        self.assertTrue(matches(f,RSIRule(family='turn',minimum=50)))
        self.assertTrue(matches(f,RSIRule(family='dip_reclaim',minimum=50,dip_level=45)))
        f['recent_low_14_5']=48
        self.assertFalse(matches(f,RSIRule(family='dip_reclaim',minimum=50,dip_level=45)))

    def test_invalid_length(self):
        with self.assertRaises(ValueError):wilder_rsi([1,2],0)


if __name__=='__main__':unittest.main()
