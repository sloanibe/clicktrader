import unittest
from recovery import walk, signals, run, DATA, REVIEW
from study import load, Bar


class RecoveryTests(unittest.TestCase):
    def test_opposite_rule(self):
        for d in (1,-1):
            def bar(i,o,h,l,c):
                return Bar(i,'2026-11-12 07:00:0%d.000'%i,i*1000,d*o,
                           h if d>0 else -l,l if d>0 else -h,d*c,0,0)
            bars=[bar(1,99,100,93,100),bar(2,101,106,99,99),
                  bar(3,100,106,99,106),bar(4,107,107,100,100)]
            # First opposite close loses one tick. The next exits at breakeven.
            trade=walk(bars,0,-14)
            self.assertEqual((trade['exit_bar'],trade['ticks'],trade['need']),(4,0,21))
            # A daily goal hit intrabar takes precedence over that close.
            self.assertEqual(walk(bars,0,0)['ticks'],7)

    def test_contract(self):
        bars=load(DATA/'MESZ26_7tick_displacement_bars.csv')
        pins=signals(bars,REVIEW/'PinBarFeedbackV1_MESZ26.csv')
        days,trades,audit=run(bars,pins)
        self.assertEqual((len(days),len(trades),len(audit)),(30,57,746))
        self.assertEqual(sum(d['gross'] for d in days),169)
        self.assertEqual(sum(d['first_ticks'] for d in days),84)
        self.assertEqual([d['day'] for d in days if d['gross']!=7],['2026-11-09'])
        self.assertEqual([t['ticks'] for t in trades if t['day']=='2026-11-30'],
                         [-14,4,6,3,-14,-14,0,0,0,36])
        for t in trades:
            self.assertEqual(t['need']+t['prior'],7)
            self.assertLess(t['signal_bar'],t['exit_bar'])
        self.assertEqual(run(bars,pins,include_blocked=True)[1],trades)


if __name__ == '__main__':
    unittest.main()
