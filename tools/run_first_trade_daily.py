#!/usr/bin/env python3
"""Repeatable frozen-rule end-of-day evaluation for diagnostic CSV exports."""
import argparse
import csv
import hashlib
import io
import json
import math
import re
import statistics
import sys
from datetime import date,datetime,time,timezone
from pathlib import Path
from zoneinfo import ZoneInfo

import optimize_ema8_bounce as engine
import optimize_ema24_signal_quality as ema24
import study_ema8_rsi as rsi
import study_ema8_stochastic as stoch
from optimize_ema8_signal_quality import wilson

ROOT = Path(__file__).resolve().parents[1]


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def atomic_text(path,text):
    path.parent.mkdir(parents=True,exist_ok=True)
    temp = path.with_name(path.name+'.tmp')
    temp.write_text(text,encoding='utf-8')
    temp.replace(path)


def csv_text(records):
    if not records:
        return ''
    stream = io.StringIO(newline='')
    writer = csv.DictWriter(stream,fieldnames=list(records[0]))
    writer.writeheader()
    writer.writerows(records)
    return stream.getvalue()


def read_csv(path):
    if not path.exists():
        return []
    with path.open(newline='',encoding='utf-8') as f:
        return list(csv.DictReader(f))


def require(condition,message):
    if not condition:
        raise ValueError(message)


def load_protocol(path):
    p = json.loads(path.read_text())
    require(p['schema_version'] == 1,'Unsupported protocol schema')
    require((p['tick_size'],p['range_ticks'],p['target_ticks'],p['failure_ticks']) == (.25,6,6,12),
            'This evaluator supports the frozen MES six-tick bars / +6,-12 protocol only.')
    for name,fingerprint in p['evaluator_sha256'].items():
        require(sha(ROOT/'tools'/name) == fingerprint,
                'Frozen evaluator changed: '+name+'. Review/version the protocol before combining results.')
    return p


def session_audit(rows,protocol):
    groups,audit = engine.classify_sessions(rows,protocol['session_close_hour'],protocol['session_open_hour'])
    bad = -1
    since_bad = []
    for i,r in enumerate(rows):
        if r['range'] > 6+1e-5 or (i and r['session'] == rows[i-1]['session'] and
                (r['time']-rows[i-1]['time']).total_seconds() > 3600):
            bad = i
        since_bad.append(i-bad)
    for a in audit:
        rth = [i for i in groups[a['session']] if 390 <= rows[i]['time'].hour*60+rows[i]['time'].minute < 840]
        context = min(rth[0],since_bad[rth[0]]) if rth else 0
        a['context_bars_before_rth'] = context
        if context < protocol['minimum_context_bars']:
            a['eligible'] = False
            a['reasons'] = ','.join(x for x in (a['reasons'],'insufficient_indicator_context') if x)
    return groups,audit


def select_days(rows,audit,requested=None,all_sessions=False):
    audits = {r['session']:r for r in audit}
    if all_sessions:
        days = [r['session'] for r in audit if r['eligible']]
        require(days,'No complete clean sessions with sufficient context were found.')
        return days
    observed = sorted({r['session'] for r in rows if 390 <= r['time'].hour*60+r['time'].minute < 840})
    require(observed,'No 06:30-14:00 bars found; export the whole chart.')
    target = requested or observed[-1]
    require(target in audits and target in observed,'Requested session '+target+' is absent; export that full trading day.')
    a = audits[target]
    require(a['eligible'],'Session '+target+' is incomplete or unsuitable: '+a['reasons']+
            '. Do not count this as a no-trade day; export full history through the final minute before14:00.')
    return [target]


def prepare_events(rows,groups,days,p):
    eight = [f for f in engine.make_features(rows,groups,set(days)) if engine.matches(f,engine.Rule(**p['baseline8']))]
    twentyfour = [f for f in ema24.make_features(rows,groups,days) if ema24.matches(f,ema24.Rule24(**p['baseline24']))]
    merged = {}
    for source,features in (('8',eight),('24',twentyfour)):
        for f in features:
            e = merged.setdefault(f['i'],dict(i=f['i'],bar=f['bar'],time=f['time'],minute=f['minute'],
                session=f['session'],d=f['d'],entry=f['entry'],outcome=f['outcome'],sources=[],f8=None,f24=None))
            require((e['d'],e['entry'],e['outcome'].reason,e['outcome'].exit_index) ==
                    (f['d'],f['entry'],f['outcome'].reason,f['outcome'].exit_index),'Same-bar detector disagreement')
            e['sources'].append(source)
            e['f8' if source == '8' else 'f24'] = f
    events = [merged[i] for i in sorted(merged)]
    for i,e in enumerate(events):
        e['event_id'] = i
    return events


def primitive_passes(events,rows,p):
    closes = [r['c'] for r in rows]
    periods = {v['rule']['length'] for v in p['primitives'].values() if v['kind'] == 'rsi'}
    rsi.populate_rsi_features(events,rows,{n:rsi.wilder_rsi(closes,n) for n in periods})
    configs = {(v['rule']['length'],v['rule']['k_smooth'],v['rule']['d_smooth']) for v in p['primitives'].values() if v['kind'] == 'stoch'}
    stoch.populate_features(events,{c:stoch.stochastic([r['h'] for r in rows],[r['l'] for r in rows],closes,*c) for c in configs})
    constructors,matchers = dict(rsi=rsi.RSIRule,stoch=stoch.StochRule),dict(rsi=rsi.matches,stoch=stoch.matches)
    return {name:[matchers[v['kind']](e,constructors[v['kind']](**v['rule'])) for e in events] for name,v in p['primitives'].items()}


def accepts(e,side,rule,passes):
    source = '8' if side == 'ema8' else '24'
    if rule['disabled'] or source not in e['sources']:
        return False
    if source == '8' and e['f8']['gap'] < rule['gap8']:
        return False
    if source == '24' and ((rule['current24'] is not None and e['f24']['current24'] < rule['current24']) or e['f24']['tail'] < rule['tail24']):
        return False
    return sum(passes[name][e['event_id']] for name in rule['confirmations']) >= (
        rule['required'] if rule['required'] is not None else len(rule['confirmations']))


def first_entry(events,spec,passes):
    for e in events:
        a = spec['start8'] <= e['minute'] < spec['end8'] and accepts(e,'ema8',spec['ema8'],passes)
        b = spec['start24'] <= e['minute'] < spec['end24'] and accepts(e,'ema24',spec['ema24'],passes)
        if (a and b) if spec['mode'] == 'both' else (a or b):
            return e,('8+24' if a and b else '8' if a else '24')
    return None,''


def phase_for(day,p):
    if day <= p['research_history_end']:
        return 'historical_replay'
    opened = datetime.combine(date.fromisoformat(day),time(6,30),ZoneInfo(p['timezone'])).astimezone(timezone.utc)
    return 'forward_frozen_rules' if datetime.fromisoformat(p['created_utc']) < opened else 'post_research_replay'


def make_records(events,rows,groups,days,p,protocol_sha,data,data_sha,stamp):
    records = []
    contract = rows[0]['contract']
    passes = primitive_passes(events,rows,p)
    for day in days:
        daily = [e for e in events if e['session'] == day]
        for name,spec in p['profiles'].items():
            e,sources = first_entry(daily,spec,passes)
            o = e['outcome'] if e else None
            last = groups[day][-1]
            records.append(dict(protocol_id=p['protocol_id'],protocol_sha256=protocol_sha,contract=contract,
                session=day,profile=name,phase=phase_for(day,p),traded='yes' if e else 'no',
                entry_time=e['time'] if e else '',entry_bar=str(e['bar']) if e else '',
                direction=str(e['d']) if e else '',entry_price=str(e['entry']) if e else '',sources=sources,
                classification=o.reason if o else 'NO_TRADE',outcome_time=rows[o.exit_index]['stamp'] if o else '',
                outcome_bar=str(rows[o.exit_index]['bar']) if o else '',
                session_close_ticks=str(e['d']*(rows[last]['c']-e['entry'])/.25) if o and o.reason == 'SESSION_CLOSE' else '',
                source_export=str(data),source_sha256=data_sha,first_recorded_utc=stamp,last_recorded_utc=stamp))
    return records


KEYS = ('protocol_sha256','contract','session','profile')
SEMANTIC = ('phase','traded','entry_time','direction','entry_price','sources','classification','outcome_time','session_close_ticks')


def merge_history(previous,incoming):
    stored = {tuple(r[k] for k in KEYS):r.copy() for r in previous}
    require(len(stored) == len(previous),'Duplicate cumulative history keys; repair history before continuing.')
    revisions,counts = [],dict(added=0,revised=0,provenance_updated=0,unchanged=0)
    for r in incoming:
        key = tuple(r[k] for k in KEYS)
        old = stored.get(key)
        if old is None:
            counts['added'] += 1
            stored[key] = r.copy()
            continue
        changed = [k for k in SEMANTIC if old[k] != r[k]]
        if not changed and old['source_sha256'] == r['source_sha256']:
            counts['unchanged'] += 1
            continue
        new = {**r,'first_recorded_utc':old['first_recorded_utc']}
        stored[key] = new
        if changed:
            counts['revised'] += 1
            revisions.append(dict(recorded_utc=r['last_recorded_utc'],protocol_sha256=r['protocol_sha256'],
                contract=r['contract'],session=r['session'],profile=r['profile'],changed_fields=','.join(changed),
                old_record=json.dumps(old,sort_keys=True),new_record=json.dumps(new,sort_keys=True)))
        else:
            counts['provenance_updated'] += 1
    return sorted(stored.values(),key=lambda r:tuple(r[k] for k in KEYS)),revisions,counts


def summarize(records):
    result = []
    groups = {}
    for r in records:
        groups.setdefault((r['protocol_sha256'],r['contract'],r['profile'],r['phase']),[]).append(r)
    for (fingerprint,contract,profile,phase),rs in sorted(groups.items()):
        trades = [r for r in rs if r['traded'] == 'yes']
        wins = sum(r['classification'] == 'TARGET' for r in trades)
        unresolved = sum(r['classification'] == 'SESSION_CLOSE' for r in trades)
        n = len(trades)
        seconds = []
        for r in trades:
            t = datetime.fromisoformat(r['entry_time'])
            seconds.append(t.hour*3600+t.minute*60+t.second+t.microsecond/1e6)
        def clock(x):
            n = round(x)
            return f'{n//3600:02d}:{n%3600//60:02d}:{n%60:02d}'
        lo,hi = wilson(wins,n)
        result.append(dict(protocol_sha256=fingerprint,contract=contract,profile=profile,phase=phase,
            eligible_days=len(rs),traded_days=n,skipped_days=len(rs)-n,wins=wins,failures=n-wins-unresolved,
            unresolved=unresolved,success_percent=100*wins/n if n else '',
            wilson_low_percent=100*lo if n else '',wilson_high_percent=100*hi if n else '',
            mean_entry_time=clock(statistics.mean(seconds)) if seconds else '',
            median_entry_time=clock(statistics.median(seconds)) if seconds else ''))
    return result


def report_text(records,summary,p,source,counts,research_status):
    lines = ['FIRST TRADE OF THE DAY - END OF DAY ANALYSIS',
        'Protocol: '+p['protocol_id'],'Sessions: '+', '.join(sorted({r['session'] for r in records})),
        'Contract: '+records[0]['contract'],'Source: '+str(source),'Success +6 ticks before failure -12 ticks; no P&L ranking.','',
        'FROZEN RULES: 8 EMA from06:45 with current8/24 gap>=11 ticks; 24 EMA from07:00 with current THREE-BAR slope>=30 degrees in direction. Other baseline gates retained. First qualifying entry only, until14:00.','',
        'DAILY RESULTS (NO_TRADE means a valid day with no qualifying entry)']
    for r in records:
        clock = r['entry_time'][11:] if r['entry_time'] else '-'
        lines.append(f"{r['session']} | {r['profile']} | {r['classification']} | {clock} | sources {r['sources'] or '-'}")
    lines += ['', 'CUMULATIVE RESULTS - PHASES KEPT SEPARATE']
    for s in summary:
        percent = f"{s['success_percent']:.2f}%" if s['success_percent'] != '' else 'n/a'
        lines.append(f"{s['contract']} | {s['profile']} | {s['phase']} | {s['wins']}/{s['traded_days']} = {percent} | skipped {s['skipped_days']}/{s['eligible_days']} | unresolved {s['unresolved']} | mean {s['mean_entry_time'] or '-'} | median {s['median_entry_time'] or '-'}")
    lines += ['', 'History update: '+json.dumps(counts,sort_keys=True),
        'Research: '+research_status,
        'Historical replay is not forward validation. Forward results use rules frozen before the session. Small samples and prior model selection limit interpretation. Unresolved stays in the trade denominator; no-trade days are shown separately.',
        'No parameters or production indicator settings were changed.']
    return '\n'.join(lines)+'\n'


def run(args):
    protocol_path = args.protocol.resolve()
    p = load_protocol(protocol_path)
    source = args.diagnostic
    if args.latest:
        files = list(args.export_directory.glob('RangeBarDiagnostics_*.csv'))
        require(files,'No RangeBarDiagnostics CSV exports found in '+str(args.export_directory))
        source = max(files,key=lambda f:f.stat().st_mtime_ns)
    require(source is not None,'Supply --diagnostic or --latest')
    source = source.resolve()
    input_sha = sha(source)
    rows = engine.read_data(source)
    require(sha(source) == input_sha,'The export changed while being read. Retry after the export finishes.')
    require(rows and rows[0]['contract'].replace(' ','').startswith(p['contract_root']),'Expected a single MES-contract export.')
    require(all(math.isfinite(r[k]) for r in rows for k in ('o','h','l','c','e8','e24','s8','s24')),'Non-finite price/EMA/slope input.')
    groups,audit = session_audit(rows,p)
    requested = args.session
    if args.today:
        now = datetime.now(ZoneInfo(p['timezone']))
        require(now.hour >= p['session_close_hour'],'Today has not reached14:00 chart/Pacific time. Run after session close.')
        requested = now.date().isoformat()
    if requested:
        date.fromisoformat(requested)
    days = select_days(rows,audit,requested,args.all_sessions)
    eligible_history = [r['session'] for r in audit if r['eligible'] and r['session'] <= days[-1]]
    events = prepare_events(rows,groups,eligible_history,p)
    stamp = datetime.now(timezone.utc).isoformat()
    data_sha,protocol_sha = input_sha,sha(protocol_path)
    records = make_records(events,rows,groups,days,p,protocol_sha,source,data_sha,stamp)
    root = args.output_root.resolve()
    run_dir = root/'runs'/(datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')+'_'+days[-1]+'_'+data_sha[:8])
    run_dir.mkdir(parents=True,exist_ok=False)
    previous = read_csv(root/'history.csv')
    history,revisions,counts = merge_history(previous,records)
    summary = summarize(history)
    atomic_text(run_dir/'daily.csv',csv_text(records))
    atomic_text(run_dir/'session_audit.csv',csv_text(audit))
    atomic_text(run_dir/'protocol.json',protocol_path.read_text())
    passes = primitive_passes(events,rows,p)
    event_records = []
    for e in events:
        if e['session'] not in days:
            continue
        qualifies = []
        for name,spec in p['profiles'].items():
            a = spec['start8'] <= e['minute'] < spec['end8'] and accepts(e,'ema8',spec['ema8'],passes)
            b = spec['start24'] <= e['minute'] < spec['end24'] and accepts(e,'ema24',spec['ema24'],passes)
            if (a and b) if spec['mode'] == 'both' else (a or b):
                qualifies.append(name)
        event_records.append(dict(session=e['session'],time=e['time'],bar=e['bar'],direction=e['d'],entry=e['entry'],
            sources='+'.join(e['sources']),qualifying_profiles='|'.join(qualifies),classification=e['outcome'].reason))
    atomic_text(run_dir/'eligible_events.csv',csv_text(event_records))
    if counts['added'] or counts['revised'] or counts['provenance_updated']:
        atomic_text(root/'history.csv',csv_text(history))
    if revisions:
        atomic_text(root/'revisions.csv',csv_text(read_csv(root/'revisions.csv')+revisions))
    atomic_text(root/'summary.csv',csv_text(summary))
    research_status = 'not requested; fixed rules evaluated without retuning'
    if args.research:
        from research_first_trade_daily import research
        research_status = research(rows,groups,eligible_history,events,run_dir/'research')
        research_report = run_dir/'research'/'report.txt'
        atomic_text(root/'latest_research_report.txt',research_report.read_text() if research_report.exists() else research_status+'\n')
    current_summary = [s for s in summary if s['protocol_sha256'] == protocol_sha and s['contract'] == rows[0]['contract']]
    warnings = [name+' differs from calibration source; results still use the frozen offline evaluator.' for name,fingerprint in p['calibration_indicator_sha256'].items() if sha(ROOT/name) != fingerprint]
    text = report_text(records,current_summary,p,source,counts,research_status)
    if warnings:
        text += '\nSOURCE NOTES\n'+'\n'.join(warnings)+'\n'
    atomic_text(run_dir/'report.txt',text)
    atomic_text(root/'latest_report.txt',text)
    manifest = dict(protocol_id=p['protocol_id'],protocol_sha256=protocol_sha,protocol=str(protocol_path),
        source=str(source),source_sha256=data_sha,contract=rows[0]['contract'],evaluated_sessions=days,
        created_utc=stamp,history_update=counts,research=research_status,warnings=warnings,
        evaluator_script_sha256=sha(Path(__file__)),session_audit=audit)
    atomic_text(run_dir/'manifest.json',json.dumps(manifest,indent=2)+'\n')
    atomic_text(root/'latest_status.txt','SUCCESS '+stamp+' | sessions '+', '.join(days)+'\n')
    print(text)
    print('Saved run:',run_dir)
    return run_dir


def parser():
    p = argparse.ArgumentParser(description=__doc__)
    inputs = p.add_mutually_exclusive_group(required=True)
    inputs.add_argument('--diagnostic',type=Path)
    inputs.add_argument('--latest',action='store_true')
    p.add_argument('--export-directory',type=Path,default=Path('/mnt/c/rangebar_diagnostics'))
    session = p.add_mutually_exclusive_group()
    session.add_argument('--session')
    session.add_argument('--today',action='store_true')
    session.add_argument('--all-sessions',action='store_true')
    p.add_argument('--protocol',type=Path,default=ROOT/'config/first_trade_daily_v1.json')
    p.add_argument('--output-root',type=Path,default=ROOT/'analysis_output/first_trade_daily')
    p.add_argument('--research',action='store_true',help='Separate research suggestions; never modifies frozen rules.')
    return p


if __name__ == '__main__':
    args = parser().parse_args()
    try:
        run(args)
    except (ValueError,KeyError,OSError) as error:
        atomic_text(args.output_root/'latest_status.txt','ERROR '+datetime.now(timezone.utc).isoformat()+' | '+str(error)+'\n')
        print('ERROR:',error,file=sys.stderr)
        sys.exit(2)
