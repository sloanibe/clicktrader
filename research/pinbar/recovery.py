"""Read-only V1 pin-bar daily replay. Run with python3 research/pinbar/recovery.py."""
import argparse
import csv
from collections import defaultdict, Counter
from pathlib import Path
from study import DATA, load, regular, valid, replay, write

REVIEW = DATA.parent / 'pinbar_review'
REFERENCE = Path(__file__).resolve().parents[2] / 'analysis_output/mesz26_pinbar/reference.csv'


def signals(bars, feedback):
    with feedback.open(encoding='utf-8-sig') as f:
        live = {r['Id']:r for r in csv.DictReader(f) if r['Source']=='Auto'}
    with REFERENCE.open(encoding='utf-8-sig') as f:
        reference = list(csv.DictReader(f))
    assert len(live) == len(reference) == 746
    result = []
    for x in reference:
        r = live['P'+x['pin']]
        i = int(x['index']) - bars[0].idx
        b = bars[i]
        assert b.time == r['Time'] == x['time']
        assert tuple(float(r[k])*4 for k in ('Open','High','Low','Close')) == (b.o,b.h,b.l,b.c)
        assert r['Direction'] == ('Long' if b.c==b.h else 'Short')
        assert (not r['BlockedBy']) == (x['accepted']=='True')
        result.append((i,r))
    assert sum(not r['BlockedBy'] for _,r in result) == 690
    return result


def walk(bars, i, prior, slip=0):
    """Follow the trade through the first qualifying exit. All price arithmetic in ticks."""
    b = bars[i]
    d = 1 if b.c == b.h else -1
    entry = b.c + d*slip
    need = 7-prior
    assert need>0
    best = heat = 0
    best_at = heat_at = ''
    for j in range(i+1,len(bars)):
        z = bars[j]
        if z.time[:10] != b.time[:10] or not regular(z) or not valid(z):
            break
        hi, lo = sorted((d*(z.h-entry),d*(z.l-entry)),reverse=True)
        assert not (hi>=need and lo<=-14)
        close = d*(z.c-entry)
        if lo<=-14:
            kind, pnl = 'Stop', -14
        elif hi>=need:
            kind, pnl = 'Target', need
        elif max(best,hi)>0 and close>=0 and d*(z.c-z.o)<0:
            kind, pnl = 'Opposite', close
        else:
            if hi>best:
                best,best_at = hi,z.time
            if -lo>heat:
                heat,heat_at = -lo,z.time
            continue
        # On a bracket fill, OHLC cannot establish when the other extreme occurred.
        # Report excursion bounds up to exit, including known open and fill.
        opening = d*(z.o-entry)
        upper = max(best,hi)
        adverse = max(heat,-lo)
        known_hi = upper if kind=='Opposite' else max(best,opening,pnl)
        known_heat = adverse if kind=='Opposite' else max(heat,-opening,-pnl)
        if kind=='Target':
            upper = need
        if kind=='Stop':
            adverse = 14
        return dict(entry=entry/4,need=need,target=(entry+d*need)/4,stop=(entry-d*14)/4,
                    exit_time=z.time,exit_price=(entry+d*pnl)/4,exit_bar=z.idx,reason=kind,
                    ticks=pnl,running=prior+pnl,seconds=(z.ms-b.ms)/1000,
                    best_before_exit_bar=best,best_time=best_at,heat_before_exit_bar=heat,
                    heat_time=heat_at,favorable_min=known_hi,favorable_max=upper,
                    heat_min=known_heat,heat_max=adverse,
                    target_clearance=hi-need if kind=='Target' else '')
    raise ValueError('Unresolved at session boundary or data gap: '+b.time)


def run(bars, pins, slip=0, include_blocked=False):
    audit, trades = [], []
    days = defaultdict(list)
    day = None
    for i,r in pins:
        b = bars[i]
        if day != b.time[:10]:
            day = b.time[:10]
            total, busy_to, active_id = 0, -1, ''
        if not include_blocked and r['BlockedBy']:
            decision = 'Hidden by V1'
        elif total == 7:
            decision = 'Goal already reached'
        elif b.idx < busy_to:
            decision = 'In '+active_id
        else:
            decision = 'Take'
        audit.append(dict(day=day,pin=r['Id'],time=b.time,decision=decision,blocked_by=r['BlockedBy']))
        if decision!='Take':
            continue
        t = walk(bars,i,total,slip)
        assert (t['exit_bar'],t['reason'],t['ticks']) == replay(bars,i,target=7-total,slip=slip)
        trade = dict(day=day,number=len(days[day])+1,pin=r['Id'],body='PB'+r['Body'],
                     side=r['Direction'],time=b.time,signal_bar=b.idx,prior=total,**t)
        days[day].append(trade)
        trades.append(trade)
        total, busy_to, active_id = t['running'], t['exit_bar'], r['Id']
    daily=[]
    for day,ts in days.items():
        last = ts[-1]
        classification = ('One and done' if len(ts)==1 else 'Recovered') if last['running']==7 else 'Below goal'
        running=[0]+[t['running'] for t in ts]
        daily.append(dict(day=day,result=classification,entries=len(ts),first=ts[0]['pin'],
                          first_time=ts[0]['time'][11:],first_ticks=ts[0]['ticks'],last=last['pin'],
                          finished=last['exit_time'][11:],low=min(running),
                          max_closed_drawdown=max(max(running[:k+1])-v for k,v in enumerate(running)),
                          stops=sum(t['reason']=='Stop' for t in ts),gross=last['running'],
                          after1=last['running']-len(ts),after2=last['running']-2*len(ts)))
    return daily,trades,audit


def report(daily,trades,stress):
    parts=['''<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Pin bar V1 · Daily recovery replay</title><style>
body{margin:3% auto;padding:0 15px;max-width:1020px;background:#f2f5f9;color:#17334a;font:16px/1.55 system-ui;font-variant-numeric:tabular-nums}
article{padding:clamp(14px,3vw,32px);background:white;border-radius:16px}h1{line-height:1.2;margin:.4em 0}small{color:#506780}
div{overflow:auto}summary{cursor:pointer;padding:.6em 0}details{border-bottom:1px solid #dae5ed}table{border-collapse:collapse;width:100%;white-space:nowrap;font-size:14px}
th,td{text-align:right;padding:6px 9px;border-bottom:1px solid #e6ecf0}th{background:#eef4fa}th:first-child,td:first-child{text-align:left}
.pos{color:#046e58}.neg{color:#b03623}strong{font-weight:650}button{padding:8px;border:1px solid #bad0dc;background:white;border-radius:6px;cursor:pointer}</style>
<article><small>MESZ26 · SEVEN-TICK BARS · NOV 2 – DEC 11, 2026 · PACIFIC TIME</small>
<h1>Pin bar V1 · Daily recovery replay</h1>''']
    totals=Counter(d['result'] for d in daily)
    gross=sum(d['gross'] for d in daily)
    parts.append(f"""<p><strong>{totals['One and done']} first-trade wins · {totals['Recovered']} recovered · {totals['Below goal']} below goal</strong><br>
    {len(trades)} simulated trades over {len(daily)} sessions, {gross:+} gross ticks at fixed size.</p>
    <p>Start flat at 06:30. Enter at each visible signal close when flat, through 13:00 or the end of available session data. Stop at −14 ticks per trade. Exit as soon as daily gross P&amp;L reaches +7. After favorable movement, exit at the first opposite-color close at breakeven or better for that trade. Skip losing opposite closes. No size changes or daily loss cutoff.</p>
    <button onclick="document.querySelectorAll('details').forEach(d=>d.open=true)">Expand all days</button>
    <button onclick="document.querySelectorAll('details').forEach(d=>d.open=false)">Collapse all</button>""")
    for day in daily:
        tag='pos' if day['gross']>0 else 'neg'
        parts.append(f"""<details {'open' if day['entries']>1 else ''}><summary>
        <b>{day['day']}</b> · {day['result']} · {day['entries']} trade{'s' if day['entries']!=1 else ''} ·
        <strong class="{tag}">{day['gross']:+} ticks</strong> · finished {day['finished'][:8]}</summary>
        <div><table><tr><th>Pin</th><th>Time</th><th>Side</th><th>Entry</th><th>Needed</th><th>Exit bar time</th><th>Exit</th><th>Reason</th><th>Ticks</th><th>Day</th></tr>""")
        for t in trades:
            if t['day']==day['day']:
                parts.append(f"""<tr><td>{t['pin']} {t['body']}</td><td>{t['time'][11:]}</td>
                <td>{t['side']}</td><td>{t['entry']:.2f}</td><td>{t['need']}</td><td>{t['exit_time'][11:]}</td>
                <td>{t['exit_price']:.2f}</td><td>{t['reason']}</td><td>{t['ticks']:+}</td><td>{t['running']:+}</td></tr>""")
        parts.append('</table></div></details>')
    parts.append(f"""<h2>Execution sensitivity</h2><p>Subtracting one or two ticks of round-trip costs per trade from the same exits leaves {gross-len(trades):+} or {gross-2*len(trades):+} ticks. Separately, entering one tick worse and recentering the bracket leads to {sum(x['entries'] for x in stress)} trades and {sum(x['gross'] for x in stress):+} gross ticks.</p>
    <small>Only completed bars after the signal count. The replay assumes fills on touch. Times are bar timestamps. Intrabar ordering and actual fills are unknown. Costs do not change the gross stopping goal. This is the same historical contract used to develop the rules.</small></article></html>""")
    return ''.join(parts)


def main(out):
    bars=load(DATA/'MESZ26_7tick_displacement_bars.csv')
    pins=signals(bars,REVIEW/'PinBarFeedbackV1_MESZ26.csv')
    days,trades,audit=run(bars,pins)
    assert run(bars,pins,include_blocked=True)[1]==trades
    stress,other,_=run(bars,pins,slip=1)
    out.mkdir(parents=True,exist_ok=True)
    for filename,rows in [('sessions',days),('trades',trades),('signal_audit',audit),
                          ('worse_entry_sessions',stress),('worse_entry_trades',other)]:
        write(out/(filename+'.csv'),rows)
    (out/'index.html').write_text(report(days,trades,stress),encoding='utf-8')
    print(Counter(t['result'] for t in days),Counter(t['reason'] for t in trades))
    print('Gross',sum(t['ticks'] for t in trades),'first only',sum(t['first_ticks'] for t in days))
    print('Target touch only',sum(t['target_clearance']==0 for t in trades))
    print('Audit',Counter(x['decision'] for x in audit))
    print('Worst day',min(days,key=lambda d:d['gross']))
    print('Largest closed drawdown',max(days,key=lambda d:d['max_closed_drawdown']))


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--out',type=Path,default=Path('/tmp/pin-recovery'))
    main(parser.parse_args().out)
