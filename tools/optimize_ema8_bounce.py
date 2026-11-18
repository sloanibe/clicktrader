#!/usr/bin/env python3
"""Chronological, reproducible MES 8/24 EMA bounce research; no order changes.

Uses only completed diagnostic OHLC and EMA8/EMA24. Recomputes outcomes through
session close instead of consuming the export's old 5/10-tick, 12-bar labels.
Standard library only. See --help and the generated manifest/report.
"""
import argparse
import csv
import hashlib
import itertools
import json
import math
import random
import statistics
from collections import Counter, defaultdict
from dataclasses import asdict, dataclass, replace
from datetime import datetime, timedelta
from pathlib import Path

TICK = 0.25
RANGE = 6
ENTRY_START = 6 * 60 + 30
ENTRY_END = 14 * 60


@dataclass(frozen=True)
class Rule:
    gap: float = 4.0                 # ticks, not price points
    slope8: float = 39
    slope24: float = 39
    penetration_max: float = 4.5     # ticks
    pattern: str = "strict"
    displacement: float = 1         # ticks; -999 disables this filter
    near: float = 0                  # allow a near miss above/below EMA8
    tail: float = 0                  # rejection tail / full bar range
    recovery: float = 0              # close distance from rejection extreme / range
    current8: float = -999
    efficiency: float = 0            # directional efficiency over preceding 8 bars
    hours: str = "all"
    baseline: bool = False


@dataclass
class Outcome:
    exit_index: int
    reason: str
    ticks: float
    ambiguous: bool = False


def read_data(path):
    with path.open(newline="", encoding="utf-8-sig") as f:
        raw = list(csv.DictReader(f))
    rows = []
    for x in raw:
        t = datetime.fromisoformat(x['Time'])
        rows.append(dict(time=t, stamp=x['Time'], bar=int(x['BarNumber']),
                         contract=x['Contract'],
                         o=float(x['Open']), h=float(x['High']),
                         l=float(x['Low']), c=float(x['Close']),
                         range=float(x['RangeTicks']),
                         e8=float(x['EMA8']), e24=float(x['EMA24']),
                         s8=float(x['Slope8']), s24=float(x['Slope24']),
                         exported=x['Ema8Bounce'] == 'True'))
    if any(b['bar'] <= a['bar'] or b['time'] < a['time'] for a, b in zip(rows, rows[1:])):
        raise ValueError("Expected strictly increasing bar IDs and nondecreasing timestamps")
    if len({r['contract'] for r in rows}) != 1:
        raise ValueError("Mixed contracts are not supported")
    for r in rows:
        if not (r['l'] <= min(r['o'], r['c']) <= max(r['o'], r['c']) <= r['h']):
            raise ValueError("Invalid OHLC: " + r['stamp'])
        if abs((r['h'] - r['l']) / TICK - r['range']) > 1e-5:
            raise ValueError("RangeTicks does not agree with MES tick size")
    return rows


def classify_sessions(rows, close_hour=14, open_hour=15):
    """Infer trade date from a configurable chart-local daily session boundary.

    Eligible days have pre-06:30 context and end in the final minute before
    14:00. Overnight bars provide EMA context only, never simulated entries.
    Data-quality decisions use timestamps/OHLC, never future trade P&L.
    """
    groups = defaultdict(list)
    for i, r in enumerate(rows):
        r['session'] = (r['time'] + timedelta(hours=24-open_hour)).date().isoformat()
        groups[r['session']].append(i)
    audit = []
    for day, ids in sorted(groups.items()):
        a, b = rows[ids[0]], rows[ids[-1]]
        day_date = datetime.fromisoformat(day)
        expected_open = day_date + timedelta(minutes=ENTRY_START)
        expected_close = day_date + timedelta(hours=close_hour)
        reasons = []
        if a['time'] >= expected_open:
            reasons.append('partial_start')
        if not (expected_close - timedelta(minutes=1) <= b['time'] < expected_close):
            reasons.append('partial_end')
        oversize = sum(rows[i]['range'] > RANGE + 1e-5 for i in ids)
        gaps = sum((rows[j]['time'] - rows[i]['time']).total_seconds() > 3600
                   for i, j in zip(ids, ids[1:]))
        jumps = sum(abs(rows[j]['o'] - rows[i]['c']) / TICK > RANGE
                    for i, j in zip(ids, ids[1:]))
        if oversize: reasons.append('oversized_bar')
        if gaps: reasons.append('intraday_gap_over_60_minutes')
        if jumps: reasons.append('open_close_discontinuity_over_one_range')
        audit.append(dict(session=day, first=a['stamp'], last=b['stamp'], bars=len(ids),
                          oversized=oversize, gaps=gaps, jumps=jumps,
                          eligible=not reasons, reasons=';'.join(reasons)))
    return groups, audit


def evaluate_outcome(rows, index, direction, last, range_ticks=RANGE):
    """Never examines entry-bar extrema. Stop-first for unsequenced dual touches.

    An opening gap through a stop fills at the observed open. A marketable
    profit limit fills at its target (no favorable gap improvement assumed).
    """
    entry = rows[index]['c']
    for j in range(index + 1, last + 1):
        r = rows[j]
        opening = direction * (r['o'] - entry) / TICK
        if opening <= -2 * range_ticks:
            return Outcome(j, 'STOP_GAP', opening)
        if opening >= range_ticks:
            return Outcome(j, 'TARGET', range_ticks)
        favorable = ((r['h'] - entry) if direction > 0 else (entry - r['l'])) / TICK
        adverse = ((r['l'] - entry) if direction > 0 else (entry - r['h'])) / TICK
        if adverse <= -2 * range_ticks:
            both = favorable >= range_ticks
            return Outcome(j, 'AMBIGUOUS_STOP_FIRST' if both else 'STOP',
                           -2 * range_ticks, both)
        if favorable >= range_ticks:
            return Outcome(j, 'TARGET', range_ticks)
    return Outcome(last, 'SESSION_CLOSE', direction * (rows[last]['c'] - entry) / TICK)


def make_features(rows, groups, eligible):
    features = []
    for day in sorted(eligible):
        ids = groups[day]
        first, last = ids[0], ids[-1]
        for i in ids:
            r = rows[i]
            minute = r['time'].hour * 60 + r['time'].minute
            if not ENTRY_START <= minute < ENTRY_END:
                continue
            # Context must already exist in this session, excluding gap-open
            # EMA transients and any accidental cross-session pattern match.
            if i < first + 9 or i >= last or abs(r['range'] - RANGE) > 1e-5:
                continue
            d = 1 if r['e8'] > r['e24'] else -1 if r['e8'] < r['e24'] else 0
            if not d: continue
            penetration = ((r['e8'] - r['l']) if d > 0 else (r['h'] - r['e8'])) / TICK
            close_side = d * (r['c'] - r['e8']) >= 0
            color = d * (r['c'] - r['o']) >= 0
            # Candidate universe: actual contact or at most a one-tick near
            # touch, same-direction/zero body, close back on trend side.
            if not (-1 <= penetration <= RANGE and close_side and color): continue
            if d > 0 and r['h'] < r['e8']: continue
            if d < 0 and r['l'] > r['e8']: continue
            colors = [d * (rows[i-j]['c'] - rows[i-j]['o']) for j in range(1, 9)]
            counter = 0
            for c in colors:
                if c >= 0: break
                counter += 1
            trend_before = 0
            for c in colors[counter:]:
                if c <= 0: break
                trend_before += 1
            strict = all(c < 0 for c in colors[:2]) and all(c > 0 for c in colors[2:4])
            ref = min(rows[i-1]['l'], rows[i-2]['l']) if d > 0 else max(rows[i-1]['h'], rows[i-2]['h'])
            displacement = (ref-r['l'])/TICK if d > 0 else (r['h']-ref)/TICK
            tail = (min(r['o'],r['c'])-r['l'])/(RANGE*TICK) if d > 0 else (r['h']-max(r['o'],r['c']))/(RANGE*TICK)
            recovery = (r['c']-r['l'])/(RANGE*TICK) if d > 0 else (r['h']-r['c'])/(RANGE*TICK)
            path = sum(abs(rows[j]['c']-rows[j-1]['c']) for j in range(i-7,i+1))
            efficiency = d*(r['c']-rows[i-8]['c'])/path if path else 0
            f = dict(i=i, session=day, time=r['stamp'], bar=r['bar'], d=d,
                     entry=r['c'], gap=abs(r['e8']-r['e24'])/TICK,
                     s8=max(d*rows[i-j]['s8'] for j in range(7)),
                     s24=max(d*rows[i-j]['s24'] for j in range(7)),
                     current8=d*r['s8'], pen=penetration,
                     displacement=displacement, strict=strict,
                     counter=counter, trend_before=trend_before,
                     mixed=sum(c < 0 for c in colors[:3]), tail=tail,
                     recovery=recovery, body=abs(r['c']-r['o'])/(RANGE*TICK),
                     efficiency=efficiency,
                     minute=minute,
                     outcome=evaluate_outcome(rows,i,d,last), exported=r['exported'])
            features.append(f)
    return features


def matches(f, p):
    if not ENTRY_START <= f['minute'] < ENTRY_END: return False
    if f['gap'] < p.gap or f['s8'] < p.slope8 or f['s24'] < p.slope24: return False
    if p.baseline:
        # C# Math.Round defaults to midpoint-to-even, as does Python round.
        if not (0 <= f['pen'] and (f['pen'] < 1 or 1 <= round(f['pen']*2)/2 <= 4.5)):
            return False
    elif not (-p.near <= f['pen'] <= p.penetration_max): return False
    if p.pattern == 'strict' and not f['strict']: return False
    if p.pattern == 'oneplus' and not (1 <= f['counter'] <= 4 and f['trend_before'] >= 1): return False
    if p.pattern == 'mixed3' and f['mixed'] < 1: return False
    if f['displacement'] < p.displacement or f['tail'] + 1e-8 < p.tail: return False
    if f['recovery'] + 1e-8 < p.recovery or f['current8'] < p.current8: return False
    if p.efficiency > 0 and f['efficiency'] < p.efficiency: return False
    if p.hours == 'rth' and not (390 <= f['minute'] < 780): return False
    if p.hours == 'morning' and not (390 <= f['minute'] < 600): return False
    return True


def selected_trades(features, p, days, sequential=True):
    busy_until = -1
    trades = []
    for f in features:
        if f['session'] not in days or (sequential and f['i'] < busy_until): continue
        if matches(f,p):
            trades.append(f)
            # An exit within a bar can be followed by a new entry at its close.
            busy_until = f['outcome'].exit_index
    return trades


def summarize(trades, days):
    n = len(trades)
    wins = sum(f['outcome'].reason == 'TARGET' for f in trades)
    stops = sum(f['outcome'].reason in ('STOP','STOP_GAP','AMBIGUOUS_STOP_FIRST') for f in trades)
    gross = sum(f['outcome'].ticks for f in trades)
    daily = {day:0.0 for day in days}
    peak = cumulative = dd = 0
    for f in trades:
        net = f['outcome'].ticks - 1
        daily[f['session']] += net
        cumulative += net
        peak = max(peak,cumulative)
        dd = max(dd,peak-cumulative)
    profits = sum(max(f['outcome'].ticks,0) for f in trades)
    losses = -sum(min(f['outcome'].ticks,0) for f in trades)
    return dict(days=len(days), trades=n, targets=wins, stops=stops,
                session_exits=n-wins-stops,
                ambiguous=sum(f['outcome'].ambiguous for f in trades),
                targets_per_day=wins/len(days) if days else 0,
                target_rate=wins/n if n else 0,
                gross_ticks=gross, net_1tick=gross-n, net_2ticks=gross-2*n,
                net_1tick_per_day=(gross-n)/len(days) if days else 0,
                worst_day_1tick=min(daily.values()) if daily else 0,
                profitable_days_1tick=sum(v>0 for v in daily.values()),
                max_drawdown_1tick=dd,
                gross_profit_factor=profits/losses if losses else None)


def write_csv(path, records):
    if not records: return
    with path.open('w', newline='') as f:
        writer = csv.DictWriter(f,fieldnames=list(records[0]))
        writer.writeheader(); writer.writerows(records)


def candidate_grid():
    for gap,s8,s24,pen,pattern,disp,near in itertools.product(
            (1.5,3,4.5,6), (0,20,39), (0,20,39), (3,4.5,6),
            ('strict','oneplus','mixed3','any'), (-999,0,1), (0,1)):
        yield Rule(gap,s8,s24,pen,pattern,disp,near)


def fold_scores(features,p,days):
    folds = [days[:len(days)//3],days[len(days)//3:2*len(days)//3],days[2*len(days)//3:]]
    scores = [summarize(selected_trades(features,p,set(part)),part) for part in folds]
    return min(s['net_1tick_per_day'] for s in scores)


def rank_rules(features, rules, days, baseline_net):
    scored=[]
    for p in rules:
        stats=summarize(selected_trades(features,p,set(days)),days)
        scored.append((p,stats))
    # Fold checks are computed on the strongest count candidates, saving work.
    eligible = sorted((x for x in scored if x[1]['net_1tick'] >= max(0,baseline_net)
                       and x[1]['trades'] >= len(days)*3),
                      key=lambda x:(x[1]['targets'],x[1]['net_1tick']), reverse=True)
    robust=[]
    for p,s in eligible[:120]:
        worst=fold_scores(features,p,days)
        if worst >= 0: robust.append((p,s,worst))
    if not robust:
        robust=[(p,s,fold_scores(features,p,days)) for p,s in eligible[:12]]
    return scored,robust


def bootstrap_daily_difference(baseline, candidate, days, seed=824, repetitions=4000):
    a=Counter(f['session'] for f in baseline if f['outcome'].reason=='TARGET')
    b=Counter(f['session'] for f in candidate if f['outcome'].reason=='TARGET')
    net_a=defaultdict(float); net_b=defaultdict(float)
    for f in baseline:net_a[f['session']]+=f['outcome'].ticks-1
    for f in candidate:net_b[f['session']]+=f['outcome'].ticks-1
    rng=random.Random(seed); win_deltas=[];net_deltas=[]
    for _ in range(repetitions):
        sample=[rng.choice(days) for _ in days]
        win_deltas.append(statistics.mean(b[d]-a[d] for d in sample))
        net_deltas.append(statistics.mean(net_b[d]-net_a[d] for d in sample))
    win_deltas.sort();net_deltas.sort()
    return dict(targets_per_day_95=[win_deltas[int(.025*repetitions)],win_deltas[int(.975*repetitions)]],
                net_1tick_per_day_95=[net_deltas[int(.025*repetitions)],net_deltas[int(.975*repetitions)]])


def verify_legacy_export(path, features, baseline):
    """Audit against OLD exported flags; EMA50 never enters new entry rules."""
    with path.open(newline='',encoding='utf-8-sig') as f:
        legacy={int(r['BarNumber']):r for r in csv.DictReader(f)}
    mismatches=[];count=0
    for f in features:
        r=legacy[f['bar']];d=f['d']
        e8,e24,e50=(float(r[k]) for k in ('EMA8','EMA24','EMA50'))
        order=d*(e24-e50)>0
        gap2450=d*(e24-e50)/TICK
        gap850=d*(e8-e50)/TICK
        fan=order and (gap2450>=RANGE*.5 or gap850>=RANGE*2)
        reconstructed=matches(f,baseline) and fan
        count+=reconstructed
        if reconstructed!=f['exported']:
            mismatches.append(dict(bar=f['bar'],time=f['time'],exported=f['exported'],reconstructed=reconstructed))
    if mismatches:raise ValueError('Legacy signal reconstruction mismatch: '+str(mismatches[:5]))
    return dict(candidate_bars_checked=len(features),matching_legacy_signals=count,mismatches=0,
                note='Legacy EMA50 audit only; EMA50 excluded from new features and selection.')


def run(args):
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    rows=read_data(args.diagnostic)
    groups,audit=classify_sessions(rows,args.close_hour,args.open_hour)
    days=[r['session'] for r in audit if r['eligible']]
    if len(days)<15:raise ValueError('Need at least 15 complete clean sessions')
    a=int(len(days)*.6);b=int(len(days)*.8)
    development,validation,test=days[:a],days[a:b],days[b:]
    parts={'development':development,'validation':validation,'test':test,'all_clean':days}
    features=make_features(rows,groups,set(days))
    print('Loaded',len(rows),'bars;',len(days),'eligible sessions;',len(features),'candidate bounces',flush=True)
    print('Partitions',parts,flush=True)
    baseline=Rule(baseline=True)
    parity=verify_legacy_export(args.diagnostic,features,baseline)
    print('Legacy export reconstruction audit:',parity,flush=True)
    baseline_stats=summarize(selected_trades(features,baseline,set(development)),development)
    grid=list(candidate_grid())
    coarse,robust=rank_rules(features,grid,development,baseline_stats['net_1tick'])
    if not robust:raise ValueError('No viable count candidate; inspect coarse results')
    print('Coarse rules',len(grid),'robust count leader',asdict(robust[0][0]),robust[0][1],flush=True)
    # Candle and context refinements are learned ONLY on development sessions.
    # Seed several distinct core rule sets, not thousands of arbitrary features.
    seeds=[]
    for p,_,_ in robust:
        signature=(p.pattern,p.slope8,p.slope24,p.near)
        if signature not in [s for s,_ in seeds]:seeds.append((signature,p))
        if len(seeds)==6:break
    refined=set()
    for _,p in seeds:
        for tail,recovery,current,efficiency,hours in itertools.product(
                (0,1/6,1/3,.5), (0,.75,1), (-999,0,20), (0,.2,.4), ('all','rth','morning')):
            refined.add(replace(p,tail=tail,recovery=recovery,current8=current,
                                efficiency=efficiency,hours=hours))
    refined=sorted(refined,key=lambda p:json.dumps(asdict(p),sort_keys=True))
    fine,fine_robust=rank_rules(features,refined,development,baseline_stats['net_1tick'])
    combined=coarse+fine
    # Lock a small shortlist BEFORE evaluating any validation/test outcomes.
    names={'baseline':baseline}
    for label,pool in [('count_guarded',[(p,s) for p,s,_ in fine_robust+robust]),
                       ('net_best',sorted(combined,key=lambda x:x[1]['net_1tick'],reverse=True)),
                       ('count_unconstrained',sorted(coarse,key=lambda x:x[1]['targets'],reverse=True))]:
        if pool:names[label]=pool[0][0]
    names['coarse_guarded']=robust[0][0]
    # Development-only ablations keep all other original baseline settings.
    ablations={'relax_pullback':replace(baseline,pattern='mixed3'),
               'remove_displacement':replace(baseline,displacement=-999),
               'lower_slopes_20':replace(baseline,slope8=20,slope24=20),
               'full_range_penetration':replace(baseline,baseline=False,penetration_max=6),
               'gap_1_5ticks':replace(baseline,gap=1.5),
               'tail_at_least_third':replace(baseline,tail=1/3)}
    # Validation is used only to select among locked, development-selected
    # candidates; no further threshold tuning. Final test remains unseen.
    val_base=summarize(selected_trades(features,baseline,set(validation)),validation)
    val_scores={name:summarize(selected_trades(features,p,set(validation)),validation)
                for name,p in names.items()}
    eligible=[name for name in names if name not in ('baseline','count_unconstrained') and
              val_scores[name]['net_1tick']>=max(0,val_base['net_1tick']) and
              val_scores[name]['targets']>=val_base['targets']]
    chosen=max(eligible,key=lambda name:(val_scores[name]['targets'],val_scores[name]['net_1tick'])) if eligible else 'baseline'
    print('Validation selected',chosen,'before opening final test results',flush=True)
    names['recommended']=names[chosen]
    (out/'selection_lock.json').write_text(json.dumps(dict(
        development=development,validation=validation,test=test,selected_name=chosen,
        shortlist={n:asdict(p) for n,p in names.items()},
        note='Selection uses development/validation only; test results cannot alter these rules.'),indent=2)+'\n')
    results=[];trade_rows=[];daily_rows=[];comparison={}
    for name,p in names.items():
        for part,period in parts.items():
            for mode in ('one_position','independent'):
                trades=selected_trades(features,p,set(period),mode=='one_position')
                results.append(dict(rule=name,period=part,mode=mode,**summarize(trades,period)))
        seq=selected_trades(features,p,set(days))
        selected_ids={f['i'] for f in seq}
        if name in ('baseline','recommended'):
            for f in selected_trades(features,p,set(days),False):
                o=f['outcome']
                trade_rows.append(dict(rule=name,session=f['session'],bar=f['bar'],time=f['time'],
                                       direction=f['d'],entry=f['entry'],
                                       selected_one_position=f['i'] in selected_ids,
                                       exit_time=rows[o.exit_index]['stamp'],exit_bar=rows[o.exit_index]['bar'],
                                       reason=o.reason,gross_ticks=o.ticks,net_1tick=o.ticks-1,
                                       tail=f['tail'],body=f['body'],penetration=f['pen'],
                                       gap=f['gap'],best8=f['s8'],best24=f['s24']))
        for day in days:
            trades=[f for f in seq if f['session']==day]
            daily_rows.append(dict(rule=name,session=day,**summarize(trades,[day])))
    for name,p in ablations.items():
        for part,period in parts.items():
            results.append(dict(rule='ablation_'+name,period=part,mode='one_position',
                                **summarize(selected_trades(features,p,set(period)),period)))
    base_seq=selected_trades(features,baseline,set(test))
    best_seq=selected_trades(features,names['recommended'],set(test))
    comparison=bootstrap_daily_difference(base_seq,best_seq,test)
    base_test=summarize(base_seq,test)
    candidate_test=summarize(best_seq,test)
    adoption=('retain_baseline' if candidate_test['net_1tick'] < max(0,base_test['net_1tick'])
              else 'paper_test_candidate_only')
    # Added/dropped signals compare independent membership; execution effects
    # are reported separately via one-position trade summaries.
    base_ind=selected_trades(features,baseline,set(days),False)
    best_ind=selected_trades(features,names['recommended'],set(days),False)
    base_ids={f['i'] for f in base_ind};best_ids={f['i'] for f in best_ind}
    added=[f for f in best_ind if f['i'] not in base_ids]
    dropped=[f for f in base_ind if f['i'] not in best_ids]
    membership={'added':summarize(added,days),'dropped':summarize(dropped,days)}
    # Conditional walk-forward: fixed development-derived shortlist, choose
    # using accumulated past sessions and evaluate each next 3-session block.
    walk=[]
    for start in range(a,len(days),3):
        train=days[:start];future=days[start:start+3]
        options=[]
        for name,p in names.items():
            if name in ('recommended','count_unconstrained'):continue
            s=summarize(selected_trades(features,p,set(train)),train)
            if s['net_1tick']>=0:options.append((s['targets'],s['net_1tick'],name,p))
        _,_,name,p=max(options) if options else (0,0,'baseline',baseline)
        walk.append(dict(training_through=train[-1],test_start=future[0],test_end=future[-1],rule=name,
                         **summarize(selected_trades(features,p,set(future)),future)))
    # Nearby parameter stability of the final choice is descriptive only;
    # never use test values to change the selected rule.
    neighbors=[]
    p=names['recommended']
    for field,values in [('gap',(max(0,p.gap-1.5),p.gap+1.5)),
                         ('slope8',(max(0,p.slope8-10),p.slope8+10)),
                         ('slope24',(max(0,p.slope24-10),p.slope24+10)),
                         ('tail',(max(0,p.tail-1/6),min(1,p.tail+1/6))),
                         ('penetration_max',(max(0,p.penetration_max-1),min(6,p.penetration_max+1)))]:
        for value in values:
            q=replace(p,**{field:value})
            neighbors.append(dict(field=field,value=value,**summarize(selected_trades(features,q,set(test)),test)))
    exported=sum(r['exported'] for r in rows)
    manifest=dict(dataset=str(args.diagnostic.resolve()),sha256=hashlib.sha256(args.diagnostic.read_bytes()).hexdigest(),
                  script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                  indicator_source_sha256={name:hashlib.sha256(
                      (Path(__file__).resolve().parents[1]/name).read_bytes()).hexdigest()
                      for name in ('RangeEMA8Bounce.cs','RangeBarDiagnostic.cs')},
                  contract=rows[0]['contract'],bars=len(rows),range_ticks=RANGE,tick_size=TICK,
                  target_ticks=RANGE,stop_ticks=2*RANGE,
                  session_open_chart_hour=args.open_hour,session_close_chart_hour=args.close_hour,
                  entry_window_chart_time='06:30 inclusive to 14:00 exclusive',
                  timezone='chart timestamps assumed America/Los_Angeles; daily gaps agree',
                  source_first=rows[0]['stamp'],source_last=rows[-1]['stamp'],
                  export_old_signal_count=exported,eligible_sessions=days,partitions=parts,
                  baseline_reconstruction_audit=parity,adoption_recommendation=adoption,
                  coarse_rules=len(grid),refined_rules=len(refined),shortlist={n:asdict(p) for n,p in names.items()},
                  selection=chosen,final_test_bootstrap=comparison,independent_membership=membership,
                  assumptions=['No EMA50 criterion or exported outcome labels used.',
                    '6-tick (1.5-point) signal bars only; +6/-12 ticks; no bar horizon.',
                    'Exit unresolved positions at last observed close before 14:00 chart time.',
                    'Entries only 06:30 <= chart time < 14:00; overnight bars provide context only.',
                    'Days without pre-06:30 context or final close, and days with gaps/oversize bars excluded.',
                    'First nine bars within each session excluded for causal same-session feature context.',
                    'One position at a time, next entry may occur at exit-bar close.',
                    'Stop opening gaps fill at observed open; limit targets at target; dual touches stop-first.',
                    'Costs 0/1/2 ticks round trip are illustrative, not measured fees/slippage.',
                    'No matching MESZ26 tick replay; chart price basis unknown.'],
                  cme_reference='https://www.cmegroup.com/trading/equity-index/files/cme-micro-e-mini-futures-fact-card.pdf')
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    write_csv(out/'session_audit.csv',audit)
    write_csv(out/'summary.csv',results)
    write_csv(out/'trades.csv',trade_rows)
    write_csv(out/'daily.csv',daily_rows)
    write_csv(out/'walkforward.csv',walk)
    write_csv(out/'neighbors_test_descriptive.csv',neighbors)
    scan_rows=[]
    for phase,items in [('coarse',coarse),('refined',fine)]:
        for p,s in items:scan_rows.append(dict(phase=phase,**asdict(p),**s))
    write_csv(out/'development_scan.csv',scan_rows)
    feature_rows=[]
    for f in features:
        feature_rows.append({**{k:v for k,v in f.items() if k!='outcome'},
                             **{'outcome_'+k:v for k,v in asdict(f['outcome']).items()}})
    write_csv(out/'features.csv',feature_rows)
    gate_rows=[];shape_rows=[]
    for part,period in parts.items():
        fs=[f for f in features if f['session'] in period]
        gates={
            'strict_four_candle_pattern':lambda f:f['strict'],
            'minimum_gap_4ticks':lambda f:f['gap']>=4,
            'best_8_slope_39':lambda f:f['s8']>=39,
            'best_24_slope_39':lambda f:f['s24']>=39,
            'penetration_and_actual_contact':lambda f:0<=f['pen'] and (f['pen']<1 or 1<=round(f['pen']*2)/2<=4.5),
            'new_extreme_at_least_1tick':lambda f:f['displacement']>=1,
        }
        for gate,passes in gates.items():
            failed=[f for f in fs if not passes(f)]
            gate_rows.append(dict(period=part,failed_gate=gate,**summarize(failed,period)))
        for ticks in range(RANGE+1):
            bucket=[f for f in fs if abs(f['tail']*RANGE-ticks)<1e-5]
            shape_rows.append(dict(period=part,rejection_tail_ticks=ticks,
                                   **summarize(bucket,period)))
    write_csv(out/'baseline_gate_failures_independent.csv',gate_rows)
    write_csv(out/'candle_shape_buckets_independent.csv',shape_rows)
    write_report(out,manifest,results,audit,comparison,membership)
    print('Artifacts saved to',out,flush=True)
    print((out/'report.md').read_text()[:7000])


def write_report(out,m,results,audit,ci,membership):
    get=lambda rule,period:next(s for s in results if s['rule']==rule and s['period']==period and s['mode']=='one_position')
    bt,ct=get('baseline','test'),get('recommended','test')
    lines=['# MESZ26 6-tick EMA8 bounce optimization research','',
           'Research only. Indicator entry rules were not changed by this experiment.','',
           '## Decision','',
           ('**Retain current entry rules for now.** The validation-selected broader candidate finds many more '+
            'target wins, but did not establish a better result after illustrative execution costs on the final test.'
            if m['adoption_recommendation']=='retain_baseline' else
            '**Paper-test the candidate before considering implementation.** Final-test results do not establish live fill performance.'),
           f"Final test: baseline {bt['targets_per_day']:.2f} targets/day versus candidate {ct['targets_per_day']:.2f}; "+
           f"net after 1 tick/trade {bt['net_1tick']:.0f} versus {ct['net_1tick']:.0f} ticks.",
           'The artifact label `recommended` identifies the validation-selected research candidate, **not approval to deploy it**. '+
           f"Machine-readable adoption decision: `{m['adoption_recommendation']}`.",
           'With a +6/-12 payoff, theoretical target-rate break-even is 66.67% before costs, '+
           '72.22% at 1 tick round-trip cost, and 77.78% at 2 ticks (ignoring session-close exits).','',
           '## Dataset and outcome definition','',
           f"- Source: `{m['dataset']}`; SHA256 `{m['sha256']}`.",
           f"- {m['bars']:,} bars; {len(m['eligible_sessions'])} complete, clean sessions.",
           '- Actual bar size: **6 ticks = 1.5 MES points**, not 6 points.',
           '- Entry at signal close; target +6 ticks; stop -12 ticks; no time/bar horizon.',
           '- Session close: 14:00 chart time; last observed close is the exit reference.',
           '- Entries only **06:30 inclusive to 14:00 exclusive** in chart time; no evening trades.',
           '- Reconstructed 8/24-only baseline. Old exported signal/outcome flags are not used for scoring.',
           f"- Reconstruction audit: {m['baseline_reconstruction_audit']['matching_legacy_signals']} old exported signals matched with zero mismatches in the candidate universe, after restoring the old 50 filter for audit only.",
           '- Primary results allow one open position. Reentry at an exit-bar close is allowed.',
           '- Cost columns subtract an illustrative 1 or 2 ticks per round trip; not measured execution costs.',
           '- Off-session feature context is excluded; both baseline and candidates use the same clean universe.','',
           'Session hours are inferred from daily data gaps, consistent with '+
           '[CME contract hours](https://www.cmegroup.com/trading/equity-index/files/cme-micro-e-mini-futures-fact-card.pdf). '+
           'Timezone and any custom chart session template were not exported.','',
           '## Chronological selection','']
    for part in ('development','validation','test'):
        d=m['partitions'][part];lines.append(f"- {part}: {d[0]} through {d[-1]} ({len(d)} sessions).")
    lines+=['',f"Tested {m['coarse_rules']:,} core rules and {m['refined_rules']:,} candle/context refinements on development only.",
            'Coarse grid varies spacing, both EMA slopes, penetration cap, preceding candle pattern, new-extreme requirement, and near touch.',
            'Refinement tests rejection tail fractions, recovery, current 8 slope, directional efficiency, and broad trading-hour windows.',
            'Guarded count candidates must beat baseline development net ticks after 1 tick/trade, be nonnegative, '+
            'and pass nonnegative net performance in three development subperiods when available.',
            'A locked shortlist is compared on validation. Choose most validation targets among guarded candidates '+
            'with nonnegative net and no lower net/targets than baseline. Otherwise retain baseline.',
            f"Validation selected **{m['selection']}**; final test was scored only afterward.",
            'The count-unconstrained candidate is diagnostic and cannot be selected automatically.','',
            '## One-position comparison','',
            '| Period | Rule | Trades | Targets/day | Target % | Stops | Close exits | Gross ticks | Net, 1 tick cost | Net, 2 tick cost | Worst day, 1 tick |',
            '|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
    for s in results:
        if s['mode']!='one_position' or s['rule'] not in ('baseline','recommended','count_unconstrained','net_best'):continue
        if s['period']=='all_clean':continue
        lines.append(f"| {s['period']} | {s['rule']} | {s['trades']} | {s['targets_per_day']:.2f} | {100*s['target_rate']:.1f} | {s['stops']} | {s['session_exits']} | {s['gross_ticks']:.1f} | {s['net_1tick']:.1f} | {s['net_2ticks']:.1f} | {s['worst_day_1tick']:.1f} |")
    lines+=['','## Selected research criteria','', '```json',json.dumps(m['shortlist']['recommended'],indent=2),'```','',
            'Rules are long/short symmetric. `gap`, `penetration_max`, `near`, and `displacement` are in ticks; '+
            '`tail` and `recovery` are fractions of one bar range. `-999` disables a threshold. '+
            '`strict` is two countertrend candles preceded by two trend candles; `oneplus` is 1–4 consecutive '+
            'countertrend candles preceded by a trend candle; `mixed3` requires at least one countertrend '+
            'candle among the preceding three; `any` imposes no prior-color pattern. All candidates require '+
            '8/24 directional order, trend-side close and a same-direction or zero body. `near=0` requires actual EMA8 contact.',
            'Efficiency is signed close displacement over eight bars divided by total absolute close movement; '+
            'a zero threshold disables this filter. Recent slopes are the best directional exported three-bar slopes '+
            'in windows ending 0–6 bars back, as in the indicator.',
            '`all` means the user-requested 06:30–14:00 window; `rth` means 06:30–13:00; '+
            '`morning` means 06:30–10:00 in chart time. These broad windows were predefined.','',
            '## Final-test uncertainty','',
            f"Paired day-bootstrap 95% interval for added targets/day: {ci['targets_per_day_95']}.",
            f"Paired day-bootstrap 95% interval for added net ticks/day at 1 tick cost: {ci['net_1tick_per_day_95']}.",
            'These intervals resample final-test sessions, do not correct for all model-selection uncertainty, '+
            'and are exploratory with a small number of days. No claim of a universal optimum.','',
            '## Added and removed independent opportunities (all clean sessions)','']
    for name,s in membership.items():
        lines.append(f"- {name}: {s['trades']} signals, {s['targets']} targets, {s['stops']} stops, {s['session_exits']} close exits, {s['net_1tick']:.1f} net ticks at 1 tick cost.")
    lines+=['','Counts above allow overlapping opportunities; use the main one-position table for executable sequencing.','',
            '## Individual filter changes','',
            'Predeclared one-filter ablations; these are attribution checks, not additional selected models.','',
            '| Change | Development targets/day | Development net, 1 tick | Test targets/day | Test net, 1 tick |',
            '|---|---:|---:|---:|---:|']
    for name in ('relax_pullback','remove_displacement','lower_slopes_20','full_range_penetration','gap_1_5ticks','tail_at_least_third'):
        d,t=get('ablation_'+name,'development'),get('ablation_'+name,'test')
        lines.append(f"| {name} | {d['targets_per_day']:.2f} | {d['net_1tick']:.0f} | {t['targets_per_day']:.2f} | {t['net_1tick']:.0f} |")
    lines+=['','## Excluded sessions','', '| Session | Reason |','|---|---|']
    for r in audit:
        if not r['eligible']:lines.append(f"| {r['session']} | {r['reasons']} |")
    lines+=['','## Limitations and next actions','',
            '- Missing-data sessions are excluded wholesale. Conclusions are conditional on clean sessions and can miss high-volatility behavior.',
            '- MESZ26 tick data was not available in the inspected tick/export directories. OHLC dual touches are flagged and scored stop-first.',
            '- Even when barrier order is clear, exact close fills, bid/ask spread, fees, slippage, and latency are not established by this dataset.',
            '- No volume/delta criterion: those fields are absent from this export.',
            '- Same-timestamp bars remain distinct by bar ID; no timestamp deduplication.',
            '- Never bridge the daily break. Incomplete final-session positions are not declared session-close exits.',
            '- Obtain matching tick data and additional fresh sessions, then paper-test the selected rule before applying it to entries.',
            '- `neighbors_test_descriptive.csv` describes nearby settings; it must not be used to retune against final-test results.',
            '- `walkforward.csv` is an expanding-history check of the fixed development-derived shortlist, not an independent second test.',
            '', '## Reproduce','', '```bash',
            f"python3 tools/optimize_ema8_bounce.py --diagnostic {m['dataset']} --output {out}",
            'python3 -m unittest discover -s tests -p test_optimize_ema8_bounce.py','```','',
            'Artifacts: manifest, complete development scan, per-bar candidate features and outcomes, '+
            'independent/sequential summaries, baseline/recommended trade ledger, daily results, session audit, '+
            'walk-forward blocks, and nearby-setting descriptions.']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--diagnostic',type=Path,required=True)
    p.add_argument('--output',type=Path,required=True)
    p.add_argument('--close-hour',type=int,default=14)
    p.add_argument('--open-hour',type=int,default=15)
    run(p.parse_args())


if __name__=='__main__':main()
