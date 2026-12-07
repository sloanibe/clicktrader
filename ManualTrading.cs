using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // Chart-side manual trade study.  It does not submit broker orders.
    // Hold Up + left-click for a long, or Down + left-click for a short.
    // Hold F12 + left-click to clear simulated trades and chart drawing objects.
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
        [Input] public int RangeSizeTicks { get; set; }
        [Input] public int Contracts { get; set; }
        [Input] public string TradeExportDirectory { get; set; }
        private const int SpreadAllowanceTicks = 2;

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
            public double EntryOpen;
            public double EntryHigh;
            public double EntryLow;
            public int RangeTicks;
            public bool UseProfitTarget;
            public double TargetPrice;
            public double BestExitQuote;
            public double StopPrice;
            public int LiveBarProcessed = -1;
            public int LastClosedBarProcessed;
            public bool IsClosed;
            public int ExitBar;
            public DateTime ExitTime;
            public double ExitPrice;
            public string ExitReason;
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
        private string m_TradeExportContract;
        private string m_TradeExportPath;
        private volatile int m_ArrowCleanupGeneration;

        public ManualTrading(object ctx) : base(ctx)
        {
            SessionStartHour = 0;
            SessionStartMinute = 0;
            RoundTripCostDollars = 0;
            Contracts = 1;
            TradeExportDirectory = @"C:\rangebar_diagnostics\manual_trades";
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
            ResetTrades();
            m_CompletedBars.Clear();
            m_FirstCompletedBar = Int32.MaxValue;
            m_LastCompletedBar = -1;
            m_TickSize = Bars.Info.PriceScale == 0
                ? 0
                : (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            m_BigPointValue = Bars.Info.BigPointValue;
            m_TradeExportContract = Bars.Info.Name;
        }

        protected override void CalcBar()
        {
            // FullSymbolData.Current is one-based; MouseClickArgs.bar_number is
            // an absolute, zero-based chart bar number.
            int currentBar = Bars.FullSymbolData.Current - 1;
            ManualTrade activeTrade = m_ActiveTrade;
            if (Bars.Status == EBarState.Close)
            {
                BarValue completed = ReadCurrentBar(currentBar);
                m_CompletedBars[currentBar] = completed;
                if (currentBar < m_FirstCompletedBar) m_FirstCompletedBar = currentBar;
                if (currentBar > m_LastCompletedBar) m_LastCompletedBar = currentBar;
                if (activeTrade != null) ProcessCompletedBar(activeTrade, completed);
                return;
            }

            if (activeTrade == null || activeTrade.IsClosed) return;
            if (currentBar <= activeTrade.EntryBar) return;

            BarValue liveBar = ReadCurrentBar(currentBar);
            activeTrade.LiveBarProcessed = currentBar;
            ProcessPrice(activeTrade, liveBar, liveBar.Close);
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

            if (IsHeld(arg.keys, Keys.F12))
            {
                ResetTrades();
                Output.WriteLine("Manual Trading: all simulated trades cleared; P&L reset to $0.00");
                ClearChartDrawings();
                return;
            }

            bool up = IsHeld(arg.keys, Keys.Up);
            bool down = IsHeld(arg.keys, Keys.Down);
            bool entryClick = up != down;
            Keys clickKey = arg.keys & Keys.KeyCode;
            bool deleteClick = (arg.keys & Keys.Modifiers) == Keys.None &&
                (clickKey == Keys.None || clickKey == Keys.LButton ||
                 clickKey == Keys.Up || clickKey == Keys.Down) &&
                !IsHeld(arg.keys, Keys.Left) && !IsHeld(arg.keys, Keys.Right);
            if (!entryClick && (!deleteClick || m_Trades.Count == 0)) return;

            if (arg.data_number != ExecInfo.BaseDataNumber)
            {
                if (entryClick) ShowStatus(arg.point, "CLICK THE CHART PRICE SERIES");
                return;
            }

            // Use the same completed-bar lookup for insertion and deletion.
            // The mouse event's bar number can require the time/price fallback.
            BarValue bar;
            if (!TryFindClickedBar(arg.bar_number, arg.point.Time, arg.point.Price, out bar))
            {
                if (entryClick) ShowStatus(arg.point, "NO COMPLETED BAR");
                return;
            }

            if (deleteClick && DeleteTradeAtEntryBar(bar.Number)) return;
            if (!entryClick) return;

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
            trade.EntryOpen = bar.Open;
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
                if (!trade.IsClosed) ExportTrades(null);
            }
            ClearStatus();

            Output.WriteLine(string.Format(
                "Manual Trading: {0} @ {1:F2} on {2:yyyy-MM-dd HH:mm:ss.fff}; " +
                "daily net at entry {3:C2}; {4}; replayed through bar {5}; {6}; " +
                "range={7} ticks; stop distance={8} ticks; contracts={9}",
                direction > 0 ? "LONG" : "SHORT", bar.Close, bar.Time,
                dailyNet, trade.UseProfitTarget ?
                string.Format("+{0} tick one-range target; stop {1:F2}", trade.RangeTicks, trade.StopPrice) :
                string.Format("profitable opposite-color close; stop {0:F2}", trade.StopPrice), trade.LastClosedBarProcessed,
                trade.IsClosed ? "closed and tallied" : "still open", trade.RangeTicks,
                Math.Abs(trade.EntryPrice - trade.StopPrice) / m_TickSize, Contracts));
        }

        private bool DeleteTradeAtEntryBar(int barNumber)
        {
            int index = m_Trades.FindIndex(trade => trade.EntryBar == barNumber);
            if (index < 0) return false;

            ManualTrade tradeToDelete = m_Trades[index];
            if (m_ActiveTrade == tradeToDelete)
                m_ActiveTrade = null;
            m_Trades.RemoveAt(index);
            ClearStatus();
            PublishDrawings();
            ExportTrades(null);
            Output.WriteLine("Manual Trading: deleted trade at entry bar " + barNumber);
            ClearChartDrawings(barNumber);
            QueueClickArrowCleanup(barNumber);
            return true;
        }

        private void QueueClickArrowCleanup(int barNumber)
        {
            int generation = m_ArrowCleanupGeneration;
            // The mapped drawing tool can add its arrow after OnMouseEvent.
            // The chart UI timer runs after queued input and waits for mouse-up.
            ChartToolBar.AccessToolBarAsync(delegate(ToolStrip toolbar)
            {
                if (generation != m_ArrowCleanupGeneration) return;

                var timer = new Timer { Interval = 40 };
                timer.Tick += delegate
                {
                    bool current = generation == m_ArrowCleanupGeneration;
                    if (current && IsHeld(Keys.None, Keys.LButton)) return;

                    timer.Stop();
                    timer.Dispose();
                    if (!current) return;

                    try { ClearChartDrawings(barNumber, arrowsOnly: true); }
                    catch (Exception error)
                    {
                        Output.WriteLine("Manual Trading arrow cleanup error: " + error.Message);
                    }
                };
                timer.Start();
            });
        }

        // Match the strategy's completed-bar measurement without looking
        // past the simulated entry during historical replay.
        private int InferRangeTicks(int entryBar)
        {
            if (RangeSizeTicks > 0) return RangeSizeTicks;
            for (int number = entryBar; number >= m_FirstCompletedBar; number--)
            {
                BarValue bar;
                if (!m_CompletedBars.TryGetValue(number, out bar)) continue;
                double ticks = Math.Round((bar.High - bar.Low) / m_TickSize);
                if (ticks > 0 && ticks <= Int32.MaxValue) return (int)ticks;
            }
            return 0;
        }

        private void ConfigureTradeExits(ManualTrade trade, double dailyNet)
        {
            trade.TargetPrice = trade.EntryPrice +
                trade.Direction * trade.RangeTicks * m_TickSize;
            double oneRangeNet = NetProfitDollars(
                trade.Direction * (trade.TargetPrice - trade.EntryPrice));
            trade.UseProfitTarget = dailyNet == 0 || (dailyNet > 0 && dailyNet < oneRangeNet);
            trade.BestExitQuote = ExitQuote(trade, trade.EntryPrice);
            trade.StopPrice = trade.BestExitQuote - trade.Direction * 2 * trade.RangeTicks * m_TickSize;
        }

        private void ProcessCompletedBar(ManualTrade trade, BarValue bar)
        {
            if (trade.IsClosed || bar.Number <= trade.EntryBar ||
                bar.Number <= trade.LastClosedBarProcessed) return;
            trade.LastClosedBarProcessed = bar.Number;
            if (bar.Number == trade.LiveBarProcessed)
                ProcessPrice(trade, bar, bar.Close);
            else
                ProcessBarSnapshot(trade, bar);

            if (trade.IsClosed || trade.UseProfitTarget ||
                trade.Direction * (bar.Close - bar.Open) >= 0) return;

            double quote = ExitQuote(trade, bar.Close);
            if (trade.Direction * (quote - trade.EntryPrice) > m_TickSize * 1e-6)
                CloseTrade(trade, bar.Number, bar.Time, quote, "profitable opposite-color close");
        }

        private void ProcessPartialBar(ManualTrade trade, BarValue bar)
        {
            if (trade.IsClosed || bar.Number <= trade.EntryBar) return;
            trade.LiveBarProcessed = bar.Number;
            ProcessBarSnapshot(trade, bar);
        }

        private void ProcessBarSnapshot(ManualTrade trade, BarValue bar)
        {
            ProcessPrice(trade, bar, bar.Open);
            if (trade.IsClosed) return;

            // The extremes have unknown order. Apply the existing stop to
            // the adverse extreme, then apply the new stop to the known close.
            double adverse = ExitQuote(trade, trade.Direction > 0 ? bar.Low : bar.High);
            double favorable = ExitQuote(trade, trade.Direction > 0 ? bar.High : bar.Low);
            if (trade.Direction * (adverse - trade.StopPrice) <= m_TickSize * 1e-6)
                CloseTrade(trade, bar.Number, bar.Time, trade.StopPrice, "protective stop");
            else if (trade.UseProfitTarget && trade.Direction * (favorable - trade.TargetPrice) >= 0)
                CloseTrade(trade, bar.Number, bar.Time, trade.TargetPrice, "one-range target");
            else
            {
                UpdateProtectiveStop(trade, favorable);
                ProcessPrice(trade, bar, bar.Close);
            }
        }

        private void ProcessPrice(ManualTrade trade, BarValue bar, double chartPrice)
        {
            if (trade.IsClosed) return;
            double quote = ExitQuote(trade, chartPrice);
            if (trade.Direction * (quote - trade.StopPrice) <= m_TickSize * 1e-6)
                CloseTrade(trade, bar.Number, bar.Time, quote, "protective stop");
            else if (trade.UseProfitTarget && trade.Direction * (quote - trade.TargetPrice) >= 0)
                CloseTrade(trade, bar.Number, bar.Time, trade.TargetPrice, "one-range target");
            else
                UpdateProtectiveStop(trade, quote);
        }

        private double ExitQuote(ManualTrade trade, double chartPrice)
        {
            return chartPrice - trade.Direction * SpreadAllowanceTicks * m_TickSize;
        }

        private void UpdateProtectiveStop(ManualTrade trade, double exitQuote)
        {
            int direction = trade.Direction;
            double epsilon = m_TickSize * 1e-6;
            if (direction * (exitQuote - trade.BestExitQuote) <= epsilon) return;

            trade.BestExitQuote = exitQuote;
            double drawdown = 2 * trade.RangeTicks * m_TickSize;
            // Cap the loss stop at entry so profitable prices still use the
            // trade's one-range target or completed opposite-color rule.
            double stopProfit = Math.Min(0, direction * (exitQuote - trade.EntryPrice) - drawdown);
            double stop = trade.EntryPrice + direction * stopProfit;
            if (direction * (stop - trade.StopPrice) <= epsilon) return;

            trade.StopPrice = stop;
            if (m_ActiveTrade == trade) PublishDrawings();
        }

        private void CloseTrade(ManualTrade trade, int barNumber,
                                DateTime time, double price, string reason)
        {
            if (trade.IsClosed) return;
            trade.IsClosed = true;
            trade.ExitBar = barNumber;
            trade.ExitTime = time;
            trade.ExitPrice = price;
            trade.ExitReason = reason;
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
            return NetProfitDollars(trade.Direction * (trade.ExitPrice - trade.EntryPrice));
        }

        private double NetProfitDollars(double profitPointsPerContract)
        {
            return Math.Round(profitPointsPerContract * m_BigPointValue * Contracts -
                RoundTripCostDollars, 2, MidpointRounding.AwayFromZero);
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
            ExportTrades(null);
        }

        private void ExportTrades(ManualTrade discardedTrade)
        {
            if (String.IsNullOrWhiteSpace(TradeExportDirectory)) return;

            string temporaryPath = null;
            try
            {
                if (m_TradeExportPath == null)
                {
                    string name = "ManualTrades_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture) +
                        "_" + Guid.NewGuid().ToString("N") + ".csv";
                    m_TradeExportPath = Path.GetFullPath(Path.Combine(TradeExportDirectory, name));
                }

                Directory.CreateDirectory(Path.GetDirectoryName(m_TradeExportPath));
                temporaryPath = m_TradeExportPath + ".tmp";
                File.WriteAllText(temporaryPath, BuildTradeCsv(discardedTrade));
                if (File.Exists(m_TradeExportPath))
                {
                    File.Replace(temporaryPath, m_TradeExportPath, null);
                }
                else
                {
                    File.Move(temporaryPath, m_TradeExportPath);
                    Output.WriteLine("Manual Trading: trade CSV saved to " + m_TradeExportPath);
                }
            }
            catch (Exception error)
            {
                Output.WriteLine("Manual Trading: trade CSV export failed: " + error.Message);
                if (temporaryPath != null)
                {
                    try { File.Delete(temporaryPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private string BuildTradeCsv(ManualTrade discardedTrade)
        {
            var csv = new StringBuilder();
            csv.AppendLine("Contract,Direction,Status,EntryBarIndex,EntryTime,EntrySessionDate,EntryPrice,EntryOpen,EntryHigh,EntryLow," +
                "RangeTicks,TickSize,Contracts,RoundTripCostDollars,ExitMode,ExitBarIndex,ExitTime,ExitSessionDate,ExitPrice,ExitReason,GrossTicks,NetPnlDollars");
            string contract = CsvText(m_TradeExportContract);
            foreach (ManualTrade trade in m_Trades)
            {
                string status = trade.IsClosed ? "Closed" : trade == discardedTrade ? "Discarded" : "Open";
                csv.AppendFormat(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4:yyyy-MM-dd HH:mm:ss.fff},{5:yyyy-MM-dd},{6:R},{7:R},{8:R},{9:R},{10},{11:R},{12},{13:R},{14}",
                    contract, trade.Direction > 0 ? "Long" : "Short", status,
                    trade.EntryBar, trade.EntryTime, trade.SessionDate, trade.EntryPrice,
                    trade.EntryOpen, trade.EntryHigh, trade.EntryLow, trade.RangeTicks, m_TickSize,
                    Contracts, RoundTripCostDollars, trade.UseProfitTarget ? "One-range target" : "Profitable opposite-color close");

                if (trade.IsClosed)
                {
                    double grossTicks = trade.Direction * (trade.ExitPrice - trade.EntryPrice) / m_TickSize;
                    double netDollars = TradeDollars(trade);
                    csv.AppendFormat(CultureInfo.InvariantCulture,
                        ",{0},{1:yyyy-MM-dd HH:mm:ss.fff},{2:yyyy-MM-dd},{3:R},{4},{5:R},{6}",
                        trade.ExitBar, trade.ExitTime, GetSessionDate(trade.ExitTime), trade.ExitPrice,
                        CsvText(trade.ExitReason), grossTicks,
                        Double.IsNaN(netDollars) ? "" : netDollars.ToString("F2", CultureInfo.InvariantCulture));
                }
                else
                {
                    csv.Append(",,,,,,,");
                }
                csv.AppendLine();
            }
            return csv.ToString();
        }

        private static string CsvText(string value)
        {
            return "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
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
            m_ArrowCleanupGeneration++;
            FinishTradeExport();
            ClearTradeDrawings();
            ClearStatus();
            if (m_Registered) { ChartCustomDraw.Unregister(m_Drawer); m_Registered = false; }
        }

        private void ResetTrades()
        {
            m_ArrowCleanupGeneration++;
            FinishTradeExport();
            m_ActiveTrade = null;
            m_Trades.Clear();
            ClearStatus();
            ClearTradeDrawings();
        }

        private void ClearChartDrawings(int? barNumber = null, bool arrowsOnly = false)
        {
            const EDrawingSource source = EDrawingSource.AnyTechOrManual;
            // Snapshot the collections before deleting from the chart.
            var drawings = new List<IDrawObject>();
            drawings.AddRange(DrwArrow.GetArrowObjects(source));
            if (!arrowsOnly)
            {
                drawings.AddRange(DrwTrendLine.GetTrendLineObjects(source));
                drawings.AddRange(DrwText.GetTextObjects(source));
                drawings.AddRange(DrwRectangle.GetRectangleObjects(source));
            }

            IDrawDataEnviroment environment = barNumber.HasValue ? ChartCustomDraw.Environment : null;
            int removed = 0;
            int failed = 0;
            foreach (IDrawObject drawing in drawings)
            {
                try
                {
                    if (!drawing.Exist || IsSessionNavigatorDayBreak(drawing)) continue;
                    if (barNumber.HasValue &&
                        !IsDrawingAnchoredToBar(drawing, environment, barNumber.Value)) continue;
                    if (drawing.Delete()) removed++;
                    else failed++;
                }
                catch (DrawingObjectException)
                {
                    failed++;
                }
            }

            if (!arrowsOnly || removed > 0 || failed > 0)
                Output.WriteLine(string.Format("Manual Trading: removed {0} chart drawing object(s); {1} could not be removed",
                    removed, failed));
        }

        private static bool IsDrawingAnchoredToBar(IDrawObject drawing,
            IDrawDataEnviroment environment, int barNumber)
        {
            if (environment == null || barNumber < 0) return false;

            var text = drawing as ITextObject;
            if (text != null) return IsAnchorOnBar(text.Location, environment, barNumber);

            var arrow = drawing as IArrowObject;
            if (arrow != null) return IsAnchorOnBar(arrow.Location, environment, barNumber);

            var line = drawing as ITrendLineObject;
            if (line != null)
                return IsAnchorOnBar(line.Begin, environment, barNumber) ||
                    IsAnchorOnBar(line.End, environment, barNumber);

            var rectangle = drawing as IRectangleObject;
            return rectangle != null &&
                (IsAnchorOnBar(rectangle.Begin, environment, barNumber) ||
                 IsAnchorOnBar(rectangle.End, environment, barNumber));
        }

        private static bool IsAnchorOnBar(ChartPoint anchor, IDrawDataEnviroment environment, int barNumber)
        {
            // Resolve the drawing's position using MultiCharts' chart mapping
            // so bars that share a timestamp still have distinct columns.
            float x = environment.ChartPoint2Point(anchor).X;
            return !Single.IsNaN(x) && !Single.IsInfinity(x) &&
                x > Int32.MinValue && x < Int32.MaxValue &&
                environment.PointX2BarIndex((int)Math.Round(x)) == (uint)barNumber;
        }

        private static bool IsSessionNavigatorDayBreak(IDrawObject drawing)
        {
            // Match the markers produced by RangeSessionNavigator, including
            // those already on the chart from an earlier build.
            var line = drawing as ITrendLineObject;
            if (line != null)
            {
                return line.Style == ETLStyle.ToolDashed && line.Size == 1 &&
                    line.ExtLeft && line.ExtRight && line.AnchorToBars &&
                    line.Color.ToArgb() == Color.FromArgb(70, 70, 70).ToArgb() &&
                    line.Begin.Time == line.End.Time;
            }

            var label = drawing as ITextObject;
            if (label == null || label.Size != 10 || label.HStyle != ETextStyleH.Right ||
                label.VStyle != ETextStyleV.Above || label.Color.ToArgb() != Color.DarkViolet.ToArgb())
                return false;

            DateTime time = label.Location.Time;
            string day = time.ToString("ddd", CultureInfo.InvariantCulture).ToUpperInvariant();
            return label.Text == day + ": " + time.ToString("M/d/yy");
        }

        private void FinishTradeExport()
        {
            if (m_Trades.Count > 0) ExportTrades(m_ActiveTrade);
            m_TradeExportPath = null;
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
                        Color arrowColor = mark.Direction > 0 ? Color.DarkBlue : Color.Red;
                        if (mark.Closed) {
                            PointF exit;
                            if (TryPoint(context, mark.ExitBar, mark.ExitPrice, false, out exit)) {
                                Color color = mark.Direction * (mark.ExitPrice - mark.EntryPrice) >= 0 ? Color.Green : Color.Red;
                                using (var pen = new Pen(color, 1.5f)) {
                                    pen.DashStyle = DashStyle.Dash;
                                    graphics.DrawLine(pen, entry, exit);
                                }
                                DrawArrow(graphics, exit, false, arrowColor);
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
                        DrawArrow(graphics, entry, true, arrowColor);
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

            private static void DrawArrow(Graphics graphics, PointF tip, bool entry, Color color)
            {
                const float headLength = 12;
                const float headHalfHeight = 7;
                const float shaftLength = 8;
                const float shaftHalfHeight = 2;
                float direction = entry ? 1 : -1;
                float baseX = tip.X - direction * headLength;
                float tailX = baseX - direction * shaftLength;
                using (var brush = new SolidBrush(color)) {
                    graphics.FillPolygon(brush, new[] {
                        tip,
                        new PointF(baseX, tip.Y - headHalfHeight),
                        new PointF(baseX, tip.Y - shaftHalfHeight),
                        new PointF(tailX, tip.Y - shaftHalfHeight),
                        new PointF(tailX, tip.Y + shaftHalfHeight),
                        new PointF(baseX, tip.Y + shaftHalfHeight),
                        new PointF(baseX, tip.Y + headHalfHeight)
                    });
                }
            }
        }
    }
}
