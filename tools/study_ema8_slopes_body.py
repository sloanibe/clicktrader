#!/usr/bin/env python3
"""Focused independent EMA8/EMA24 slope and candle-body-penetration study.

Current loosened EMA8, six-tick success / twelve-tick failure, full session.
Only slope criteria and body-overlap criteria vary; no profit ranking.
"""
import argparse
import hashlib
import itertools
import json
import math
from dataclasses import asdict,dataclass
from pathlib import Path

import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score,rate_bootstrap


@dataclass(frozen=True)
class Rule:
    fast_mode: str = 'best'
    fast_min: float = 39
    slow_mode: str = 'best'
    slow_min: float = 39
    body_mode: str = 'none'
    body_min: float = 0


def body_overlap(o,c,ema,direction,range_price=1.5):
    lo,hi=min(o,c),max(o,c);length=hi-lo
    if length==0:
        return dict(body_ticks=0,adverse_fraction=None,trend_fraction=None,
                    adverse_range_fraction=0,body_crosses=False,trend_range_fraction=0)
    adverse=max(0,min(hi,ema)-lo) if direction>0 else max(0,hi-max(lo,ema))
    adverse=min(length,adverse);trend=length-adverse
    return dict(body_ticks=length/.25,adverse_fraction=adverse/length,
                trend_fraction=trend/length,adverse_range_fraction=adverse/range_price,
                trend_range_fraction=trend/range_price,body_crosses=lo<ema<hi)


def matches(f,p):
    if f[p.fast_mode+'8']<p.fast_min or f[p.slow_mode+'24']<p.slow_min:return False
    if p.body_mode!='none':
        if p.body_mode.endswith('_cross') and not f['body_crosses']:return False
        mode=p.body_mode.removesuffix('_cross')
        value=f[mode+'_fraction']
        if value is None or value+1e-10<p.body_min:return False
    return True


def signals(fs,p):return [f for f in fs if matches(f,p)]


def complexity(p):
    return sum((p.fast_mode!='best',p.fast_min!=39,p.slow_mode!='best',p.slow_min!=39,p.body_mode!='none'))


def scan(fs,days,rules):return [(p,score(signals(fs,p),days)) for p in rules]


def ranked(items,minimum,evidence=False):
    valid=[(p,s) for p,s in items if s['signals']>=minimum and s['active_days']>=8]
    return sorted(valid,key=lambda x:((x[1]['wilson_low'] if evidence else x[1]['success_rate']),
                                     x[1]['wilson_low'],-complexity(x[0])),reverse=True)


def slope_value(rows,i,key):
    return math.degrees(math.atan2(rows[i][key]-rows[i-3][key],.75))


def run(args):
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    original=json.loads((args.experiment/'manifest.json').read_text())
    verified=json.loads((args.verification/'verification.json').read_text())
    data=Path(original['dataset']);source=Path(__file__).resolve().parents[1]/'RangeEMA8Bounce.cs'
    assert hashlib.sha256(data.read_bytes()).hexdigest()==original['sha256']==verified['dataset_sha256']
    assert hashlib.sha256(source.read_bytes()).hexdigest()==verified['indicator_sha256']
    rows=engine.read_data(data);groups,audit=engine.classify_sessions(rows)
    days=original['eligible_sessions'];parts=original['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    original_features=engine.make_features(rows,groups,set(days))
    # Remove only the two original slope gates. Preserve all other currently
    # active criteria including four-tick gap, actual contact, depth and new low/high.
    universe=[f for f in original_features if engine.matches(f,engine.Rule(
        pattern='any',baseline=True,slope8=-90,slope24=-90))]
    for f in universe:
        i,d=f['i'],f['d']
        for key,name in (('e8','8'),('e24','24')):
            values=[d*slope_value(rows,i-j,key) for j in range(7)]
            f['current'+name]=values[0];f['best'+name]=max(values)
        r=rows[i]
        f.update(body_overlap(r['o'],r['c'],r['e8'],d,(r['h']-r['l'])))
        f['source_old_baseline']=engine.matches(f,engine.Rule(pattern='any',baseline=True))
    baseline=signals(universe,Rule())
    assert {f['bar'] for f in baseline}=={f['bar'] for f in universe if f['source_old_baseline']}
    assert len(baseline)==1531 and sum(f['outcome'].reason=='TARGET' for f in baseline)==1114
    train_days=parts['development'];val_days=parts['validation']
    train=[f for f in universe if f['session'] in train_days]
    train_base=score(signals(train,Rule()),train_days)
    body_settings=[('none',0)]+[(mode,minimum) for mode in ('adverse','trend') for minimum in (0,.25,.5,.75)]
    body_settings += [(mode,minimum) for mode in ('adverse_cross','trend_cross') for minimum in (.25,.5,.75)]
    thresholds=(-90,0,18,30,39,50,60)
    rules=[Rule(fm,ft,sm,st,bm,bv) for fm,ft,sm,st,(bm,bv) in itertools.product(
        ('current','best'),thresholds,('current','best'),thresholds,body_settings)]
    development=scan(train,train_days,rules)
    names={'baseline':Rule()}
    for label,minimum,evidence in (('percentage_selective',60,False),
                                  ('percentage_moderate',120,False),
                                  ('retain_frequency',train_base['signals'],False),
                                  ('evidence_weighted',60,True)):
        options=ranked(development,minimum,evidence)
        if options:names[label]=options[0][0]
    options=[(p,s) for p,s in development if s['success_rate']>=train_base['success_rate'] and s['active_days']>=8]
    names['expand_frequency']=max(options,key=lambda x:(x[1]['signals'],x[1]['success_rate'],-complexity(x[0])))[0]
    val=[f for f in universe if f['session'] in val_days]
    val_scores={n:score(signals(val,p),val_days) for n,p in names.items()}
    eligible=[n for n in names if val_scores[n]['signals']>=20 and val_scores[n]['active_days']>=3]
    chosen=max(eligible,key=lambda n:(val_scores[n]['success_rate'],val_scores[n]['wilson_low'],-complexity(names[n]))) if eligible else 'baseline'
    names['selected_candidate']=names[chosen]
    lock=dict(profiles={n:asdict(p) for n,p in names.items()},selected=chosen,
        development_minimums='60/120 signals; retain-frequency requires at least baseline development count; all at least eight days.',
        validation_minimums='20 signals across three days; highest success percentage.',
        expand_frequency_policy='Maximum development opportunities with success percentage at least baseline.',
        validation_scores=val_scores)
    (out/'selection_lock.json').write_text(json.dumps(lock,indent=2)+'\n')
    print('Slope-independent universe:',len(universe),'current baseline:',len(baseline),'joint rules:',len(rules),flush=True)
    print('Locked validation choice:',chosen,asdict(names[chosen]),flush=True)
    summary=[];daily=[];ledger=[];selected={n:signals(universe,p) for n,p in names.items()}
    for name,sig in selected.items():
        for part,period in parts.items():
            summary.append(dict(profile=name,period=part,**score([f for f in sig if f['session'] in period],period)))
        for day in days:daily.append(dict(profile=name,session=day,**score([f for f in sig if f['session']==day],[day])))
        for f in sig:
            o=f['outcome']
            ledger.append(dict(profile=name,session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],
                reference_entry=f['entry'],classification=o.reason,classified_at=rows[o.exit_index]['stamp'],
                current8=f['current8'],current24=f['current24'],best8=f['best8'],best24=f['best24'],
                body_ticks=f['body_ticks'],body_adverse_fraction=f['adverse_fraction'],
                body_trend_fraction=f['trend_fraction'],body_crosses=f['body_crosses']))
    # Attribution is descriptive and cannot change the locked shortlist.
    independent=[];bins=[];body_stats=[]
    axes={}
    for length in (8,24):
        for threshold in (0,10,20,30,39,50,60):
            # Add current-slope test on current baseline; preserve recent-best gates.
            sig=[f for f in baseline if f['current'+str(length)]>=threshold]
            axes[('additional_current'+str(length),threshold)]=sig
        for threshold in (-90,0,18,30,39,50,60):
            p=Rule(fast_min=threshold) if length==8 else Rule(slow_min=threshold)
            axes[('replace_best'+str(length),threshold)]=signals(universe,p)
    for (axis,threshold),sig in axes.items():
        for part,period in parts.items():
            independent.append(dict(axis=axis,threshold_degrees=threshold,period=part,
                **score([f for f in sig if f['session'] in period],period)))
    for mode in ('adverse','trend','adverse_cross','trend_cross'):
        for minimum in (0,.25,.5,.75):
            sig=signals(baseline,Rule(body_mode=mode,body_min=minimum))
            for part,period in parts.items():
                body_stats.append(dict(body_side=mode,minimum_fraction=minimum,period=part,
                    **score([f for f in sig if f['session'] in period],period)))
    for feature,cuts in (('current8',(-90,0,20,39,50,90)),('current24',(-90,0,20,39,50,90)),
                         ('best8',(-90,20,39,50,60,90)),('best24',(-90,20,39,50,60,90)),
                         ('adverse_fraction',(0,.0000001,.25,.5,.75,1.0000001))):
        for lo,hi in zip(cuts,cuts[1:]):
            sig=[f for f in baseline if f[feature] is not None and lo<=f[feature]<hi]
            bins.append(dict(feature=feature,lower_inclusive=lo,upper_exclusive=hi,**score(sig,days)))
    hypothesis=[]
    for mode,fraction,fast,slow in itertools.product(
            ('trend_cross','adverse_cross'),(.25,.5,.75),(-90,20,39,50),(-90,50,60)):
        sig=[f for f in signals(baseline,Rule(body_mode=mode,body_min=fraction))
             if f['current8']>=fast and f['current24']>=slow]
        for part,period in parts.items():
            hypothesis.append(dict(body_side=mode,minimum_fraction=fraction,
                added_current8_min=fast,added_current24_min=slow,period=part,
                **score([f for f in sig if f['session'] in period],period)))
    # Training Pareto frontier: higher count and percentage are both desirable.
    pareto=[];best_rate=-1
    for p,s in sorted(development,key=lambda x:(x[1]['signals'],x[1]['success_rate']),reverse=True):
        if s['signals']>=60 and s['active_days']>=8 and s['success_rate']>best_rate:
            pareto.append(dict(**asdict(p),**s));best_rate=s['success_rate']
    uncertainty={}
    for name in names:
        uncertainty[name]={}
        for part in ('all_clean','test'):
            period=parts[part]
            a=[f for f in baseline if f['session'] in period]
            b=[f for f in selected[name] if f['session'] in period]
            uncertainty[name][part]=rate_bootstrap(a,b,period)
    representative={}
    checks={
        'current8_at_least_50': [f for f in baseline if f['current8']>=50],
        'current24_at_least_60':[f for f in baseline if f['current24']>=60],
        'best8_at_least_60':signals(universe,Rule(fast_min=60)),
        'best24_at_least_60':signals(universe,Rule(slow_min=60)),
        'crossing_body_trend_fraction_at_least_75':signals(baseline,Rule(body_mode='trend_cross',body_min=.75)),
        'crossing_body_trend75_current8_at_least_39':[f for f in signals(baseline,Rule(body_mode='trend_cross',body_min=.75)) if f['current8']>=39],
        'crossing_body_trend75_current8_at_least_50':[f for f in signals(baseline,Rule(body_mode='trend_cross',body_min=.75)) if f['current8']>=50],
        'crossing_body_adverse_fraction_at_least_25':signals(baseline,Rule(body_mode='adverse_cross',body_min=.25))}
    for name,sig in checks.items():
        representative[name]={}
        for part in ('all_clean','test'):
            period=parts[part];a=[f for f in baseline if f['session'] in period]
            b=[f for f in sig if f['session'] in period]
            representative[name][part]=dict(**score(b,period),
                difference_pp_95=rate_bootstrap(a,b,period) if b else None)
    conditional={}
    cross=signals(baseline,Rule(body_mode='trend_cross',body_min=.75))
    for fast in (39,50):
        conditional[fast]={}
        for part in ('all_clean','test'):
            period=parts[part];a=[f for f in cross if f['session'] in period]
            b=[f for f in a if f['current8']>=fast]
            conditional[fast][part]=dict(**score(b,period),
                extra_fast_filter_difference_pp_95=rate_bootstrap(a,b,period))
    geometry_groups=[]
    for group,sig in (('all',baseline),('strict_body_crossing',[f for f in baseline if f['body_crosses']]),
                      ('body_entirely_trend_side',[f for f in baseline if f['body_ticks']>0 and f['adverse_fraction']==0]),
                      ('zero_body',[f for f in baseline if f['body_ticks']==0])):
        for part,period in parts.items():
            geometry_groups.append(dict(group=group,period=part,**score([f for f in sig if f['session'] in period],period)))
    geometry=dict(current_signals=len(baseline),zero_body=sum(f['body_ticks']==0 for f in baseline),
                  strict_body_crosses=sum(f['body_crosses'] for f in baseline),
                  positive_body_entirely_trend_side=sum(f['body_ticks']>0 and f['adverse_fraction']==0 for f in baseline))
    manifest=dict(dataset=str(data),dataset_sha256=original['sha256'],
        indicator_sha256=verified['indicator_sha256'],script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        partitions=parts,universe=len(universe),baseline=1531,joint_rules=len(rules),geometry=geometry,
        objective='Improve independent-entry success percentage and describe opportunity-count tradeoffs; no profit/cost ranking.',
        entry_window='06:30–14:00 chart timestamps assumed Pacific local time',target_ticks=6,failure_ticks=12,
        slope_definition='Directional atan2(EMA[current]-EMA[3 bars back],3*tick_size); current at signal close; best=max over seven recent readings.',
        body_definition='Adverse fraction: body below EMA8 for longs, above for shorts; trend fraction: complementary body portion on trend side. Denominator is absolute close-open, not full bar range.',
        geometry_notes='Strict body crossing separately recorded; fully trend-side bodies can have 100% trend fraction without crossing; zero bodies have undefined fractions and fail body-fraction filters.',
        fixed_filters='Current four-tick/half-range gap, actual EMA8 contact, original depth cap/rounding, matching or zero body, trend-side close, one-tick fresh extreme. No prior-pattern/50 EMA/minimum-tail criterion.',
        selection=lock,bootstrap_difference_pp=uncertainty,
        representative_independent_tests=representative,
        conditional_fast_effect_after_body_filter=conditional,
        limitations=['All dates previously examined; reused chronological checks, no fresh holdout.',
                     'Independent overlapping labels; day bootstrap is descriptive and not a multiple-testing correction.',
                     'Slope/body observations can be correlated; marginal associations are not causal effects.',
                     'Same incomplete/gap-corrupt session exclusions and exported EMA rounding as prior studies.',
                     'No indicator code or actual profit-taking rules changed.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    engine.write_csv(out/'summary.csv',summary);engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'signals.csv',ledger);engine.write_csv(out/'independent_axes.csv',independent)
    engine.write_csv(out/'body_thresholds.csv',body_stats);engine.write_csv(out/'baseline_feature_bins.csv',bins)
    engine.write_csv(out/'body_geometry_groups.csv',geometry_groups)
    engine.write_csv(out/'fixed_hypothesis_combinations.csv',hypothesis)
    engine.write_csv(out/'development_pareto.csv',pareto)
    engine.write_csv(out/'development_scan.csv',[dict(**asdict(p),**s) for p,s in development])
    feature_rows=[]
    for f in universe:
        feature_rows.append({**{k:v for k,v in f.items() if k!='outcome'},'classification':f['outcome'].reason})
    engine.write_csv(out/'features.csv',feature_rows)
    report(out,manifest,summary,independent,body_stats,hypothesis)
    print((out/'report.md').read_text())


def report(out,m,summary,independent,body_stats,hypothesis):
    lines=['# Focused EMA8/EMA24 slope and body-penetration study','',
        '**Current loosened EMA8 entry baseline; success percentage and opportunities, no P&L ranking.**','',
        '- Fixed success/failure distances: +6/−12 ticks. Full 06:30–14:00 Pacific/chart-time entry window.',
        '- Same 27 clean days. Current baseline: 1,114/1,531 = 72.76%, 56.70 signals/day.',
        '- Vary only each EMA slope independently and candle-body overlap with EMA8. All other entry gates fixed.',
        '- Current slope: directional three-bar angle at signal close. Best slope: best directional reading among the recent seven.',
        '- Adverse-body percentage: below EMA8 for longs, above for shorts. Trend-body percentage is the complementary portion.',
        '- Both use candle-body size as denominator. Wick penetration and fraction of full bar range are distinct.',
        f"- Body geometry: {json.dumps(m['geometry'])}.",
        '- A body entirely on the trend side has 100% trend fraction but never crosses the EMA. Strict crossing is recorded separately.',
        '- Zero-body candles have undefined body percentages and are excluded only when a body-percentage criterion is applied.','',
        '## Independent current-slope filters','',
        'Each row adds one current-slope threshold to the existing baseline. The other EMA and original best-slope gates stay unchanged.','',
        '| Added condition | Signals | Success % | Signals/day | Later six-day % |',
        '|---|---:|---:|---:|---:|']
    for axis in ('additional_current8','additional_current24'):
        for threshold in (0,20,39,50,60):
            a=next(x for x in independent if x['axis']==axis and x['threshold_degrees']==threshold and x['period']=='all_clean')
            t=next(x for x in independent if x['axis']==axis and x['threshold_degrees']==threshold and x['period']=='test')
            lines.append(f"| {axis} ≥{threshold}° | {a['signals']} | {100*a['success_rate']:.2f} | {a['signals_per_day']:.2f} | {100*t['success_rate']:.2f} |")
    lines+=['','## Body-percentage thresholds on current baseline','',
        '| Body portion | Minimum % | Signals | Success % | Signals/day | Later six-day % |',
        '|---|---:|---:|---:|---:|---:|']
    for mode in ('adverse','trend','adverse_cross','trend_cross'):
        for minimum in (.25,.5,.75):
            a=next(x for x in body_stats if x['body_side']==mode and x['minimum_fraction']==minimum and x['period']=='all_clean')
            t=next(x for x in body_stats if x['body_side']==mode and x['minimum_fraction']==minimum and x['period']=='test')
            lines.append(f"| {mode} | {100*minimum:.0f} | {a['signals']} | {100*a['success_rate']:.2f} | {a['signals_per_day']:.2f} | {100*t['success_rate']:.2f} |")
    lines+=['', '`_cross` requires the candle body to strictly straddle EMA8, excluding candles '+
            'whose entire body is already on the trend side. Other body rows do not require a body crossing.']
    lines+=['','## Direct higher-fast-slope plus body-recovery hypothesis','',
        'Require the body to cross EMA8 and have at least 75% on the trend side. '+
        'Add a current fast-slope threshold without changing other current rules. These fixed '+
        'comparisons do not retune the selected shortlist.','',
        '| Additional current 8 slope | Signals | Success % | Signals/day | Later six-day % |',
        '|---|---:|---:|---:|---:|']
    for fast in (-90,20,39,50):
        a=next(x for x in hypothesis if x['body_side']=='trend_cross' and x['minimum_fraction']==.75 and
               x['added_current8_min']==fast and x['added_current24_min']==-90 and x['period']=='all_clean')
        t=next(x for x in hypothesis if x['body_side']=='trend_cross' and x['minimum_fraction']==.75 and
               x['added_current8_min']==fast and x['added_current24_min']==-90 and x['period']=='test')
        label='none' if fast==-90 else str(fast)+'°'
        lines.append(f"| {label} | {a['signals']} | {100*a['success_rate']:.2f} | {a['signals_per_day']:.2f} | {100*t['success_rate']:.2f} |")
    lines+=['','## Joint criteria and chronological checks','',
        f"Tested {m['joint_rules']} combinations on development only. The slope-independent universe has {m['universe']} otherwise eligible entries.",
        'Independent 8 and 24 modes/thresholds can relax or tighten their original best≥39° gates; the two slopes are not forced to share a threshold.',
        'Profiles maximize percentage subject to evidence minimums, preserve baseline frequency, or expand frequency while maintaining baseline development percentage. '+
        'A fixed shortlist is compared on validation percentage, then evaluated on later dates without retuning.',
        f"Locked validation selection: **{m['selection']['selected']}**.",
        '**All dates were used in previous research; later checks are not a fresh holdout.**','',
        '| Period | Profile | Successes/signals | Success % | Signals/day |',
        '|---|---|---:|---:|---:|']
    for part in ('development','validation','test','all_clean'):
        for s in summary:
            if s['period']==part:
                lines.append(f"| {part} | {s['profile']} | {s['successes']}/{s['signals']} | {100*s['success_rate']:.2f} | {s['signals_per_day']:.2f} |")
    chosen=m['selection']['profiles']['selected_candidate']
    lines+=['','## Selected research rule','', '```json',json.dumps(chosen,indent=2),'```','',
        '`best` and `current` are defined above. −90 disables an angle threshold. '+
        '`body_mode=none` retains the baseline doji policy; `adverse`/`trend` require nonzero bodies and the stated minimum fraction. '+
        'The `_cross` suffix additionally requires the body itself to straddle EMA8.',
        'Paired day-bootstrap 95% intervals for selected-minus-baseline percentage differences:']
    for part in ('all_clean','test'):
        ci=m['bootstrap_difference_pp']['selected_candidate'][part]
        lines.append(f"- {part}: {ci[0]:+.2f} to {ci[1]:+.2f} percentage points.")
    lines+=['','## Representative independent checks','',
        'Exploratory paired day-bootstrap intervals, not adjusted for the many comparisons.','',
        '| Condition | All-days successes/signals | All-days % | Difference 95% interval | Later successes/signals | Later % |',
        '|---|---:|---:|---:|---:|---:|']
    for name,periods in m['representative_independent_tests'].items():
        a=periods['all_clean'];t=periods['test'];ci=a['difference_pp_95']
        lines.append(f"| {name} | {a['successes']}/{a['signals']} | {100*a['success_rate']:.2f} | {ci[0]:+.2f} to {ci[1]:+.2f} pp | {t['successes']}/{t['signals']} | {100*t['success_rate']:.2f} |")
    lines+=['','These are exploratory conditional comparisons. Body fractions and slopes are correlated, '+
        'full-sample winners can reflect selection, and confidence intervals do not account for all earlier research. '+
        'Entry quality is not actual profit-taking performance. No indicator code changed.','',
        '## Reproduce','', '```bash',f'python3 tools/study_ema8_slopes_body.py --output {out}', '```']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--verification',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_slopes_body_2026_11_11'))
    run(p.parse_args())
