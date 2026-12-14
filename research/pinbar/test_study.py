import unittest

from study import Bar, DATA, EXAMPLES, collect, features, load, matches, replay, sequence


class PinStudyTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bars = load(DATA/'MESZ26_7tick_displacement_bars.csv')

    def test_examples_use_closed_history_only(self):
        for idx, body, reach, clear in [(30364, 0, 1, 2), (31577, 2, -2, 3)]:
            i = idx-self.bars[0].idx
            x = features(self.bars[:i+1], i)
            self.assertEqual((x['body'], x['reach'], x['clear']), (body,reach,clear))
            self.assertEqual(x, features(self.bars,i))
            self.assertTrue(matches(x))
            self.assertEqual(matches(x,reach=0), idx==30364)
            self.assertEqual(replay(self.bars,i)[1:], ('Target',7))

    def test_mirror(self):
        i = EXAMPLES[0]-self.bars[0].idx
        sample = self.bars[i-21:i+1]
        mirror = [b._replace(o=-b.o,c=-b.c,h=-b.l,l=-b.h,fast=-b.fast,slow=-b.slow)
                  for b in sample]
        a, b = features(sample,21),features(mirror,21)
        self.assertEqual((a.pop('side'),b.pop('side')),('Short','Long'))
        self.assertEqual(a.pop('price'),-b.pop('price'))
        self.assertEqual(a,b)

    def test_stop_opposite_and_breaks(self):
        def bar(i,o,h,l,c):
            return Bar(i,'2026-11-12 12:00:00.000',0,o,h,l,c,0,0)
        a = [bar(1,99,100,93,100),bar(2,101,106,99,99),bar(3,98,98,91,91)]
        self.assertEqual(replay(a,0)[1],'Unresolved')
        self.assertEqual(replay(a+[bar(4,90,91,84,84)],0)[1:],('Stop',-14))
        self.assertEqual(replay(a+[bar(4,90,91,83,83)],0)[1],'Unresolved')
        self.assertEqual(replay([a[0],bar(2,101,107,100,107),bar(3,108,108,101,101)],
                                0,target=10)[1:],('Opposite',1))
        after=bar(2,101,107,100,107)._replace(time='2026-11-12 13:00:00.000')
        self.assertEqual(replay([a[0],after],0)[1],'Unresolved')

    def test_session_regression(self):
        rows,bad=collect(self.bars)
        self.assertEqual([x.idx for x in bad],[9503,99808,103338])
        reference=[x for x in rows if matches(x)]
        active=list(sequence(reference))
        self.assertEqual((len(reference),len(active)),(746,690))
        self.assertTrue(all(a['end']<=b['index'] for a,b in zip(active,active[1:])))
        self.assertEqual(sum(x['ticks'] or 0 for x in active),672)
        self.assertTrue(all(abs(x['gap']-x['air']-7)<1e-6 for x in reference))


if __name__=='__main__':
    unittest.main()
