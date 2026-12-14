"""Independent, spreadsheet-style check of the selected path from the raw exports (stdlib only)."""
import csv
from pathlib import Path
from collections import Counter

OUT=Path(__file__).resolve().parents[3]/'analysis_output/mesz26_balance'
ROOT=Path('/mnt/c/rangebar_diagnostics')

def read(f):
    with f.open(encoding='utf-8-sig') as h: return list(csv.DictReader(h))

def check():
    bars={int(r['Index']):r for r in read(ROOT/'ema8_feedback/MESZ26_7tick_displacement_bars.csv')}
    events={int(r['BarIndex']):r for r in read(ROOT/'ema8_pinbar_feedback/CombinedFeedback_MESZ26.csv') if r['Source']=='Auto'}
    assert len(events)==489
    fills=[]
    seen=Counter()
    for day in sorted({r['Time'][:10] for r in bars.values() if '06:30'<=r['Time'][11:16]<'13:00'}):
        free=0
        pnl=0
        count=0
        for bar,r in sorted(events.items()):
            if r['Time'][:10]!=day or bar<free:continue
            if count>=3 or pnl>=7 or pnl< -16:break
            z=bars[bar]
            long=r['Direction']=='Long'
            if count==0:
                if r['SetupType']!='EMA8':continue
                # C# BoxMarginTicks compares the prior 14 bars with the window i-110 ... i-11.
                field='High' if long else 'Low'
                extreme=max if long else min
                peak=extreme(float(bars[k][field]) for k in range(bar-14,bar))
                older=extreme(float(bars[k][field]) for k in range(bar-110,bar-10))
                clearance=(peak-older)*(4 if long else -4)
                assert clearance==float(r['Box100Ticks'])
                if clearance<10:continue
            elif abs(float(z['EMA8'])-float(z['EMA24']))<2.5:continue
            entry=float(z['Close'])
            target=(12 if count==0 else 7-pnl)+2
            level=entry+target/4 if long else entry-target/4
            stop=entry-3.5 if long else entry+3.5
            k=bar
            while True:
                k+=1
                x=bars[k]
                assert x['Time'][:10]==day and x['Time'][11:16]<'13:00'
                o,h,l,c=(float(x[key]) for key in ['Open','High','Low','Close'])
                if (l<=stop if long else h>=stop):
                    price=stop
                elif (h>=level if long else l<=level):
                    price=level
                elif (o>c>=entry+.5 if long else o<c<=entry-.5):
                    price=c
                else:continue
                fill=price-.5 if long else price+.5
                change=int((fill-entry)*(4 if long else -4))
                pnl+=change
                count+=1
                free=k
                fills.append((day,r['Id'],z['Time'][11:],x['Time'][11:],fill,change,pnl))
                break
        seen[day]=pnl
    exported=read(OUT/'Z_selected.csv')
    assert fills==[(r['day'],r['id'],r['time'],r['end'],float(r['fill']),int(r['pnl']),int(r['net'])) for r in exported]
    assert len(seen)==30 and len(fills)==47 and sum(seen.values())==242
    print(len(fills),'fills matched',Counter(seen.values()))

if __name__=='__main__':check()
