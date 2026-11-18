"""Causal EMA calculations, mirrored candle gates and chronological selection."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/'tools'))
from compare_ema8_failure_distances import BarrierResult
from study_ema8_lengths import ema, slopes, fast_touch, choose_pair


class EMALengthTests(unittest.TestCase):
    def test_known_ema_step_and_constant(self):
        self.assertEqual(ema([10,10,14,14],3),[10,10,12,13])
        self.assertEqual(ema([17]*50,24),[17]*50)
        self.assertEqual(ema([],8),[])
        with self.assertRaises(ValueError):
            ema([1],0)

    def test_ema_and_slope_do_not_use_future_prices(self):
        prices = [100+i%5 for i in range(60)]
        full = ema(prices+[10000]*20,24)
        self.assertEqual(ema(prices,24),full[:60])
        for d in (1,-1):
            self.assertEqual(slopes(ema(prices,24))[d],slopes(full)[d][:60])

    def test_short_long_mirror(self):
        row = dict(o=100.25,l=100,h=101.5,c=101.25)
        prior = [dict(l=100.25,h=101.75),dict(l=100.5,h=102)]
        self.assertTrue(fast_touch(row,prior,100.75,1))
        def mirror(r):
            return {k: -r[{'l':'h','h':'l'}.get(k,k)] for k in r}
        self.assertTrue(fast_touch(mirror(row),[mirror(p) for p in prior],-100.75,-1))

    def test_contact_depth_and_new_extreme_boundaries(self):
        row = dict(o=100,l=100,h=101.5,c=101.5)
        prior = [dict(l=100.25,h=102),dict(l=100.5,h=102)]
        self.assertTrue(fast_touch(row,prior,100,1))
        self.assertFalse(fast_touch(row,prior,99.999,1))
        self.assertTrue(fast_touch(row,prior,100+4.749*.25,1))
        self.assertFalse(fast_touch(row,prior,100+4.75*.25,1))
        self.assertFalse(fast_touch(row,[dict(l=100,h=102),prior[1]],100.75,1))

    def test_selection_ignores_later_results(self):
        parts = dict(development=[f'd{i}' for i in range(16)],validation=[f'v{i}' for i in range(5)],test=['later'])
        def entries(devwins,valwins,testwins):
            return [dict(session=days[i%len(days)],outcome=BarrierResult(i,'TARGET' if i<wins else 'STOP'))
                    for days,wins,n in ((parts['development'],devwins,160),
                                        (parts['validation'],valwins,50),(parts['test'],testwins,50))
                    for i in range(n)]
        pops = {(8,24):entries(100,30,50),(10,24):entries(120,40,0)}
        a = choose_pair(list(pops),pops,parts,.7,False)[0]
        pops[(8,24)] = entries(100,30,0)
        pops[(10,24)] = entries(120,40,50)
        b = choose_pair(list(pops),pops,parts,.7,False)[0]
        self.assertEqual(a,(10,24))
        self.assertEqual(a,b)


if __name__ == '__main__':
    unittest.main()
