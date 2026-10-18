using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // Manual annotations for Renko or range bars of any size; no fixed bar size.
    // This indicator never submits orders.
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    [MouseEvents(true)]
    [UpdateOnEveryTick(true)]
    public class RenkoManualTrading : IndicatorObject
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        private sealed class BarValue
        {
            public int Number;
            public DateTime Time;
            public double Open, High, Low, Close, FastEma, SlowEma;
        }

        private sealed class Trade
        {
            public int EntryBar, LastProcessed, ExitBar, Direction;
            public double EntryPrice, StopPrice, ExitPrice;
            public DateTime ExitTime;
            public bool Closed;
            public double TargetPrice;
        }

        private readonly Dictionary<int, BarValue> m_Bars = new Dictionary<int, BarValue>();
        private readonly List<Trade> m_Trades = new List<Trade>();
        [Input] public bool RequireTailSetup { get; set; }
        [Input] public int Contracts { get; set; }
        [Input] public int DayStartHour { get; set; }
        [Input] public int DayStartMinute { get; set; }
        [Input] public int OneBarProfitTicks { get; set; }
        private XAverage m_FastEMA, m_SlowEMA;
        private ChartPoint m_ClickPoint;
        private TradeDrawer m_Drawer;
        private bool m_Registered;
        private ITextObject m_Status;
        private int m_LastCompleted = -1;
        private double m_TickSize;
        private double m_BigPointValue;

        public RenkoManualTrading(object ctx) : base(ctx) { Contracts = 1; }

        protected override void Create()
        {
            m_Drawer = new TradeDrawer();
            m_FastEMA = new XAverage(this);
            m_SlowEMA = new XAverage(this);
        }

        protected override void StartCalc()
        {
            if (!m_Registered) {
                ChartCustomDraw.Register(m_Drawer);
                m_Registered = true;
            }
            ClearDrawings();
            m_Trades.Clear();
            m_Bars.Clear();
            m_LastCompleted = -1;
            m_FastEMA.Length = 8;
            m_FastEMA.Price = Bars.Close;
            m_SlowEMA.Length = 24;
            m_SlowEMA.Price = Bars.Close;
            m_BigPointValue = Bars.Info.BigPointValue;
            m_TickSize = Bars.Info.PriceScale == 0 ? 0 :
                (double)Bars.Info.MinMove / Bars.Info.PriceScale;
        }

        protected override void CalcBar()
        {
            int number = Bars.FullSymbolData.Current - 1;
            // Evaluate both functions every calculation, including forming bars.
            double fast = m_FastEMA[0], slow = m_SlowEMA[0];
            BarValue bar = ReadBar(number);
            bar.FastEma = fast;
            bar.SlowEma = slow;
            if (Bars.Status == EBarState.Close)
            {
                m_Bars[number] = bar;
                m_LastCompleted = Math.Max(m_LastCompleted, number);
            }
            if (!UpdateOpenTrades(bar, Bars.Status == EBarState.Close)) return;
            PublishDrawings();
        }

        protected override void OnMouseEvent(MouseClickArgs arg)
        {
            if (arg.buttons != MouseButtons.Left) return;
            bool shiftHeld = IsShiftHeld(arg.keys);
            m_ClickPoint = arg.point;
            try {
                if (arg.data_number != ExecInfo.BaseDataNumber) {
                    if (shiftHeld) ShowStatus(arg.bar_number, "CLICK THE CHART PRICE SERIES");
                    return;
                }
                BarValue clicked;
                if (!TryFindClickedBar(arg.bar_number, arg.point.Time, arg.point.Price, out clicked)) {
                    if (shiftHeld) ShowStatus(arg.bar_number, "SELECT A COMPLETED BAR");
                    return;
                }
                // Plain clicks remove existing entries; Shift-click also
                // toggles them, while only Shift-click can create a trade.
                if (shiftHeld || m_Trades.Exists(delegate(Trade trade) { return trade.EntryBar == clicked.Number; }))
                    MarkEntry(clicked.Number);
            }
            catch (Exception error) { ShowStatus(arg.bar_number, "CLICK ERROR: " + error.Message); }
        }

        private bool IsShiftHeld(Keys keys)
        {
            if ((keys & Keys.Shift) == Keys.Shift ||
                (Control.ModifierKeys & Keys.Shift) == Keys.Shift) return true;
            try { return (GetAsyncKeyState((int)Keys.ShiftKey) & 0x8000) != 0; }
            catch { return false; }
        }

        private void MarkEntry(int number)
        {
            if (RemoveTradeAt(number)) {
                if (m_Status != null) { m_Status.Delete(); m_Status = null; }
                Output.WriteLine("Renko Manual Trading: TRADE REMOVED");
                RebuildTrades(CurrentPartialBar());
                PublishDrawings();
                return;
            }
            BarValue bar, previous;
            if (Contracts <= 0) { ShowStatus(number, "CONTRACTS MUST BE POSITIVE"); return; }
            if (m_TickSize <= 0) { ShowStatus(number, "INVALID TICK SIZE"); return; }
            if (!m_Bars.TryGetValue(number, out bar))
            { ShowStatus(number, "SELECT A COMPLETED BAR"); return; }
            int direction = GetDirection(bar.FastEma, bar.SlowEma);
            if (direction == 0) { ShowStatus(number, "EMA 8 AND 24 ARE EQUAL OR UNAVAILABLE"); return; }
            if (RequireTailSetup && (!m_Bars.TryGetValue(number - 1, out previous) ||
                !IsTailSetup(bar, previous, direction)))
            { ShowStatus(number, "TAIL MUST EXTEND BEYOND PREVIOUS BODY"); return; }
            Trade trade = new Trade {
                EntryBar = number, LastProcessed = number,
                Direction = direction, EntryPrice = bar.Close,
                StopPrice = EntryTailStop(bar, direction, m_TickSize)
            };
            m_Trades.Add(trade);
            RebuildTrades(CurrentPartialBar());
            if (m_Status != null) { m_Status.Delete(); m_Status = null; }
            Output.WriteLine(direction > 0 ? "Renko Manual Trading: LONG MARKED" : "Renko Manual Trading: SHORT MARKED");
            PublishDrawings();
        }

        private BarValue CurrentPartialBar()
        {
            return Bars.Status == EBarState.Close ? null : ReadBar(Bars.FullSymbolData.Current - 1);
        }

        private double GetOneBarDistance(int entryBar)
        {
            if (OneBarProfitTicks > 0) return OneBarProfitTicks * m_TickSize;
            // Use only completed chart ranges available at entry. Mode avoids
            // a single oversize/gap bar changing the normal range distance.
            var counts = new Dictionary<int, int>();
            int best = 0, bestCount = 0;
            for (int number = entryBar; number >= Math.Max(0, entryBar - 19); number--) {
                BarValue bar;
                if (!m_Bars.TryGetValue(number, out bar)) continue;
                int ticks = (int)Math.Round((bar.High - bar.Low) / m_TickSize);
                if (ticks <= 0) continue;
                int count;
                counts.TryGetValue(ticks, out count);
                counts[ticks] = ++count;
                if (count > bestCount) { best = ticks; bestCount = count; }
            }
            return best * m_TickSize;
        }

        private double GetDailyRealizedAt(BarValue entry)
        {
            double total = 0;
            DateTime day = GetTradeDay(entry.Time);
            foreach (Trade trade in m_Trades) {
                if (trade.Closed && trade.ExitBar <= entry.Number && GetTradeDay(trade.ExitTime) == day)
                    total += TradeDollars(trade, m_BigPointValue, Contracts);
            }
            return total;
        }

        private void RebuildTrades(BarValue partial)
        {
            // A corrected historical entry can change later entry-time P&L.
            // Recompute in entry order, with each rule latched for that trade.
            m_Trades.Sort(delegate(Trade first, Trade second) { return first.EntryBar.CompareTo(second.EntryBar); });
            foreach (Trade trade in m_Trades) {
                trade.Closed = false;
                trade.ExitBar = 0;
                trade.ExitTime = default(DateTime);
                trade.ExitPrice = 0;
                trade.TargetPrice = 0;
                trade.LastProcessed = trade.EntryBar;
            }
            foreach (Trade trade in m_Trades) {
                BarValue entry;
                if (!m_Bars.TryGetValue(trade.EntryBar, out entry)) continue;
                double pnl = GetDailyRealizedAt(entry);
                double distance = GetOneBarDistance(trade.EntryBar);
                if (m_BigPointValue > 0 && Math.Abs(pnl) < .005 && distance > 0)
                    trade.TargetPrice = trade.EntryPrice + trade.Direction * distance;
                for (int number = trade.EntryBar + 1; number <= m_LastCompleted; number++) {
                    BarValue bar;
                    if (!m_Bars.TryGetValue(number, out bar)) break;
                    ProcessBar(trade, bar, true);
                    if (trade.Closed) break;
                }
                if (!trade.Closed && partial != null && partial.Number > trade.EntryBar)
                    ProcessBar(trade, partial, false);
            }
        }

        private bool RemoveTradeAt(int number)
        {
            for (int index = 0; index < m_Trades.Count; index++) {
                Trade trade = m_Trades[index];
                if (trade.EntryBar != number) continue;
                m_Trades.RemoveAt(index);
                return true;
            }
            return false;
        }

        private static int GetDirection(double fast, double slow)
        {
            if (Double.IsNaN(fast) || Double.IsNaN(slow)) return 0;
            return fast > slow ? 1 : fast < slow ? -1 : 0;
        }

        private bool TryFindClickedBar(int number, DateTime time, double price, out BarValue bar)
        {
            // Prefer the exact chart index; Renko bricks may share timestamps.
            if (m_Bars.TryGetValue(number, out bar) && bar.Time == time) return true;
            bar = null;
            double best = Double.MaxValue;
            foreach (BarValue candidate in m_Bars.Values) {
                if (candidate.Time != time) continue;
                double distance = price < candidate.Low ? candidate.Low - price :
                    price > candidate.High ? price - candidate.High : 0;
                if (distance < best || (distance == best && (bar == null || candidate.Number > bar.Number))) {
                    best = distance;
                    bar = candidate;
                }
            }
            return bar != null;
        }

        private static bool IsTailSetup(BarValue bar, BarValue previous, int direction)
        {
            return direction > 0 ? IsLowerTailSetup(bar, previous) :
                bar.High > Math.Max(bar.Open, bar.Close) &&
                bar.High > Math.Max(previous.Open, previous.Close);
        }

        private static bool IsLowerTailSetup(BarValue bar, BarValue previous)
        {
            return bar.Low < Math.Min(bar.Open, bar.Close) &&
                   bar.Low < Math.Min(previous.Open, previous.Close);
        }

        private bool UpdateOpenTrades(BarValue bar, bool completed)
        {
            bool updated = false;
            foreach (Trade trade in m_Trades) {
                if (trade.Closed || bar.Number <= trade.EntryBar) continue;
                if (completed) ProcessBar(trade, bar, true);
                else if (StopReached(trade, bar.Close)) Finish(trade, bar.Number, bar.Close, bar.Time);
                else if (TargetReached(trade, bar.Close)) Finish(trade, bar.Number, trade.TargetPrice, bar.Time);
                updated = true;
            }
            return updated;
        }

        private void ProcessBar(Trade trade, BarValue bar, bool completed)
        {
            if (trade.Closed || bar.Number <= trade.LastProcessed) return;
            // Stop takes priority if a completed bar both crosses the stop and
            // closes with the opposite color. Gaps use the worse opening price.
            if (StopReached(trade, bar.Open))
                Finish(trade, bar.Number, bar.Open, bar.Time);
            else if (StopReached(trade, trade.Direction > 0 ? bar.Low : bar.High))
                Finish(trade, bar.Number, trade.StopPrice, bar.Time);
            else if (TargetReached(trade, trade.Direction > 0 ? bar.High : bar.Low))
                Finish(trade, bar.Number, trade.TargetPrice, bar.Time);
            // Color changes take profit only. Break-even or losing closes
            // leave the trade open until its fixed entry-tail stop is touched.
            else if (trade.TargetPrice == 0 && completed && trade.Direction * (bar.Close - trade.EntryPrice) > m_TickSize * 1e-6 &&
                     (trade.Direction > 0 ? bar.Close < bar.Open : bar.Close > bar.Open))
                Finish(trade, bar.Number, bar.Close - trade.Direction * 2 * m_TickSize, bar.Time);
            if (completed) trade.LastProcessed = bar.Number;
        }

        private static bool TargetReached(Trade trade, double price)
        {
            return trade.TargetPrice != 0 && trade.Direction * (price - trade.TargetPrice) >= 0;
        }

        private static double EntryTailStop(BarValue bar, int direction, double tickSize)
        {
            return direction > 0 ? bar.Low - 2 * tickSize : bar.High + 2 * tickSize;
        }

        private static bool StopReached(Trade trade, double price)
        {
            return trade.Direction > 0 ? price <= trade.StopPrice : price >= trade.StopPrice;
        }

        private void Finish(Trade trade, int number, double price, DateTime time)
        {
            trade.Closed = true;
            trade.ExitBar = number;
            trade.ExitPrice = price;
            trade.ExitTime = time;
        }

        private BarValue ReadBar(int number)
        {
            return new BarValue { Number = number, Time = Bars.Time[0], Open = Bars.Open[0],
                High = Bars.High[0], Low = Bars.Low[0], Close = Bars.Close[0] };
        }

        private void PublishDrawings()
        {
            m_Drawer.Publish(BuildTradeMarks());
            if (m_Registered) ChartCustomDraw.ReDraw();
        }

        private static double TradeDollars(Trade trade, double pointValue, int contracts)
        {
            if (!trade.Closed || pointValue <= 0 || Double.IsNaN(pointValue) ||
                Double.IsInfinity(pointValue) || contracts <= 0) return Double.NaN;
            return Math.Round(trade.Direction * (trade.ExitPrice - trade.EntryPrice) *
                pointValue * contracts, 2, MidpointRounding.AwayFromZero);
        }

        private DateTime GetTradeDay(DateTime time)
        {
            int hour = Math.Max(0, Math.Min(23, DayStartHour));
            int minute = Math.Max(0, Math.Min(59, DayStartMinute));
            DateTime boundary = time.Date.AddHours(hour).AddMinutes(minute);
            return time >= boundary ? time.Date : time.Date.AddDays(-1);
        }

        private TradeMark[] BuildTradeMarks()
        {
            // Realized totals follow exit order, which can differ from entry
            // order for overlapping trades. Tie-break same-bar exits by entry.
            // Historical insertions and deletions rebuild every later total.
            var trades = new List<Trade>(m_Trades);
            trades.Sort(delegate(Trade first, Trade second) {
                int firstExit = first.Closed ? first.ExitBar : Int32.MaxValue;
                int secondExit = second.Closed ? second.ExitBar : Int32.MaxValue;
                int order = firstExit.CompareTo(secondExit);
                return order != 0 ? order : first.EntryBar.CompareTo(second.EntryBar);
            });
            var marks = new List<TradeMark>();
            var dailyTotals = new Dictionary<DateTime, double>();
            foreach (Trade trade in trades) {
                double dollars = TradeDollars(trade, m_BigPointValue, Contracts);
                double total = 0;
                if (trade.Closed) {
                    DateTime day = GetTradeDay(trade.ExitTime);
                    dailyTotals.TryGetValue(day, out total);
                    total = Math.Round(total + dollars, 2, MidpointRounding.AwayFromZero);
                    dailyTotals[day] = total;
                }
                marks.Add(new TradeMark { EntryBar = trade.EntryBar, ExitBar = trade.ExitBar,
                    EntryPrice = trade.EntryPrice, ExitPrice = trade.ExitPrice,
                    StopPrice = trade.StopPrice, Direction = trade.Direction, Closed = trade.Closed,
                    Dollars = dollars, TotalDollars = total });
            }
            return marks.ToArray();
        }

        private static string DollarText(double value)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value)) return "N/A";
            return (value < 0 ? "-$" : value > 0 ? "+$" : "$") +
                Math.Abs(value).ToString("F2", CultureInfo.InvariantCulture);
        }

        private void ShowStatus(int number, string text)
        {
            Output.WriteLine("Renko Manual Trading: " + text);
            ChartPoint point = m_ClickPoint;
            if (m_Status == null) m_Status = DrwText.Create(point, text);
            m_Status.Location = point;
            m_Status.Text = text;
            m_Status.Color = Color.DarkOrange;
            m_Status.Size = 11;
        }

        private void ClearDrawings()
        {
            if (m_Drawer != null) m_Drawer.Publish(new TradeMark[0]);
            if (m_Status != null) { m_Status.Delete(); m_Status = null; }
            if (m_Registered) ChartCustomDraw.ReDraw();
        }

        protected override void Destroy()
        {
            ClearDrawings();
            if (m_Registered) { ChartCustomDraw.Unregister(m_Drawer); m_Registered = false; }
        }

        private sealed class TradeMark
        {
            public int EntryBar, ExitBar, Direction;
            public double EntryPrice, ExitPrice, StopPrice, Dollars, TotalDollars;
            public bool Closed;
        }

        private sealed class TradeDrawer : IChartCustomDrawer
        {
            private readonly object m_Lock = new object();
            private TradeMark[] m_Marks = new TradeMark[0];
            public void Publish(TradeMark[] marks) { lock (m_Lock) m_Marks = marks; }

            public void Draw(DrawContext context, EDrawPhases phase)
            {
                if (phase != EDrawPhases.Final || context.graphics == null) return;
                TradeMark[] marks;
                lock (m_Lock) marks = m_Marks;
                Graphics graphics = context.graphics;
                GraphicsState state = graphics.Save();
                try {
                    graphics.SetClip(context.DrawRect, CombineMode.Intersect);
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    var labelOffsets = new Dictionary<string, float>();
                    foreach (TradeMark mark in marks) {
                        PointF entry;
                        if (!TryPoint(context, mark.EntryBar, mark.EntryPrice, true, out entry)) continue;
                        if (mark.Closed) {
                            PointF exit;
                            if (TryPoint(context, mark.ExitBar, mark.ExitPrice, false, out exit)) {
                                Color color = mark.Direction * (mark.ExitPrice - mark.EntryPrice) >= 0 ? Color.Green : Color.Red;
                                using (var pen = new Pen(color, 1.5f)) {
                                    pen.DashStyle = DashStyle.Dash;
                                    graphics.DrawLine(pen, entry, exit);
                                }
                                DrawArrow(graphics, exit, false);
                                string key = mark.ExitBar + ":" + mark.Direction;
                                float offset;
                                labelOffsets.TryGetValue(key, out offset);
                                labelOffsets[key] = offset + DrawProfitLabel(context, mark, offset);
                            }
                        } else {
                            PointF stop;
                            if (TryPoint(context, mark.EntryBar, mark.StopPrice, true, out stop)) {
                                using (var pen = new Pen(Color.Red, 1)) {
                                    pen.DashStyle = DashStyle.Dash;
                                    graphics.DrawLine(pen, stop, new PointF(context.DrawRect.Right, stop.Y));
                                }
                            }
                        }
                        DrawArrow(graphics, entry, true);
                    }
                } finally { graphics.Restore(state); }
            }

            private static float DrawProfitLabel(DrawContext context, TradeMark mark, float offset)
            {
                Bar[] bars;
                uint index = (uint)mark.ExitBar;
                context.Environment.Bars.Get(index, index + 1, out bars);
                if (bars == null || bars.Length == 0) return 0;
                // Shorts label below the exit low; longs label above the exit high.
                double extreme = mark.Direction < 0 ? bars[0].Low : bars[0].High;
                float y = context.Environment.ChartPoint2Point(new ChartPoint(bars[0].Time, extreme)).Y;
                float x = context.Environment.BarIndex2PointX(index);
                string text = "Trade " + DollarText(mark.Dollars) + "\nTotal " + DollarText(mark.TotalDollars);
                using (var font = new Font("Arial", 10, FontStyle.Bold))
                using (var brush = new SolidBrush(Color.Black)) {
                    SizeF size = context.graphics.MeasureString(text, font);
                    y = mark.Direction < 0 ? y + 8 + offset : y - size.Height - 8 - offset;
                    context.graphics.DrawString(text, font, brush, x - size.Width / 2, y);
                    return size.Height + 4;
                }
            }

            private static bool TryPoint(DrawContext context, int number, double price, bool entry, out PointF point)
            {
                point = PointF.Empty;
                uint count = context.Environment.Bars.Count;
                if (number < 0 || (uint)number >= count) return false;
                uint index = (uint)number;
                Bar[] bars;
                context.Environment.Bars.Get(index, index + 1, out bars);
                if (bars == null || bars.Length == 0) return false;
                float center = context.Environment.BarIndex2PointX(index);
                float spacing = index + 1 < count
                    ? Math.Abs(context.Environment.BarIndex2PointX(index + 1) - center)
                    : index > 0 ? Math.Abs(center - context.Environment.BarIndex2PointX(index - 1)) : 8;
                if (spacing <= 0) spacing = 8;
                // Resolve X directly from the chart index; a timestamp lookup
                // can move a Renko marker onto a neighboring brick.
                float y = context.Environment.ChartPoint2Point(new ChartPoint(bars[0].Time, price)).Y;
                point = ArrowTip(center, spacing, y, entry);
                return !Single.IsNaN(point.X) && !Single.IsInfinity(point.X) &&
                       !Single.IsNaN(point.Y) && !Single.IsInfinity(point.Y);
            }

            private static PointF ArrowTip(float center, float spacing, float y, bool entry)
            {
                float edge = Math.Max(1, (float)Math.Round(spacing * .7f)) / 2;
                return new PointF(center + (entry ? -edge : edge), y);
            }

            private static void DrawArrow(Graphics graphics, PointF tip, bool entry)
            {
                // Match RangeBarTradeHistory: white horizontal entry points
                // right at the left candle edge; exit points left at the right.
                float direction = entry ? 1 : -1;
                float baseX = tip.X - direction * 10;
                using (var brush = new SolidBrush(Color.White)) {
                    graphics.FillPolygon(brush, new[] { tip,
                        new PointF(baseX, tip.Y - 5), new PointF(baseX, tip.Y + 5) });
                    graphics.FillRectangle(brush, Math.Min(baseX, baseX - direction * 6), tip.Y - 1, 6, 2);
                }
            }
        }
    }
}
