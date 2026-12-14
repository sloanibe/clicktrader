from compare import *
from collections import Counter
from math import sqrt

def local(ev,threshold=35,lo=18,hi=24,guard='default',count=(2,6)):
    r=[]
    for v in ev:
        if not (count[0]<=v['bars']<=count[1] and lo<=v['room']<=hi):continue
        if v['end_slope']<0 and guard not in ('slope1','slope5','either slope'):continue
        if guard=='slope1' and v['end1']<0:continue
        if guard=='slope5' and v['end5']<0:continue
        if guard=='either slope' and max(v['end_slope'],v['end1'])<0:continue
        if guard=='50' and v['a50']<30:continue
        if guard=='not slowing' and v['pb_pace']>v['drive_pace']:continue
        if guard=='pace15' and v['pace6']<15:continue
        if guard=='24 touch' and v['touch']!='24':continue
        if guard=='8 touch' and v['touch']!='8':continue
        if guard=='reclaim8' and not v['reclaimed']:continue
        if guard=='strong breakout' and v['new_by']<8:continue
        if guard=='low gap' and v['gap']>=12:continue
        if guard=='EMA' and not rules(v)['EMA reference']:continue
        if guard=='wide' and not rules(v)['EMA wide']:continue
        if guard=='EMA only':
            if not rules(v)['EMA reference']:continue
        elif guard=='union':
            if not (rules(v)['EMA wide'] or rules(v)['ADX35']):continue
        elif v['adx']<threshold or v['di']<=0:continue
        r.append(v)
    return r

def checks(panel):
    ev,days=generate(panel)
    variants={'ADX35':local(ev)}
    for thr in [20,25,28,30,31,32,33,34,36,37,38,39,40,42,45]:variants['threshold '+str(thr)]=local(ev,threshold=thr)
    for lo,hi in [(9,13),(14,17),(14,21),(15,24),(16,24),(17,24),(19,24),(20,24),(18,22),(18,23),(18,25),(18,26),(18,30),(25,30)]:
        variants['room %d-%d'%(lo,hi)]=local(ev,lo=lo,hi=hi)
    for k in ['slope1','slope5','either slope','50','not slowing','pace15','24 touch','8 touch','reclaim8','strong breakout','low gap','EMA','wide','EMA only','union']:
        variants[k]=local(ev,guard=k)
    for n in range(2,7):variants['bars '+str(n)]=local(ev,count=(n,n))
    for k in ['EMA wide','EMA loose','EMA reference','Efficiency12','ADX25','ADX30','ADX35','EMA + ADX35','order only','EMA steep','EMA50 rising']:
        for lo,hi in [(14,21),(18,24)]:
            variants[k+' %d-%d'%(lo,hi)]=[v for v in ev if v['end_slope']>=0 and v['bars']<=6 and lo<=v['room']<=hi and rules(v)[k]]
    for n in range(8,17):
        variants['gap '+str(n)]=[v for v in ev if v['end_slope']>=0 and v['bars']<=6 and 14<=v['room']<=21 and v['a8']>=40 and v['a24']>=45 and v['gap']>=n]
    variants['reference']=[v for v in variants['EMA reference 14-21'] if v['bars'] in (3,4)]
    variants['frequent AM']=[v for v in ev if v['end_slope']>=0 and v['bars']<=6 and 14<=v['room']<=18 and rules(v)['ADX20'] and v['time']<'08:00']
    variants['mid ADX']=[v for v in local(ev,threshold=20) if v['adx']<35]
    variants['ADX35 ex gaps']=[v for v in variants['ADX35'] if v['day'] not in ('2026-11-05','2026-11-26','2026-11-27')]
    rows=[];ledgers=[];ranges=[]
    rng=np.random.default_rng(8345)
    indices=rng.integers(len(days),size=(20000,len(days)))
    for name,g in variants.items():
        for pol in ('first','all','plan','am'):
            t=list(trades(g,pol));m=metrics(t)
            stats={}
            for f in ('entry','through','both','old'):
                h=metrics(list(trades(g,pol,f)),f)
                stats[f]=h['net']-(h['n']-h['open'] if f=='both' else 0) if h['open']==0 else None
            a=[r for r in t if r['day']<days[20 if panel=='Z' else 16]]
            rows.append(dict(test=name,policy=pol,**m,earlier=metrics(a)['net'],later=m['net']-metrics(a)['net'],**stats))
            if name in ('ADX35','EMA wide 14-21','reference','frequent AM','union') and pol in ('all','first'):
                ledgers.extend(dict(test=name,policy=pol,**r) for r in t)
                v=np.array([[sum((r['base_net'] or 0)>0 for r in t if r['day']==day),
                             sum(r['base_net']!=None for r in t if r['day']==day),
                             sum(r['base_net'] or 0 for r in t if r['day']==day)] for day in days])
                w,n,x=v[indices].sum(axis=1).T
                mask=n>0
                lo,hi=np.percentile(w[mask]*100/n[mask],[2.5,97.5])
                low,high=np.percentile(x[mask]/n[mask],[2.5,97.5])
                ranges.append(dict(test=name,policy=pol,lower=lo,upper=hi,low_ticks=low,high_ticks=high,
                                 minus_best_day=m['net']-max(v[:,2]),minus_worst_day=m['net']-min(v[:,2])))
    for label,data in [('checks',rows),('ledger',ledgers),('intervals',ranges)]:write(OUT/(panel+'_'+label+'.csv'),data)
    for name in ['ADX35','EMA wide 14-21','frequent AM','union']:
        t=list(trades(variants[name]))
        print(panel,name,'number',len(t),'bars',Counter(r['bars'] for r in t),'before8',sum(r['time']<'08:00' for r in t),
              'side',Counter((r['side'],r['base_net']>0) for r in t if r['base_net'] is not None),
              'room',Counter(r['room'] for r in t),'same filters',sum(rules(r)['EMA reference'] for r in t))
if __name__=='__main__':
    for p in 'ZU':checks(p)
