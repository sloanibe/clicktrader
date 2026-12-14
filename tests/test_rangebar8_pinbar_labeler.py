"""Run the exact platform-independent detector, replay and feedback store used on the chart."""
import csv
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).parents[1]
BARS = Path('/mnt/c/rangebar_diagnostics/ema8_feedback/MESZ26_7tick_displacement_bars.csv')
REFERENCE = ROOT / 'analysis_output/mesz26_pinbar_v2/reference.csv'

HARNESS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

class Tests {
    static void Check(bool ok, string test) {
        if (!ok) throw new Exception(test);
    }
    static PinBarV2Bar Bar(int index, int d, double o, double h, double l, double c) {
        return new PinBarV2Bar { Index=index, Time=new DateTime(2026,11,12,7,0,0).AddSeconds(index),
            Open=d*o, High=d>0?h:-l, Low=d>0?l:-h, Close=d*c,
            Fast=d*(79+index*3), Slow=d*(76+index*2) };
    }
    static void Boundaries(int d) {
        var e = new PinBarV2Engine(1);
        for (int k=0;k<4;k++) e.Push(Bar(k,d,93,99,92,99));
        var b=Bar(4,d,100,102,95,102);
        var m=e.Push(b);
        Check(m!=null && m.Body==2 && m.Tail==5 && m.Gap==11 && m.Reach==-2,"inclusive bounds");
        Check(e.Push(b)==null && e.Signals.Count==1,"duplicate");
        m.Reach=-3; Check(!PinBarV2Engine.Qualifies(m),"reach");
        m.Reach=0; m.Clear=1; Check(!PinBarV2Engine.Qualifies(m),"clear");
        e.Push(Bar(5,d,103,110,103,110));
        Check(m.Status=="Open","eight ticks gross is short of net goal");
        e.Push(Bar(6,d,111,111,104,104));
        Check(m.Status=="Target","target");
        var data = new List<PinBarV2Bar>();
        for(int k=0;k<4;k++) data.Add(Bar(k,d,93,99,92,99));
        var pin=e.Measure(Bar(4,d,102,102,95,102),data);
        Check(pin.Body==0 && pin.Tail==7 && PinBarV2Engine.Qualifies(pin),"PB0");
        pin.Slope8=59.99; Check(!PinBarV2Engine.Qualifies(pin),"fast slope");
        pin.Slope8=60; pin.Slope24=54.99; Check(!PinBarV2Engine.Qualifies(pin),"slow slope");
        pin.Slope24=55; Check(PinBarV2Engine.Qualifies(pin),"inclusive slopes");
        pin.Gap=10.999; Check(!PinBarV2Engine.Qualifies(pin),"too little wick air");
        pin.Gap=11; pin.Breakout=0; Check(!PinBarV2Engine.Qualifies(pin),"breakout");
        var flip=new PinBarV2Engine(1);
        foreach (var prior in data) flip.Push(prior);
        var trade=flip.Push(b);
        flip.Push(Bar(5,d,105,110,103,103));
        Check(trade.Status=="Open","one gross tick would lose after costs");
        flip.Push(Bar(6,d,104,110,103,110));
        flip.Push(Bar(7,d,109,110,103,103));
        Check(trade.Status=="Open","one gross tick still insufficient");
        flip.Push(Bar(8,d,101,103,96,96));
        flip.Push(Bar(9,d,95,95,88,88));
        Check(trade.Status=="Stop","stop at fourteen");
        b.Time=new DateTime(2026,11,12,13,0,0);
        Check(!e.InSession(b),"end");
        b.Time=b.Time.Date.AddHours(6.5);
        Check(e.InSession(b),"start");
    }
    static void BookTest() {
        var a=new PinBarV2Mark { Bar=Bar(1,1,101,102,95,102) };
        var b=new PinBarV2Mark { Bar=Bar(2,-1,101,102,95,102), BlockedBy=a };
        var pair=new List<PinBarV2Mark>{a,b};
        var path=Path.GetFullPath("feedback.csv");
        var book=new PinBarV2Book(path);
        book.Sync(pair,a,"GOOD");
        Check(b.Id=="P2" && a.Label=="GOOD","grade");
        var text=File.ReadAllLines(path);
        text[1]+="\"comma, test\"";
        File.WriteAllLines(path,text);
        b.Id="P1";
        book.Sync(new List<PinBarV2Mark>{b},b,"BAD");
        Check(b.Id=="P2" && File.ReadAllLines(path)[1]==text[1],"partial load preserves IDs and notes");
        var manual = new PinBarV2Mark { Bar=Bar(3,1,100,101,94,101), Manual=true };
        book.Sync(pair,manual,"MISSED");
        Check(manual.Id=="M1" && File.ReadAllLines(path).Length==4,"miss");
        book.Sync(pair,manual,"UNGRADED");
        Check(File.ReadAllLines(path).Length==3,"undo");
        File.AppendAllText(path,"broken row\n");
        var original=File.ReadAllText(path);
        try { book.Sync(pair,a,"BAD"); throw new Exception("expected rejection"); }
        catch (InvalidDataException) {}
        Check(original==File.ReadAllText(path),"malformed file");
    }
    static void Main(string[] args) {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Boundaries(-1); Boundaries(1); BookTest();
        if (args.Length==0) return;
        var e=new PinBarV2Engine(.25);
        foreach (var line in File.ReadLines(args[0]).Skip(1)) {
            var v=line.Split(',');
            var b=new PinBarV2Bar {Index=int.Parse(v[0]),Time=DateTime.Parse(v[1]),
                Open=double.Parse(v[2]),High=double.Parse(v[3]),Low=double.Parse(v[4]),
                Close=double.Parse(v[5]),Fast=double.Parse(v[6]),Slow=double.Parse(v[7])};
            e.Push(b);
        }
        var book=new PinBarV2Book(Path.GetFullPath("pins.csv"));
        book.Sync(e.Signals,null,null);
        File.WriteAllLines("status.txt",e.Signals.Select(m=>m.Bar.Index+","+m.Status+","+m.ExitIndex));
    }
}
"""


class PinBarTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.work = Path(cls.temp.name)
        src = (ROOT / 'RangeBar8PinBarLabeler.cs').read_text()
        engine = src[src.index('    internal sealed class PinBarV2Bar'):].rstrip()[:-1]
        major = subprocess.check_output(['dotnet', '--version'], text=True).split('.')[0]
        (cls.work/'Pins.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net{major}.0</TargetFramework>
</PropertyGroup></Project>""")
        (cls.work/'Program.cs').write_text(HARNESS + engine)
        cmd = ['dotnet','run']
        if BARS.exists():
            cmd += ['--', str(BARS)]
        subprocess.run(cmd, cwd=cls.work, check=True)

    def test_boundaries_and_feedback(self):
        # The C# harness throws on failure, even with no historical export.
        self.assertTrue((self.work/'feedback.csv').exists())

    @unittest.skipUnless(BARS.exists() and REFERENCE.exists(), 'Requires local MESZ26 export')
    def test_full_contract(self):
        with REFERENCE.open() as f:
            expected=list(csv.DictReader(f))
        with (self.work/'pins.csv').open() as f:
            signals=list(csv.DictReader(f))
        status=(self.work/'status.txt').read_text().splitlines()
        self.assertEqual(len(expected),452)
        self.assertEqual(sum(not m['BlockedBy'] for m in signals),414)
        self.assertEqual(len(signals),len(expected))
        self.assertEqual(len(status),len(expected))
        until=-1
        blocker=''
        for x,m,s in zip(expected,signals,status):
            index,outcome,end=s.split(',')
            self.assertEqual((index,m['Id'],m['Time'],m['Direction']),
                             (x['index'],'P'+x['pin'],x['time'],x['side']))
            for col,field in [('Close','price'),('Body','body'),('Tail','tail'),('Reach','reach'),
                              ('Breakout','extreme'),('Clear','clear'),('Slope8','fast'),('Slope24','slow'),
                              ('Gap','gap'),('Air','air'),('Separation','sep'),('Expansion','expansion'),
                              ('Seconds','seconds'),('Impulse','impulse')]:
                self.assertAlmostEqual(float(m[col]),float(x[field]),delta=.000011,msg=m['Id']+col)
            self.assertEqual(m['Label'],'UNGRADED')
            self.assertEqual(m['BlockedBy'],blocker if int(index)<until else '')
            self.assertEqual(m['BlockedBy'], x['blocked_by'])
            if x['accepted']=='True':
                self.assertEqual((m['BarsAligned'],m['PinInRun']),(x['age'],x['order']))
                self.assertEqual((outcome,end),(x['status'],x['end']),m['Id'])
                blocker=m['Id']
                until=int(end)
            else:
                self.assertEqual(outcome,'Overlap')
        if os.environ.get('PIN_V2_SEED'):
            with Path(os.environ['PIN_V2_SEED']).open('xb') as target:
                target.write((self.work/'pins.csv').read_bytes())


if __name__=='__main__':
    unittest.main()
