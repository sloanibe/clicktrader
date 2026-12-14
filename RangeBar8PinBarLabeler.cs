using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // RangeBar 8 Pin Bar Labeler V2. Research only, seven-tick range bars in Pacific chart time.
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    [MouseEvents(true)]
    [UpdateOnEveryTick(true)]
    public class RangeBar8PinBarLabeler : IndicatorObject
    {
        [Input] public bool ShowPB0 { get; set; }
        [Input] public bool ShowPB1 { get; set; }
        [Input] public bool ShowPB2 { get; set; }
        [Input] public bool ShowNearMisses { get; set; }
        [Input] public bool ShowOverlaps { get; set; }
        [Input] public bool ShowDetails { get; set; }
        [Input] public bool FirstPinOnly { get; set; }
        [Input] public bool ShowRunOrder { get; set; }
        [Input] public bool ShowLegend { get; set; }
        [Input] public int DisplayStart { get; set; }
        [Input] public int DisplayEnd { get; set; }
        [Input] public string FeedbackDirectory { get; set; }

        private XAverage fast, slow;
        private IPlotObject signal;
        private readonly PinDrawer drawer = new PinDrawer();
        private int last;
        private bool registered, initialSync;
        private PinBarV2Engine engine;
        private PinBarV2Book book;
        private readonly Dictionary<int, PinBarV2Bar> byIndex = new Dictionary<int, PinBarV2Bar>();
        private readonly Dictionary<DateTime, List<PinBarV2Bar>> byTime =
            new Dictionary<DateTime, List<PinBarV2Bar>>();
        private readonly Dictionary<int, PinBarV2Mark> visible = new Dictionary<int, PinBarV2Mark>();

        public RangeBar8PinBarLabeler(object ctx) : base(ctx)
        {
            ShowPB0 = ShowPB1 = ShowPB2 = ShowNearMisses = ShowDetails = ShowLegend = true;
            ShowOverlaps = false;
            DisplayStart = 630;
            DisplayEnd = 1300;
            FeedbackDirectory = @"C:\rangebar_diagnostics\pinbar_review";
        }

        protected override void Create()
        {
            fast = new XAverage(this);
            slow = new XAverage(this);
            signal = AddPlot(new PlotAttributes("RangeBar 8 Pin Bar Labeler", EPlotShapes.Point,
                Color.Teal, Color.Empty, 1, 0, true));
        }

        protected override void StartCalc()
        {
            if (DisplayStart < 0 || DisplayStart >= DisplayEnd || DisplayStart % 100 >= 60 ||
                DisplayEnd > 2400 || DisplayEnd % 100 >= 60)
                throw new ArgumentException("Display hours must be same-day HHmm.");
            if (Bars.Info.PriceScale <= 0 || Bars.Info.MinMove <= 0)
                throw new ArgumentException("This chart needs a valid tick size.");
            engine = new PinBarV2Engine((double)Bars.Info.MinMove / Bars.Info.PriceScale);
            fast.Price = Bars.Close;
            slow.Price = Bars.Close;
            fast.Length = 8;
            slow.Length = 24;
            string name = Bars.Info.Name;
            if (String.IsNullOrWhiteSpace(name)) throw new ArgumentException("Chart symbol missing.");
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            book = new PinBarV2Book(Path.GetFullPath(Path.Combine(FeedbackDirectory,
                "PinBarFeedbackV2_" + name.Trim() + ".csv")));
            byTime.Clear();
            byIndex.Clear();
            visible.Clear();
            drawer.Publish(new PinDrawer.Mark[0], "");
            last = -1;
            initialSync = false;
            if (!registered)
            {
                ChartCustomDraw.Register(drawer);
                registered = true;
            }
            ChartCustomDraw.ReDraw();
        }

        protected override void CalcBar()
        {
            double ema8 = fast[0], ema24 = slow[0];
            if (Bars.Status != EBarState.Close)
            {
                if (!initialSync && last >= 0 && Bars.LastBarOnChart) Sync(null, null);
                return;
            }
            int index = Bars.FullSymbolData.Current - 1;
            if (index <= last) return;
            last = index;
            signal.Set(Double.NaN);
            PinBarV2Bar b = new PinBarV2Bar { Index=index, Time=Bars.Time[0], Open=Bars.Open[0],
                High=Bars.High[0], Low=Bars.Low[0], Close=Bars.Close[0], Fast=ema8, Slow=ema24 };
            if (engine.InSession(b) && engine.Valid(b))
            {
                byIndex.Add(index, b);
                List<PinBarV2Bar> same;
                if (!byTime.TryGetValue(b.Time, out same))
                    byTime.Add(b.Time, same = new List<PinBarV2Bar>());
                same.Add(b);
            }
            PinBarV2Mark m = engine.Push(b);
            if (m != null && IsVisible(m)) signal.Set(b.Tip);
            if (Bars.LastBarOnChart && (!initialSync || m != null)) Sync(null, null);
        }

        private bool IsVisible(PinBarV2Mark m)
        {
            int time = 100*m.Bar.Time.Hour + m.Bar.Time.Minute;
            if (time < DisplayStart || time >= DisplayEnd) return false;
            if (m.Manual) return true;
            if (FirstPinOnly && m.PinInRun != 1) return false;
            return (ShowOverlaps || m.BlockedBy == null) && (ShowNearMisses || m.Reach >= 0) &&
                (m.Body == 0 ? ShowPB0 : m.Body == 1 ? ShowPB1 : ShowPB2);
        }

        private void Sync(PinBarV2Mark edit, string label)
        {
            string message = "";
            try
            {
                book.Sync(engine.Signals, edit, label);
                initialSync = true;
                if (edit != null) message = "   " + edit.Id + " " + label;
            }
            catch (Exception e)
            {
                initialSync = true;
                message = "   CSV unavailable. Alt+R to retry";
                Output.WriteLine("PinBar V2 feedback error " + e.Message);
            }
            visible.Clear();
            foreach (PinBarV2Mark m in engine.Signals)
                if (IsVisible(m)) visible[m.Bar.Index] = m;
            foreach (PinBarV2Mark m in book.ManualMarks(byTime))
                if (IsVisible(m) && !visible.ContainsKey(m.Bar.Index)) visible[m.Bar.Index] = m;
            List<PinDrawer.Mark> marks = new List<PinDrawer.Mark>();
            foreach (PinBarV2Mark m in visible.Values)
            {
                string text = m.Id;
                if (ShowDetails && !m.Manual) text += " PB" + m.Body + (m.Reach < 0 ? "~" : "");
                if (ShowRunOrder && !m.Manual) text += " #" + m.PinInRun;
                if (m.BlockedBy != null) text += "*";
                Color color = m.Label == "GOOD" ? Color.SeaGreen : m.Label == "BAD" ? Color.Firebrick :
                    m.Label == "MISSED" ? Color.DarkCyan : m.Bar.Side > 0 ? Color.FromArgb(30,82,160) :
                    Color.FromArgb(120,66,148);
                marks.Add(new PinDrawer.Mark { Index=m.Bar.Index, Time=m.Bar.Time, Price=m.Bar.Tip,
                    Side=m.Bar.Side, Text=text, Tint=color });
            }
            marks.Sort(delegate(PinDrawer.Mark a, PinDrawer.Mark b) { return a.Index.CompareTo(b.Index); });
            string legend = ShowLegend ? "Pin V2   4t air / 55°   " + marks.Count + " shown   ~ near open   * overlap   Alt + G/B/M/X/R" : "";
            drawer.Publish(marks.ToArray(), legend + message);
            ChartCustomDraw.ReDraw();
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        private static bool Held(Keys keys, Keys key)
        {
            return (keys & Keys.KeyCode) == key || (GetAsyncKeyState((int)key) & 0x8000) != 0;
        }

        // Deliberately use different grading keys from the EMA8 review on the same chart.
        protected override void OnMouseEvent(MouseClickArgs arg)
        {
            if (arg.buttons != MouseButtons.Left || engine == null || !initialSync ||
                ((arg.keys & Keys.Alt) == 0 && !Held(arg.keys, Keys.Menu))) return;
            if (Held(arg.keys, Keys.R)) { Sync(null, null); return; }
            if (arg.data_number != ExecInfo.BaseDataNumber) return;
            bool good = Held(arg.keys, Keys.G), bad = Held(arg.keys, Keys.B);
            bool missed = Held(arg.keys, Keys.M), undo = Held(arg.keys, Keys.X);
            if ((good?1:0)+(bad?1:0)+(missed?1:0)+(undo?1:0) != 1) return;
            PinBarV2Bar b;
            if (!byIndex.TryGetValue(arg.bar_number, out b) || b.Time != arg.point.Time)
            {
                List<PinBarV2Bar> same;
                if (!byTime.TryGetValue(arg.point.Time, out same) || same.Count != 1) return;
                b = same[0];
            }
            PinBarV2Mark m;
            if (!visible.TryGetValue(b.Index, out m))
            {
                if (!missed || engine.Signals.Exists(delegate(PinBarV2Mark x) { return x.Bar.Index == b.Index; })) return;
                List<PinBarV2Bar> prior = new List<PinBarV2Bar>();
                PinBarV2Bar z;
                for (int k = b.Index-1; k >= b.Index-20 && byIndex.TryGetValue(k, out z) && z.Time.Date == b.Time.Date; k--)
                    prior.Add(z);
                prior.Reverse();
                m = engine.Measure(b, prior);
                if (m == null) return;
                m.Manual = true;
            }
            if (missed && !m.Manual) return;
            if (m.Manual && !missed && !undo) return;
            Sync(m, undo ? "UNGRADED" : good ? "GOOD" : bad ? "BAD" : "MISSED");
        }

        protected override void Destroy()
        {
            if (registered) ChartCustomDraw.Unregister(drawer);
            registered = false;
        }

        private sealed class PinDrawer : IChartCustomDrawer
        {
            public struct Mark
            {
                public int Index, Side;
                public DateTime Time;
                public double Price;
                public string Text;
                public Color Tint;
            }

            private Mark[] marks = new Mark[0];
            private string legend = "";
            private readonly object gate = new object();

            public void Publish(Mark[] snapshot, string caption)
            {
                lock (gate) { marks = snapshot; legend = caption; }
            }

            public void Draw(DrawContext context, EDrawPhases phase)
            {
                if (phase != EDrawPhases.Final || context.graphics == null) return;
                Mark[] list;
                string caption;
                lock (gate) { list = marks; caption = legend; }
                var env = context.Environment;
                var rect = context.DrawRect;
                var g = context.graphics;
                var state = g.Save();
                try
                {
                    g.SetClip(rect, System.Drawing.Drawing2D.CombineMode.Intersect);
                    using (var font = new Font("Arial", 9, FontStyle.Bold))
                    {
                        List<RectangleF> boxes = new List<RectangleF>();
                        foreach (Mark m in list)
                        {
                            if ((uint)m.Index >= env.Bars.Count) break;
                            float x = env.BarIndex2PointX((uint)m.Index);
                            if (Single.IsNaN(x) || Single.IsInfinity(x) || x < rect.Left - 60) continue;
                            if (x > rect.Right + 60) break;
                            float y = env.ChartPoint2Point(new ChartPoint(m.Time, m.Price)).Y;
                            if (Single.IsNaN(y) || Single.IsInfinity(y) || y < rect.Top || y > rect.Bottom) continue;
                            SizeF size = g.MeasureString(m.Text, font);
                            RectangleF box = new RectangleF(x-size.Width/2-3,
                                m.Side > 0 ? y+10 : y-size.Height-14, size.Width+6, size.Height+4);
                            for (int lane = 0; lane < 5; ++lane)
                            {
                                if (!boxes.Exists(delegate(RectangleF b) { return b.IntersectsWith(box); })) break;
                                box.Y += (box.Height+2)*m.Side;
                            }
                            boxes.Add(box);
                            using (SolidBrush brush = new SolidBrush(m.Tint))
                            using (Pen pen = new Pen(brush))
                            {
                                g.DrawLine(pen, x, y + 8*m.Side, x, m.Side > 0 ? box.Top : box.Bottom);
                                g.FillPolygon(brush, new PointF[] { new PointF(x, y + 2*m.Side),
                                    new PointF(x-5, y+10*m.Side), new PointF(x+5, y+10*m.Side) });
                                g.FillRectangle(brush, box);
                                g.DrawString(m.Text, font, Brushes.White, box.X+3, box.Y+2);
                            }
                        }
                        if (caption.Length != 0)
                        {
                            SizeF size = g.MeasureString(caption, font);
                            float y = rect.Bottom - size.Height - 8;
                            g.FillRectangle(Brushes.MidnightBlue, rect.Left+4, y, size.Width+10, size.Height+4);
                            g.DrawString(caption, font, Brushes.White, rect.Left+9, y+2);
                        }
                    }
                }
                finally { g.Restore(state); }
            }
        }
    }

    // All inputs are closed bars. The research measurements use ticks and three-bar angles.
    internal sealed class PinBarV2Bar
    {
        public int Index;
        public DateTime Time;
        public double Open, High, Low, Close, Fast, Slow;
        public int Side { get { return Close == High ? 1 : -1; } }
        public double Tip { get { return Side > 0 ? Low : High; } }
        public string Key
        {
            get
            {
                return String.Format(CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm:ss.fff},{1:F8},{2:F8},{3:F8},{4:F8}", Time, Open, High, Low, Close);
            }
        }
    }

    internal sealed class PinBarV2Mark
    {
        public PinBarV2Bar Bar;
        public PinBarV2Mark BlockedBy;
        public int Body, Tail, Reach, Breakout, Clear, BarsAligned, PinInRun;
        public double Slope8, Slope24, Gap, Separation, Expansion, Seconds, Impulse;
        public bool Manual;
        public string Id, Label = "UNGRADED";
        public string Status = "ReviewOnly";
        public int ExitIndex = -1;

        public string CsvPrefix()
        {
            return String.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5},{6},{7},{8:F5},{9:F5},{10:F5},{11:F5},{12:F5},{13:F5},{14:F3},{15},{16},{17},{18},{19}",
                Id, Bar.Key, Bar.Side > 0 ? "Long" : "Short", Body, Tail, Reach, Breakout, Clear,
                Slope8, Slope24, Gap, Gap - 7, Separation, Expansion, Seconds, Impulse,
                BarsAligned, PinInRun, BlockedBy == null ? "" : BlockedBy.Id, Manual ? "Manual" : "Auto");
        }
    }

    internal sealed class PinBarV2Engine
    {
        private readonly double tick;
        private readonly List<PinBarV2Bar> history = new List<PinBarV2Bar>(21);
        private int last = -1, cooldown;
        private int alignment, barsAligned, pinsInRun;
        private PinBarV2Mark active;
        private const int ExitCost = 2;
        private bool profitable;
        public readonly List<PinBarV2Mark> Signals = new List<PinBarV2Mark>();

        public PinBarV2Engine(double tickSize)
        {
            if (!(tickSize > 0) || Double.IsInfinity(tickSize)) throw new ArgumentException("Invalid tick size.");
            tick = tickSize;
        }

        private int Ticks(double distance) { return (int)Math.Round(distance / tick); }

        public bool InSession(PinBarV2Bar b)
        {
            int minutes = 60 * b.Time.Hour + b.Time.Minute;
            return minutes >= 390 && minutes < 780;
        }

        public bool Valid(PinBarV2Bar b)
        {
            return Math.Abs((b.High - b.Low) / tick - 7) < 0.00001 &&
                (b.Close == b.High || b.Close == b.Low) && b.Open >= b.Low && b.Open <= b.High;
        }

        private void Finish(string status, int index)
        {
            if (active == null) return;
            active.Status = status;
            active.ExitIndex = index;
            active = null;
        }

        private void Advance(PinBarV2Bar b)
        {
            if (active == null) return;
            int d = active.Bar.Side;
            double entry = active.Bar.Close;
            int best = Ticks(d * ((d > 0 ? b.High : b.Low) - entry));
            int worst = Ticks(d * ((d > 0 ? b.Low : b.High) - entry));
            profitable |= best > 0;
            // On a seven-tick bar it is impossible to hit both bracket levels.
            if (worst <= -14) Finish("Stop", b.Index);
            else if (best >= 7 + ExitCost) Finish("Target", b.Index);
            else if (profitable && Ticks(d * (b.Close - entry)) >= ExitCost && d * (b.Close - b.Open) < 0)
                Finish("Opposite", b.Index);
        }

        public PinBarV2Mark Measure(PinBarV2Bar b, IList<PinBarV2Bar> prior)
        {
            int n = prior.Count, d = b.Side;
            if (n < 4 || !Valid(b)) return null;
            PinBarV2Bar prev = prior[n-1], older = prior[n-3];
            PinBarV2Mark m = new PinBarV2Mark();
            m.Bar = b;
            m.Body = Ticks(Math.Abs(b.Close - b.Open));
            m.Tail = Ticks(Math.Abs(b.Open - b.Tip));
            m.Reach = Ticks(d * (prev.Open - b.Tip));
            m.Breakout = Ticks(d * (b.Close - (d > 0 ? prev.High : prev.Low)));
            m.Gap = d * (b.Close - b.Fast) / tick;
            m.Separation = d * (b.Fast - b.Slow) / tick;
            m.Expansion = m.Separation - d * (prev.Fast - prev.Slow) / tick;
            m.Slope8 = Math.Atan(d * (b.Fast - older.Fast) / (3 * tick)) * 180 / Math.PI;
            m.Slope24 = Math.Atan(d * (b.Slow - older.Slow) / (3 * tick)) * 180 / Math.PI;
            m.Seconds = (b.Time - prev.Time).TotalSeconds;
            m.Impulse = Ticks(d * (prev.Close - prior[n-4].Close));
            for (int k = n-1; k >= 0 && k >= n-20; --k)
            {
                PinBarV2Bar z = prior[k];
                if (d > 0 ? z.Low <= z.Fast : z.High >= z.Fast) break;
                m.Clear++;
            }
            return m;
        }

        public static bool Qualifies(PinBarV2Mark m)
        {
            // The seven-tick range leaves four ticks from the nearest wick to EMA8.
            return m != null && m.Tail >= 5 && m.Reach >= -2 && m.Breakout >= 1 &&
                m.Separation > 0 && m.Slope8 >= 60 && m.Slope24 >= 55 &&
                m.Gap >= 11 && m.Clear >= 2;
        }

        public PinBarV2Mark Push(PinBarV2Bar b)
        {
            if (b.Index <= last) return null;
            bool inSession = InSession(b);
            bool valid = inSession && Valid(b);
            if (!valid || last+1 != b.Index || (history.Count > 0 && history[0].Time.Date != b.Time.Date))
            {
                Finish("Unresolved", last);
                history.Clear();
                alignment = barsAligned = pinsInRun = 0;
            }
            last = b.Index;
            // Count all chart bars during the post-anomaly EMA warmup, including overnight.
            bool warming = cooldown > 0;
            if (warming) --cooldown;
            if (!valid)
            {
                if (inSession) cooldown = 120;
                return null;
            }
            // A run is a continuous stretch with the same EMA ordering, within one session.
            int side = b.Fast.CompareTo(b.Slow);
            if (side != alignment)
            {
                alignment = side;
                barsAligned = pinsInRun = 0;
            }
            barsAligned++;
            Advance(b);
            PinBarV2Mark m = !warming && Math.Abs(b.Open - b.Close) <= 2.00001*tick
                ? Measure(b, history) : null;
            if (history.Count == 20) history.RemoveAt(0);
            history.Add(b);
            if (!Qualifies(m)) return null;
            m.Id = "P" + (Signals.Count + 1).ToString(CultureInfo.InvariantCulture);
            m.BarsAligned = barsAligned;
            m.PinInRun = ++pinsInRun;
            m.BlockedBy = active;
            Signals.Add(m);
            if (active == null)
            {
                m.Status = "Open";
                active = m;
                profitable = false;
            }
            else m.Status = "Overlap";
            return m;
        }
    }

    // Preserve labels and notes across partial history loads, display filters and chat edits.
    // Only the last field (Notes) can contain quoted commas. Feedback is one record per line.
    internal sealed class PinBarV2Book
    {
        public const string Header = "Id,Time,Open,High,Low,Close,Direction,Body,Tail,Reach,Breakout,Clear," +
            "Slope8,Slope24,Gap,Air,Separation,Expansion,Seconds,Impulse,BarsAligned,PinInRun,BlockedBy,Source,Label,Notes";
        private const int SourceColumn = 23, LabelColumn = 24, Columns = 26;
        private readonly string path;
        private readonly Dictionary<string, string[]> records = new Dictionary<string, string[]>();
        private int maxPin, maxManual;

        public PinBarV2Book(string file) { path = file; }

        private void Read()
        {
            maxPin = maxManual = 0;
            records.Clear();
            if (!File.Exists(path)) return;
            HashSet<string> ids = new HashSet<string>();
            using (StreamReader reader = new StreamReader(path))
            {
                if (reader.ReadLine() != Header) throw new InvalidDataException("Unexpected pin bar feedback header.");
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (String.IsNullOrWhiteSpace(line)) continue;
                    string[] fields = line.Split(new char[] { ',' }, Columns);
                    int number;
                    DateTime time;
                    if (fields.Length != Columns || !DateTime.TryParseExact(fields[1],
                        "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out time) ||
                        fields[0].Length < 2 || !ids.Add(fields[0]) ||
                        !Int32.TryParse(fields[0].Substring(1), out number) || number <= 0 ||
                        (fields[0][0] != 'P' && fields[0][0] != 'M'))
                        throw new InvalidDataException("Invalid or duplicate pin bar feedback row.");
                    if (fields[0][0] == 'P') maxPin = Math.Max(maxPin, number);
                    else maxManual = Math.Max(maxManual, number);
                    records.Add(String.Join(",", fields, 1, 5), fields);
                }
            }
        }

        private void Write()
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (StreamWriter writer = new StreamWriter(temp))
                {
                    writer.WriteLine(Header);
                    foreach (string[] fields in records.Values) writer.WriteLine(String.Join(",", fields));
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public void Sync(List<PinBarV2Mark> signals, PinBarV2Mark edit, string label)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (FileStream guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                DateTime originalStamp = File.GetLastWriteTimeUtc(path);
                Read();
                bool dirty = false;
                foreach (PinBarV2Mark m in signals)
                {
                    string[] fields;
                    if (!records.TryGetValue(m.Bar.Key, out fields))
                    {
                        m.Id = "P" + (++maxPin).ToString(CultureInfo.InvariantCulture);
                        fields = (m.CsvPrefix() + ",UNGRADED,").Split(',');
                        records.Add(m.Bar.Key, fields);
                        dirty = true;
                    }
                    m.Id = fields[0];
                    m.Label = fields[LabelColumn];
                }
                if (edit != null)
                {
                    string[] fields;
                    if (!records.TryGetValue(edit.Bar.Key, out fields))
                    {
                        if (!edit.Manual || label != "MISSED") throw new InvalidOperationException("Unknown pin.");
                        edit.Id = "M" + (++maxManual).ToString(CultureInfo.InvariantCulture);
                        fields = (edit.CsvPrefix() + ",MISSED,").Split(',');
                        records.Add(edit.Bar.Key, fields);
                    }
                    if (edit.Manual && label == "UNGRADED") records.Remove(edit.Bar.Key);
                    else fields[LabelColumn] = label;
                    dirty = true;
                }
                if (!dirty) return;
                if (File.GetLastWriteTimeUtc(path) != originalStamp)
                    throw new IOException("Feedback changed. Reload and retry.");
                Write();
                if (edit != null) edit.Label = label;
            }
        }

        public IEnumerable<PinBarV2Mark> ManualMarks(Dictionary<DateTime, List<PinBarV2Bar>> bars)
        {
            foreach (KeyValuePair<string,string[]> pair in records)
            {
                string[] row = pair.Value;
                if (row[SourceColumn] != "Manual") continue;
                DateTime t = DateTime.ParseExact(row[1], "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                List<PinBarV2Bar> matches;
                if (!bars.TryGetValue(t, out matches)) continue;
                foreach (PinBarV2Bar b in matches)
                {
                    if (b.Key != pair.Key) continue;
                    yield return new PinBarV2Mark { Bar = b, Manual = true, Label = row[LabelColumn], Id = row[0] };
                    break;
                }
            }
        }
    }
}
