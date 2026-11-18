#!/usr/bin/env python3
"""Compare two-EMA lengths with the current fast-EMA bounce rules fixed.

Classification percentages only; independent entries, no P&L or order changes.
Both target distances are studied separately with the failure barrier fixed.
"""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path

import optimize_ema8_bounce as engine
from compare_ema8_failure_distances import classify
from optimize_ema8_signal_quality import score, rate_bootstrap
from study_ema8_rsi import RSIRule, populate_rsi_features, matches, wilder_rsi


FAST = (3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 18)
SLOW = (12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 48, 60)


def ema(closes, length):
    if length < 1:
        raise ValueError('EMA length must be positive')
    if not closes:
        return []
    alpha = 2.0 / (length + 1)
    result = [closes[0]]
    for price in closes[1:]:
        result.append(result[-1] + alpha * (price - result[-1]))
    return result


def slopes(values):
    angles = [0.0] * min(3,len(values)) + [math.degrees(math.atan2(values[i]-values[i-3], .75))
                                  for i in range(3, len(values))]
    # Positive and negative directional maxima use only the current/past bars.
    return {d: [0.0] * min(9,len(values)) + [max(d*a for a in angles[i-6:i+1])
                            for i in range(9, len(values))] for d in (1, -1)}


def fast_touch(row, previous, value, direction):
    """The production contact, candle, rounded depth and new-extreme gates."""
    if not row['l'] <= value <= row['h']:
        return False
    if direction*(row['c']-value) < 0 or direction*(row['c']-row['o']) < 0:
        return False
    penetration = (value-row['l'] if direction > 0 else row['h']-value)/.25
    if not (0 <= penetration < 1 or 1 <= round(penetration*2)/2 <= 4.5):
        return False
    displacement = ((min(p['l'] for p in previous)-row['l']) if direction > 0
                    else (row['h']-max(p['h'] for p in previous)))/.25
    return displacement >= 1


def build_populations(rows, groups, days, pairs):
    closes = [r['c'] for r in rows]
    lengths = sorted({n for pair in pairs for n in pair})
    values = {n: ema(closes, n) for n in lengths}
    recent = {n: slopes(values[n]) for n in lengths}
    ids = [i for day in days for i in groups[day]
           if groups[day][0]+9 <= i < groups[day][-1]
           and 390 <= rows[i]['time'].hour*60+rows[i]['time'].minute < 840
           and abs(rows[i]['range']-6) <= 1e-5]
    assert min(ids) >= 10*max(lengths)
    error = {str(n): max(abs(values[n][i]-rows[i][field]) for i in ids)
             for n, field in ((8, 'e8'), (24, 'e24'))}
    assert max(error.values()) < 1e-6, error
    fast_candidates = {}
    rsi = {28: wilder_rsi(closes, 28)}
    outcomes = {}
    for n in sorted({p[0] for p in pairs}):
        items = []
        for i in ids:
            r = rows[i]
            for d in (1, -1):
                if recent[n][d][i] < 39 or not fast_touch(r, rows[i-2:i], values[n][i], d):
                    continue
                f = dict(i=i, session=r['session'], time=r['stamp'], bar=r['bar'],
                         d=d, entry=r['c'])
                for target in (6, 12):
                    key = (i, d, target)
                    if key not in outcomes:
                        outcomes[key] = classify(rows, i, d, groups[r['session']][-1], 12, target)
                    f['target'+str(target)] = outcomes[key]
                items.append(f)
        populate_rsi_features(items, rows, rsi)
        fast_candidates[n] = items
    populations = {}
    for fast, slow in pairs:
        populations[(fast, slow)] = [f for f in fast_candidates[fast]
            if f['d']*(values[fast][f['i']]-values[slow][f['i']])/.25 >= 4
            and recent[slow][f['d']][f['i']] >= 39]
    return populations, dict(eligible_price_bars=len(ids), earliest_entry_index=min(ids),
                            ema_max_absolute_price_error=error)


def ranked(candidates, statistics):
    return sorted(candidates, key=lambda p: (statistics[p]['success_rate'],
        statistics[p]['wilson_low'], -abs(p[0]-8)-abs(p[1]-24), -p[0], -p[1]), reverse=True)


def choose_pair(candidates, populations, parts, retention, rsi):
    """Training shortlist then validation choice; later six days never consulted."""
    stats = {part: {pair: score([f for f in populations[pair] if f['session'] in parts[part]], parts[part])
                   for pair in candidates} for part in ('development', 'validation')}
    floors = {part: max((40 if part == 'development' else 10) if rsi else
                        (120 if part == 'development' else 30),
                        math.ceil(stats[part][(8,24)]['signals']*retention))
              for part in stats}
    eligible = [p for p in candidates if stats['development'][p]['signals'] >= floors['development']
                and stats['development'][p]['active_days'] >= 8]
    shortlist = ranked(eligible, stats['development'])[:10]
    if (8,24) not in shortlist:
        shortlist.append((8,24))
    valid = [p for p in shortlist if stats['validation'][p]['signals'] >= floors['validation']]
    # Baseline is always an admissible control, even if an absolute floor fails.
    if (8,24) not in valid:
        valid.append((8,24))
    selected = ranked(valid, stats['validation'])[0]
    return selected, dict(retention=retention, minimum_signals=floors,
        development_top10_plus_baseline=[list(p) for p in shortlist], selected=list(selected))


def run(args):
    out = args.output
    out.mkdir(parents=True, exist_ok=True)
    parent = json.loads((args.experiment/'manifest.json').read_text())
    proof = json.loads((args.verification/'verification.json').read_text())
    data = Path(parent['dataset'])
    source = Path('RangeEMA8Bounce.cs')
    assert hashlib.sha256(data.read_bytes()).hexdigest() == parent['sha256'] == proof['dataset_sha256']
    assert hashlib.sha256(source.read_bytes()).hexdigest() == proof['indicator_sha256']
    rows = engine.read_data(data)
    groups, audit = engine.classify_sessions(rows)
    days, parts = parent['eligible_sessions'], parent['partitions']
    assert days == [r['session'] for r in audit if r['eligible']]
    pairs = [(f,s) for f in FAST for s in SLOW if f < s]
    print('Recalculating', len(pairs), 'EMA pairs on', len(days), 'sessions', flush=True)
    populations, parity = build_populations(rows, groups, days, pairs)
    legacy = [f for f in engine.make_features(rows,groups,set(days))
              if engine.matches(f,engine.Rule(pattern='any',baseline=True))]
    assert {(f['bar'],f['d']) for f in populations[(8,24)]} == {(f['bar'],f['d']) for f in legacy}
    for f in populations[(8,24)]:
        old = next(x for x in legacy if x['bar'] == f['bar'])
        assert (f['target6'].reason,f['target6'].exit_index) == (old['outcome'].reason,old['outcome'].exit_index)
    parity.update(current_baseline_exact_signal_parity=True, baseline_signals=len(legacy))
    rsi_lock = json.loads(Path('analysis_output/ema8_rsi_2026_11_11/selection_lock.json').read_text())
    rsi_rule = RSIRule(**rsi_lock['rules']['selected_candidate'])
    assert (rsi_rule.length,rsi_rule.momentum_bars,rsi_rule.mean_bars) == (28,3,3)
    configurations = {(target,mode): {p: [{**f,'outcome':f['target'+str(target)]}
                           for f in fs if mode == 'no_RSI' or matches(f,rsi_rule)]
                           for p,fs in populations.items()}
                      for target in (6,12) for mode in ('no_RSI','fixed_RSI28')}
    for (target, mode), pops in configurations.items():
        expected = {(6,'no_RSI'):(1531,1114), (12,'no_RSI'):(1531,833),
                    (6,'fixed_RSI28'):(150,126), (12,'fixed_RSI28'):(150,99)}[(target,mode)]
        s = score(pops[(8,24)],days)
        assert (s['signals'],s['successes']) == expected
    selections = {}
    # Commit all choices before reading any later-six-session outcomes for ranking.
    for (target,mode),pops in configurations.items():
        selections[(target,mode)] = {'baseline': (8,24)}
        for label, retention, subset in (
                ('retain_70pct', .70, pairs), ('retain_25pct', .25, pairs),
                ('change_fast_only', .70, [p for p in pairs if p[1] == 24]),
                ('change_slow_only', .70, [p for p in pairs if p[0] == 8])):
            pair, detail = choose_pair(subset,pops,parts,retention,mode != 'no_RSI')
            selections[(target,mode)][label] = pair
            selections[(target,mode)][label+'_selection'] = detail
    lock = {str(target)+'_'+mode: {name: list(value) if isinstance(value,tuple) else value
                  for name,value in choices.items()} for (target,mode),choices in selections.items()}
    (out/'selection_lock.json').write_text(json.dumps(lock,indent=2)+'\n')
    print('Baseline parity passed; EMA-pair choices recorded.', flush=True)
    grid, summary, daily, ledger, uncertainty = [], [], [], [], {}
    for (target,mode),pops in configurations.items():
        for pair,sig in pops.items():
            for part,period in parts.items():
                grid.append(dict(target_ticks=target,rsi=mode,fast=pair[0],slow=pair[1],
                    period=part,**score([f for f in sig if f['session'] in period],period)))
        for name,pair in selections[(target,mode)].items():
            if name.endswith('_selection'):
                continue
            sig = pops[pair]
            for part,period in parts.items():
                summary.append(dict(target_ticks=target,rsi=mode,profile=name,fast=pair[0],slow=pair[1],
                    period=part,**score([f for f in sig if f['session'] in period],period)))
            for day in days:
                daily.append(dict(target_ticks=target,rsi=mode,profile=name,fast=pair[0],slow=pair[1],
                    session=day,**score([f for f in sig if f['session'] == day],[day])))
            for f in sig:
                o = f['outcome']
                last = groups[f['session']][-1]
                ledger.append(dict(target_ticks=target,failure_ticks=12,rsi=mode,profile=name,
                    fast=pair[0],slow=pair[1],session=f['session'],time=f['time'],bar=f['bar'],
                    direction=f['d'],reference_entry=f['entry'],classification=o.reason,
                    classified_at=rows[o.exit_index]['stamp'],classified_bar=rows[o.exit_index]['bar'],
                    session_close_distance_ticks=f['d']*(rows[last]['c']-f['entry'])/.25
                        if o.reason == 'SESSION_CLOSE' else ''))
            uncertainty[f'{target}_{mode}_{name}'] = {part: rate_bootstrap(
                [f for f in pops[(8,24)] if f['session'] in parts[part]],
                [f for f in sig if f['session'] in parts[part]],parts[part])
                for part in ('all_clean','test')}
    manifest = dict(dataset=str(data),dataset_sha256=parent['sha256'],
        indicator_sha256=proof['indicator_sha256'],script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        helper_sha256={Path(module.__file__).name:hashlib.sha256(Path(module.__file__).read_bytes()).hexdigest()
            for module in (engine,__import__('compare_ema8_failure_distances'),
                           __import__('optimize_ema8_signal_quality'),__import__('study_ema8_rsi'))},
        fast_lengths=FAST,slow_lengths=SLOW,pair_count=len(pairs),partitions=parts,parity=parity,
        target_ticks=[6,12],failure_ticks=12,tick_size=.25,range_bar_ticks=6,
        entry_window='06:30 inclusive to 14:00 exclusive, chart timestamps assumed Pacific local time',
        rsi_rule=vars(rsi_rule),selection_protocol='Each target/RSI combination selected separately. Development top ten success-rate pairs plus baseline; validation highest percentage subject to volume floors. Two-EMA lengths only; no slope, gap, RSI, candle or stop tuning.',
        uncertainty_difference_pp_95=uncertainty,
        notes=['All 27 sessions were previously studied; later six days are a chronological stability check, not fresh holdout.',
               'Independent overlapping entries, evaluated from signal close on subsequent bars until target, failure or session close.',
               'Unresolved remain separate and in the primary percentage denominator; no P&L ranking.',
               'EMA alpha=2/(length+1), first-close seed, continuous overnight history retained for warmup.',
               'A different fast length changes the EMA being bounced from, not just trend confirmation.',
               'Four-tick current directional gap, 39-degree best three-bar slope within seven readings for both EMAs, original half-tick depth comparison and one-tick new local extreme retained.',
               'No preceding candle-color pattern, minimum tail or EMA50 filter.',
               'Paired day-bootstrap intervals are exploratory and do not correct for scanning multiple pairs or repeated reuse of dates.',
               'No production indicator or settings modified.'])
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    for name,records in (('grid',grid),('summary',summary),('daily',daily),('signals',ledger)):
        engine.write_csv(out/(name+'.csv'),records)
    report(out,manifest,summary,grid)
    print((out/'report.md').read_text(), flush=True)


def report(out,m,summary,grid):
    lines = ['# Alternative EMA lengths for the current fast-EMA bounce','',
        f"Tested {m['pair_count']} pairs on the same 27 clean MESZ26 sessions, 06:30–14:00 chart/Pacific time. "
        'Only EMA lengths change. Targets +6 and +12 ticks are analyzed separately; failure remains −12 ticks.','',
        'All percentages measure successful independent entry signals, not daily profit. Unresolved session-close entries remain in the denominator. '
        'RSI28 is frozen from the earlier study; no new RSI tuning.','',
        '## Chronologically selected pairs','',
        '| Target ticks | RSI | Selection | EMA pair | Successes/signals | Success % | Signals/day | Earlier 16-day % | Validation 5-day % | Later 6-day successes/signals | Later % |',
        '|---:|---|---|---|---:|---:|---:|---:|---:|---:|---:|']
    for a in summary:
        if a['period'] != 'all_clean':
            continue
        def lookup(period):
            return next(s for s in summary if s['target_ticks'] == a['target_ticks'] and
                        s['rsi'] == a['rsi'] and s['profile'] == a['profile'] and s['period'] == period)
        dev,val,later = [lookup(p) for p in ('development','validation','test')]
        lines.append(f"| {a['target_ticks']} | {a['rsi']} | {a['profile']} | {a['fast']}/{a['slow']} | "
            f"{a['successes']}/{a['signals']} | {100*a['success_rate']:.2f} | {a['signals_per_day']:.2f} | "
            f"{100*dev['success_rate']:.2f} | {100*val['success_rate']:.2f} | "
            f"{later['successes']}/{later['signals']} | {100*later['success_rate']:.2f} |")
    lines += ['', '## Selection and interpretation','',
        '- Earlier 16 sessions rank pairs by success percentage, with Wilson lower bound as a tie-break. '
        'Top ten eligible pairs plus 8/24 form a fixed shortlist; next five sessions choose the final pair. Later six are then reported.',
        '- Volume guards require at least 70% or 25% of baseline signals in both selection periods. '
        'Absolute development/validation minimums: 120/30 without RSI and 40/10 with RSI; development also needs signals on eight days. '
        'The unchanged baseline is always an admissible control.',
        '- Fast-only and slow-only comparisons use the 70% volume guard. No pair was chosen using later-six-session performance.',
        '- The +12-target pair choices are fitted separately from the +6 choices, rather than assuming the same pair must be best for both.',
        '- All dates have been examined in earlier studies. These are exploratory comparisons; multiple testing and market changes can erase apparent improvements.',
        '- Every candidate uses the same unchanged non-EMA-length rules. The maximum percentage in this finite grid is not a proven universal optimum.','',
        '## EMA and baseline checks','', '```json',json.dumps(m['parity'],indent=2),'```','',
        '## Tested lengths','',f"Fast: {list(FAST)}. Slow: {list(SLOW)}. Only fast < slow pairs.",'',
        '## Full-sample leaders (descriptive, not selected using later results)','',
        'The following leaders are shown only to expose selection risk. They are not recommendations. '
        'Minimum sample: 300 signals without RSI or 100 with RSI across all 27 sessions.','',
        '| Target | RSI | EMA pair | Successes/signals | Success % | Signals/day |',
        '|---:|---|---|---:|---:|---:|']
    for target in (6,12):
        for mode in ('no_RSI','fixed_RSI28'):
            pool = [g for g in grid if g['target_ticks'] == target and g['rsi'] == mode and
                    g['period'] == 'all_clean' and g['signals'] >= (100 if mode != 'no_RSI' else 300)]
            for g in sorted(pool,key=lambda g:(g['success_rate'],g['wilson_low']),reverse=True)[:3]:
                lines.append(f"| {target} | {mode} | {g['fast']}/{g['slow']} | {g['successes']}/{g['signals']} | "
                             f"{100*g['success_rate']:.2f} | {g['signals_per_day']:.2f} |")
    lines += ['', '## Smaller-sample percentage leaders (retrospective only)','',
        'The sample floors above can hide higher percentages with few entries. These are the top three '
        'full-sample rates with at least 40 no-RSI entries or 20 RSI entries. They failed the larger-sample '
        'selection requirements or were not selected by that protocol. Choosing them after seeing all '
        'dates would use hindsight; later results below are descriptive rather than independent validation.','',
        '| Target | RSI | EMA pair | Successes/signals | Success % | Signals/day | Later successes/signals | Later % |',
        '|---:|---|---|---:|---:|---:|---:|---:|']
    for target in (6,12):
        for mode in ('no_RSI','fixed_RSI28'):
            pool = [g for g in grid if g['target_ticks'] == target and g['rsi'] == mode and
                    g['period'] == 'all_clean' and g['signals'] >= (20 if mode != 'no_RSI' else 40)]
            for g in sorted(pool,key=lambda g:(g['success_rate'],g['wilson_low']),reverse=True)[:3]:
                later = next(r for r in grid if r['target_ticks'] == target and r['rsi'] == mode
                             and (r['fast'],r['slow']) == (g['fast'],g['slow']) and r['period'] == 'test')
                lines.append(f"| {target} | {mode} | {g['fast']}/{g['slow']} | {g['successes']}/{g['signals']} | "
                    f"{100*g['success_rate']:.2f} | {g['signals_per_day']:.2f} | "
                    f"{later['successes']}/{later['signals']} | {100*later['success_rate']:.2f} |")
    lines += ['', '## Artifacts and reproduction','',
        '`grid.csv` contains every pair and period. `summary.csv`, `daily.csv` and `signals.csv` contain '
        'selected profiles with full counts and entry-level classifications. `selection_lock.json` records '
        'shortlists, volume floors and chosen pairs; `manifest.json` records source hashes and day-bootstrap intervals. '
        '`csharp_verification.json`, generated by the second command below, checks the unchanged compiled indicator '
        'and both diagnostic classifiers against alternative EMA arrays.','',
        '```bash',f'python3 tools/study_ema8_lengths.py --output {out}',
        f'python3 tools/check_ema8_length_replay.py --study {out}','```','',
        'Production indicator settings have not been changed.']
    (out/'report.md').write_text('\n'.join(lines)+'\n')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--experiment',type=Path,default=Path('analysis_output/ema8_optimization_2026_11_11'))
    p.add_argument('--verification',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_lengths_2026_11_11'))
    run(p.parse_args())
