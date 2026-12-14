"""First countertrend bar sets the target. First trend-colored close after the pullback sets entry."""
from replay import *

def measure(b,days):
    candidates=[]
    for src in signals(b,days,end='13:00',min_sep=8):
        if src['bars'] not in (3,4):continue
        i=src['i'];d=src['d'];first=i-src['bars'];z=b[first]
        wick=z.h if d==1 else z.l
        room=d*(wick-b[i].c)
        if room<9:continue
        hit24=any((v.l<=v.slow if d==1 else v.h>=v.slow) for v in b[first:i+1])
        hit8=any((v.l<=v.fast if d==1 else v.h>=v.fast) for v in b[first:i+1])
        row=dict(day=src['day'],time=src['time'],side=src['side'],bars=src['bars'],i=i,d=d,
                 first_counter=z.time[11:],swing=wick/4,entry=b[i].c/4,room=room,stop=(b[i].c-d*room)/4,
                 sep=src['sep'],end_sep=src['end_sep'],test='24' if hit24 else '8' if hit8 else 'none')
        candidates.append(row)
    return candidates

def study(panel):
    b,days=get(panel)
    candidates=measure(b,days)
    table=[]
    detail=[]
    for session in ['morning','regular']:
        for floor in [9,10,12,14,16,18,20,22,24]:
            subset=[r for r in candidates if r['room']>=floor and (session=='regular' or r['time'][:5]<'08:00')]
            m,tr,ds=run(b,days,subset,lambda r:True,'chart',False)
            st,_,_=run(b,days,subset,lambda r:True,'chart',False,cost=3)
            table.append(dict(session=session,minimum=floor,**m,exit3=st['net'] if st['unknown']==0 else None))
            detail.extend(dict(session=session,minimum=floor,**t) for t in tr)
    write(OUT/(panel+'_wick_thresholds.csv'),table)
    write(OUT/(panel+'_wick_trades.csv'),detail)
    if panel=='Z':
        examples=[]
        for t in ['11:08:38.420','07:46:12.104']:
            r=next(r for r in candidates if r['day']=='2026-11-10' and r['time']==t)
            j,pnl,why=resolve(b,r,r['room'],r['room'])
            print(r,why,b[j].time,pnl)
            assert why=='target' and pnl==r['room']-2
            examples.append(dict(**r,exit_time=b[j].time[11:],exit_index=j,pnl=pnl))
        write(OUT/'examples.csv',examples)
if __name__=='__main__':
    for panel in 'ZU':study(panel)
