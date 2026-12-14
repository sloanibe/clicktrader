"""Run from the project root using python3 -m unittest discover -s research/pinbar."""
import unittest
from december import Panel, BASE, Model, DEC, DATA, load, stats, Bar


class Execution(unittest.TestCase):
    def test_both_sides_and_constant_quote_shift(self):
        for d in (-1, 1):
            for offset in (0, -1, -3):
                def bar(i, o, h, l, c):
                    high, low = sorted([d*h, d*l], reverse=True)
                    return Bar(i, DEC+' 07:00:0%d.000'%i, i*1000, offset+d*o,
                               offset+high, offset+low, offset+d*c, 0, 0)
                p=Panel([bar(0,99,100,93,100),bar(1,101,107,100,107),
                         bar(2,108,108,101,101),bar(3,103,109,102,102)],False)
                # First opposite bar would realize -1. Next bar touches +9 and closes at +2.
                self.assertEqual(p.exit_at(0,9,BASE),(3,9,'Goal'))
                self.assertEqual(p.exit_at(0,9,Model(through=1)),(3,2,'Flip'))
                self.assertEqual(p.exit_at(0,24,BASE),(3,2,'Flip'))
                for m,expected in [(BASE,7),(Model(through=1),0)]:
                    row=p.replay([dict(i=0,id='P1')],model=m)[0]
                    self.assertEqual(row['net'],expected)
                q=Panel([bar(0,99,100,93,100),bar(1,99,100,93,93),bar(2,92,93,86,86)],False)
                self.assertEqual(q.replay([dict(i=0,id='P1')])[0]['net'],-16)

    @classmethod
    def setUpClass(cls):
        cls.p=Panel(load(DATA/'MESZ26_7tick_displacement_bars.csv'),True)

    def test_reconcile(self):
        p=self.p
        for mode,total,expected in [('Pin',73,7),('EMA',-10,-35),('Both',7,-143)]:
            rows=p.replay(p.baseline,mode)
            actual=stats(rows)
            self.assertEqual((actual['net'],actual['dec3'],actual['unresolved']),(total,expected,0))
        self.assertEqual(p.replay(p.baseline,'Both',Model(1,0),only=DEC)[0]['net'],-97)

    def test_p604_and_short_recovery(self):
        p=self.p
        audit=[]
        p.replay(p.baseline,only=DEC,audit=audit)
        r,=audit
        self.assertEqual((r['id'],r['entry'],r['chart_exit'],r['fill'],r['pnl']),
                         ('P604',7383.25,7385.5,7385.0,7))
        tight=[x for x in p.baseline if x['air']>=4 and x['slow']>=55]
        for m in (BASE,Model(through=1)):
            audit=[]
            rows=p.replay(tight,'Both',m,'Five and 32',audit=audit)
            dec=[r for r in audit if r['day']==DEC]
            self.assertEqual([(r['id'],r['pnl']) for r in dec],
                             [('E742',-16),('E743',1),('P604',0),('E747',4),('P608',18)])
            self.assertEqual((dec[-1]['fill'],dec[-1]['running']),(7375.25,7))
            self.assertTrue(all(r['trades']<=5 and r['low']>=-32 and not r['unresolved'] for r in rows))
            self.assertEqual(stats(rows)['net'],171 if m==BASE else 149)

    def test_independent_ledger(self):
        p=self.p
        events=sorted(p.ema+[(x['i'],x['id']) for x in p.baseline])
        ledger=[]
        p.replay(p.baseline,'Both',audit=ledger)
        # Independent walk in index order. Compute price levels directly from cash balance.
        fresh=[]
        for day in p.days:
            net=0
            available=0
            for i,label in events:
                b=p.bars[i]
                if i<available or b.time[:10]!=day or b.time[11:16]>='11:00':
                    continue
                long=b.c==b.h
                target=b.c+(9-net if long else net-9)
                stop=b.c+(-14 if long else 14)
                for j in range(i+1,len(p.bars)):
                    q=p.bars[j]
                    self.assertEqual(q.time[:10],day)
                    if (q.l<=stop if long else q.h>=stop):
                        net-=16
                    elif (q.h>=target if long else q.l<=target):
                        net=7
                    elif (q.o>q.c>=b.c+2 if long else q.o<q.c<=b.c-2):
                        net+=abs(q.c-b.c)-2
                    else:
                        continue
                    available=j
                    fresh.append((day,label,q.time[11:],net))
                    break
                if net==7:
                    break
        self.assertEqual(fresh,[(r['day'],r['id'],r['exit_time'],r['running']) for r in ledger])


if __name__=='__main__':
    unittest.main()
