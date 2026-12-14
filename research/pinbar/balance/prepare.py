"""Reconstruct the actual combined marker engine. Exact export parity is required on MESZ26."""
import csv, hashlib, subprocess, sys, tempfile
from pathlib import Path
from datetime import datetime, timedelta
import numpy as np
ROOT=Path(__file__).resolve().parents[3]
sys.path.insert(0,str(ROOT/'research/pinbar'))
from study import DATA, Bar, load, write, regular
HERE = Path(__file__).resolve().parent
D = ROOT/'analysis_output/mesz26_balance'
D.mkdir(parents=True,exist_ok=True)
seven=ROOT/'research/seven'
source=ROOT/'RangeBarEma8PinBarLabeler.cs'
feedback=DATA.parent/'ema8_pinbar_feedback/CombinedFeedback_MESZ26.csv'
native=DATA/'MESZ26_7tick_displacement_bars.csv'
files=[seven/'cache'/(s+'.npz') for s in ['MESU26-Tick-Ask','MESU26-Tick-Ask-2']]
def read(path):
    with path.open(encoding='utf-8-sig') as f:return list(csv.DictReader(f))
def get(panel):
    if panel=='Z':
        bars=load(native)
        days=sorted({x.time[:10] for x in bars if regular(x)})
        return bars,days
    days=sorted(datetime.strptime(r['day'],'%Y%m%d').date().isoformat() for r in read(seven/'results/coverage.csv')
                if r['source']=='ask' and r['split']=='discovery')
    bars=[]
    for z in files:
        fast=slow=None
        prev=0
        for row in np.load(z)['bars']:
            dt,sec,o,h,l,c,ask,seq,offset=map(int,row)
            fast=c if fast is None else fast+(c-fast)*2/9
            slow=c if slow is None else slow+(c-slow)*2/25
            if prev!=dt:
                prev=dt
                date=datetime.strptime(str(dt),'%Y%m%d')
                epoch=int((date-datetime(1970,1,1)).total_seconds())
            t=date+timedelta(seconds=sec)
            bars.append(Bar(len(bars),str(t)+'.000',(epoch+sec)*1000,o,h,l,c,fast,slow))
    return bars,days

HARNESS="""using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
class Offline {
 static void Main(string[] args) {
   CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
   foreach(string path in args){
    var engine=new CombinedEngine(new CombinedConfig(),1);
    var bars=new List<CombinedBarSnap>();
    using(var writer=new StreamWriter(path+".csv")){
     writer.WriteLine("i,SetupType,SubType,d,box30,box50,box100,run,reach");
     foreach(var row in File.ReadLines(path)){
      var x=row.Split(',');
      int i=bars.Count;
      var b = new CombinedBarSnap{BarIndex=i,Time=DateTime.Parse(x[0]),Open=double.Parse(x[1]),High=double.Parse(x[2]),Low=double.Parse(x[3]),Close=double.Parse(x[4]),Ema8=double.Parse(x[5]),Ema24=double.Parse(x[6])};
      b.RangeTicks=b.High-b.Low;
      b.SepTicks=Math.Abs(b.Ema8-b.Ema24);
      if(i>=3){
       b.Slope8=CombinedEngine.Angle(b.Ema8,bars[i-3].Ema8,3,1);
       b.Slope24=CombinedEngine.Angle(b.Ema24,bars[i-3].Ema24,3,1);
      }
      b.YellowEma8=CombinedEngine.IsYellowEma8(b.Ema8,b.Ema24,b.Slope8,1);
      bars.Add(b);
      bool resolved;
      var m=engine.Push(b,out resolved);
      if(m!=null)writer.WriteLine(String.Join(",",i,m.SetupType,m.SubType,m.Direction,m.Box30Ticks,m.Box50Ticks,m.Box100Ticks,m.Run24Bars,m.PinReach));
     }
    }
   }
 }
}
"""
def main():
    with tempfile.TemporaryDirectory() as root:
        tmp=Path(root)
        text=source.read_text()
        engine=text[text.index('    internal sealed class CombinedConfig'):].rstrip()[:-1]
        (tmp/'Program.cs').write_text(HARNESS+engine)
        version=subprocess.check_output(['dotnet','--version'],text=True).split('.')[0]
        (tmp/'app.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net'+version+'.0</TargetFramework><WarningLevel>0</WarningLevel></PropertyGroup></Project>')
        data={}
        for panel in 'ZU':
            bars,days=get(panel)
            data[panel]=(bars,days)
            with (tmp/panel).open('w') as f:
                for b in bars:print(b.time,b.o,b.h,b.l,b.c,b.fast,b.slow,sep=',',file=f)
        subprocess.run(['dotnet','run','--','Z','U'],cwd=root,check=True)
        for panel,(bars,days) in data.items():
            events=[x for x in read(tmp/(panel+'.csv')) if bars[int(x['i'])].time[:10] in days]
            print(panel,len(bars),len(days),len(events))
            if panel=='Z':
                exp=[r for r in read(feedback) if r['Source']=='Auto']
                assert len(events)==len(exp)==489
                for x,r in zip(events,exp):
                    b=bars[int(x['i'])]
                    assert b.idx==int(r['BarIndex']) and b.time==r['Time'] and b.c==4*float(r['Close'])
                    assert (x['SetupType'],x['SubType'],int(x['d']))==(r['SetupType'],r['SubType'],1 if r['Direction']=='Long' else -1)
                    x['id']=r['Id']
            else:
                for x in events:x['id']='U'+x['i']
            write(D/(panel+'_events.csv'),events)
    with (D/'inputs.sha256').open('w') as f:
        for path in [source,native,feedback,*files,seven/'results/coverage.csv']:
            print(hashlib.sha256(path.read_bytes()).hexdigest(),path,sep='  ',file=f)
if __name__=='__main__': main()
