"""Refine the pullback with a 24 EMA test and the first close back through it."""
from replay import *

def touch(b,raw,delay=0):
    out=[]
    for r in raw:
        i=r['i'];d=r['d'];j=i-r['bars']-1
        if d*(b[j].c-b[j].slow)<=0:continue
        wick=lambda z:d*(z.l if d>0 else z.h)
        reach=max(d*z.slow-wick(z) for z in b[j+1:i+1])
        if reach<0:continue
        for k in range(i,i+delay+1):
            z=b[k]
            if not valid(z) or not regular(z) or z.time[:10]!=r['day'] or z.time[11:16]>='08:00' or z.ms-b[k-1].ms>900000:break
            if d*(z.fast-z.slow)<=0 or d*(z.h if d>0 else z.l)>=d*r['swing']*4:break
            if d*(z.c-z.o)<=0 or d*(z.c-z.slow)<=0:continue
            tip=min(wick(t) for t in b[j+1:k+1])
            x=dict(r,i=k,time=z.time[11:],entry=z.c/4,room=int(d*(4*r['swing']-z.c)),
                   tip=tip*d/4,depth=int(d*4*r['swing']-tip),retraced=d*z.c-tip,
                   end_fast=slope(b,k,d,'fast'),end_slow=slope(b,k,d,'slow'),end_sep=d*(z.fast-z.slow),
                   closes8=d*(z.c-z.fast)>=0,anchor_room=d*(b[j].c-z.c),
                   bars_waited=k-i,reach24=reach,min_gap=min(d*(v.fast-v.slow) for v in b[j:k+1]),
                   slow_at_entry=z.slow/4,fast_at_entry=z.fast/4)
            out.append(x)
            break
    return out

def main24(panel):
    b,days=get(panel)
    raw=signals(b,days)
    initial=touch(b,raw)
    rows=[];trades=[];scores=[]
    for delay in (0,3):
        hits=initial if not delay else touch(b,raw,delay)
        for label,fn in [
            ('3 or 4',lambda r:r['bars'] in (3,4)),
            ('3',lambda r:r['bars']==3),('4',lambda r:r['bars']==4),
            ('18 or more ticks in up to 4 bars',lambda r:r['depth']>=18 and r['bars']<=4),
            ('3 or 4 and gap >= 3',lambda r:r['bars'] in (3,4) and r['min_gap']>=3),
            ('3 or 4 and gap >= 5',lambda r:r['bars'] in (3,4) and r['min_gap']>=5),
            ('3 or 4 and risk <= 16',lambda r:r['bars'] in (3,4) and r['room']<=18)]:
            subset=sorted([r for r in hits if fn(r)],key=lambda r:r['i'])
            subset=list({s['i']:s for s in reversed(subset)}.values())[::-1]
            for mode,flip in [('chart',False),('net',False),('net',True),('chart',True)]:
                if mode=='chart' and 'risk' in label:continue
                meta=dict(rule=label,wait=delay,mode=mode,opposite=flip)
                m,tr,day=run(b,days,subset,lambda r:True,mode,flip)
                stress={}
                for tag,kwargs in [('exit3',dict(cost=3)),('through',dict(through=1)),('extra_both',dict(cost=3,entry_cost=1))]:
                    st=run(b,days,subset,lambda r:True,mode,flip,**kwargs)[0]
                    stress[tag]=st['net'] if not st['unknown'] else 'incomplete'
                rows.append(dict(**meta,candidates=len(subset),**m,**stress))
                trades.extend(dict(**meta,**t) for t in tr)
                scores.extend(dict(**meta,**s) for s in day)
                if label=='3 or 4' or (mode=='net' and not flip and not delay):
                    print(panel,*meta.values(),len(subset),*(m[k] for k in ['active','one','goals','trades','targets','stops','net','worst','early','unknown']),*stress.values())
    independent=[]
    for r in initial:
        if r['bars'] not in (3,4) or r['room']<9:continue
        row=dict(r)
        for mode in ['chart','net']:
            t,risk=bracket(r,mode)
            j,pnl,why=resolve(b,r,t,risk)
            heat=max(-r['d']*((v.l if r['d']==1 else v.h)-b[r['i']].c) for v in b[r['i']+1:j+1])
            row.update({mode+'_stop':r['entry']-r['d']*risk/4,mode+'_pnl':pnl,mode+'_result':why,mode+'_time':b[j].time[11:],mode+'_adverse_bar_extreme':heat})
        independent.append(row)
        if r['day']=='2026-11-10' and r['time']=='07:46:12.104':
            print('MATCH',row)
            assert row['net_pnl']==18 and row['net_stop']==7528.25 and row['chart_stop']==7529.25
    for name,arr in [('independent',independent),('summary',rows),('trades',trades),('daily',scores)]:
        write(OUT/(panel+'_touch24_'+name+'.csv'),arr)
if __name__=='__main__':
    for panel in 'ZU':main24(panel)
