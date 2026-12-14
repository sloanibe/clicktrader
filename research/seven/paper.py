"""Frozen compression fade. Offline research only. No fitting and no broker access."""
import argparse
import csv
import sys
from collections import defaultdict
from datetime import datetime
from typing import NamedTuple

class Bar(NamedTuple):
    contract:str
    id:int
    stamp:datetime
    o:int
    h:int
    l:int
    c:int

    @property
    def direction(self):
        return 1 if self.c==self.h else -1

    @property
    def seconds(self):
        t=self.stamp
        return t.hour*3600+t.minute*60+t.second+t.microsecond/1000000

def read_export(path):
    with open(path,encoding='utf-8-sig',newline='') as f:
        for row in csv.DictReader(f):
            ticks=[float(row[k])*4 for k in ('Open','High','Low','Close')]
            if not row['Contract'].startswith('MES') or not all(k.is_integer() for k in ticks):
                raise ValueError('Expected an MES export with prices in quarter-point increments')
            yield Bar(row['Contract'],int(row['BarNumber']),datetime.fromisoformat(row['Time']),*map(int,ticks))

def signal(bars,i):
    if i<48: return 0
    recent=bars[i-48:i]
    hi=max(v.h for v in recent[-10:])
    lo=min(v.l for v in recent[-10:])
    width=hi-lo
    full=max(v.h for v in recent)-min(v.l for v in recent)
    bar=bars[i]
    d=bar.direction
    edge=hi-bar.c if d==1 else bar.c-lo
    if 100*width>35*full or 20*edge>width: return 0
    if all(b.direction==d for b in recent[-5:]): return 0
    path=sum(abs(bars[j].c-bars[j-1].c) for j in range(i-47,i+1))
    if 4*d*(bar.c-recent[0].c)<-path: return 0
    return -d

def replay(bars,st,end,cut,complete,through):
    i=st
    net=0
    trace=[]
    while i<end and bars[i].seconds<cut and len(trace)<2 and net<7:
        side=signal(bars,i)
        if not side:
            i+=1
            continue
        entry=bars[i+1].o
        target=10-net
        for j in range(i+1,end+1):
            b=bars[j]
            if min(side*(b.l-entry),side*(b.h-entry))<=-23:
                pnl=min(-23,side*(b.o-entry))-3
                break
            if max(side*(b.l-entry),side*(b.h-entry))>=target+through:
                pnl=target-3
                break
        else:
            if not complete: return None,trace
            pnl=side*(bars[end].c-entry)-3
        net+=pnl
        trace.append((bars[i].id,side,entry,bars[j].id,pnl,bars[j].seconds))
        i=j+13
    return (net if complete or net>=7 or len(trace)==2 else None),trace

def score(bars,after,early_dates):
    days=defaultdict(list)
    for i,b in enumerate(bars):
        day=b.stamp.date().isoformat()
        if day>after and b.stamp.weekday()<5 and b.seconds>=23400:
            days[day].append(i)
    for day,indices in sorted(days.items()):
        close=36000 if day in early_dates else 46800
        cut=min(39600,close-600)
        st=indices[0]
        if st<48 or bars[st].seconds>23580:
            yield [day,'missing open or context','','','','','']
            continue
        end=st
        reason='truncated'
        for j in range(st-48,indices[-1]+1):
            b=bars[j]
            if b.h-b.l!=7 or b.c not in (b.h,b.l) or not b.l<=b.o<=b.h:
                reason='invalid 7-tick bar'
                break
            if j>st-48:
                prev=bars[j-1]
                if b.id!=prev.id+1 or b.contract!=prev.contract or b.stamp<prev.stamp:
                    reason='sequence break'
                    break
                if j>st and (b.stamp-prev.stamp).total_seconds()>900:
                    reason='data gap'
                    break
            end=j
            if j>=st and b.seconds>=close:
                reason='complete'
                break
        if end<=st:
            yield [day,reason,'','','','','']
            continue
        for through in [0,1]:
            net,t=replay(bars,st,end,cut,reason=='complete',through)
            yield [day,reason,through,'' if net is None else net,len(t),
                   t[-1][-1] if net is not None and net>=7 else '',
                   ' / '.join(f'#{i} {"long" if d==1 else "short"} {p/4:.2f} to #{j} {gain:+d}t'
                              for i,d,p,j,gain,_ in t)]

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('export',help='One chronological 7-tick MES RangeBarDiagnostics CSV in Pacific time')
    parser.add_argument('--after',default='2026-12-11',help='Exclusive start date YYYY-MM-DD')
    parser.add_argument('--early-close',action='append',default=['2026-11-27'],help='Add a 10 AM close date')
    args=parser.parse_args()
    out=csv.writer(sys.stdout)
    out.writerow(['day','coverage','through_ticks','resolved_net','closed_trades','goal_seconds_PT','trades'])
    out.writerows(score(list(read_export(args.export)),args.after,args.early_close))
