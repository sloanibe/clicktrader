#!/usr/bin/env python3
"""Fixed minimum rejection-tail tests on the newly broadened EMA8 indicator.

Signal quality only. Planned thresholds 0..6 ticks; no entry-rule fitting,
profit ranking, or changes to the current display indicator.
"""
import argparse
import hashlib
import json
import random
from collections import Counter
from pathlib import Path

import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score


def rejection_tail_ticks(row,direction):
    return ((min(row['o'],row['c'])-row['l']) if direction>0 else
            (row['h']-max(row['o'],row['c'])))/engine.TICK


def select_tail(signals,minimum):
    return [f for f in signals if f['tail_ticks']+1e-8>=minimum]


def quantile(values,p):
    values=sorted(values)
    if not values:return None
    index=p*(len(values)-1);lo=int(index);hi=min(lo+1,len(values)-1)
    return values[lo]+(values[hi]-values[lo])*(index-lo)


def clustered_intervals(signals,days,repeats=20000):
    """Paired day resampling; six preplanned nonzero thresholds.

    Difference is retained signal percentage minus the full-current baseline
    percentage in the same resampled days. Bonferroni quantiles address the six
    comparisons approximately; repeated use of source data remains a limitation.
    """
    tallies=[]
    for threshold in range(7):
        selected=select_tail(signals,threshold)
        n=Counter(f['session'] for f in selected)
        w=Counter(f['session'] for f in selected if f['outcome'].reason=='TARGET')
        tallies.append([(n[d],w[d]) for d in days])
    rng=random.Random(82024);values=[[] for _ in range(7)]
    for _ in range(repeats):
        sample=[rng.randrange(len(days)) for _ in days]
        rates=[]
        for counts in tallies:
            n=sum(counts[i][0] for i in sample)
            rates.append(sum(counts[i][1] for i in sample)/n if n else None)
        for threshold in range(1,7):
            if rates[threshold] is not None:
                values[threshold].append(100*(rates[threshold]-rates[0]))
    result={}
    for threshold in range(1,7):
        v=values[threshold]
        result[threshold]=dict(
            pointwise_95_pp=[quantile(v,.025),quantile(v,.975)],
            bonferroni_six_comparisons_pp=[quantile(v,.05/(2*6)),quantile(v,1-.05/(2*6))],
            valid_bootstrap_samples=len(v),zero_denominator_samples=repeats-len(v))
    return result


def run(args):
    out=args.output;out.mkdir(parents=True,exist_ok=True)
    original=json.loads((args.experiment/'manifest.json').read_text())
    verified=json.loads((args.verification/'verification.json').read_text())
    source=Path(__file__).resolve().parents[1]/'RangeEMA8Bounce.cs'
    assert hashlib.sha256(source.read_bytes()).hexdigest()==verified['indicator_sha256']
    path=Path(original['dataset'])
    assert hashlib.sha256(path.read_bytes()).hexdigest()==verified['dataset_sha256']==original['sha256']
    rows=engine.read_data(path);groups,audit=engine.classify_sessions(rows)
    days=original['eligible_sessions'];parts=original['partitions']
    assert days==[r['session'] for r in audit if r['eligible']]
    fs=engine.make_features(rows,groups,set(days))
    baseline=[f for f in fs if engine.matches(f,engine.Rule(baseline=True,pattern='any'))]
    assert len(baseline)==1531 and sum(f['outcome'].reason=='TARGET' for f in baseline)==1114
    for f in baseline:
        f['tail_ticks']=rejection_tail_ticks(rows[f['i']],f['d'])
        assert abs(f['tail_ticks']-6*f['tail'])<1e-7
        assert abs(f['tail_ticks']-round(f['tail_ticks']))<1e-7
    train=parts['development'];validation=parts['validation']
    dev_scores={threshold:score([f for f in select_tail(baseline,threshold) if f['session'] in train],train)
                for threshold in range(7)}
    eligible=[t for t in dev_scores if dev_scores[t]['signals']>=60 and dev_scores[t]['active_days']>=8]
    proposed=max(eligible,key=lambda t:(dev_scores[t]['success_rate'],dev_scores[t]['wilson_low'],-t))
    val_scores={t:score([f for f in select_tail(baseline,t) if f['session'] in validation],validation)
                for t in (0,proposed)}
    accepted=(val_scores[proposed]['signals']>=20 and val_scores[proposed]['active_days']>=3 and
              val_scores[proposed]['success_rate']>val_scores[0]['success_rate'])
    selected=proposed if accepted else 0
    (out/'selection_lock.json').write_text(json.dumps(dict(proposed_on_development=proposed,
        validation_passed=accepted,selected_threshold=selected,development_scores=dev_scores,
        validation_scores=val_scores,
        policy='Highest development success percentage among at least 60 signals across eight days; require validation improvement with 20 signals across three days. Later data cannot change selection.'),indent=2)+'\n')
    comparisons={};summary=[];daily=[];exact=[]
    for part,period in parts.items():
        subset=[f for f in baseline if f['session'] in period]
        comparisons[part]=clustered_intervals(subset,period,args.bootstrap)
        base=score(subset,period)
        for threshold in range(7):
            kept=select_tail(subset,threshold);s=score(kept,period)
            ci=comparisons[part].get(threshold)
            summary.append(dict(period=part,minimum_tail_ticks=threshold,**s,
                improvement_pp=100*(s['success_rate']-base['success_rate']) if kept else None,
                pointwise_low_pp=ci['pointwise_95_pp'][0] if ci else 0,
                pointwise_high_pp=ci['pointwise_95_pp'][1] if ci else 0,
                adjusted_low_pp=ci['bonferroni_six_comparisons_pp'][0] if ci else 0,
                adjusted_high_pp=ci['bonferroni_six_comparisons_pp'][1] if ci else 0))
        print('Scored',part,'with',len(subset),'baseline signals',flush=True)
    for threshold in range(7):
        for day in days:
            daily.append(dict(minimum_tail_ticks=threshold,session=day,
                **score([f for f in select_tail(baseline,threshold) if f['session']==day],[day])))
    for ticks in range(7):
        exact.append(dict(exact_tail_ticks=ticks,
            **score([f for f in baseline if abs(f['tail_ticks']-ticks)<1e-7],days)))
    ledger=[]
    for f in baseline:
        o=f['outcome']
        ledger.append(dict(session=f['session'],time=f['time'],bar=f['bar'],direction=f['d'],
            reference_entry=f['entry'],rejection_tail_ticks=f['tail_ticks'],classification=o.reason,
            classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar']))
    manifest=dict(dataset=str(path),dataset_sha256=original['sha256'],
        indicator_source=str(source),indicator_sha256=verified['indicator_sha256'],
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        verification_source=str(args.verification/'verification.json'),partitions=parts,
        thresholds_ticks=list(range(7)),entry_window='06:30 <= chart/Pacific local time < 14:00',
        baseline='Current broadened EMA8; no fixed preceding pattern. 1531 signals, 1114 successes.',
        tail_definition='Long: (min(open,close)-low)/0.25; short: (high-max(open,close))/0.25.',
        objective='Percentage reaching +6 ticks before -12 ticks after signal close, independently; not actual exits.',
        no_profit_or_cost_ranking=True,classification_end='14:00 session close; unresolved reported separately.',
        denominator='All signals including unresolved.',selected_threshold=selected,
        bootstrap_repetitions=args.bootstrap,comparisons=comparisons,
        uncertainty='Paired day bootstrap; pointwise 95% and approximate Bonferroni-adjusted intervals for six nonzero thresholds.',
        limitations=['All source dates previously examined; no fresh holdout.',
                     'Overlapping labels correlated; daily bootstrap handles day clustering approximately.',
                     'Small high-tail groups can be unstable; adjusted intervals do not correct for earlier research.',
                     'Source has no timezone metadata; same clean-day exclusions as prior analyses.',
                     'No indicator edits in this experiment.'])
    engine.write_csv(out/'summary.csv',summary);engine.write_csv(out/'daily.csv',daily)
    engine.write_csv(out/'exact_tail_buckets.csv',exact);engine.write_csv(out/'signals.csv',ledger)
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    make_report(out,manifest,summary)
    print((out/'report.md').read_text())


def make_report(out,m,summary):
    lines=['# Minimum rejection tails on the broadened EMA8 bounce indicator','',
        'Only the minimum rejection-tail size varies. Other current entry filters stay unchanged.','',
        '- Longs: lower wick below the candle body; shorts: upper wick above the body. Size measured in ticks.',
        '- MESZ26 six-tick bars; full 06:30–14:00 Pacific/chart-time entry window; same 27 clean days.',
        '- Current baseline is the newly loosened detector: no required preceding candle pattern.',
        '- Independent signals. Success means +6 ticks before −12 ticks, not an actual profit-taking exit.',
        '- Unresolved classifications at 14:00 are separate and remain in the percentage denominator.',
        '- Thresholds 1–6 ticks were specified before evaluating their results. Zero means no minimum-tail filter.','',
        '| Minimum tail | Signals | Successes | Failures | Unresolved | Success % | Signals/day | Later six-day success % |',
        '|---|---:|---:|---:|---:|---:|---:|---:|']
    for t in range(7):
        s=next(r for r in summary if r['period']=='all_clean' and r['minimum_tail_ticks']==t)
        later=next(r for r in summary if r['period']=='test' and r['minimum_tail_ticks']==t)
        rate=f"{100*s['success_rate']:.2f}" if s['signals'] else 'n/a'
        late=f"{100*later['success_rate']:.2f} ({later['successes']}/{later['signals']})" if later['signals'] else 'n/a'
        lines.append(f"| {t} ticks | {s['signals']} | {s['successes']} | {s['failures']} | {s['unresolved']} | {rate} | {s['signals_per_day']:.2f} | {late} |")
    lines+=['','## Improvement uncertainty','',
        'Percentage-point differences compare each retained set with the unfiltered current baseline '+
        'in the same resampled days. The adjusted interval uses Bonferroni quantiles for six thresholds.','',
        '| Minimum tail | Observed improvement | Pointwise 95% interval | Six-comparison adjusted interval |',
        '|---|---:|---:|---:|']
    for t in range(1,7):
        s=next(r for r in summary if r['period']=='all_clean' and r['minimum_tail_ticks']==t)
        if s['signals'] and s['pointwise_low_pp'] is not None:
            lines.append(f"| {t} | {s['improvement_pp']:+.2f} pp | {s['pointwise_low_pp']:+.2f} to {s['pointwise_high_pp']:+.2f} | {s['adjusted_low_pp']:+.2f} to {s['adjusted_high_pp']:+.2f} |")
    lines+=['',f"Development/validation-only selection retained minimum tail **{m['selected_threshold']} ticks**. "+
        'Zero retains current rules. See selection_lock.json for the proposed threshold and validation decision.',
        'Evidence minimums are 60 development signals across eight days and 20 validation signals across three days. '+
        'Full-sample best percentages are descriptive; later results do not retune this choice.',
        'A six-tick rejection tail on a six-tick bar requires a zero body. The current indicator permits '+
        'zero-body candles, so they remain eligible rather than silently changing the baseline.',
        'Confidence intervals are exploratory and approximate. These dates have been used repeatedly, '+
        'and the adjustment covers only the six comparisons in this study, not all earlier research. '+
        'Fresh sessions are needed for confirmation. No signal code was changed.','',
        '## Reproduce','', '```bash',f'python3 tools/test_ema8_tail_filters.py --output {out}', '```']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--verification',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_tail_filters_2026_11_11'))
    p.add_argument('--bootstrap',type=int,default=20000)
    run(p.parse_args())
