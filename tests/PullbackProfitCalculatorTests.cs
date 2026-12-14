using System;
using System.Drawing;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Runtime.Serialization;
using PowerLanguage;
using Ruler = PowerLanguage.Indicator.PullbackProfitCalculator.Ruler;

class CalculatorTests
{
    // A synthetic chart with one quarter-point tick per four pixels.
    static double close=97.5;
    static float shift;
    static uint count=10;
    class Data : RealProxy
    {
        public Data(Type t):base(t) {}
        public override IMessage Invoke(IMessage call)
        {
            IMethodCallMessage m=(IMethodCallMessage)call;
            object result;
            switch(m.MethodName)
            {
                case "get_Bars": result=new Data(typeof(IDrawSymbolBars)).GetTransparentProxy();break;
                case "get_Count": result=count;break;
                case "get_Item": result=new Bar {Time=DateTime.Today,High=100,Low=95,Close=close};break;
                case "PointX2BarIndex": result=2u;break;
                case "BarIndex2PointX": result=32;break;
                case "Point2ChartPoint": result=new ChartPoint(DateTime.Today,105-((PointF)m.Args[0]).Y/16);break;
                case "ChartPoint2Point": result=new PointF(32,shift+(float)(105-((ChartPoint)m.Args[0]).Price)*16);break;
                default: throw new Exception(m.MethodName);
            }
            return new ReturnMessage(result,null,0,m.LogicalCallContext,m);
        }
    }
    static void Check(bool ok) { if(!ok) throw new Exception("Ruler assertion failed"); }
    static void Main()
    {
        using(var img=new Bitmap(900,300))
        using(var g=Graphics.FromImage(img))
        {
            var ctx=(DrawContext)FormatterServices.GetUninitializedObject(typeof(DrawContext));
            typeof(DrawContext).GetField("graphics").SetValue(ctx,g);
            typeof(DrawContext).GetField("DrawRect").SetValue(ctx,new RectangleF(0,0,900,300));
            typeof(DrawContext).GetField("Environment").SetValue(ctx,new Data(typeof(IDrawDataEnviroment)).GetTransparentProxy());
            var r=new Ruler(IntPtr.Zero,.25,5,true);
            Action draw=delegate { g.Clear(Color.White);r.Draw(ctx,EDrawPhases.Final); };
            Action<int,int,int> check=delegate(int t,int e,int s) {
                draw();
                Check(img.GetPixel(100,t).G==117 && img.GetPixel(100,e).B==112 && img.GetPixel(100,s).R==183);
            };
            draw();
            Check(!r.NeedsPaint(false,500));
            Check(!r.Move(new Point(-10,80),true,false));
            r.Move(new Point(32,83),true,false);
            r.Move(new Point(50,100),true,false); check(80,100,120);
            r.Move(new Point(80,123),true,false); check(80,120,160);
            Check(r.NeedsPaint(true,1000));
            Check(!r.Move(new Point(80,123),true,false));
            Check(!r.NeedsPaint(false,1016));
            Check(r.NeedsPaint(false,1064)); check(80,120,160);
            // The bar moves while the pointer is still. Release must freeze the
            // displayed value, even though the new close would also snap.
            close=97.25;
            check(80,120,160);
            Check(r.Move(new Point(80,123),false,false));
            Check(r.NeedsPaint(true,1100)); check(80,120,160);
            Check(!r.NeedsPaint(false,1116));
            for (int t=1300;t<=5300;t+=200)
            {
                close=t%400==100 ? 97.25 : 97.75;
                count++;
                shift=count%2==0 ? 8 : -4;
                g.Clear(Color.White);
                Check(r.NeedsPaint(false,t)); check(80+(int)shift,120+(int)shift,160+(int)shift);
            }
            close=97.5; shift=0;
            r.Move(new Point(32,83),true,false);
            r.Move(new Point(50,100),true,false);
            Check(r.Finish()); check(80,100,120);
            Check(r.NeedsPaint(false,5600)); check(80,100,120);
            // The first poll after button-up can see a warped cursor back at the wick.
            Check(r.Move(new Point(32,83),true,false));
            Check(r.Move(new Point(80,123),true,false)); check(80,120,160);
            Check(r.Move(new Point(32,83),false,false)); check(80,120,160);
            Check(!r.Move(new Point(80,100),false,false)); check(80,120,160);
            // A second drag may have a pending, unpainted move at release.
            Check(r.Move(new Point(32,83),true,false));
            Check(r.Move(new Point(50,100),true,false)); check(80,100,120);
            Check(r.Move(new Point(80,123),true,false));
            Check(r.Move(new Point(80,123),false,false)); check(80,100,120);
            r.Move(new Point(32,159),true,false);
            r.Move(new Point(90,120),false,false);check(160,120,80);
            r.Move(Point.Empty,false,true);draw();Check(img.GetPixel(100,120).R==255);
            Check(r.NeedsPaint(true,5700));
            Check(!r.NeedsPaint(false,6100));
            Console.WriteLine("PASS bounds, wick/close snapping, live 5 and 10 ticks, live close, new bars, scale changes, persistence, release warp, pending move, short, clear");
        }
    }
}
