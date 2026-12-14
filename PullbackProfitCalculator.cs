using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;

namespace PowerLanguage.Indicator
{
    // Release lock v3.
    // Visual ruler only. No orders, hooks, simulated clicks or shared drawings.
    [SameAsSymbol(true), RecoverDrawings(false)]
    public class PullbackProfitCalculator : IndicatorObject
    {
        [Input] public bool ShadeZones { get; set; }
        [Input] public int SnapPixels { get; set; }
        private volatile Ruler ruler;
        private Timer timer;
        private int polling;
        public PullbackProfitCalculator(object ctx) : base(ctx)
        {
            ShadeZones = true;
            SnapPixels = 5;
        }
        protected override void Create() { }
        protected override void CalcBar() { }
        protected override void StartCalc()
        {
            double tick = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (!(tick > 0) || Double.IsInfinity(tick)) return;
            var r = ruler;
            if (r != null && r.Matches(Environment.ChartWindowHWND, tick, Math.Max(0, SnapPixels), ShadeZones))
            {
                ChartCustomDraw.ReDraw();
                return;
            }
            StopRuler();
            r = new Ruler(Environment.ChartWindowHWND, tick, Math.Max(0, SnapPixels), ShadeZones);
            ChartCustomDraw.Register(r);
            ruler = r;
            timer = new Timer(Poll, r, 0, 16);
        }
        private void Poll(object state)
        {
            if (Interlocked.Exchange(ref polling, 1) != 0) return;
            try
            {
                var r = (Ruler)state;
                if (r != ruler) return;
                bool changed = r.Sample();
                if (r.NeedsPaint(changed, System.Environment.TickCount) && r == ruler)
                    ChartCustomDraw.ReDraw();
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { } // Chart closing or rebuilding.
            finally { Interlocked.Exchange(ref polling, 0); }
        }
        private void StopRuler()
        {
            var old = ruler;
            ruler = null;
            if (timer != null) { timer.Dispose(); timer = null; }
            if (old != null) ChartCustomDraw.Unregister(old);
        }
        // Keep the chart-owned overlay across calculation pauses and restarts.
        protected override void StopCalc() { }
        protected override void Destroy() { StopRuler(); }

        internal sealed class Ruler : IChartCustomDrawer
        {
            [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
            [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
            [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window, ref Point p);
            [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
            [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr child);
            [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flag);
            static bool Held(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }
            readonly object gate = new object();
            readonly IntPtr window;
            readonly double tick;
            readonly int snap;
            readonly bool shade;
            bool previous, dragging, pending, clear, newOrigin;
            Point origin, cursor;
            RectangleF bounds;
            // Prices are frozen in instrument ticks on release. Only Draw accesses chart data.
            long target, entry;
            uint anchor;
            DateTime time;
            bool visible;
            internal Ruler(IntPtr hwnd, double size, int tolerance, bool fill)
            {
                window = hwnd; tick = size; snap = tolerance; shade = fill;
                previous = Held(1);
            }
            internal bool Matches(IntPtr hwnd, double size, int tolerance, bool fill)
            {
                return window == hwnd && tick == size && snap == tolerance && shade == fill;
            }
            // MultiCharts can restore a cached frame when motion ends. Keep requesting
            // paints while a measurement exists, without sampling a new entry price.
            private int lastPaint;
            internal bool NeedsPaint(bool changed, int now)
            {
                lock (gate)
                {
                    if (!changed)
                    {
                        if (clear || (!visible && !pending)) return false;
                        if (unchecked((uint)(now - lastPaint)) < (dragging ? 64u : 200u)) return false;
                    }
                    lastPaint = now;
                    return true;
                }
            }
            internal bool Finish()
            {
                lock (gate)
                {
                    if (!dragging) return false;
                    dragging = false;
                    // A mouse-up poll can include cursor motion after release.
                    // Commit what was painted. Only use queued points for a
                    // short gesture that has not produced a preview yet.
                    if (!newOrigin && visible) pending = false;
                    return true;
                }
            }
            internal static long Stop(long target, long entry) { return entry + (entry - target); }
            internal long Ticks(double price) { return (long)Math.Round(price / tick, MidpointRounding.AwayFromZero); }
            internal bool Sample()
            {
                bool down = Held(1), press = down && !previous;
                previous = down;
                if (!dragging && !Held(18)) return false;
                bool focus = window != IntPtr.Zero && GetAncestor(window, 2) == GetForegroundWindow();
                Point p;
                if (!focus || !GetCursorPos(out p))
                    return Finish();
                if (!dragging)
                {
                    IntPtr hit = WindowFromPoint(p);
                    if (hit != window && !IsChild(window, hit)) return false;
                    if (Held(46))
                    {
                        lock (gate) { if (clear) return false; clear = true; pending = false; }
                        return true;
                    }
                    if (!press || Held(16) || Held(17)) return false;
                    for (int key = 65; key <= 90; key++) if (Held(key)) return false;
                }
                if (!ScreenToClient(window, ref p)) return Finish();
                return Move(p, down, Held(46));
            }
            internal bool Move(Point p, bool down, bool cancel)
            {
                lock (gate)
                {
                    if (cancel) { dragging = false; clear = true; pending = false; return true; }
                    if (!dragging)
                    {
                        if (!down || !bounds.Contains(p.X,p.Y)) return false;
                        newOrigin = true; dragging = true; clear = false; origin = cursor = p;
                    }
                    else
                    {
                        if (!down && (cursor == p || (!newOrigin && visible))) return Finish();
                        if (cursor == p) return false;
                        cursor = p;
                        dragging = down;
                    }
                    pending = true;
                    return true;
                }
            }
            long Price(IDrawDataEnviroment env, Point p, bool start)
            {
                var cp = env.Point2ChartPoint(p);
                uint index = env.PointX2BarIndex(p.X);
                if (start) { time = cp.Time; anchor = index; }
                if (index < env.Bars.Count)
                {
                    Bar bar = env.Bars[index];
                    if (start) time = bar.Time;
                    double level = bar.Close;
                    if (start) level = Math.Abs(cp.Price - bar.High) < Math.Abs(cp.Price - bar.Low) ? bar.High : bar.Low;
                    if (snap > 0 && Math.Abs(env.ChartPoint2Point(new ChartPoint(bar.Time, level)).Y - p.Y) <= snap)
                        return Ticks(level);
                }
                return Ticks(cp.Price);
            }
            public void Draw(DrawContext context, EDrawPhases phase)
            {
                if (phase != EDrawPhases.Final || context.graphics == null) return;
                var env = context.Environment;
                RectangleF rect = context.DrawRect;
                bool locked;
                lock (gate)
                {
                    bounds = rect;
                    locked = !dragging;
                    if (clear) { visible = false; return; }
                    if (pending)
                    {
                        if (newOrigin)
                        {
                            target = Price(env, origin, true);
                            newOrigin = false;
                        }
                        entry = cursor == origin ? target : Price(env, cursor, false);
                        visible = entry != target;
                        pending = false;
                    }
                }
                if (!visible || anchor >= env.Bars.Count || rect.Width < 40) return;
                float x = Math.Max(rect.Left, env.BarIndex2PointX(anchor));
                if (x >= rect.Right) return;
                float top = env.ChartPoint2Point(new ChartPoint(time, target*tick)).Y;
                float mid = env.ChartPoint2Point(new ChartPoint(time, entry*tick)).Y;
                long stop = Stop(target,entry);
                float bottom = env.ChartPoint2Point(new ChartPoint(time, stop*tick)).Y;
                Graphics g = context.graphics;
                var state = g.Save();
                try
                {
                    g.SetClip(rect, CombineMode.Intersect);
                    Color green = Color.FromArgb(0,117,72), red = Color.FromArgb(183,35,53);
                    if (shade)
                    {
                        using (var gain = new SolidBrush(Color.FromArgb(29,green)))
                        using (var loss = new SolidBrush(Color.FromArgb(29,red)))
                        {
                            g.FillRectangle(gain,x,Math.Min(top,mid),rect.Right-x,Math.Abs(mid-top));
                            g.FillRectangle(loss,x,Math.Min(mid,bottom),rect.Right-x,Math.Abs(mid-bottom));
                        }
                    }
                    using (var f = new Font("Segoe UI",9,FontStyle.Bold))
                    {
                        string ticks = Math.Abs(entry-target) + "t";
                        Line(g,f,rect,x,top,green,"Target +" + ticks,target,0);
                        Line(g,f,rect,x,mid,Color.MidnightBlue,(locked ? "Locked " : "") + (target>entry?"Long":"Short"),entry,1);
                        Line(g,f,rect,x,bottom,red,"Stop -" + ticks,stop,2);
                    }
                }
                finally { g.Restore(state); }
            }
            void Line(Graphics g, Font font, RectangleF rect, float x, float y, Color color, string title, long value, int column)
            {
                string text = title + "  " + (tick*value).ToString("0.########");
                var size = g.MeasureString(text,font);
                float w = size.Width+10, h = size.Height+4;
                float left = Math.Max(rect.Left,rect.Right-w-4-column*Math.Min(175,(rect.Width-w)/2));
                float labelY = Math.Max(rect.Top,Math.Min(rect.Bottom-h,y-h/2));
                using (var pen = new Pen(color,2))
                using (var brush = new SolidBrush(color))
                {
                    g.DrawLine(pen,x,y,rect.Right,y);
                    g.FillRectangle(brush,left,labelY,w,h);
                    g.DrawString(text,font,Brushes.White,left+5,labelY+2);
                }
            }
        }
    }
}
