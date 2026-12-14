"""Keep an initially slope-rejected pullback alive while the EMA order and original swing survive."""
from analyze import *

def reconsider(b,r,slope,wait=3):
    i=r['i'];d=r['d'];target=int(r['origin']*4);tip=d*int(4*r['tip'])
    assert r['slope'+str(slope)]<0
    for k in range(i+1,min(i+wait+1,len(b))):
        z=b[k]
        if z.time[:10]!=r['day'] or not regular(z) or not valid(z) or not 0<=z.ms-b[k-1].ms<=900000:
            return 'data end',None
        if d*(z.fast-z.slow)<=0:return 'EMA cross',None
        if extreme(z,d)>=d*target:return 'target already touched',None
        tip=min(tip,-extreme(z,-d))
        # The first eligible color + close + slope decides the setup. Never shop for a better price later.
        if d*(z.c-z.o)<=0 or d*(z.c-z.slow)<=0 or sl(b,k,d,slope,'slow')<=0:continue
        room=d*(target-z.c)
        event=dict(day=r['day'],time=z.time[11:],i=k,d=d,side=r['side'],bars=r['bars'],
                   origin=r['origin'],entry=z.c/4,room=room,stop=(z.c-d*room)/4,depth=d*target-tip,
                   ema8=z.fast/4,ema24=z.slow/4,gap=d*(z.fast-z.slow),entry_slope=sl(b,k,d,slope,'slow'),
                   wait_bars=k-i,wait_seconds=(z.ms-b[i].ms)/1000)
        if room>=4:event.update(track(b,event))
        return 'confirmed',event
    return 'expired',None

def evaluate(panel):
    b,days=get(panel)
    pool=[r for r in events(b,days) if r['fresh'] and r['bars']>=3 and r['room']>=14]
    records=[];summary=[];ledgers=[];plans=[]
    for r in pool:r.update(track(b,r))
    for look in [1,3,5]:
        blocked=[r for r in pool if r['slope'+str(look)]<0]
        checks={r['i']:reconsider(b,r,look,5) for r in blocked}
        for r in blocked:
            reason,event=reconsider(b,r,look,3)
            info=dict(lookback=look,day=r['day'],side=r['side'],bars=r['bars'],origin=r['origin'],
                      initial_time=r['time'],initial_price=r['entry'],initial_room=r['room'],
                      initial_gap=r['d']*(b[r['i']].fast-b[r['i']].slow),initial_slope=r['slope'+str(look)],reason=reason,
                      time='',room='',status='',pnl='',accepted=False)
            if event:
                info.update(event)
                info['accepted']=14<=event['room']<=21
            records.append(info)
        groups={'3-4':lambda r:r['bars']<=4,'5-6':lambda r:5<=r['bars']<=6,
                '3-6':lambda r:r['bars']<=6,'3+':lambda r:True,
                '3-6 original 14-21':lambda r:r['bars']<=6 and r['room']<=21,
                '3-6 original 22+':lambda r:r['bars']<=6 and r['room']>21}
        for length,include in groups.items():
            g=[r for r in blocked if include(r)]
            for wait in [1,2,3,5]:
                results=[checks[r['i']] if wait==5 else reconsider(b,r,look,wait) for r in g]
                c=Counter(status for status,event in results)
                for lower,upper in [(14,21),(14,30),(12,21),(9,21)]:
                    q=[event for status,event in results if event and lower<=event['room']<=upper]
                    meta=dict(lookback=look,length=length,maxwait=wait,minimum=lower,maximum=upper)
                    summary.append(dict(**meta,blocked=len(g),cross=c['EMA cross'],expired=c['expired'],session_end=c['data end'],
                         used_target=c['target already touched'],confirmed=c['confirmed'],
                         too_close=sum(1 for status,event in results if event and event['room']<lower),
                         too_far=sum(1 for status,event in results if event and event['room']>upper),**stat(q)))
                    if lower!=14 or upper!=21 or wait!=3 or length not in ('3-4','3-6','5-6'):continue
                    initial=[r for r in pool if include(r) and r['room']<=21 and r['slope'+str(look)]>=0]
                    for kind,x in [('immediate',initial),('delayed',q),('combined',sorted(initial+q,key=lambda r:r['i']))]:
                        plan=sequential(x)
                        first=list(reversed(list({r['day']:r for r in reversed(plan)}.values())))
                        for label,arr in [('all',plan),('first',first),('limits',sequential(x,True))]:
                            plans.append(dict(**meta,entries=kind,selection=label,**stat(arr)))
        print(panel,look)
        for row in summary:
            if row['lookback']==look and row['maxwait']==3 and row['minimum']==14 and row['maximum']==21:
                print(row['length'],*[row[k] for k in 'blocked confirmed too_close too_far n touched wins losses open ticks'.split()])
    keys=list(dict.fromkeys(k for r in records for k in r))
    write(OUT/(panel+'_waiting.csv'),[{k:r.get(k) for k in keys} for r in records])
    write(OUT/(panel+'_delay.csv'),summary)
    write(OUT/(panel+'_combined.csv'),plans)
if __name__=='__main__':
    for panel in 'ZU':evaluate(panel)
