from universe import *
from interrupted import broken
from collections import Counter
for p in 'ZU':
 b,days=get(p)
 ev=[]
 for r in read(OUT/(p+'_features.csv')):
  i,d,n=map(int,[r['i'],r['d'],r['bars']]);j=i-n-1
  if not (2<=n<=6 and 18<=int(r['room'])<=24 and float(r['end_slope'])>=0 and float(r['gap'])>=12 and float(r['a8'])>=40 and float(r['a24'])>=45):continue
  ev.append((i,j,d,n,int(r['room']),float(r['adx'])>=35 and float(r['di'])>0,False))
 ax,di=adx14(*[np.array([getattr(z,k) for z in b],float) for k in ("h","l","c")])
 for r in broken(b,days):
  if r['extra_depth']<1 or r['slope3']<0 or not 18<=r['room']<=24 or r['angle8']<40 or r['angle24']<45 or r['pre_gap']<12:continue
  ev.append((r['i'],r['first_i']-r['leg1']-1,r['d'],r['bars']+1,r['room'],False,True))
 rows=[]
 for i,j,d,n,room,adx,mixed in sorted(ev):
  assert j==i-n-1
  if mixed:adx=ax[j]>=35 and d*di[j]>0
  if b[j-23].time[:10]!=b[j].time[:10] or any(not valid(b[k]) or b[k].ms-b[k-1].ms>900000 for k in range(j-22,j-2)):continue
  base=(b[j-3].ms-b[j-23].ms)/20000
  drive=(b[j].ms-b[j-3].ms)/3000
  pull=(b[i-1].ms-b[j].ms)/(1000*n)
  net,late=[settle(b,i,d,room,entry_slip=k)[1] for k in (0,2)]
  if net==None or late==None:continue
  rows.append(dict(day=b[i].time[:10],time=b[i].time[11:],n=n,room=room,adx=adx,mixed=mixed,net=net,late=late,fast=drive<=base,quick=pull<=base,direct=room+7>=5*n,run=d*(b[j].c-b[j-3].c)>=15,drive=drive,pull=pull,ref=base,trigger=(b[i].ms-b[i-1].ms)/1000))
 def show(g):
  return (len(g),sum(r['net']>0 for r in g),sum(r['net'] for r in g),sum(r['late'] for r in g))
 print(p,'interrupted',show([r for r in rows if r['mixed']]))
 for ad in (False,True):
  a=[r for r in rows if not r['mixed'] and (r['adx'] or not ad)]
  print('adx',ad,show(a))
  for k in ['fast','quick','direct','run','fast quick','fast quick direct run','direct run']:
   z=[r for r in a if all(r[m] for m in k.split())]
   print(k,show(z),show([r for r in a if r not in z]))
  for n in range(2,7):print(n,show([r for r in a if r['n']==n]))
 write(OUT/(p+'_tempo.csv'),rows)
 print('mixed adx',show([r for r in rows if r['mixed'] and r['adx']]))
 for k in [[],['fast'],['quick'],['fast','quick']]:
  g=[r for r in a if all(r[m] for m in k)]
  print(k,show(list({r['day']:r for r in reversed(g)}.values())),show([r for r in g if r['n']<=4]),'trigger',np.median([r['trigger'] for r in g]))
