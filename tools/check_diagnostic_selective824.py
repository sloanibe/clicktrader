#!/usr/bin/env python3
"""Execute the full diagnostic with SDK stubs, replay parity, compile the standalone study."""
import argparse
import csv
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path
import optimize_ema8_bounce as engine
from check_ema8_pattern_relaxation import block

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dataset', type=Path, required=True)
    args = parser.parse_args()
    diagnostic = ROOT/'RangeBarDiagnostic.cs'
    indicator = ROOT/'RangeBarEMA824SelectiveBounce.cs'
    text = diagnostic.read_text()
    original = block(indicator.read_text(), '    internal static class RangeBarEMA824SelectiveBounceRules')
    embedded = block(text, 'private static class Selective824Rules')
    normalize = lambda s: ''.join(s.replace('internal static class RangeBarEMA824SelectiveBounceRules', 'private static class Selective824Rules').split())
    assert normalize(original) == normalize(embedded), 'Embedded rules drifted from indicator'
    rsi_original=block(indicator.read_text(), '    internal sealed class Selective824WilderRsi')
    rsi_embedded=block(text, 'private sealed class Selective824WilderRsi')
    assert ''.join(rsi_original.replace('internal sealed','private sealed').split()) == ''.join(rsi_embedded.split()), 'Embedded RSI drifted'
    stubs = (ROOT/'tests/EMA824SelectiveBounceTests.cs').read_text().split('// REFERENCE_ENGINES')[0]
    stubs = stubs.replace('public class InputAttribute', '''public class MouseEventsAttribute : Attribute {public MouseEventsAttribute(bool x){}}
    public class MouseClickArgs {public System.Windows.Forms.MouseButtons buttons;public System.Windows.Forms.Keys keys;public ChartPoint point;}
    public static class Output {public static void WriteLine(string s){Console.WriteLine(s);}}
    public class InputAttribute''')
    stubs = stubs.replace('public int Bar; public double Price;', 'public int Bar; public double Price; public DateTime Time; public ChartPoint(DateTime t,double p){Time=t;Price=p;}')
    stubs = stubs.replace('public int MinMove=1,PriceScale=4;', 'public int MinMove=1,PriceScale=4;public string Name;')
    stubs = stubs.replace('Close,Fast,Slow;', 'Close,Fast,Slow,Trend;')
    stubs = stubs.replace('protected virtual void Create()', 'protected virtual void OnMouseEvent(MouseClickArgs a){} protected virtual void Create()')
    stubs = stubs.replace('owner.TestContext.Bars.Slow)[i]', 'Length==24?owner.TestContext.Bars.Slow:owner.TestContext.Bars.Trend)[i]')
    harness = (ROOT/'tests/DiagnosticSelective824Tests.cs').read_text().replace('// SDK_STUBS',stubs)
    rows = engine.read_data(args.dataset)
    compiler = '/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    def win(path):return subprocess.check_output(['wslpath','-w',str(path.resolve())],text=True).strip()
    out = ROOT/'analysis_output/diagnostic_selective824_updated_2026_11_12'
    out.mkdir(exist_ok=True,parents=True)
    with tempfile.TemporaryDirectory(prefix='diagnostic824-', dir='/mnt/c/Windows/Temp') as folder:
        folder = Path(folder)
        code,exe,inputs,outputs = [folder/name for name in ('Tests.cs','Tests.exe','Inputs.csv','Outputs.csv')]
        code.write_text(harness)
        with inputs.open('w',newline='') as f:
            writer = csv.writer(f)
            for i in range(len(rows)):
                writer.writerow([rows[i]['bar'],rows[i]['stamp']]+[rows[max(0,i-j)][key] for key in ('e8','e24','o','l','h','c') for j in range(10)])
        subprocess.run([compiler,'/nologo','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/out:'+win(exe),win(code),win(diagnostic),win(indicator)],check=True)
        subprocess.run([str(exe),win(inputs),win(folder),win(outputs)],check=True)
        actual = list(csv.reader(outputs.open()))
        assert len(actual) == len(rows)
        platform = Path('/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition')
        refs = ['/r:'+win(platform/name) for name in ('PLTypes.dll','PLStudiesProxy.dll','PLCommon.dll','PLBuiltInFunctions.dll')]
        # Compile independently to ensure importing the diagnostic alone is enough.
        subprocess.run([compiler,'/nologo','/target:library','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
                        '/out:'+win(folder/'RangeBarDiagnostic.dll')]+refs+[win(diagnostic)],check=True)
    result = dict(dataset=str(args.dataset),dataset_sha256=hashlib.sha256(args.dataset.read_bytes()).hexdigest(),
                  diagnostic_sha256=hashlib.sha256(diagnostic.read_bytes()).hexdigest(),
                  indicator_sha256=hashlib.sha256(indicator.read_bytes()).hexdigest(),
                  replayed_bars=len(actual),mismatches=0,signal_bars=sum(int(r[1])!=0 for r in actual),
                  standalone_sdk_compile=True,identical_embedded_rules=True)
    engine.write_csv(out/'signals.csv',[dict(bar=int(r[0]),signal=int(r[1])) for r in actual if int(r[1])])
    (out/'verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__ == '__main__':
    main()
