using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // Chart-side manual trade study.  It does not submit broker orders.
    // Hold Up + left-click for a long, or Down + left-click for a short.
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    [MouseEvents(true)]
    [UpdateOnEveryTick(true)]
    public class ManualTrading : IndicatorObject
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        [Input] public int SessionStartHour { get; set; }
        [Input] public int SessionStartMinute { get; set; }
        [Input] public double RoundTripCostDollars { get; set; }
        [Input] public int ProtectiveStopLossTicks { get; set; }
        [Input] public int Contracts { get; set; }
        [Input] public bool TakeOneBarProfitWhenFlat { get; set; }

        private sealed class BarValue
        {
            public int Number;
            public DateTime Time;
            public double Open;
            public double High;
            public double Low;
            public double Close;
        }

        private sealed class ManualTrade
        {
            public int EntryBar;
            public DateTime EntryTime;
            public DateTime SessionDate;
            public int Direction;
            public double EntryPrice;
            public double EntryHigh;
            public double EntryLow;
            public int RangeTicks;
            public bool UseProfitTarget;
            public double TargetPrice;
            public double StopPrice;
            public int LastClosedBarProcessed;
            public bool IsClosed;
            public int ExitBar;
            public DateTime ExitTime;
            public double ExitPrice;
        }

        private readonly List<ManualTrade> m_Trades = new List<ManualTrade>();
        private TradeDrawer m_Drawer;
        private bool m_Registered;
        // CalcBar captures every completed bar while the study is calculated.
        // Mouse callbacks must replay these snapshots: FullSymbolData.Current
        // is a calculation cursor and is not a reliable "last completed bar"
        // for a click on a historical bar.
        private readonly Dictionary<int, BarValue> m_CompletedBars =
            new Dictionary<int, BarValue>();
        private int m_FirstCompletedBar = Int32.MaxValue;
        private int m_LastCompletedBar = -1;
        private ManualTrade m_ActiveTrade;
        private ITextObject m_StatusMessage;
        private double m_TickSize;
        private double m_BigPointValue;

        public ManualTrading(object ctx) : base(ctx)
        {
            SessionStartHour = 6;
            SessionStartMinute = 30;
            RoundTripCostDollars = 0;
            ProtectiveStopLossTicks = 0;
            Contracts = 1;
            TakeOneBarProfitWhenFlat = true;
        }

        protected override void Create()
        {
            m_Drawer = new TradeDrawer();
        }

        protected override void StartCalc()
        {
            if (!m_Registered)
            {
                ChartCustomDraw.Register(m_Drawer);
                m_Registered = true;
            }
            // A full recalculation builds a fresh completed-bar timeline.
            // Old click marks cannot safely be replayed against changed data.
            ClearTradeDrawings();
            m_Trades.Clear();
            m_ActiveTrade = null;
            ClearStatus();
            m_CompletedBars.Clear();
            m_FirstCompletedBar = Int32.MaxValue;
            m_LastCompletedBar = -1;
            m_TickSize = Bars.Info.PriceScale == 0
                ? 0
                : (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            m_BigPointValue = Bars.Info.BigPointValue;
        }

        protected override void CalcBar()
        {
            // FullSymbolData.Current is one-based; MouseClickArgs.bar_number is
            // an absolute, zero-based chart bar number.
            int currentBar = Bars.FullSymbolData.Current - 1;
            if (Bars.Status == EBarState.Close)
            {
                BarValue completed = ReadCurrentBar(currentBar);
                m_CompletedBars[currentBar] = completed;
                if (currentBar < m_FirstCompletedBar) m_FirstCompletedBar = currentBar;
                if (currentBar > m_LastCompletedBar) m_LastCompletedBar = currentBar;
            }

            if (m_ActiveTrade == null || m_ActiveTrade.IsClosed) return;
            if (currentBar <= m_ActiveTrade.EntryBar) return;

            // On a live/forming bar use the last price, so whichever protective
            // level actually trades first wins.  Completed historical bars have
            // only OHLC; their stop/target tie is resolved stop-first below.
            if (Bars.Status != EBarState.Close)
            {
                double price = Bars.Close[0];
                if (StopReached(m_ActiveTrade, price))
                    CloseTrade(m_ActiveTrade, currentBar, Bars.Time[0],
                        StopFill(m_ActiveTrade, price), "protective stop");
                else if (TargetReached(m_ActiveTrade, price))
                    CloseTrade(m_ActiveTrade, currentBar, Bars.Time[0],
                        m_ActiveTrade.TargetPrice, "one-range target");
                return;
            }

            if (Bars.Status == EBarState.Close &&
                currentBar > m_ActiveTrade.LastClosedBarProcessed)
            {
                BarValue bar;
                if (m_CompletedBars.TryGetValue(currentBar, out bar))
                    ProcessCompletedBar(m_ActiveTrade, bar);
            }
        }

        protected override void OnMouseEvent(MouseClickArgs arg)
        {
            try
            {
                HandleClick(arg);
            }
            catch (Exception error)
            {
                Output.WriteLine("Manual Trading click error: " + error.Message);
            }
        }

        private void HandleClick(MouseClickArgs arg)
        {
            if (arg.buttons != MouseButtons.Left) return;

            bool up = IsHeld(arg.keys, Keys.Up);
            bool down = IsHeld(arg.keys, Keys.Down);
            if (up == down) return;

            if (RoundTripCostDollars < 0 || Double.IsNaN(RoundTripCostDollars) || Double.IsInfinity(RoundTripCostDollars))
            {
                ShowStatus(arg.point, "CHECK COST INPUT");
                return;
            }
            if (Contracts <= 0)
            {
                ShowStatus(arg.point, "CONTRACTS MUST BE POSITIVE");
                return;
            }
            if (m_TickSize <= 0 || Double.IsNaN(m_TickSize) || Double.IsInfinity(m_TickSize))
            {
                ShowStatus(arg.point, "INVALID TICK SIZE");
                return;
            }
            if (arg.data_number != ExecInfo.BaseDataNumber)
            {
                ShowStatus(arg.point, "CLICK THE CHART PRICE SERIES");
                return;
            }

            BarValue bar;
            if (!TryFindClickedBar(arg.bar_number, arg.point.Time,
                                   arg.point.Price, out bar))
            {
                ShowStatus(arg.point, "NO COMPLETED BAR");
                return;
            }

            int latestCompleted = m_LastCompletedBar;
            if (bar.Number > latestCompleted)
            {
                ShowStatus(arg.point, "WAIT FOR BAR CLOSE");
                return;
            }

            DateTime sessionDate = GetSessionDate(bar.Time);
            foreach (ManualTrade prior in m_Trades)
            {
                if (prior.EntryBar == bar.Number)
                {
                    ShowStatus(arg.point, "BAR ALREADY MARKED");
                    return;
                }
                // Clicks within a session must be entered in bar order: an
                // earlier insertion would change the later trade's P&L mode.
                if (prior.SessionDate == sessionDate &&
                    prior.EntryBar > bar.Number)
                {
                    ShowStatus(arg.point, "CLICK THIS DAY IN BAR ORDER");
                    return;
                }
                if (prior.EntryBar < bar.Number &&
                    (!prior.IsClosed || prior.ExitBar >= bar.Number))
                {
                    ShowStatus(arg.point, "TRADE STILL OPEN HERE");
                    return;
                }
            }

            int rangeTicks = InferRangeTicks(bar.Number);
            if (rangeTicks <= 0)
            {
                ShowStatus(arg.point, "CANNOT DETERMINE RANGE SIZE");
                return;
            }

            int direction = up ? 1 : -1;
            double dailyNet = GetDailyNetAtEntry(bar);
            ManualTrade trade = new ManualTrade();
            trade.EntryBar = bar.Number;
            trade.EntryTime = bar.Time;
            trade.SessionDate = sessionDate;
            trade.Direction = direction;
            trade.EntryPrice = bar.Close;
            trade.EntryHigh = bar.High;
            trade.EntryLow = bar.Low;
            trade.RangeTicks = rangeTicks;
            ConfigureTradeExits(trade, dailyNet);
            trade.LastClosedBarProcessed = bar.Number;

            // Resolve old clicked bars against the bars already on the chart.
            // The active trade, if any, is subsequently followed tick by tick.
            for (int number = bar.Number + 1; number <= latestCompleted; number++)
            {
                BarValue subsequent;
                if (!m_CompletedBars.TryGetValue(number, out subsequent))
                {
                    Output.WriteLine(string.Format(
                        "Manual Trading: replay stopped at missing bar {0} of {1}",
                        number, latestCompleted));
                    break;
                }
                ProcessCompletedBar(trade, subsequent);
                if (trade.IsClosed) break;
            }

            if (!trade.IsClosed && m_ActiveTrade != null &&
                !m_ActiveTrade.IsClosed)
            {
                ShowStatus(arg.point, "ANOTHER TRADE IS OPEN");
                return;
            }

            // A historical trade must not overlap a later mark, either.
            foreach (ManualTrade later in m_Trades)
            {
                if (later.EntryBar <= bar.Number) continue;
                if (!trade.IsClosed || trade.ExitBar >= later.EntryBar)
                {
                    ShowStatus(arg.point, "OVERLAPS A LATER TRADE");
                    return;
                }
                // Exit-day accounting also makes a previous-session trade
                // relevant if it exits in a day already marked later on. Do
                // not change those entries' latched mode or realized fills.
                if (GetSessionDate(trade.ExitTime) == later.SessionDate)
                {
                    ShowStatus(arg.point, "CLICK THIS DAY IN BAR ORDER");
                    return;
                }
            }

            m_Trades.Add(trade);
            if (trade.IsClosed)
                TallyAndLabel(trade);
            else
            {
                m_ActiveTrade = trade;
                if (Bars.Status != EBarState.Close && Bars.FullSymbolData.Current - 1 > trade.EntryBar)
                    ProcessPartialBar(trade, ReadCurrentBar(Bars.FullSymbolData.Current - 1));
                PublishDrawings();
            }
            ClearStatus();

            Output.WriteLine(string.Format(
                "Manual Trading: {0} @ {1:F2} on {2:yyyy-MM-dd HH:mm:ss.fff}; " +
                "daily net at entry {3:C2}; {4}; replayed through bar {5}; {6}; " +
                "range={7} ticks; stop distance={8} ticks; contracts={9}",
                direction > 0 ? "LONG" : "SHORT", bar.Close, bar.Time,
                dailyNet, trade.UseProfitTarget ?
                string.Format("+{0} tick one-range target; stop {1:F2}", trade.RangeTicks, trade.StopPrice) :
                string.Format("profitable opposing close less 2 ticks; stop {0:F2}", trade.StopPrice), trade.LastClosedBarProcessed,
                trade.IsClosed ? "closed and tallied" : "still open", trade.RangeTicks,
                Math.Abs(trade.EntryPrice - trade.StopPrice) / m_TickSize, Contracts));
        }

        // Use the most common positive high-low range in the last 20
        // completed bars at entry. Historical entries never use future bars.
        // Ties favor the most recently seen size; forming bars are excluded.
        private int InferRangeTicks(int entryBar)
        {
            const int lookback = 20;
            Dictionary<int, int> counts = new Dictionary<int, int>();
            List<int> recentSizes = new List<int>();
            int first = Math.Max(m_FirstCompletedBar, entryBar - lookback + 1);
            for (int number = entryBar; number >= first; number--)
            {
                BarValue bar;
                if (!m_CompletedBars.TryGetValue(number, out bar)) continue;
                double ticks = (bar.High - bar.Low) / m_TickSize;
                if (Double.IsNaN(ticks) || Double.IsInfinity(ticks) ||
                    ticks < 0.5 || ticks > Int32.MaxValue) continue;
                int size = (int)Math.Round(ticks, MidpointRounding.AwayFromZero);
                if (size <= 0) continue;
                int count;
                counts.TryGetValue(size, out count);
                counts[size] = count + 1;
                recentSizes.Add(size);
            }

            int bestSize = 0;
            int bestCount = 0;
            foreach (int size in recentSizes)
            {
                if (counts[size] <= bestCount) continue;
                bestSize = size;
                bestCount = counts[size];
            }
            return bestSize;
        }

        private void ConfigureTradeExits(ManualTrade trade, double dailyNet)
        {
            // Optional early target only for a flat realized day. Otherwise
            // use the existing profitable opposite-color close rule.
            trade.UseProfitTarget = TakeOneBarProfitWhenFlat && Math.Abs(dailyNet) < .005;
            trade.TargetPrice = trade.EntryPrice +
                trade.Direction * trade.RangeTicks * m_TickSize;
            // A losing trade gets two complete chart ranges plus one tick of
            // room, measured from the entry price, independently of its tail.
            // Retain the optional input as a widening override only.
            double stopTicks = Math.Max(2.0 * trade.RangeTicks + 1, ProtectiveStopLossTicks);
            trade.StopPrice = trade.EntryPrice - trade.Direction * stopTicks * m_TickSize;
        }

        private static bool IsOpposingColorClose(int currentPosition,
                                                 bool barClosed,
                                                 double open, double close)
        {
            return barClosed && (currentPosition > 0 ? close < open
                               : currentPosition < 0 && close > open);
        }

        private static bool IsProfitableOpposingColorClose(int direction, bool barClosed,
                                                           double open, double close,
                                                           double entryPrice, double tickSize) {
            return direction * (close - entryPrice) > tickSize * 1e-6 &&
                   IsOpposingColorClose(direction, barClosed, open, close);
        }

        private void ProcessCompletedBar(ManualTrade trade, BarValue bar)
        {
            if (trade.IsClosed || bar.Number <= trade.EntryBar ||
                bar.Number <= trade.LastClosedBarProcessed) return;
            trade.LastClosedBarProcessed = bar.Number;

            // An open beyond the stop is a gap: use that worse open.  For a
            // completed bar whose high and low touch both exits, assume stop
            // first because OHLC cannot establish the intrabar order.
            if (StopReached(trade, bar.Open))
            {
                CloseTrade(trade, bar.Number, bar.Time,
                    StopFill(trade, bar.Open), "protective stop gap");
                return;
            }
            if (StopTouched(trade, bar))
            {
                CloseTrade(trade, bar.Number, bar.Time,
                    trade.StopPrice, "protective stop");
                return;
            }
            if (trade.UseProfitTarget && TargetTouched(trade, bar))
            {
                CloseTrade(trade, bar.Number, bar.Time,
                    trade.TargetPrice, "one-range target");
                return;
            }
            // Qualify on the close before applying slippage, as in Renko.
            // A marginally profitable close can become a losing assumed fill.
            if (!trade.UseProfitTarget &&
                IsProfitableOpposingColorClose(trade.Direction, true, bar.Open, bar.Close,
                                               trade.EntryPrice, m_TickSize))
            {
                CloseTrade(trade, bar.Number, bar.Time,
                    bar.Close - trade.Direction * 2 * m_TickSize, "opposing-color close (2-tick adverse slippage)");
            }
        }

        private void ProcessPartialBar(ManualTrade trade, BarValue bar)
        {
            if (trade.IsClosed) return;
            if (StopReached(trade, bar.Open))
                CloseTrade(trade, bar.Number, bar.Time,
                    StopFill(trade, bar.Open), "protective stop gap");
            else if (StopTouched(trade, bar))
                CloseTrade(trade, bar.Number, bar.Time,
                    trade.StopPrice, "protective stop");
            else if (trade.UseProfitTarget && TargetTouched(trade, bar))
                CloseTrade(trade, bar.Number, bar.Time,
                    trade.TargetPrice, "one-range target");
        }

        private bool StopReached(ManualTrade trade, double price)
        {
            return trade.Direction > 0
                ? price <= trade.StopPrice
                : price >= trade.StopPrice;
        }

        private bool TargetReached(ManualTrade trade, double price)
        {
            return trade.UseProfitTarget && (trade.Direction > 0
                ? price >= trade.TargetPrice
                : price <= trade.TargetPrice);
        }

        private bool StopTouched(ManualTrade trade, BarValue bar)
        {
            return StopReached(trade, trade.Direction > 0 ? bar.Low : bar.High);
        }

        private bool TargetTouched(ManualTrade trade, BarValue bar)
        {
            return TargetReached(trade, trade.Direction > 0 ? bar.High : bar.Low);
        }

        private double StopFill(ManualTrade trade, double price)
        {
            return trade.Direction > 0
                ? Math.Min(price, trade.StopPrice)
                : Math.Max(price, trade.StopPrice);
        }

        private void CloseTrade(ManualTrade trade, int barNumber,
                                DateTime time, double price, string reason)
        {
            if (trade.IsClosed) return;
            trade.IsClosed = true;
            trade.ExitBar = barNumber;
            trade.ExitTime = time;
            trade.ExitPrice = price;
            if (m_ActiveTrade == trade) m_ActiveTrade = null;

            // A trade being replayed on a historical click is not in m_Trades
            // yet; OnMouseEvent tallies it only after overlap checks pass.
            if (m_Trades.Contains(trade)) TallyAndLabel(trade);

            Output.WriteLine(string.Format(
                "Manual Trading: exit {0} @ {1:F2} on {2:yyyy-MM-dd HH:mm:ss.fff}",
                reason, price, time));
        }

        private void PublishDrawings()
        {
            m_Drawer.Publish(BuildTradeMarks());
            if (m_Registered) ChartCustomDraw.ReDraw();
        }

        private double TradeDollars(ManualTrade trade)
        {
            if (!trade.IsClosed || m_BigPointValue <= 0 || Double.IsNaN(m_BigPointValue) ||
                Double.IsInfinity(m_BigPointValue) || Contracts <= 0) return Double.NaN;
            return Math.Round(trade.Direction * (trade.ExitPrice - trade.EntryPrice) *
                m_BigPointValue * Contracts - RoundTripCostDollars, 2, MidpointRounding.AwayFromZero);
        }

        private TradeMark[] BuildTradeMarks()
        {
            // Labels use realized exit order and exit-day accounting, matching
            // RenkoManualTrading. Open positions contribute no realized P&L.
            var trades = new List<ManualTrade>(m_Trades);
            trades.Sort(delegate(ManualTrade first, ManualTrade second) {
                int firstExit = first.IsClosed ? first.ExitBar : Int32.MaxValue;
                int secondExit = second.IsClosed ? second.ExitBar : Int32.MaxValue;
                int order = firstExit.CompareTo(secondExit);
                return order != 0 ? order : first.EntryBar.CompareTo(second.EntryBar);
            });
            var marks = new List<TradeMark>();
            var dailyTotals = new Dictionary<DateTime, double>();
            foreach (ManualTrade trade in trades) {
                double dollars = TradeDollars(trade);
                double total = 0;
                if (trade.IsClosed) {
                    DateTime day = GetSessionDate(trade.ExitTime);
                    dailyTotals.TryGetValue(day, out total);
                    total = Math.Round(total + dollars, 2, MidpointRounding.AwayFromZero);
                    dailyTotals[day] = total;
                }
                marks.Add(new TradeMark { EntryBar = trade.EntryBar, ExitBar = trade.ExitBar,
                    EntryPrice = trade.EntryPrice, ExitPrice = trade.ExitPrice,
                    StopPrice = trade.StopPrice, Direction = trade.Direction, Closed = trade.IsClosed,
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

        private void TallyAndLabel(ManualTrade trade)
        {
            PublishDrawings();
            DateTime day = GetSessionDate(trade.ExitTime);
            Output.WriteLine(string.Format(
                "Manual Trading: trade net {0:C2}; {1:yyyy-MM-dd} " +
                "cumulative {2:C2}", TradeDollars(trade), day, GetDailyNet(day)));
        }

        private DateTime GetSessionDate(DateTime time)
        {
            int hour = Math.Max(0, Math.Min(23, SessionStartHour));
            int minute = Math.Max(0, Math.Min(59, SessionStartMinute));
            DateTime boundary = time.Date.AddHours(hour).AddMinutes(minute);
            return time >= boundary ? time.Date : time.Date.AddDays(-1);
        }

        private double GetDailyNet(DateTime sessionDate)
        {
            double total = 0;
            foreach (ManualTrade trade in m_Trades)
                if (trade.IsClosed && GetSessionDate(trade.ExitTime) == sessionDate) total += TradeDollars(trade);
            return Math.Round(total, 2, MidpointRounding.AwayFromZero);
        }

        private double GetDailyNetAtEntry(BarValue entry)
        {
            double total = 0;
            DateTime day = GetSessionDate(entry.Time);
            foreach (ManualTrade trade in m_Trades)
                if (trade.IsClosed && trade.ExitBar <= entry.Number && GetSessionDate(trade.ExitTime) == day)
                    total += TradeDollars(trade);
            return Math.Round(total, 2, MidpointRounding.AwayFromZero);
        }

        private bool IsHeld(Keys eventKeys, Keys key)
        {
            if ((eventKeys & Keys.KeyCode) == key) return true;
            try { return (GetAsyncKeyState((int)key) & 0x8000) != 0; }
            catch { return false; }
        }

        private BarValue ReadCurrentBar(int number)
        {
            return new BarValue
            {
                Number = number,
                Time = Bars.Time[0],
                Open = Bars.Open[0],
                High = Bars.High[0],
                Low = Bars.Low[0],
                Close = Bars.Close[0]
            };
        }

        private bool TryFindClickedBar(int suggestedNumber, DateTime time,
                                       double price, out BarValue bar)
        {
            BarValue suggested;
            if (m_CompletedBars.TryGetValue(suggestedNumber, out suggested) &&
                suggested.Time == time)
            {
                bar = suggested;
                return true;
            }

            bar = null;
            double bestDistance = Double.MaxValue;
            for (int number = m_LastCompletedBar;
                 number >= m_FirstCompletedBar; number--)
            {
                BarValue candidate;
                if (!m_CompletedBars.TryGetValue(number, out candidate)) continue;
                if (candidate.Time < time) break;
                if (candidate.Time != time) continue;
                double distance = price < candidate.Low
                    ? candidate.Low - price
                    : price > candidate.High ? price - candidate.High : 0;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bar = candidate;
                }
            }
            return bar != null;
        }

        private void ShowStatus(ChartPoint point, string message)
        {
            Output.WriteLine("Manual Trading: " + message);
            try
            {
                if (m_StatusMessage == null)
                    m_StatusMessage = DrwText.Create(point, message);
                if (m_StatusMessage == null) return;
                m_StatusMessage.Location = point;
                m_StatusMessage.Text = message;
                m_StatusMessage.Color = Color.DarkOrange;
                m_StatusMessage.Size = 11;
                m_StatusMessage.HStyle = ETextStyleH.Right;
                m_StatusMessage.VStyle = ETextStyleV.Above;
            }
            catch (NullReferenceException)
            {
                m_StatusMessage = null;
            }
        }

        private void ClearStatus()
        {
            if (m_StatusMessage == null) return;
            try { m_StatusMessage.Delete(); }
            catch { }
            m_StatusMessage = null;
        }

        protected override void Destroy()
        {
            ClearTradeDrawings();
            ClearStatus();
            if (m_Registered) { ChartCustomDraw.Unregister(m_Drawer); m_Registered = false; }
        }

        private void ClearTradeDrawings()
        {
            if (m_Drawer != null) m_Drawer.Publish(new TradeMark[0]);
            if (m_Registered) ChartCustomDraw.ReDraw();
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
