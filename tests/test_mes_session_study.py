"""Deterministic checks for MES session rules. Prices below are integer ticks."""
import unittest
from dataclasses import replace
from tools.mes_session_study import Bar, Policy, Study, Rule, Setup, resolve

def bar(o, c, t=420):
    h = c if c>o else c+7
    return Bar(1,'2026-11-02 07:00:00',t,o,h,h-7,c,0,0)

def mirror(b):
    return b._replace(o=-b.o,h=-b.l,l=-b.h,c=-b.c)

class Replay(unittest.TestCase):
    def test_target_needs_nine_ticks_from_actual_entry(self):
        b=[bar(94,99),bar(100,107),bar(108,101),bar(102,109),bar(110,115)]
        for d,bars in [(1,b),(-1,list(map(mirror,b)))]:
            e=resolve(bars,0,d,True,Policy())
            self.assertEqual(tuple(e),(3,7,'target',100*d))
        self.assertEqual(resolve(b,0,1,True,Policy(fill='close')).j,2)
        self.assertEqual(resolve(b,0,1,True,Policy(be='chart')).reason,'BE')

    def test_fixed_stop_and_gap(self):
        b=[bar(94,99),bar(100,93),bar(92,86)]
        self.assertEqual(resolve(b,0,1,True,Policy()).gross,-16)
        b[-1]=bar(82,86)
        self.assertEqual(resolve(b,0,1,True,Policy()).gross,-20)

    def test_queue_miss(self):
        b=[bar(94,99),bar(100,107),bar(108,109),bar(110,104)]
        self.assertEqual(resolve(b[:-1],0,1,True,Policy()).reason,'target')
        # No trade-through on touch. Once armed, protect the entry on reversal.
        b=[bar(94,99),bar(100,107),bar(108,102),bar(101,94)]
        self.assertEqual(resolve(b,0,1,True,Policy(buffer=1)).reason,'BE')
        self.assertEqual(resolve(b,0,1,True,Policy()).reason,'target')

    def test_runner_waits_for_profitable_opposite(self):
        b=[bar(94,99),bar(100,95),bar(94,101),bar(102,109),bar(110,117),
           bar(118,111),bar(110,104)]
        e=resolve(b,0,1,False,Policy())
        self.assertEqual(tuple(e),(5,8,'flip',100))
        self.assertEqual(resolve(b,0,1,False,Policy(runner='any')).j,1)

    def test_one_position_and_done_after_recovery(self):
        b=[bar(94,99),bar(100,93),bar(92,86),bar(90,96),bar(97,104),
           bar(105,112),bar(113,120),bar(121,128),bar(129,136),bar(137,130),
           bar(129,122),bar(125,129),bar(130,137)]
        day='2026-11-02'
        st=Study({day:b})
        st.signals[day]=[Setup(i,1,8,0,1,3,16,2,25,50,240,True) for i in (0,1,3,6,11)]
        p=Policy()
        a=st.replay(day,Rule(),p)
        self.assertEqual((a['trades'],a['goal'],a['net']),(2,True,12))
        self.assertEqual(st.replay(day,Rule(),replace(p,cap=1))['net'],-17)
        b[3]=b[3]._replace(minute=660)
        b[6]=b[6]._replace(minute=661)
        b[11]=b[11]._replace(minute=662)
        self.assertEqual(st.replay(day,Rule(),replace(p,recovery=660))['trades'],1)

if __name__=='__main__':
    unittest.main()
