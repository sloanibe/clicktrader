import unittest
from datetime import datetime,timedelta
import numpy as np
from engine import outcome,replay,load,run,OUT
from signals import Bank
from validate import read
import paper

class Execution(unittest.TestCase):
    def test_stop_before_target_and_short_symmetry(self):
        a=np.array([[100.,112,88,105,23500]])
        for d in [-1,1]:
            self.assertEqual(outcome(a,0,d,10,10,0)[1],-13)

    def test_costs_through_and_time_exit(self):
        a=np.array([[100.,110,98,107,23500]])
        self.assertEqual(outcome(a,0,1,10,14,0)[1],7)
        self.assertEqual(outcome(a,0,1,10,14,0,3,1)[1],4)
        self.assertEqual(outcome(a,0,1,9,14,0)[1],6)

    def test_no_entry_and_recovery(self):
        a=np.array([[100.,101,99,100,23400+i] for i in range(25)])
        a[1,2]=77
        a[15,1]=136
        sig=np.zeros(25,dtype=np.int8)
        v=np.zeros(9)
        trades=np.zeros((6,11))
        policy=np.array([0,23,6,63,12,0,270])
        replay(a,0,24,24,sig,policy,v,trades)
        self.assertEqual(tuple(v[:4]),(0,0,0,-1))
        sig[:]=1
        replay(a,0,24,24,sig,policy,v,trades)
        self.assertEqual(tuple(v[:4]),(7,-26,2,23415))
        self.assertEqual(tuple(trades[:2,0]),(0,14))
        self.assertEqual(tuple(trades[:2,5]),(10,36))
        policy[3]=51
        replay(a,0,24,24,sig,policy,v,trades)
        self.assertEqual(tuple(v[:3]),(-26,-26,1))

    def test_unfinished_morning(self):
        start=datetime(2026,12,14,6,29,12)
        bars=[paper.Bar('MESH27',i,start+timedelta(seconds=i),100,107,100,107) for i in range(60)]
        results=list(paper.score(bars,'2026-12-11',[]))
        self.assertEqual(results[0][3],'')
        self.assertEqual(results[0][1],'truncated')

class HistoricalChecks(unittest.TestCase):
    def test_future_changes_do_not_change_signals(self):
        p=load('validation')
        specs=read(OUT/'shortlist.json')[::12]+read(OUT/'in_sample.json')[:1]
        i=p.bounds[4,0]+80
        b=Bank(p)
        before=[b.signal(s['rule'])[:i].copy() for s in specs]
        p.data[i:,:4]+=100
        p.data[i:,4]+=10
        b=Bank(p)
        for sig,s in zip(before,specs):
            np.testing.assert_array_equal(b.signal(s['rule'])[:i],sig)

    def test_standalone_and_batch_on_every_session(self):
        p=load('discovery','validation','test')
        spec=read(OUT/'in_sample.json')[0]
        signal=Bank(p).signal(spec['rule'])
        for through in (0,1):
            d,t=run(p,signal,spec['policy'],through=through)
            for day,(st,cut,end) in zip(p.days,p.bounds):
                start=datetime.strptime(str(day),'%Y%m%d')
                bars=[paper.Bar('MES',j,start+timedelta(seconds=sec),o,h,l,c)
                      for j,(o,h,l,c,sec) in enumerate(p.data[st-48:end+1],st-48)]
                net,tr=paper.replay(bars,48,len(bars)-1,35400 if day==20261127 else 39600,True,through)
                self.assertEqual(net,d[d.day==day].net.iat[0])
                self.assertEqual([(i,j,pnl) for i,side,price,j,pnl,sec in tr],
                    list(t[t.day==day][['signal','exit','pnl']].itertuples(index=False,name=None)))
if __name__=='__main__': unittest.main()
