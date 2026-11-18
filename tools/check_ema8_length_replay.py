#!/usr/bin/env python3
"""Replay alternative EMA arrays through the actual compiled C# bounce gates."""
import argparse
import csv
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path

import optimize_ema8_bounce as engine
from check_ema8_pattern_relaxation import fixture_sources
from study_ema8_lengths import ema, slopes, fast_touch


def run(args):
    study = json.loads((args.study/'manifest.json').read_text())
    lock = json.loads((args.study/'selection_lock.json').read_text())
    data = Path(study['dataset'])
    assert hashlib.sha256(data.read_bytes()).hexdigest() == study['dataset_sha256']
    source = Path('RangeEMA8Bounce.cs')
    diagnostic = Path('RangeBarDiagnostic.cs')
    assert hashlib.sha256(source.read_bytes()).hexdigest() == study['indicator_sha256']
    rows = engine.read_data(data)
    groups, _ = engine.classify_sessions(rows)
    days = study['partitions']['all_clean']
    pairs = sorted({tuple(p) for values in lock.values() for name,p in values.items()
                    if not name.endswith('_selection')} | {(3,12),(18,60)})
    lengths = {n for p in pairs for n in p}
    values = {n:ema([r['c'] for r in rows],n) for n in lengths}
    recent = {n:slopes(values[n]) for n in lengths}
    ids = [i for day in days for i in groups[day]
           if groups[day][0]+9 <= i < groups[day][-1]
           and 390 <= rows[i]['time'].hour*60+rows[i]['time'].minute < 840
           and abs(rows[i]['range']-6) <= 1e-5]
    expected = {}
    csc = Path('/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
    def win(path):
        return subprocess.check_output(['wslpath','-w',str(path.resolve())],text=True).strip()
    with tempfile.TemporaryDirectory(prefix='ema-lengths-',dir='/mnt/c/Windows/Temp') as folder:
        folder = Path(folder)
        code,exe,inputs,outputs = [folder/name for name in ('Replay.cs','Replay.exe','Inputs.csv','Outputs.csv')]
        code.write_text(fixture_sources(source.read_text(),diagnostic.read_text()))
        with inputs.open('w',newline='') as f:
            w = csv.writer(f)
            for fast,slow in pairs:
                for i in ids:
                    r = rows[i]
                    d = 1 if values[fast][i] > values[slow][i] else -1
                    passed = (d*(values[fast][i]-values[slow][i])/.25 >= 4
                              and recent[fast][d][i] >= 39 and recent[slow][d][i] >= 39
                              and fast_touch(r,rows[i-2:i],values[fast][i],d))
                    # Include every signal, near-contact rejection examples,
                    # and a deterministic sample of all other eligible bars.
                    near = r['l']-.25 <= values[fast][i] <= r['h']+.25
                    if not (passed or i%31 == 0 or near and i%7 == 0):
                        continue
                    key = len(expected)
                    expected[key] = passed
                    w.writerow([key]+[values[n][i-j] for n in (fast,slow) for j in range(10)]
                               +[rows[i-j][field] for field in ('o','h','l','c') for j in range(10)])
        subprocess.run([str(csc),'/nologo','/warn:0','/out:'+win(exe),win(code)],check=True)
        subprocess.run([str(exe),win(inputs),win(outputs)],check=True)
        count = 0
        with outputs.open() as f:
            for row in csv.reader(f):
                key = int(row[0])
                actual = tuple(v == '1' for v in row[1:])
                assert actual == (expected[key],)*3,(key,actual,expected[key])
                count += 1
        assert count == len(expected)
    result = dict(dataset_sha256=study['dataset_sha256'],indicator_sha256=study['indicator_sha256'],
        diagnostic_sha256=hashlib.sha256(diagnostic.read_bytes()).hexdigest(),
        script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        pairs=pairs,replay_bars=count,compiled_comparisons=count*3,mismatches=0,
        classifiers=['Indicator BuildDiagnostic','Diagnostic snapshot','Diagnostic readable report'],
        note='Actual unchanged source methods compiled with test EMA arrays; no production code edited.')
    (args.study/'csharp_verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--study',type=Path,default=Path('analysis_output/ema8_lengths_2026_11_11'))
    run(p.parse_args())
