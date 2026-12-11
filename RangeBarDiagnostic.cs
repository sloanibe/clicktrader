using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Globalization;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // Standalone read-only diagnostic companion for the range-bar strategies.
    // Alt+D + left-click a bar to see every relevant PB/EMA gate for that bar.
    // Alt+A + left-click exports all captured chart bars when no selection is in progress.
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    [MouseEvents(true)]
    public class RangeBarDiagnostic : IndicatorObject
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        private const int FastEmaLength = 8;
        private const int SlowEmaLength = 24;
        private const int TrendEmaLength = 50;
        private const int SlopeBars = 3;
        private const int SlopeLookbackBars = 6;
        private const int BasePinBarRangeTicks = 5;
        private const int PBSlowEmaPersistenceBars = 4;
        private const double PBMinimumSeparationTicks = 3.0;
        private const double PBMinimumFastSlopeDegrees = 20.0;
        private const double Ema8MinimumSeparationTicks = 4.0;
        private const double Ema8MinimumFastSlopeDegrees = 39.0;
        private const double Ema8MinimumSlowSlopeDegrees = 39.0;
        private const double Ema8StrongOneBarFastSlopeDegrees = 50.0;
        private const double Ema8StrongOneBarSlowSlopeDegrees = 40.0;
        private const double Ema8StrongOneBarTrendSlopeDegrees = 30.0;
        private const double Ema8StrongOneBarRecoveryFraction = 0.75;
        private const double Ema8MinimumPenetrationTicks = 1.0;
        private const double Ema8MaximumPenetrationTicks = 4.5;
        private const double Ema24MinimumCurrentSeparationTicks = 1.5;
        private const double Ema24MinimumBestSeparationTicks = 2.0;
        private const double Ema24MinimumSlowSlopeDegrees = 20.0;
        private const double Ema24MinimumCurrentSlowSlopeDegrees = 15.0;
        private const double Ema24MinimumFanGapBarFraction = 0.475;
        private const double Ema24TouchToleranceTicks = 1.0;
        private const int ProfilePersistenceBars = 4;
        private const double ProfileMinFastSlowSeparationTicks = 3.0;
        private const double ProfileMinSlowTrendSeparationTicks = 2.0;
        private const double ProfileMinFastTrendSeparationTicks = 5.0;
        private const double ProfileMinFastSlopeDegrees = 20.0;
        private const double ProfileMinSlowSlopeDegrees = 20.0;
        private const double ProfileMinTrendSlopeDegrees = 10.0;
        private const double ProfileMaximumCompressionTicks = 1.0;
        private const double StrongContinuationFastSlopeDegrees = 45.0;
        private const double StrongContinuationSlowSlopeDegrees = 40.0;
        private const double StrongContinuationTrendSlopeDegrees = 20.0;
        private const double StrongContinuationSeparationTicks = 4.5;
        private const double Ema50TouchToleranceTicks = 0.75;
        private const double Ema50MinimumRecentTrendSlopeDegrees = 12.0;
        private const int Ema50TrendSlopeLookbackBars = 3;
        private const double Ema50MinimumSlowTrendSeparationBarFraction = 0.48;
        private const int MaximumPerBarDetailsInWindow = 25;

        private XAverage m_FastEMA;
        private XAverage m_SlowEMA;
        private XAverage m_TrendEMA;
        private readonly Selective824WilderRsi m_SelectiveRsi = new Selective824WilderRsi();
        // Range bars can legitimately share an exchange timestamp.  Bar number
        // is the unique identity; using the timestamp as a dictionary key
        // silently discarded one of those bars and made a selected range omit
        // the very bar being inspected.
        private readonly Dictionary<int, DiagnosticSnapshot> m_SnapshotsByBar =
            new Dictionary<int, DiagnosticSnapshot>();
        private Form m_DiagnosticWindow;
        private TextBox m_DiagnosticText;
        private TextBox m_NotesText;
        private Button m_SaveNotesButton;
        private ITextObject m_FirstSelectionNotice;
        private ITextObject m_CompletionNotice;
        private DateTime m_FirstSelectionTime = DateTime.MinValue;
        private DateTime m_SecondSelectionTime = DateTime.MinValue;
        private List<DiagnosticSnapshot> m_ActiveRangeSnapshots;
        private Dictionary<int, ManualTradeAnnotation> m_ActiveRangeManualByBar;
        private string m_ActiveRangeManualSource = "";
        private string m_ActiveRangeReport = "";
        private string m_ActiveRangeExportPath = "";

        [Input] public string ExportDirectory { get; set; }
        [Input] public string ManualTradeDirectory { get; set; }
        [Input] public string ManualTradeFile { get; set; }
        // Forward outcomes are deliberately measured from the signal-bar close
        // and begin on the next completed range bar.  This makes the exported
        // labels deterministic from OHLC data; they are research labels, not
        // a claim about an intrabar live-order fill.
        [Input] public int OutcomeHorizonBars { get; set; }
        [Input] public double OutcomeTargetTicks { get; set; }
        [Input] public double OutcomeStopTicks { get; set; }

        // Match these inputs to RangeBarEMA824SelectiveBounce on the chart.
        // This standalone diagnostic recomputes the same completed-bar rules.
        [Input] public int Selective824StartTime { get; set; }
        [Input] public int Selective824EndTime { get; set; }
        [Input] public double Selective824Minimum8SeparationTicks { get; set; }
        [Input] public double Selective824Minimum24SlopeDegrees { get; set; }
        [Input] public double Selective824MinimumCurrent8SlopeDegrees { get; set; }
        [Input] public bool Selective824Use8RsiFilter { get; set; }
        [Input] public int Selective824RsiLength { get; set; }
        [Input] public double Selective824Minimum8DirectionalRsi { get; set; }

        private class DiagnosticSnapshot
        {
            public int BarNumber;
            public DateTime Time;
            public double Open, High, Low, Close;
            public double FastEma, SlowEma, TrendEma;
            public double FastSlope, SlowSlope, TrendSlope;
            public double Separation824, Separation850, Separation2450;
            public int TrendDirection;
            public double RangeTicks;
            public double LowToEma8Ticks, HighToEma8Ticks, CloseToEma8Ticks;
            public double LowToEma24Ticks, HighToEma24Ticks, CloseToEma24Ticks;
            public double LowToEma50Ticks, HighToEma50Ticks, CloseToEma50Ticks;
            public bool CrossesEma8, CrossesEma24, CrossesEma50;
            public bool BullishOrder, BearishOrder;
            public bool CompactShortPB, CompactLongPB, GeneralPB;
            public bool Ema8Bounce, Ema24Bounce, Ema50Bounce;
            public int Selective824Signal;
            public double Selective824Rsi;
            public string GeneralPBDetail;
            public string Report;
        }

        private sealed class ManualTradeRecord
        {
            public int TradeId;
            public string Contract;
            public string Direction;
            public string Status;
            public int EntryBarIndex;
            public DateTime EntryTime;
            public double EntryPrice, EntryOpen, EntryHigh, EntryLow;
            public string ExitMode;
            public bool HasExit;
            public int ExitBarIndex;
            public DateTime ExitTime;
            public double ExitPrice;
            public string ExitReason;
            public bool HasGrossTicks;
            public double GrossTicks;
            public bool HasNetPnlDollars;
            public double NetPnlDollars;
            public int MatchedEntryBarNumber = -1;
            public int MatchedExitBarNumber = -1;
        }

        private sealed class ManualTradeAnnotation
        {
            public ManualTradeRecord Trade;
            public string EventType;
        }

        public RangeBarDiagnostic(object ctx) : base(ctx)
        {
            ExportDirectory = @"C:\rangebar_diagnostics";
            ManualTradeDirectory = @"C:\rangebar_diagnostics\manual_trades";
            ManualTradeFile = "";
            OutcomeHorizonBars = 12;
            OutcomeTargetTicks = 5.0;
            OutcomeStopTicks = 10.0;
            Selective824StartTime = 645;
            Selective824EndTime = 1400;
            Selective824Minimum8SeparationTicks = 11.0;
            Selective824Minimum24SlopeDegrees = 30.0;
            Selective824MinimumCurrent8SlopeDegrees = 40.0;
            Selective824Use8RsiFilter = true;
            Selective824RsiLength = 28;
            Selective824Minimum8DirectionalRsi = 60.0;
        }

        protected override void Create()
        {
            m_FastEMA = new XAverage(this);
            m_SlowEMA = new XAverage(this);
            m_TrendEMA = new XAverage(this);
        }

        protected override void StartCalc()
        {
            ValidateSelective824Settings();
            m_SelectiveRsi.Reset(Selective824RsiLength);
            m_SnapshotsByBar.Clear();
            m_FirstSelectionTime = DateTime.MinValue;
            m_SecondSelectionTime = DateTime.MinValue;
            m_ActiveRangeSnapshots = null;
            m_ActiveRangeManualByBar = null;
            m_ActiveRangeManualSource = "";
            m_ActiveRangeReport = "";
            m_ActiveRangeExportPath = "";
            ClearFirstSelectionNotice();
            ClearCompletionNotice();
            m_FastEMA.Length = FastEmaLength;
            m_FastEMA.Price = Bars.Close;
            m_SlowEMA.Length = SlowEmaLength;
            m_SlowEMA.Price = Bars.Close;
            m_TrendEMA.Length = TrendEmaLength;
            m_TrendEMA.Price = Bars.Close;
        }

        protected override void CalcBar()
        {
            // The visual bounce indicators decide only when a range bar has
            // completed. Recording forming-bar values here could associate a
            // later click with a partial state that never produced a signal.
            if (Bars.Status != EBarState.Close) return;
            m_SelectiveRsi.Update(Bars.CurrentBar, Bars.Close[0]);
            if (Bars.CurrentBar < SlopeBars + SlopeLookbackBars) return;
            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (tickSize <= 0) tickSize = 0.25;
            int selectiveSignal = EvaluateSelective824(tickSize);
            string report = BuildReport(tickSize, selectiveSignal);
            m_SnapshotsByBar[Bars.CurrentBar] = BuildSnapshot(tickSize, report, selectiveSignal);
        }

        protected override void OnMouseEvent(MouseClickArgs arg)
        {
            if (arg.buttons != MouseButtons.Left || !IsAltHeld(arg.keys))
                return;

            if (IsAHeld(arg.keys))
            {
                if (m_FirstSelectionTime != DateTime.MinValue)
                {
                    ShowDiagnosticWindow("A range selection is in progress. Alt+D-left-click " +
                        "the last bar to export that range before exporting the full chart.",
                        "Range Bar Diagnostic");
                    return;
                }
                ClearFirstSelectionNotice();
                ClearCompletionNotice();
                ClearActiveRange();
                string exportPath;
                string report = BuildRangeReport(DateTime.MinValue, DateTime.MaxValue,
                    true, out exportPath);
                ShowDiagnosticWindow(report, "Range Bar Diagnostic: Full Chart");
                return;
            }
            if (!IsDHeld(arg.keys)) return;

            DiagnosticSnapshot snapshot = FindSnapshotAt(arg.point.Time, arg.point.Price);
            if (snapshot == null)
            {
                ShowDiagnosticWindow("No diagnostic was captured for this bar. " +
                    "Click a completed bar after the chart has recalculated.",
                    "Range Bar Diagnostic");
                return;
            }

            if (m_FirstSelectionTime == DateTime.MinValue)
            {
                m_FirstSelectionTime = snapshot.Time;
                ClearActiveRange();
                ClearCompletionNotice();
                ShowFirstSelectionNotice(snapshot.Time, arg.point.Price);
                return;
            }

            if (m_SecondSelectionTime == DateTime.MinValue)
            {
                m_SecondSelectionTime = snapshot.Time;
                ClearFirstSelectionNotice();
                ShowCompletionNotice(snapshot.Time, arg.point.Price);
                string exportPath;
                string rangeReport = BuildRangeReport(m_FirstSelectionTime,
                                                       m_SecondSelectionTime,
                                                       out exportPath);
                // The range is complete. Keep its report available for notes,
                // but reset click-selection state so the next Alt+D click can
                // immediately begin a fresh range.
                m_FirstSelectionTime = DateTime.MinValue;
                m_SecondSelectionTime = DateTime.MinValue;
                ShowDiagnosticWindow(rangeReport,
                    "Range Bar Diagnostic: Selected Range");
                return;
            }
        }

        // Mouse events identify a chart point by time and price, not bar
        // number.  When several range bars have the same time, choose the
        // clicked bar by its price proximity while retaining every bar in the
        // diagnostic store.
        private DiagnosticSnapshot FindSnapshotAt(DateTime time, double price)
        {
            DiagnosticSnapshot closest = null;
            double closestDistance = Double.MaxValue;
            foreach (KeyValuePair<int, DiagnosticSnapshot> entry in m_SnapshotsByBar)
            {
                DiagnosticSnapshot candidate = entry.Value;
                if (candidate.Time != time) continue;
                double distance = price < candidate.Low ? candidate.Low - price :
                                  price > candidate.High ? price - candidate.High : 0;
                if (distance < closestDistance ||
                    (distance == closestDistance &&
                     (closest == null || candidate.BarNumber > closest.BarNumber)))
                {
                    closest = candidate;
                    closestDistance = distance;
                }
            }
            return closest;
        }

        private bool IsAHeld(Keys eventKeys)
        {
            if ((eventKeys & Keys.KeyCode) == Keys.A) return true;
            try { return (GetAsyncKeyState((int)Keys.A) & 0x8000) != 0; }
            catch { return false; }
        }

        private bool IsDHeld(Keys eventKeys)
        {
            if ((eventKeys & Keys.KeyCode) == Keys.D) return true;
            try { return (GetAsyncKeyState((int)Keys.D) & 0x8000) != 0; }
            catch { return false; }
        }

        private bool IsAltHeld(Keys eventKeys)
        {
            if ((eventKeys & Keys.Alt) == Keys.Alt) return true;
            try { return (GetAsyncKeyState((int)Keys.Menu) & 0x8000) != 0; }
            catch { return false; }
        }

        private void ValidateSelective824Settings()
        {
            Selective824Rules.ValidateConfirmations(Selective824MinimumCurrent8SlopeDegrees,
                Selective824RsiLength, Selective824Minimum8DirectionalRsi);
            if (!Selective824Rules.ValidTime(Selective824StartTime) ||
                !Selective824Rules.ValidTime(Selective824EndTime) || Selective824StartTime >= Selective824EndTime)
                throw new ArgumentException("Selective824 times must be HHmm, with start before end on the same day.");
            if (Double.IsNaN(Selective824Minimum8SeparationTicks) || Double.IsInfinity(Selective824Minimum8SeparationTicks) ||
                Selective824Minimum8SeparationTicks < 4)
                throw new ArgumentException("Selective824Minimum8SeparationTicks must be at least four ticks.");
            if (Double.IsNaN(Selective824Minimum24SlopeDegrees) || Double.IsInfinity(Selective824Minimum24SlopeDegrees) ||
                Selective824Minimum24SlopeDegrees < 0 || Selective824Minimum24SlopeDegrees >= 90)
                throw new ArgumentException("Selective824Minimum24SlopeDegrees must be in [0, 90).");
        }

        private int EvaluateSelective824(double tickSize)
        {
            if (Bars.Status != EBarState.Close) return 0;
            m_SelectiveRsi.Update(Bars.CurrentBar, Bars.Close[0]);
            if (Bars.CurrentBar < 10) return 0;
            double[] fast = new double[10], slow = new double[10];
            for (int back = 0; back < 10; back++)
            {
                fast[back] = m_FastEMA[back];
                slow[back] = m_SlowEMA[back];
            }
            int signal = Selective824Rules.Evaluate(fast, slow, tickSize,
                Bars.Open[0], Bars.Low[0], Bars.High[0], Bars.Close[0],
                Bars.Low[1], Bars.Low[2], Bars.High[1], Bars.High[2], Bars.Time[0],
                Selective824StartTime, Selective824EndTime,
                Selective824Minimum8SeparationTicks, Selective824Minimum24SlopeDegrees);
            return Selective824Rules.ApplyConfirmations(signal, fast, tickSize, m_SelectiveRsi.Value,
                Selective824MinimumCurrent8SlopeDegrees, Selective824Use8RsiFilter, Selective824Minimum8DirectionalRsi);
        }

        private static string Selective824Sources(int signal)
        {
            int sources = Math.Abs(signal);
            return sources == 1 ? "8" : sources == 2 ? "24" : sources == 3 ? "8+24" : "NONE";
        }

        private void AppendSelective824Report(StringBuilder text, int signal)
        {
            text.AppendLine("RANGEBAR-8-24 EMA SELECTIVE BOUNCE");
            text.AppendFormat(CultureInfo.InvariantCulture,
                "Chart-time window {0:0000}-{1:0000} (end exclusive); current 8/24 gap >= {2:F2}t for EMA8; " +
                "current three-bar EMA24 slope >= {3:F2} degrees in trade direction, with baseline gates retained.\n",
                Selective824StartTime, Selective824EndTime,
                Selective824Minimum8SeparationTicks, Selective824Minimum24SlopeDegrees);
            text.AppendFormat(CultureInfo.InvariantCulture,
                "Current three-bar EMA8 slope >= {0:F2} degrees for BOTH sources; EMA8 RSI filter {1}, " +
                "Wilder length {2}, directional RSI >= {3:F2} (long >= {3:F2}, short <= {4:F2}).\n",
                Selective824MinimumCurrent8SlopeDegrees, Selective824Use8RsiFilter ? "ON" : "OFF",
                Selective824RsiLength, Selective824Minimum8DirectionalRsi, 100 - Selective824Minimum8DirectionalRsi);
            text.AppendLine("Current Wilder RSI: " + (Double.IsNaN(m_SelectiveRsi.Value) ? "WARMING UP" :
                m_SelectiveRsi.Value.ToString("F4", CultureInfo.InvariantCulture)));
            text.AppendFormat("Selective 8: [{0}] | Selective 24: [{1}] | Direction: {2} | Sources: {3} | Signal: {4}\n",
                Pass((Math.Abs(signal) & 1) != 0), Pass((Math.Abs(signal) & 2) != 0),
                DirectionName(Math.Sign(signal)), Selective824Sources(signal), signal);
            text.AppendLine("Recomputed from the chart's completed bars using matching indicator inputs; no daily signal limit.");
        }

        private string BuildReport(double tickSize, int selectiveSignal)
        {
            StringBuilder text = new StringBuilder();
            int direction = GetUnarmedPBDisplayDirection(tickSize);
            int emaDirection = GetTrendDirection();
            double fastSlope = GetAngle(m_FastEMA[0], m_FastEMA[SlopeBars],
                                        SlopeBars, tickSize);
            double slowSlope = GetAngle(m_SlowEMA[0], m_SlowEMA[SlopeBars],
                                        SlopeBars, tickSize);
            double trendSlope = GetAngle(m_TrendEMA[0], m_TrendEMA[SlopeBars],
                                         SlopeBars, tickSize);
            double separation = Math.Abs(m_FastEMA[0] - m_SlowEMA[0]) / tickSize;

            text.AppendLine("RANGE BAR DIAGNOSTIC");
            text.AppendFormat("OHLC: {0:F2} / {1:F2} / {2:F2} / {3:F2} [{4}]\n",
                Bars.Open[0], Bars.High[0], Bars.Low[0], Bars.Close[0],
                BodyName());
            text.AppendFormat("8 / 24 / 50 EMA: {0:F2} / {1:F2} / {2:F2} | context: {3}\n",
                m_FastEMA[0], m_SlowEMA[0], m_TrendEMA[0], DirectionName(emaDirection));
            text.AppendFormat("8/24 separation: {0:F2}t | slopes 8/24/50: {1:F1}° / " +
                "{2:F1}° / {3:F1}°\n\n", separation, fastSlope, slowSlope,
                trendSlope);

            AppendSelective824Report(text, selectiveSignal);
            text.AppendLine();
            AppendPBReport(text, direction, separation, fastSlope, tickSize);
            text.AppendLine();
            AppendEma8Report(text, emaDirection, separation, tickSize);
            text.AppendLine();
            AppendEma24Report(text, emaDirection, separation, tickSize);
            text.AppendLine();
            AppendEma50Report(text, tickSize);
            text.AppendLine();
            AppendEma50BounceReport(text, tickSize);
            text.AppendLine();
            AppendTradeProfileReport(text, tickSize);
            text.AppendLine();
            text.AppendLine("Note: this indicator diagnoses completed-bar rules only. " +
                            "Live order arming, chart-side direction, and an active " +
                            "virtual-trade lock are strategy/display state, not bar filters.");
            return text.ToString();
        }

        private DiagnosticSnapshot BuildSnapshot(double tickSize, string report, int selectiveSignal)
        {
            DiagnosticSnapshot result = new DiagnosticSnapshot();
            result.BarNumber = Bars.CurrentBar;
            result.Time = Bars.Time[0];
            result.Open = Bars.Open[0]; result.High = Bars.High[0];
            result.Low = Bars.Low[0]; result.Close = Bars.Close[0];
            result.FastEma = m_FastEMA[0]; result.SlowEma = m_SlowEMA[0];
            result.TrendEma = m_TrendEMA[0];
            result.FastSlope = GetAngle(m_FastEMA[0], m_FastEMA[SlopeBars],
                                        SlopeBars, tickSize);
            result.SlowSlope = GetAngle(m_SlowEMA[0], m_SlowEMA[SlopeBars],
                                        SlopeBars, tickSize);
            result.TrendSlope = GetAngle(m_TrendEMA[0], m_TrendEMA[SlopeBars],
                                         SlopeBars, tickSize);
            result.Separation824 = Math.Abs(result.FastEma - result.SlowEma) /
                                    tickSize;
            result.Separation850 = (result.FastEma - result.TrendEma) / tickSize;
            result.Separation2450 = (result.SlowEma - result.TrendEma) / tickSize;
            result.BullishOrder = result.FastEma > result.SlowEma &&
                                  result.SlowEma > result.TrendEma;
            result.BearishOrder = result.FastEma < result.SlowEma &&
                                  result.SlowEma < result.TrendEma;
            result.TrendDirection = result.FastEma > result.SlowEma ? 1 :
                                    result.FastEma < result.SlowEma ? -1 : 0;
            result.RangeTicks = Math.Abs(result.High - result.Low) / tickSize;
            result.LowToEma8Ticks = (result.Low - result.FastEma) / tickSize;
            result.HighToEma8Ticks = (result.High - result.FastEma) / tickSize;
            result.CloseToEma8Ticks = (result.Close - result.FastEma) / tickSize;
            result.LowToEma24Ticks = (result.Low - result.SlowEma) / tickSize;
            result.HighToEma24Ticks = (result.High - result.SlowEma) / tickSize;
            result.CloseToEma24Ticks = (result.Close - result.SlowEma) / tickSize;
            result.LowToEma50Ticks = (result.Low - result.TrendEma) / tickSize;
            result.HighToEma50Ticks = (result.High - result.TrendEma) / tickSize;
            result.CloseToEma50Ticks = (result.Close - result.TrendEma) / tickSize;
            result.CrossesEma8 = result.Low <= result.FastEma && result.High >= result.FastEma;
            result.CrossesEma24 = result.Low <= result.SlowEma && result.High >= result.SlowEma;
            result.CrossesEma50 = result.Low <= result.TrendEma && result.High >= result.TrendEma;
            result.Report = report;
            result.Selective824Signal = selectiveSignal;
            result.Selective824Rsi = m_SelectiveRsi.Value;

            int tail, body;
            result.CompactShortPB = IsCompactPBContinuationValid(-1, tickSize);
            result.CompactLongPB = IsCompactPBContinuationValid(1, tickSize);

            int direction = GetUnarmedPBDisplayDirection(tickSize);
            bool normalShape = TryGetPBShape(direction, tickSize, out tail, out body);
            bool twoPriorCloses = HasTwoPriorPBTrendCloses(direction);
            bool priorDirection = HasPriorPBTrendDirection(direction);
            bool directionalFastSlope = HasDirectionalFastEmaSlopeForThreeBars(direction);
            bool tailOnFastSide = IsCompletedPinBarTailOnFastEmaSide(direction);
            bool emaOrder = IsPB1EmaOrderValid(direction);
            bool trendFilter = IsPB1TrendFilterValid(direction, tickSize);
            bool emaFan = HasRequiredEmaFan(direction, tickSize);
            bool openSide = direction > 0 ? Bars.Open[0] > result.SlowEma :
                            direction < 0 && Bars.Open[0] < result.SlowEma;
            bool leadIn = HasPBLeadInStructure(direction);
            bool strongContinuation = IsStrongTrendContinuationValid(direction, tickSize);
            // PB1/PB0 are evaluated only by the compact path above.  The
            // regular PB path is PB2+ and follows RangePBBounce exactly.
            result.GeneralPB = normalShape &&
                               body > GetPB1BodyTicks(tickSize) && twoPriorCloses &&
                               priorDirection && directionalFastSlope &&
                               tailOnFastSide && emaOrder && trendFilter &&
                               emaFan &&
                               (leadIn || strongContinuation) && openSide;
            result.GeneralPBDetail = string.Format(
                "shape PB2+ {0}; two prior closes {1}; prior direction {2}; " +
                "8 slope sequence {3}; tail side {4}; order {5}; trend {6}; " +
                "EMA fan / half-bar gaps {7}; lead-in {8}; strong continuation {9}; open side {10}",
                Pass(normalShape && body > GetPB1BodyTicks(tickSize)),
                Pass(twoPriorCloses),
                Pass(priorDirection), Pass(directionalFastSlope),
                Pass(tailOnFastSide), Pass(emaOrder), Pass(trendFilter),
                Pass(emaFan), Pass(leadIn), Pass(strongContinuation),
                Pass(openSide));

            // PB display direction is inferred from its own continuation
            // rules; EMA bounce diagnostics must instead follow current
            // 8/24 order.
            int emaDirection = GetTrendDirection();
            double bestFast = GetBestDirectionalSlope(m_FastEMA, emaDirection, tickSize);
            double bestSlow = GetBestDirectionalSlope(m_SlowEMA, emaDirection, tickSize);
            double currentFast = GetAngle(m_FastEMA[0], m_FastEMA[SlopeBars],
                                          SlopeBars, tickSize);
            double lead = emaDirection > 0 ? bestFast - bestSlow :
                          emaDirection < 0 ? Math.Abs(bestFast) - Math.Abs(bestSlow) : 0;
            bool crossesFast = Bars.Low[0] <= result.FastEma && Bars.High[0] >= result.FastEma;
            double rawPenetration = emaDirection > 0 ? (result.FastEma - Bars.Low[0]) / tickSize :
                                    emaDirection < 0 ? (Bars.High[0] - result.FastEma) / tickSize : 0;
            double penetration = Math.Round(rawPenetration * 2.0) / 2.0;
            bool shallowTouch = crossesFast && rawPenetration >= 0 &&
                                rawPenetration < Ema8MinimumPenetrationTicks;
            bool fastSlope = emaDirection > 0 ? bestFast >= Ema8MinimumFastSlopeDegrees :
                             emaDirection < 0 && bestFast <= -Ema8MinimumFastSlopeDegrees;
            bool slowSlope = emaDirection > 0 ? bestSlow >= Ema8MinimumSlowSlopeDegrees :
                             emaDirection < 0 && bestSlow <= -Ema8MinimumSlowSlopeDegrees;
            bool closeFastSide = emaDirection > 0 ? Bars.Close[0] >= result.FastEma :
                                 emaDirection < 0 && Bars.Close[0] <= result.FastEma;
            bool color = emaDirection > 0 ? Bars.Close[0] >= Bars.Open[0] :
                         emaDirection < 0 && Bars.Close[0] <= Bars.Open[0];
            result.Ema8Bounce = emaDirection != 0 &&
                result.Separation824 >= Ema8MinimumSeparationTicks && fastSlope && slowSlope &&
                crossesFast &&
                ((penetration >= Ema8MinimumPenetrationTicks &&
                  penetration <= Ema8MaximumPenetrationTicks) || shallowTouch) &&
                HasRequiredEma8OrderAndGap(emaDirection, tickSize) &&
                closeFastSide && color &&
                GetLocalDisplacement(emaDirection, tickSize) >= 1.0;

            double bestSeparation = GetBestDirectionalSeparation(emaDirection, tickSize);
            double currentSlowSlope = GetAngle(m_SlowEMA[0], m_SlowEMA[SlopeBars],
                                                SlopeBars, tickSize);
            double slowGap = result.SlowEma < Bars.Low[0]
                ? (Bars.Low[0] - result.SlowEma) / tickSize
                : result.SlowEma > Bars.High[0]
                    ? (result.SlowEma - Bars.High[0]) / tickSize : 0;
            bool closeSlowSide = emaDirection > 0 ? Bars.Close[0] > result.SlowEma :
                                 emaDirection < 0 && Bars.Close[0] < result.SlowEma;
            result.Ema24Bounce = emaDirection != 0 &&
                result.Separation824 >= Ema24MinimumCurrentSeparationTicks &&
                bestSeparation >= Ema24MinimumBestSeparationTicks &&
                (emaDirection > 0 ? bestSlow >= Ema24MinimumSlowSlopeDegrees :
                 bestSlow <= -Ema24MinimumSlowSlopeDegrees) &&
                (emaDirection > 0 ? currentSlowSlope >= Ema24MinimumCurrentSlowSlopeDegrees :
                 currentSlowSlope <= -Ema24MinimumCurrentSlowSlopeDegrees) &&
                slowGap <= Ema24TouchToleranceTicks && closeSlowSide && color &&
                HasRequired24EmaFan(emaDirection, tickSize);
            result.Ema50Bounce = IsFiftyEmaBounce(tickSize);
            return result;
        }

        private string BuildRangeReport(DateTime firstTime, DateTime secondTime,
                                        out string exportPath)
        {
            return BuildRangeReport(firstTime, secondTime, false, out exportPath);
        }

        private string BuildRangeReport(DateTime firstTime, DateTime secondTime,
                                        bool fullChart, out string exportPath)
        {
            DateTime start = firstTime <= secondTime ? firstTime : secondTime;
            DateTime end = firstTime <= secondTime ? secondTime : firstTime;
            List<DiagnosticSnapshot> snapshots = new List<DiagnosticSnapshot>();
            foreach (KeyValuePair<int, DiagnosticSnapshot> entry in m_SnapshotsByBar)
            {
                if (entry.Value.Time >= start && entry.Value.Time <= end)
                    snapshots.Add(entry.Value);
            }
            snapshots.Sort(delegate(DiagnosticSnapshot left, DiagnosticSnapshot right) {
                int byTime = left.Time.CompareTo(right.Time);
                return byTime != 0 ? byTime : left.BarNumber.CompareTo(right.BarNumber);
            });

            if (fullChart && snapshots.Count > 0)
            {
                start = snapshots[0].Time;
                end = snapshots[snapshots.Count - 1].Time;
            }

            StringBuilder text = new StringBuilder();
            text.AppendLine(fullChart ? "RANGE BAR DIAGNOSTIC: FULL CHART" :
                "RANGE BAR DIAGNOSTIC: SELECTED RANGE");
            if (fullChart)
                text.AppendLine("Includes all captured completed bars loaded on this chart, " +
                    "including off-screen bars. Initial warm-up and forming bars are excluded.");
            text.AppendFormat("Start: {0} | End: {1} | Bars: {2}\n\n",
                start.ToString("yyyy-MM-dd HH:mm:ss.fff"), end.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                snapshots.Count);
            if (snapshots.Count == 0)
            {
                exportPath = "";
                text.AppendLine("No completed diagnostic bars were found " +
                    (fullChart ? "on this chart." : "in this selection."));
                return text.ToString();
            }

            int bullish = 0, bearish = 0, compactShort = 0, compactLong = 0;
            int generalPB = 0, ema8 = 0, ema24 = 0, ema50 = 0;
            int selectiveTotal = 0, selective8 = 0, selective24 = 0, selectiveLong = 0, selectiveShort = 0;
            foreach (DiagnosticSnapshot snapshot in snapshots)
            {
                if (snapshot.BullishOrder) bullish++;
                if (snapshot.BearishOrder) bearish++;
                if (snapshot.CompactShortPB) compactShort++;
                if (snapshot.CompactLongPB) compactLong++;
                if (snapshot.GeneralPB) generalPB++;
                if (snapshot.Ema8Bounce) ema8++;
                if (snapshot.Ema24Bounce) ema24++;
                if (snapshot.Ema50Bounce) ema50++;
                if (snapshot.Selective824Signal != 0) selectiveTotal++;
                if ((Math.Abs(snapshot.Selective824Signal) & 1) != 0) selective8++;
                if ((Math.Abs(snapshot.Selective824Signal) & 2) != 0) selective24++;
                if (snapshot.Selective824Signal > 0) selectiveLong++;
                if (snapshot.Selective824Signal < 0) selectiveShort++;
            }
            text.AppendLine("EMA PROFILE SUMMARY");
            text.AppendFormat("8 slope min/avg/max: {0}\n", FormatRange(snapshots, 0));
            text.AppendFormat("24 slope min/avg/max: {0}\n", FormatRange(snapshots, 1));
            text.AppendFormat("50 slope min/avg/max: {0}\n", FormatRange(snapshots, 2));
            text.AppendFormat("8/24 separation min/avg/max: {0}\n", FormatRange(snapshots, 3));
            text.AppendFormat("8/50 separation min/avg/max: {0}\n", FormatRange(snapshots, 4));
            text.AppendFormat("24/50 separation min/avg/max: {0}\n", FormatRange(snapshots, 5));
            text.AppendFormat("8>24>50: {0}/{1} | 8<24<50: {2}/{1}\n", bullish,
                snapshots.Count, bearish);
            text.AppendFormat("Signals: compact long PB {0}, compact short PB {1}, " +
                "general PB {2}, 8 EMA {3}, 24 EMA {4}, 50 EMA {5}\n\n", compactLong,
                compactShort, generalPB, ema8, ema24, ema50);
            text.AppendFormat("RangeBar-8-24 EMA Selective Bounce: {0} unique signal bars; EMA8 {1}, EMA24 {2}; long {3}, short {4}\n",
                selectiveTotal, selective8, selective24, selectiveLong, selectiveShort);
            text.AppendFormat(CultureInfo.InvariantCulture,
                "Selective settings: StartTime={0}, EndTime={1} exclusive, Minimum8SeparationTicks={2}, Minimum24SlopeDegrees={3}\n\n",
                Selective824StartTime, Selective824EndTime, Selective824Minimum8SeparationTicks, Selective824Minimum24SlopeDegrees);
            text.AppendFormat(CultureInfo.InvariantCulture,
                "Selective confirmations: MinimumCurrent8SlopeDegrees={0}, Use8RsiFilter={1}, RsiLength={2}, Minimum8DirectionalRsi={3}\n\n",
                Selective824MinimumCurrent8SlopeDegrees, Selective824Use8RsiFilter, Selective824RsiLength, Selective824Minimum8DirectionalRsi);

            string manualSource;
            List<ManualTradeRecord> manualTrades;
            Dictionary<int, ManualTradeAnnotation> manualByBar = LoadManualTrades(out manualTrades, out manualSource);
            AppendManualTradesSummary(text, snapshots, manualTrades, manualByBar, manualSource);

            text.AppendLine("PER-BAR RESULTS (first " + MaximumPerBarDetailsInWindow + " bars; full data is in the CSV export)");
            int displayedSnapshots = 0;
            foreach (DiagnosticSnapshot snapshot in snapshots)
            {
                if (displayedSnapshots++ >= MaximumPerBarDetailsInWindow) break;
                text.AppendFormat("{0} [bar {1}]: OHLC {2:F2}/{3:F2}/{4:F2}/{5:F2} | " +
                    "8/24/50 {6:F2}/{7:F2}/{8:F2} | slopes {9:F1}/{10:F1}/{11:F1} | " +
                    "PB L/S/G {12}/{13}/{14} | 8E/24E/50E {15}/{16}/{17}\n",
                    snapshot.Time.ToString("HH:mm:ss.fff"), snapshot.BarNumber,
                    snapshot.Open, snapshot.High, snapshot.Low, snapshot.Close,
                    snapshot.FastEma, snapshot.SlowEma, snapshot.TrendEma,
                    snapshot.FastSlope, snapshot.SlowSlope, snapshot.TrendSlope,
                    Pass(snapshot.CompactLongPB), Pass(snapshot.CompactShortPB),
                    Pass(snapshot.GeneralPB), Pass(snapshot.Ema8Bounce),
                    Pass(snapshot.Ema24Bounce), Pass(snapshot.Ema50Bounce));
                ManualTradeAnnotation manualAnn;
                if (manualByBar != null && manualByBar.TryGetValue(snapshot.BarNumber, out manualAnn))
                    text.AppendLine("  " + FormatManualTradeBarLine(manualAnn));
                text.AppendFormat("  Selective 824: {0} | direction {1} | sources {2}\n",
                    snapshot.Selective824Signal, Math.Sign(snapshot.Selective824Signal), Selective824Sources(snapshot.Selective824Signal));
                text.AppendFormat("  General PB gates: {0}\n", snapshot.GeneralPBDetail);
                // Keep the exact completed-bar decisions produced for this
                // snapshot. This lets a marked signal be compared directly
                // with its 8/24/50-EMA gate values rather than only a summary.
                text.AppendLine("  Exact completed-bar diagnostic:");
                text.Append(snapshot.Report);
                text.AppendLine();
            }
            if (snapshots.Count > MaximumPerBarDetailsInWindow)
                text.AppendLine("... " + (snapshots.Count - MaximumPerBarDetailsInWindow) +
                    " additional bars omitted from this window; they remain in the CSV export.");

            m_ActiveRangeSnapshots = snapshots;
            m_ActiveRangeManualByBar = manualByBar;
            m_ActiveRangeManualSource = manualSource;
            m_ActiveRangeReport = text.ToString();
            m_ActiveRangeExportPath = ExportRangeReport(snapshots, manualByBar, manualSource,
                m_NotesText == null ? "" : m_NotesText.Text, "");
            exportPath = m_ActiveRangeExportPath;
            text.AppendLine();
            text.AppendLine(exportPath.Length > 0 ? "Report and analysis CSV exported: " + exportPath :
                "Report export failed; see the diagnostic output log for the error.");
            text.AppendLine("Alt+D-left-click two bars to export a range. " +
                "With no selection in progress, Alt+A-left-click exports the full chart.");
            return text.ToString();
        }

        private void AppendPBReport(StringBuilder text, int direction,
                                    double separation, double fastSlope,
                                    double tickSize)
        {
            int shortTail, shortBody;
            bool shortShape = TryGetPBShape(-1, tickSize, out shortTail,
                                            out shortBody);
            bool compactShort = shortShape && shortBody <= GetPB1BodyTicks(tickSize);
            bool compactPass = IsCompactPBContinuationValid(-1, tickSize);
            bool compactShortPriorPass =
                HasCompactPBPriorTrendConfirmation(-1, tickSize);

            text.AppendLine("PB BOUNCE");
            text.AppendFormat("Short shape: tail {0}t / body {1}t [{2}]\n",
                shortTail, shortBody, shortShape ? "VALID PB" : "NOT A PB SHAPE");
            text.AppendFormat("Compact short PB1/PB0: shape [{0}], 8<24 + persistent 24 down, " +
                "8/24 >= 3t, 8 slope/sequence down, close below prior 3, tail <= 8\n",
                Pass(compactShort));
            text.AppendFormat("Prior confirmation: down-close or directional PB0 [{0}]\n",
                Pass(compactShortPriorPass));
            text.AppendFormat("Compact PB1/PB0 RESULT: [{0}]\n", Pass(compactPass));

            int longTail, longBody;
            bool longShape = TryGetPBShape(1, tickSize, out longTail, out longBody);
            bool compactLong = longShape && longBody <= GetPB1BodyTicks(tickSize);
            bool compactLongPass = IsCompactPBContinuationValid(1, tickSize);
            bool compactLongPriorPass =
                HasCompactPBPriorTrendConfirmation(1, tickSize);
            text.AppendFormat("Compact long PB1/PB0: shape [{0}], 8>24 + persistent 24 up, " +
                "8/24 >= 3t, 8 slope/sequence up, close above prior 3, tail >= 8\n",
                Pass(compactLong));
            text.AppendFormat("Prior confirmation: up-close or directional PB0 [{0}]\n",
                Pass(compactLongPriorPass));
            text.AppendFormat("Compact long PB1/PB0 RESULT: [{0}]\n",
                Pass(compactLongPass));

            int tail, body;
            bool normalShape = TryGetPBShape(direction, tickSize, out tail, out body);
            bool pb2PlusShape = normalShape &&
                                body > GetPB1BodyTicks(tickSize);
            bool twoPriorCloses = HasTwoPriorPBTrendCloses(direction);
            bool priorDirection = HasPriorPBTrendDirection(direction);
            bool fastSequence = HasDirectionalFastEmaSlopeForThreeBars(direction);
            bool tailSide = IsCompletedPinBarTailOnFastEmaSide(direction);
            bool emaOrderPass = IsPB1EmaOrderValid(direction);
            bool trendFilterPass = IsPB1TrendFilterValid(direction, tickSize);
            bool emaFanPass = HasRequiredEmaFan(direction, tickSize);
            bool leadInPass = HasPBLeadInStructure(direction);
            bool strongContinuationPass = IsStrongTrendContinuationValid(direction,
                                                                           tickSize);
            bool openSidePass = direction > 0 ? Bars.Open[0] > m_SlowEMA[0] :
                                direction < 0 && Bars.Open[0] < m_SlowEMA[0];
            bool normalPass = pb2PlusShape && twoPriorCloses && priorDirection &&
                              fastSequence && tailSide && emaOrderPass &&
                              trendFilterPass && emaFanPass &&
                              (leadInPass || strongContinuationPass) && openSidePass;
            text.AppendFormat("Regular PB2+ ({0}): shape tail/body {1}/{2} [{3}], " +
                "two prior closes [{4}], prior direction [{5}], 8 sequence [{6}]\n",
                DirectionName(direction), tail, body, Pass(pb2PlusShape),
                Pass(twoPriorCloses), Pass(priorDirection), Pass(fastSequence));
            text.AppendFormat("Tail side [{0}], 8/24 order [{1}], 3t + 8-slope trend " +
                "filter [{2}], EMA fan / half-bar gaps [{3}], lead-in OR strong [{4}], open side [{5}]\n",
                Pass(tailSide), Pass(emaOrderPass), Pass(trendFilterPass),
                Pass(emaFanPass), Pass(leadInPass || strongContinuationPass),
                Pass(openSidePass));
            text.AppendFormat("Regular PB2+ RESULT: [{0}]\n", Pass(normalPass));
        }

        private void AppendEma8Report(StringBuilder text, int direction,
                                      double separation, double tickSize)
        {
            double bestFast = GetBestDirectionalSlope(m_FastEMA, direction, tickSize);
            double bestSlow = GetBestDirectionalSlope(m_SlowEMA, direction, tickSize);
            double currentFast = GetAngle(m_FastEMA[0], m_FastEMA[SlopeBars],
                                          SlopeBars, tickSize);
            double lead = direction > 0 ? bestFast - bestSlow :
                          direction < 0 ? Math.Abs(bestFast) - Math.Abs(bestSlow) : 0;
            bool separationPass = direction != 0 &&
                                  separation >= Ema8MinimumSeparationTicks;
            bool fastPass = direction > 0 ? bestFast >= Ema8MinimumFastSlopeDegrees :
                            direction < 0 && bestFast <= -Ema8MinimumFastSlopeDegrees;
            bool slowPass = direction > 0 ? bestSlow >= Ema8MinimumSlowSlopeDegrees :
                            direction < 0 && bestSlow <= -Ema8MinimumSlowSlopeDegrees;
            bool leadPass = true;
            bool crosses = Bars.Low[0] <= m_FastEMA[0] && Bars.High[0] >= m_FastEMA[0];
            double penetration = direction > 0
                ? (m_FastEMA[0] - Bars.Low[0]) / tickSize
                : direction < 0 ? (Bars.High[0] - m_FastEMA[0]) / tickSize : 0;
            double comparablePenetration = Math.Round(penetration * 2.0) / 2.0;
            bool penetrationPass = crosses &&
                comparablePenetration >= Ema8MinimumPenetrationTicks &&
                comparablePenetration <= Ema8MaximumPenetrationTicks;
            bool twoBarPullback = HasTwoBarCounterTrendEma8Pullback(direction);
            bool shallowTouchPass = crosses && penetration >= 0 &&
                                    penetration < Ema8MinimumPenetrationTicks;
            penetrationPass = penetrationPass || shallowTouchPass;
            bool closeSidePass = direction > 0 ? Bars.Close[0] >= m_FastEMA[0] :
                                 direction < 0 && Bars.Close[0] <= m_FastEMA[0];
            bool colorPass = direction > 0 ? Bars.Close[0] >= Bars.Open[0] :
                             direction < 0 && Bars.Close[0] <= Bars.Open[0];
            double displacement = GetLocalDisplacement(direction, tickSize);
            bool displacementPass = displacement >= 1.0;
            bool emaFanPass = HasRequiredEma8OrderAndGap(direction, tickSize);
            bool result = separationPass && fastPass && slowPass && leadPass &&
                          emaFanPass &&
                          penetrationPass && closeSidePass && colorPass &&
                          displacementPass;
            text.AppendLine("8 EMA BOUNCE");
            text.AppendFormat("Current/best 8 slope: {0:F1}° / {1:F1}° | best 24 slope {2:F1}° | lead {3:F1}°\n",
                currentFast, bestFast, bestSlow, lead);
            text.AppendFormat("Separation >= {0:F1}t [{1}], best 8 slope >= {2:F0}° [{3}], " +
                "24 slope >= {4:F0}° [{5}], slope lead informational [{6}]\n",
                Ema8MinimumSeparationTicks, Pass(separationPass),
                Ema8MinimumFastSlopeDegrees, Pass(fastPass),
                Ema8MinimumSlowSlopeDegrees, Pass(slowPass), Pass(leadPass));
            text.AppendFormat("Crosses 8 EMA [{0}], penetration {1:F2}t (1-4.5) [{2}], " +
                "close side [{3}], color [{4}], displacement {5:F2}t [{6}]\n",
                Pass(crosses), comparablePenetration, Pass(penetrationPass),
                Pass(closeSidePass), Pass(colorPass), displacement, Pass(displacementPass));
            text.AppendFormat("Preceding candle pattern: unrestricted; former two-bar pattern {0} (informational), " +
                "shallow touch (<1t) [{1}]\n", twoBarPullback ? "present" : "absent",
                Pass(shallowTouchPass));
            text.AppendFormat("8/24 order and gap >= half the signal bar range [{0}]\n",
                Pass(emaFanPass));
            text.AppendFormat("8 EMA BOUNCE RESULT: [{0}]\n", Pass(result));
        }

        private void AppendEma24Report(StringBuilder text, int direction,
                                       double separation, double tickSize)
        {
            double bestSeparation = GetBestDirectionalSeparation(direction, tickSize);
            double bestSlow = GetBestDirectionalSlope(m_SlowEMA, direction, tickSize);
            double currentSlow = GetAngle(m_SlowEMA[0], m_SlowEMA[SlopeBars],
                                          SlopeBars, tickSize);
            bool currentSepPass = direction != 0 &&
                                  separation >= Ema24MinimumCurrentSeparationTicks;
            bool bestSepPass = bestSeparation >= Ema24MinimumBestSeparationTicks;
            bool slopePass = direction > 0 ? bestSlow >= Ema24MinimumSlowSlopeDegrees :
                             direction < 0 && bestSlow <= -Ema24MinimumSlowSlopeDegrees;
            bool currentSlopePass = direction > 0
                ? currentSlow >= Ema24MinimumCurrentSlowSlopeDegrees
                : direction < 0 && currentSlow <= -Ema24MinimumCurrentSlowSlopeDegrees;
            double gap = m_SlowEMA[0] < Bars.Low[0]
                ? (Bars.Low[0] - m_SlowEMA[0]) / tickSize
                : m_SlowEMA[0] > Bars.High[0]
                    ? (m_SlowEMA[0] - Bars.High[0]) / tickSize : 0;
            bool touchPass = gap <= Ema24TouchToleranceTicks;
            bool closePass = direction > 0 ? Bars.Close[0] > m_SlowEMA[0] :
                             direction < 0 && Bars.Close[0] < m_SlowEMA[0];
            bool colorPass = direction > 0 ? Bars.Close[0] >= Bars.Open[0] :
                             direction < 0 && Bars.Close[0] <= Bars.Open[0];
            bool emaFanPass = HasRequired24EmaFan(direction, tickSize);
            bool result = currentSepPass && bestSepPass && slopePass && currentSlopePass && touchPass &&
                          closePass && colorPass && emaFanPass;
            text.AppendLine("24 EMA BOUNCE");
            text.AppendFormat("Current separation {0:F2}t >= 1.5 [{1}], best {2:F2}t >= 2 [{3}], " +
                "best 24 slope {4:F1}° >= 20° [{5}]\n", separation,
                Pass(currentSepPass), bestSeparation, Pass(bestSepPass), bestSlow,
                Pass(slopePass));
            text.AppendFormat("Current 24 slope {0:F1}° must be {1}{2:F0}° [{3}]\n",
                currentSlow, direction > 0 ? ">= +" : "<= -",
                Ema24MinimumCurrentSlowSlopeDegrees, Pass(currentSlopePass));
            text.AppendFormat("24 EMA gap {0:F2}t <= {1:F2} [{2}], close side [{3}], color [{4}]\n",
                gap, Ema24TouchToleranceTicks, Pass(touchPass), Pass(closePass),
                Pass(colorPass));
            text.AppendFormat("24E EMA fan with 8/24 and 24/50 gaps >= {0:F1}% bar [{1}]\n",
                Ema24MinimumFanGapBarFraction * 100.0, Pass(emaFanPass));
            text.AppendFormat("24 EMA BOUNCE RESULT: [{0}]\n", Pass(result));
        }

        private void AppendEma50Report(StringBuilder text, double tickSize)
        {
            double slope = GetAngle(m_TrendEMA[0], m_TrendEMA[SlopeBars],
                                    SlopeBars, tickSize);
            double fastSeparation = (m_FastEMA[0] - m_TrendEMA[0]) / tickSize;
            double slowSeparation = (m_SlowEMA[0] - m_TrendEMA[0]) / tickSize;
            string barLocation = Bars.Low[0] > m_TrendEMA[0] ? "ABOVE" :
                                 Bars.High[0] < m_TrendEMA[0] ? "BELOW" :
                                 "CROSSES";
            text.AppendLine("50 EMA CONTEXT (informational)");
            text.AppendFormat("50 EMA: {0:F2} | 3-bar slope: {1:F1}°\n",
                m_TrendEMA[0], slope);
            text.AppendFormat("8 vs 50: {0:F2}t [{1}] | 24 vs 50: {2:F2}t [{3}]\n",
                fastSeparation, fastSeparation >= 0 ? "ABOVE" : "BELOW",
                slowSeparation, slowSeparation >= 0 ? "ABOVE" : "BELOW");
            text.AppendFormat("Clicked bar relative to 50 EMA: [{0}]\n", barLocation);
        }

        private void AppendEma50BounceReport(StringBuilder text, double tickSize)
        {
            int direction = GetFiftyBounceDirection();
            double gap = m_TrendEMA[0] < Bars.Low[0]
                ? (Bars.Low[0] - m_TrendEMA[0]) / tickSize
                : m_TrendEMA[0] > Bars.High[0]
                    ? (m_TrendEMA[0] - Bars.High[0]) / tickSize : 0;
            bool touchPass = direction != 0 && gap <= Ema50TouchToleranceTicks;
            bool closeColorPass = direction > 0
                ? Bars.Close[0] >= Bars.Open[0] && Bars.Close[0] > m_TrendEMA[0]
                : direction < 0 && Bars.Close[0] <= Bars.Open[0] &&
                  Bars.Close[0] < m_TrendEMA[0];
            double slowTrendGap = Math.Abs(m_SlowEMA[0] - m_TrendEMA[0]) / tickSize;
            double requiredSlowTrendGap = Math.Abs(Bars.High[0] - Bars.Low[0]) /
                tickSize * Ema50MinimumSlowTrendSeparationBarFraction;
            bool slowTrendSeparationPass = slowTrendGap >= requiredSlowTrendGap;
            double bestRecentTrendSlope = GetBestRecentDirectionalTrendSlope(direction, tickSize);
            bool trendSlopePass = direction > 0
                ? bestRecentTrendSlope >= Ema50MinimumRecentTrendSlopeDegrees
                : direction < 0 && bestRecentTrendSlope <= -Ema50MinimumRecentTrendSlopeDegrees;
            bool result = touchPass && closeColorPass && slowTrendSeparationPass &&
                          trendSlopePass;
            text.AppendLine("50 EMA BOUNCE");
            text.AppendFormat("Direction / current order: {0} [{1}] | 50 EMA gap {2:F2}t <= 0.75 [{3}]\n",
                DirectionName(direction), Pass(direction != 0), gap, Pass(touchPass));
            text.AppendFormat("Close back on 50-EMA trend side with color [{0}]\n",
                Pass(closeColorPass));
            text.AppendFormat("Current 24/50 separation {0:F2}t >= {1:F0}% bar {2:F2}t [{3}]\n",
                slowTrendGap, Ema50MinimumSlowTrendSeparationBarFraction * 100.0,
                requiredSlowTrendGap, Pass(slowTrendSeparationPass));
            text.AppendFormat("Best prior-three directional 50 slope {0:F1}° (threshold ±12°) [{1}]\n",
                bestRecentTrendSlope, Pass(trendSlopePass));
            text.AppendFormat("50 EMA BOUNCE RESULT: [{0}]\n", Pass(result));
        }

        // This is the shared 8/24/50 market-profile gate used by the PB, 8 EMA,
        // and 24 EMA displays and by the live strategy.  Keeping it here makes a
        // setup/filter disagreement visible in the same diagnostic report.
        private void AppendTradeProfileReport(StringBuilder text, double tickSize)
        {
            text.AppendLine("TRADE PROFILE GATE (PB / 8 EMA / 24 EMA)");

            int direction = GetProfileOrderDirectionAt(0);
            string directionName = direction > 0 ? "BULLISH (8 > 24 > 50)" :
                                   direction < 0 ? "BEARISH (8 < 24 < 50)" :
                                   "NOT ORDERED";
            text.AppendFormat("Current EMA order: {0} [{1}]\n", directionName,
                Pass(direction != 0));
            if (direction == 0)
            {
                text.AppendLine("Required current-bar profile: [FAIL]");
                return;
            }

            bool currentProfilePass = HasTradeProfileDirectionAt(direction, 0, tickSize);
            bool persistencePass = true;
            StringBuilder bars = new StringBuilder();
            for (int barsBack = 0; barsBack < ProfilePersistenceBars; barsBack++)
            {
                bool barPass = HasTradeProfileDirectionAt(direction, barsBack, tickSize);
                persistencePass = persistencePass && barPass;
                if (barsBack > 0) bars.Append(", ");
                bars.AppendFormat("-{0} [{1}]", barsBack, Pass(barPass));
            }
            int oldestBar = ProfilePersistenceBars - 1;
            double currentFastSlow = Math.Abs(m_FastEMA[0] - m_SlowEMA[0]) / tickSize;
            double currentSlowTrend = Math.Abs(m_SlowEMA[0] - m_TrendEMA[0]) / tickSize;
            double oldFastSlow = Math.Abs(m_FastEMA[oldestBar] -
                                          m_SlowEMA[oldestBar]) / tickSize;
            double oldSlowTrend = Math.Abs(m_SlowEMA[oldestBar] -
                                           m_TrendEMA[oldestBar]) / tickSize;
            bool compressionPass = currentFastSlow + ProfileMaximumCompressionTicks >= oldFastSlow &&
                                   currentSlowTrend + ProfileMaximumCompressionTicks >= oldSlowTrend;
            text.AppendFormat("Required current-bar order / spread / slope profile [{0}]\n",
                Pass(currentProfilePass));
            text.AppendFormat("Recent four-bar history (informational): {0} [{1}]\n",
                bars, Pass(persistencePass));
            text.AppendFormat("8/24 spread now {0:F2}t vs -3 {1:F2}t; 24/50 now {2:F2}t vs -3 {3:F2}t\n",
                currentFastSlow, oldFastSlow, currentSlowTrend, oldSlowTrend);
            text.AppendFormat("Compression context (informational), allowance {0:F1}t [{1}]\n",
                ProfileMaximumCompressionTicks, Pass(compressionPass));
            text.AppendFormat("TRADE PROFILE RESULT: [{0}]\n",
                Pass(currentProfilePass));
        }

        private int GetProfileOrderDirectionAt(int barsBack)
        {
            double fast = m_FastEMA[barsBack];
            double slow = m_SlowEMA[barsBack];
            double trend = m_TrendEMA[barsBack];
            return fast > slow && slow > trend ? 1 :
                   fast < slow && slow < trend ? -1 : 0;
        }

        private bool HasTradeProfileDirectionAt(int direction, int barsBack,
                                                double tickSize)
        {
            if (GetProfileOrderDirectionAt(barsBack) != direction) return false;
            double fast = m_FastEMA[barsBack];
            double slow = m_SlowEMA[barsBack];
            double trend = m_TrendEMA[barsBack];
            double fastSlow = Math.Abs(fast - slow) / tickSize;
            double slowTrend = Math.Abs(slow - trend) / tickSize;
            double fastTrend = Math.Abs(fast - trend) / tickSize;
            if (fastSlow < ProfileMinFastSlowSeparationTicks ||
                slowTrend < ProfileMinSlowTrendSeparationTicks ||
                fastTrend < ProfileMinFastTrendSeparationTicks)
                return false;

            double fastSlope = GetAngle(m_FastEMA[barsBack],
                m_FastEMA[barsBack + SlopeBars], SlopeBars, tickSize);
            double slowSlope = GetBestPriorDirectionalSlope(m_SlowEMA, direction,
                                                             tickSize);
            double trendSlope = GetAngle(m_TrendEMA[barsBack],
                m_TrendEMA[barsBack + SlopeBars], SlopeBars, tickSize);
            return direction > 0
                ? fastSlope >= ProfileMinFastSlopeDegrees &&
                  slowSlope >= ProfileMinSlowSlopeDegrees &&
                  trendSlope >= ProfileMinTrendSlopeDegrees
                : fastSlope <= -ProfileMinFastSlopeDegrees &&
                  slowSlope <= -ProfileMinSlowSlopeDegrees &&
                  trendSlope <= -ProfileMinTrendSlopeDegrees;
        }

        private bool Has24EmaTradeProfileDirectionAt(int direction, int barsBack,
                                                      double tickSize)
        {
            if (GetProfileOrderDirectionAt(barsBack) != direction) return false;
            double fast = m_FastEMA[barsBack];
            double slow = m_SlowEMA[barsBack];
            double trend = m_TrendEMA[barsBack];
            if (Math.Abs(fast - slow) / tickSize < ProfileMinFastSlowSeparationTicks ||
                Math.Abs(slow - trend) / tickSize < ProfileMinSlowTrendSeparationTicks ||
                Math.Abs(fast - trend) / tickSize < ProfileMinFastTrendSeparationTicks)
                return false;
            double slowSlope = GetAngle(m_SlowEMA[barsBack],
                m_SlowEMA[barsBack + SlopeBars], SlopeBars, tickSize);
            double trendSlope = GetAngle(m_TrendEMA[barsBack],
                m_TrendEMA[barsBack + SlopeBars], SlopeBars, tickSize);
            return direction > 0
                ? slowSlope >= ProfileMinSlowSlopeDegrees &&
                  trendSlope >= ProfileMinTrendSlopeDegrees
                : slowSlope <= -ProfileMinSlowSlopeDegrees &&
                  trendSlope <= -ProfileMinTrendSlopeDegrees;
        }

        private int GetFiftyBounceDirection()
        {
            return m_SlowEMA[0] > m_TrendEMA[0]
                ? 1
                : m_SlowEMA[0] < m_TrendEMA[0]
                    ? -1 : 0;
        }

        private bool IsFiftyEmaBounce(double tickSize)
        {
            int direction = GetFiftyBounceDirection();
            if (direction == 0) return false;
            double gap = m_TrendEMA[0] < Bars.Low[0]
                ? (Bars.Low[0] - m_TrendEMA[0]) / tickSize
                : m_TrendEMA[0] > Bars.High[0]
                    ? (m_TrendEMA[0] - Bars.High[0]) / tickSize : 0;
            bool closeAndColor = direction > 0
                ? Bars.Close[0] >= Bars.Open[0] && Bars.Close[0] > m_TrendEMA[0]
                : Bars.Close[0] <= Bars.Open[0] && Bars.Close[0] < m_TrendEMA[0];
            double rangeTicks = Math.Abs(Bars.High[0] - Bars.Low[0]) / tickSize;
            bool slowTrendSeparation = Math.Abs(m_SlowEMA[0] - m_TrendEMA[0]) /
                                       tickSize >= rangeTicks *
                                       Ema50MinimumSlowTrendSeparationBarFraction;
            bool trendSlopePass = HasRecentDirectionalTrendSlope(direction, tickSize);
            return gap <= Ema50TouchToleranceTicks && closeAndColor &&
                   slowTrendSeparation && trendSlopePass;
        }

        private bool HasRecentDirectionalTrendSlope(int direction, double tickSize)
        {
            double best = GetBestRecentDirectionalTrendSlope(direction, tickSize);
            return direction > 0
                ? best >= Ema50MinimumRecentTrendSlopeDegrees
                : direction < 0 && best <= -Ema50MinimumRecentTrendSlopeDegrees;
        }

        private double GetBestRecentDirectionalTrendSlope(int direction, double tickSize)
        {
            if (direction == 0) return 0;
            double best = direction > 0 ? Double.NegativeInfinity : Double.PositiveInfinity;
            for (int barsBack = 1; barsBack <= Ema50TrendSlopeLookbackBars; barsBack++)
            {
                double slope = GetAngle(m_TrendEMA[barsBack],
                    m_TrendEMA[barsBack + SlopeBars], SlopeBars, tickSize);
                best = direction > 0 ? Math.Max(best, slope) : Math.Min(best, slope);
            }
            return best;
        }

        private double GetBestPriorDirectionalSlope(XAverage ema, int direction,
                                                     double tickSize)
        {
            if (direction == 0) return 0;
            double best = direction > 0 ? Double.NegativeInfinity : Double.PositiveInfinity;
            for (int barsBack = 1; barsBack <= SlopeLookbackBars; barsBack++)
            {
                double angle = GetAngle(ema[barsBack], ema[barsBack + SlopeBars],
                                        SlopeBars, tickSize);
                best = direction > 0 ? Math.Max(best, angle) : Math.Min(best, angle);
            }
            return best;
        }

        private bool IsStrongTrendContinuationValid(int direction, double tickSize)
        {
            if (direction == 0 || !HasTradeProfileDirectionAt(direction, 0, tickSize))
                return false;
            double fastSlope = GetAngle(m_FastEMA[0], m_FastEMA[SlopeBars],
                                        SlopeBars, tickSize);
            double slowSlope = GetAngle(m_SlowEMA[0], m_SlowEMA[SlopeBars],
                                        SlopeBars, tickSize);
            double trendSlope = GetAngle(m_TrendEMA[0], m_TrendEMA[SlopeBars],
                                         SlopeBars, tickSize);
            double separation = Math.Abs(m_FastEMA[0] - m_SlowEMA[0]) / tickSize;
            return direction > 0
                ? Bars.Close[1] > Bars.Open[1] && Bars.Low[0] >= m_FastEMA[0] &&
                  separation >= StrongContinuationSeparationTicks &&
                  fastSlope >= StrongContinuationFastSlopeDegrees &&
                  slowSlope >= StrongContinuationSlowSlopeDegrees &&
                  trendSlope >= StrongContinuationTrendSlopeDegrees
                : Bars.Close[1] < Bars.Open[1] && Bars.High[0] <= m_FastEMA[0] &&
                  separation >= StrongContinuationSeparationTicks &&
                  fastSlope <= -StrongContinuationFastSlopeDegrees &&
                  slowSlope <= -StrongContinuationSlowSlopeDegrees &&
                  trendSlope <= -StrongContinuationTrendSlopeDegrees;
        }

        private bool TryGetPBShape(int direction, double tickSize, out int tail,
                                   out int body)
        {
            tail = body = 0;
            double tolerance = tickSize * 0.1;
            double open = RoundToTick(Bars.Open[0], tickSize);
            double high = RoundToTick(Bars.High[0], tickSize);
            double low = RoundToTick(Bars.Low[0], tickSize);
            double close = RoundToTick(Bars.Close[0], tickSize);
            if (direction > 0)
            {
                tail = ToTicks(open - low, tickSize);
                body = ToTicks(high - open, tickSize);
                if (Math.Abs(close - high) > tolerance) return false;
            }
            else
            {
                tail = ToTicks(high - open, tickSize);
                body = ToTicks(open - low, tickSize);
                if (Math.Abs(close - low) > tolerance) return false;
            }
            int rangeTicks = GetPinBarRangeTicks(tickSize);
            return (body == GetPB2BodyTicks(tickSize) ||
                    (body >= 0 && body <= GetPB1BodyTicks(tickSize))) &&
                   tail + body == rangeTicks;
        }

        private int GetPinBarRangeTicks(double tickSize)
        {
            return Math.Max(1, ToTicks(Bars.High[0] - Bars.Low[0], tickSize));
        }

        private int GetPB2BodyTicks(double tickSize)
        {
            return Math.Max(1, (int)Math.Round(GetPinBarRangeTicks(tickSize) *
                                                2.0 / BasePinBarRangeTicks));
        }

        private int GetPB1BodyTicks(double tickSize)
        {
            return Math.Max(1, (int)Math.Round(GetPinBarRangeTicks(tickSize) *
                                                1.0 / BasePinBarRangeTicks));
        }

        // Mirrors RangePBBounce's current PB routing, including the compact
        // PB1/PB0 three-close breakout rule.
        private int GetUnarmedPBDisplayDirection(double tickSize)
        {
            if (HasSharplyMovingFastEma(1, tickSize)) return 1;
            if (HasSharplyMovingFastEma(-1, tickSize)) return -1;
            return m_SlowEMA[0] >= m_SlowEMA[1] ? 1 : -1;
        }

        private bool IsCompactPBContinuationValid(int direction, double tickSize)
        {
            int tail, body;
            return TryGetPBShape(direction, tickSize, out tail, out body) &&
                   body <= GetPB1BodyTicks(tickSize) &&
                   HasRequiredEmaFan(direction, tickSize) &&
                   HasDirectional824PBTrendContext(direction) &&
                   HasMinimumPBFastSlowSeparation(tickSize) &&
                   HasSharplyMovingFastEma(direction, tickSize) &&
                   HasDirectionalFastEmaSlopeForThreeBars(direction) &&
                   HasThreeBarPBCloseBreakout(direction) &&
                   HasCompactPBPriorTrendConfirmation(direction, tickSize) &&
                   IsCompletedPinBarTailOnFastEmaSide(direction);
        }

        private bool HasDirectional824PBTrendContext(int direction)
        {
            return direction > 0
                ? m_FastEMA[0] > m_SlowEMA[0] && HasPersistentPBSlowEmaDirection(1)
                : direction < 0 && m_FastEMA[0] < m_SlowEMA[0] &&
                  HasPersistentPBSlowEmaDirection(-1);
        }

        private bool HasPersistentPBSlowEmaDirection(int direction)
        {
            for (int barsBack = 0; barsBack < PBSlowEmaPersistenceBars; barsBack++)
            {
                if (direction > 0 && m_SlowEMA[barsBack] <= m_SlowEMA[barsBack + 1]) return false;
                if (direction < 0 && m_SlowEMA[barsBack] >= m_SlowEMA[barsBack + 1]) return false;
            }
            return true;
        }

        private bool HasMinimumPBFastSlowSeparation(double tickSize)
        {
            return Math.Abs(m_FastEMA[0] - m_SlowEMA[0]) >=
                   PBMinimumSeparationTicks * tickSize;
        }

        private bool HasRequiredEmaFan(int direction, double tickSize)
        {
            double rangeTicks = Math.Abs(Bars.High[0] - Bars.Low[0]) / tickSize;
            double minimumGap = rangeTicks * 0.5;
            return direction > 0
                ? m_FastEMA[0] > m_SlowEMA[0] && m_SlowEMA[0] > m_TrendEMA[0] &&
                  (m_FastEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap &&
                  (m_SlowEMA[0] - m_TrendEMA[0]) / tickSize >= minimumGap
                : direction < 0 && m_FastEMA[0] < m_SlowEMA[0] && m_SlowEMA[0] < m_TrendEMA[0] &&
                  (m_SlowEMA[0] - m_FastEMA[0]) / tickSize >= minimumGap &&
                  (m_TrendEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap;
        }

        // The dedicated 24E continuation filter is fractionally more open
        // than the PB/8E fan: 47.5% of the active range versus one half.
        private bool HasRequired24EmaFan(int direction, double tickSize)
        {
            double rangeTicks = Math.Abs(Bars.High[0] - Bars.Low[0]) / tickSize;
            double minimumGap = rangeTicks * Ema24MinimumFanGapBarFraction;
            return direction > 0
                ? m_FastEMA[0] > m_SlowEMA[0] && m_SlowEMA[0] > m_TrendEMA[0] &&
                  (m_FastEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap &&
                  (m_SlowEMA[0] - m_TrendEMA[0]) / tickSize >= minimumGap
                : direction < 0 && m_FastEMA[0] < m_SlowEMA[0] && m_SlowEMA[0] < m_TrendEMA[0] &&
                  (m_SlowEMA[0] - m_FastEMA[0]) / tickSize >= minimumGap &&
                  (m_TrendEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap;
        }

        private bool HasRequiredEma8OrderAndGap(int direction, double tickSize)
        {
            double rangeTicks = Math.Abs(Bars.High[0] - Bars.Low[0]) / tickSize;
            double minimumGap = rangeTicks * 0.5;
            return direction > 0
                ? m_FastEMA[0] > m_SlowEMA[0] &&
                  (m_FastEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap
                : direction < 0 && m_FastEMA[0] < m_SlowEMA[0] &&
                  (m_SlowEMA[0] - m_FastEMA[0]) / tickSize >= minimumGap;
        }

        private bool HasSharplyMovingFastEma(int direction, double tickSize)
        {
            double slope = GetAngle(m_FastEMA[0], m_FastEMA[SlopeBars], SlopeBars, tickSize);
            return direction > 0 ? slope >= PBMinimumFastSlopeDegrees :
                   direction < 0 && slope <= -PBMinimumFastSlopeDegrees;
        }

        private bool HasDirectionalFastEmaSlopeForThreeBars(int direction)
        {
            return direction > 0
                ? m_FastEMA[0] > m_FastEMA[1] && m_FastEMA[1] > m_FastEMA[2] &&
                  m_FastEMA[2] > m_FastEMA[3]
                : direction < 0 && m_FastEMA[0] < m_FastEMA[1] &&
                  m_FastEMA[1] < m_FastEMA[2] && m_FastEMA[2] < m_FastEMA[3];
        }

        private bool HasPriorPBTrendDirection(int direction)
        {
            return direction > 0 ? Bars.Close[1] > Bars.Open[1] :
                   direction < 0 && Bars.Close[1] < Bars.Open[1];
        }

        private bool HasCompactPBPriorTrendConfirmation(int direction,
                                                         double tickSize)
        {
            return HasPriorPBTrendDirection(direction) ||
                   IsPriorDirectionalPB0(direction, tickSize);
        }

        private bool IsPriorDirectionalPB0(int direction, double tickSize)
        {
            double tolerance = tickSize * 0.1;
            double open = RoundToTick(Bars.Open[1], tickSize);
            double high = RoundToTick(Bars.High[1], tickSize);
            double low = RoundToTick(Bars.Low[1], tickSize);
            double close = RoundToTick(Bars.Close[1], tickSize);

            return direction > 0
                ? Math.Abs(open - high) <= tolerance &&
                  Math.Abs(close - high) <= tolerance &&
                  ToTicks(open - low, tickSize) == GetPinBarRangeTicks(tickSize)
                : direction < 0 &&
                  Math.Abs(open - low) <= tolerance &&
                  Math.Abs(close - low) <= tolerance &&
                  ToTicks(high - open, tickSize) == GetPinBarRangeTicks(tickSize);
        }

        private bool HasTwoPriorPBTrendCloses(int direction)
        {
            for (int barsBack = 1; barsBack <= 2; barsBack++)
            {
                bool withTrend = direction > 0
                    ? Bars.Close[barsBack] > Bars.Open[barsBack]
                    : Bars.Close[barsBack] < Bars.Open[barsBack];
                if (!withTrend) return false;
            }
            return true;
        }

        private bool HasThreeBarPBCloseBreakout(int direction)
        {
            for (int barsBack = 1; barsBack <= 3; barsBack++)
            {
                if (direction > 0 && Bars.Close[0] <= Bars.Close[barsBack]) return false;
                if (direction < 0 && Bars.Close[0] >= Bars.Close[barsBack]) return false;
            }
            return true;
        }

        private bool IsCompletedPinBarTailOnFastEmaSide(int direction)
        {
            return direction > 0 ? Bars.Low[0] >= m_FastEMA[0] :
                   direction < 0 && Bars.High[0] <= m_FastEMA[0];
        }

        private bool IsPB1EmaOrderValid(int direction)
        {
            return direction > 0 ? m_FastEMA[0] > m_SlowEMA[0] :
                   direction < 0 && m_FastEMA[0] < m_SlowEMA[0];
        }

        private bool IsPB1TrendFilterValid(int direction, double tickSize)
        {
            return direction != 0 && HasMinimumPBFastSlowSeparation(tickSize) &&
                   HasSharplyMovingFastEma(direction, tickSize);
        }

        private bool HasPBLeadInStructure(int direction)
        {
            if (direction == 0) return false;
            for (int barsBack = 1; barsBack <= 2; barsBack++)
            {
                int priorBar = barsBack + 1;
                bool pass = direction > 0
                    ? Bars.Low[barsBack] >= Bars.Low[priorBar] &&
                      Bars.Close[barsBack] > Bars.Open[barsBack] &&
                      Bars.Close[barsBack] > Bars.Close[priorBar]
                    : Bars.High[barsBack] <= Bars.High[priorBar] &&
                      Bars.Close[barsBack] < Bars.Open[barsBack] &&
                      Bars.Close[barsBack] < Bars.Close[priorBar];
                if (!pass) return false;
            }
            return true;
        }

        // The shallow 8 EMA-bounce variation is valid only after two complete
        // bars pulled back against the established EMA direction.
        private bool HasTwoBarCounterTrendEma8Pullback(int direction)
        {
            return direction > 0
                ? Bars.Close[1] < Bars.Open[1] && Bars.Close[2] < Bars.Open[2]
                  && Bars.Close[3] > Bars.Open[3] && Bars.Close[4] > Bars.Open[4]
                : direction < 0 && Bars.Close[1] > Bars.Open[1] &&
                  Bars.Close[2] > Bars.Open[2] && Bars.Close[3] < Bars.Open[3] &&
                  Bars.Close[4] < Bars.Open[4];
        }

        private bool HasStrongOneBarEma8Rejection(int direction, double tickSize)
        {
            if (Bars.CurrentBar < 1 || !HasRequiredEmaFan(direction, tickSize))
                return false;
            bool priorCounterTrend = direction > 0
                ? Bars.Close[1] < Bars.Open[1]
                : direction < 0 && Bars.Close[1] > Bars.Open[1];
            if (!priorCounterTrend) return false;

            double fastSlope = GetBestDirectionalSlope(m_FastEMA, direction, tickSize);
            double slowSlope = GetBestDirectionalSlope(m_SlowEMA, direction, tickSize);
            double trendSlope = GetBestDirectionalSlope(m_TrendEMA, direction, tickSize);
            bool steep = direction > 0
                ? fastSlope >= Ema8StrongOneBarFastSlopeDegrees &&
                  slowSlope >= Ema8StrongOneBarSlowSlopeDegrees &&
                  trendSlope >= Ema8StrongOneBarTrendSlopeDegrees
                : fastSlope <= -Ema8StrongOneBarFastSlopeDegrees &&
                  slowSlope <= -Ema8StrongOneBarSlowSlopeDegrees &&
                  trendSlope <= -Ema8StrongOneBarTrendSlopeDegrees;
            double priorRange = Math.Abs(Bars.High[1] - Bars.Low[1]);
            double recovery = direction > 0 ? Bars.Close[0] - Bars.Low[0] :
                              direction < 0 ? Bars.High[0] - Bars.Close[0] : 0;
            return steep && priorRange > 0 && recovery + tickSize * 0.1 >=
                   priorRange * Ema8StrongOneBarRecoveryFraction;
        }

        private bool HasRangeClearance(int direction, int lookbackBars)
        {
            if (direction == 0) return false;
            for (int barsBack = 1; barsBack <= lookbackBars; barsBack++)
            {
                if (direction > 0 && Bars.Close[0] <= Bars.High[barsBack]) return false;
                if (direction < 0 && Bars.Close[0] >= Bars.Low[barsBack]) return false;
            }
            return true;
        }

        private double GetBestDirectionalSlope(XAverage ema, int direction,
                                               double tickSize)
        {
            if (direction == 0) return 0;
            double best = direction > 0 ? Double.NegativeInfinity : Double.PositiveInfinity;
            for (int barsBack = 0; barsBack <= SlopeLookbackBars; barsBack++)
            {
                double angle = GetAngle(ema[barsBack], ema[barsBack + SlopeBars],
                                        SlopeBars, tickSize);
                best = direction > 0 ? Math.Max(best, angle) : Math.Min(best, angle);
            }
            return best;
        }

        private double GetBestDirectionalSeparation(int direction, double tickSize)
        {
            if (direction == 0) return 0;
            double best = 0;
            for (int barsBack = 0; barsBack <= SlopeLookbackBars; barsBack++)
            {
                double separation = direction > 0
                    ? m_FastEMA[barsBack] - m_SlowEMA[barsBack]
                    : m_SlowEMA[barsBack] - m_FastEMA[barsBack];
                best = Math.Max(best, separation / tickSize);
            }
            return best;
        }

        private double GetLocalDisplacement(int direction, double tickSize)
        {
            if (direction == 0) return 0;
            double reference = direction > 0
                ? Math.Min(Bars.Low[1], Bars.Low[2])
                : Math.Max(Bars.High[1], Bars.High[2]);
            return direction > 0 ? (reference - Bars.Low[0]) / tickSize :
                                   (Bars.High[0] - reference) / tickSize;
        }

        private int GetTrendDirection()
        {
            return m_FastEMA[0] > m_SlowEMA[0] ? 1 :
                   m_FastEMA[0] < m_SlowEMA[0] ? -1 : 0;
        }

        private string BodyName()
        {
            return Bars.Close[0] > Bars.Open[0] ? "BULLISH" :
                   Bars.Close[0] < Bars.Open[0] ? "BEARISH" : "ZERO-BODY";
        }

        private string DirectionName(int direction)
        {
            return direction > 0 ? "LONG" : direction < 0 ? "SHORT" : "FLAT";
        }

        private string Pass(bool value) { return value ? "PASS" : "FAIL"; }

        private int ToTicks(double distance, double tickSize)
        {
            return (int)Math.Round(distance / tickSize);
        }

        private double RoundToTick(double price, double tickSize)
        {
            return Math.Round(price / tickSize) * tickSize;
        }

        private double GetAngle(double current, double previous, int barsBack,
                                double tickSize)
        {
            return Math.Atan2(current - previous, barsBack * tickSize) *
                   (180.0 / Math.PI);
        }

        private string FormatRange(List<DiagnosticSnapshot> snapshots, int metric)
        {
            double minimum = Double.PositiveInfinity;
            double maximum = Double.NegativeInfinity;
            double total = 0;
            foreach (DiagnosticSnapshot snapshot in snapshots)
            {
                double value = metric == 0 ? snapshot.FastSlope :
                               metric == 1 ? snapshot.SlowSlope :
                               metric == 2 ? snapshot.TrendSlope :
                               metric == 3 ? snapshot.Separation824 :
                               metric == 4 ? snapshot.Separation850 :
                               snapshot.Separation2450;
                minimum = Math.Min(minimum, value);
                maximum = Math.Max(maximum, value);
                total += value;
            }
            return string.Format("{0:F2} / {1:F2} / {2:F2}", minimum,
                                 total / snapshots.Count, maximum);
        }

        private string ExportRangeReport(List<DiagnosticSnapshot> snapshots,
                                         Dictionary<int, ManualTradeAnnotation> manualByBar,
                                         string manualSource,
                                         string notes, string existingPath)
        {
            try
            {
                string directory = String.IsNullOrEmpty(ExportDirectory)
                    ? @"C:\rangebar_diagnostics" : ExportDirectory;
                Directory.CreateDirectory(directory);
                string path = String.IsNullOrEmpty(existingPath)
                    ? Path.Combine(directory, "RangeBarDiagnostics_" +
                        DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".md")
                    : existingPath;
                string csvPath = Path.ChangeExtension(path, ".csv");
                string csv = BuildAnalysisCsvWithManualTrades(snapshots, manualByBar);
                StringBuilder document = new StringBuilder();
                document.AppendLine("# Range Bar Diagnostic");
                document.AppendLine();
                document.AppendLine("## Notes");
                document.AppendLine(String.IsNullOrEmpty(notes)
                    ? "_No notes entered._" : notes);
                document.AppendLine();
                document.AppendLine("## Range Summary");
                document.AppendLine("```text");
                document.AppendLine(m_ActiveRangeReport);
                document.AppendLine("```");
                document.AppendLine();
                document.AppendLine("## Analysis Dataset");
                document.AppendLine("The complete per-bar dataset is written beside this report as:");
                document.AppendLine();
                document.AppendLine("`" + Path.GetFileName(csvPath) + "`");
                if (!String.IsNullOrEmpty(manualSource))
                {
                    document.AppendLine();
                    document.AppendLine("Manual trade overlay matched from: `" + Path.GetFileName(manualSource) + "`");
                }
                document.AppendLine();
                document.AppendLine("Forward outcomes use the signal-bar close as the hypothetical entry, " +
                    "evaluate the next completed bars only, and treat a bar touching both target " +
                    "and stop as stop-first. They are research labels, not simulated live fills.");
                File.WriteAllText(path, document.ToString());
                File.WriteAllText(csvPath, csv.ToString());
                Output.WriteLine("Range Bar Diagnostic: exported " + snapshots.Count + " bars to " + csvPath);
                return path;
            }
            catch (Exception exception)
            {
                Output.WriteLine("Range Bar Diagnostic report export failed: " +
                                 exception.Message);
                return "";
            }
        }

        private string BuildAnalysisCsv(List<DiagnosticSnapshot> snapshots)
        {
            string source;
            List<ManualTradeRecord> trades;
            Dictionary<int, ManualTradeAnnotation> manualByBar = LoadManualTrades(out trades, out source);
            return BuildAnalysisCsvWithManualTrades(snapshots, manualByBar);
        }

        private string BuildAnalysisCsvWithManualTrades(List<DiagnosticSnapshot> snapshots,
                                        Dictionary<int, ManualTradeAnnotation> manualByBar)
        {
            StringBuilder csv = new StringBuilder();
            csv.AppendLine("Contract,BarNumber,Time,Open,High,Low,Close,RangeTicks,TrendDirection," +
                "EMA8,EMA24,EMA50,Slope8,Slope24,Slope50,Separation8_24Ticks," +
                "Separation8_50Ticks,Separation24_50Ticks,LowToEMA8Ticks,HighToEMA8Ticks," +
                "CloseToEMA8Ticks,LowToEMA24Ticks,HighToEMA24Ticks,CloseToEMA24Ticks," +
                "LowToEMA50Ticks,HighToEMA50Ticks,CloseToEMA50Ticks,CrossesEMA8,CrossesEMA24," +
                "CrossesEMA50,BullishOrder,BearishOrder,CompactLongPB,CompactShortPB,GeneralPB," +
                "Ema8Bounce,Ema24Bounce,Ema50Bounce,OutcomeDirection,OutcomeEntryPrice," +
                "OutcomeHorizonBars,OutcomeBarsAvailable,OutcomeComplete,ForwardMFETicks," +
                "ForwardMAETicks,TargetTicks,StopTicks,TargetStopResult," +
                "Selective824Signal,Selective824Direction,Selective824Sources,Selective824Ema8,Selective824Ema24," +
                "Selective824StartTime,Selective824EndTime,Selective824Minimum8SeparationTicks,Selective824Minimum24SlopeDegrees," +
                "Selective824MinimumCurrent8SlopeDegrees,Selective824Use8RsiFilter,Selective824RsiLength," +
                "Selective824Minimum8DirectionalRsi,Selective824Rsi,Selective824DirectionalRsi," +
                "ManualTradeId,ManualTradeEvent,ManualTradeDirection,ManualTradeStatus," +
                "ManualTradeEntryPrice,ManualTradeExitPrice,ManualTradeExitReason," +
                "ManualTradeGrossTicks,ManualTradeNetPnlDollars,ManualTradeExitMode");

            for (int index = 0; index < snapshots.Count; index++)
            {
                DiagnosticSnapshot snapshot = snapshots[index];
                int direction = snapshot.TrendDirection;
                ForwardOutcome outcome = GetForwardOutcome(snapshots, index, direction);
                ManualTradeAnnotation manualAnn = null;
                if (manualByBar != null)
                    manualByBar.TryGetValue(snapshot.BarNumber, out manualAnn);
                ManualTradeRecord mt = manualAnn == null ? null : manualAnn.Trade;

                csv.AppendFormat(CultureInfo.InvariantCulture,
                    "{0},{1},{2:yyyy-MM-dd HH:mm:ss.fff},{3},{4},{5},{6},{7},{8},{9},{10},{11}," +
                    "{12},{13},{14},{15},{16},{17},{18},{19},{20},{21},{22},{23},{24},{25},{26}," +
                    "{27},{28},{29},{30},{31},{32},{33},{34},{35},{36},{37},{38},{39},{40},{41},{42}," +
                    "{43},{44},{45},{46},{47},{48},{49},{50},{51},{52},{53},{54},{55},{56},{57},{58},{59},{60},{61},{62}," +
                    "{63},{64},{65},{66},{67},{68},{69},{70},{71},{72}\r\n",
                    CsvText(Bars.Info.Name), snapshot.BarNumber, snapshot.Time,
                    CsvNumber(snapshot.Open), CsvNumber(snapshot.High), CsvNumber(snapshot.Low),
                    CsvNumber(snapshot.Close), CsvNumber(snapshot.RangeTicks), snapshot.TrendDirection,
                    CsvNumber(snapshot.FastEma), CsvNumber(snapshot.SlowEma), CsvNumber(snapshot.TrendEma),
                    CsvNumber(snapshot.FastSlope), CsvNumber(snapshot.SlowSlope), CsvNumber(snapshot.TrendSlope),
                    CsvNumber(snapshot.Separation824), CsvNumber(snapshot.Separation850), CsvNumber(snapshot.Separation2450),
                    CsvNumber(snapshot.LowToEma8Ticks), CsvNumber(snapshot.HighToEma8Ticks), CsvNumber(snapshot.CloseToEma8Ticks),
                    CsvNumber(snapshot.LowToEma24Ticks), CsvNumber(snapshot.HighToEma24Ticks), CsvNumber(snapshot.CloseToEma24Ticks),
                    CsvNumber(snapshot.LowToEma50Ticks), CsvNumber(snapshot.HighToEma50Ticks), CsvNumber(snapshot.CloseToEma50Ticks),
                    snapshot.CrossesEma8, snapshot.CrossesEma24, snapshot.CrossesEma50,
                    snapshot.BullishOrder, snapshot.BearishOrder, snapshot.CompactLongPB,
                    snapshot.CompactShortPB, snapshot.GeneralPB, snapshot.Ema8Bounce,
                    snapshot.Ema24Bounce, snapshot.Ema50Bounce, outcome.Direction,
                    CsvNumber(outcome.EntryPrice), outcome.HorizonBars, outcome.BarsAvailable,
                    outcome.Complete, CsvNumber(outcome.MfeTicks), CsvNumber(outcome.MaeTicks),
                    CsvNumber(outcome.TargetTicks), CsvNumber(outcome.StopTicks), outcome.Result,
                    snapshot.Selective824Signal, Math.Sign(snapshot.Selective824Signal), Selective824Sources(snapshot.Selective824Signal),
                    (Math.Abs(snapshot.Selective824Signal) & 1) != 0, (Math.Abs(snapshot.Selective824Signal) & 2) != 0,
                    Selective824StartTime, Selective824EndTime, CsvNumber(Selective824Minimum8SeparationTicks),
                    CsvNumber(Selective824Minimum24SlopeDegrees), CsvNumber(Selective824MinimumCurrent8SlopeDegrees),
                    Selective824Use8RsiFilter, Selective824RsiLength, CsvNumber(Selective824Minimum8DirectionalRsi),
                    Double.IsNaN(snapshot.Selective824Rsi) ? "" : CsvNumber(snapshot.Selective824Rsi),
                    Double.IsNaN(snapshot.Selective824Rsi) || snapshot.TrendDirection == 0 ? "" :
                        CsvNumber(snapshot.TrendDirection > 0 ? snapshot.Selective824Rsi : 100 - snapshot.Selective824Rsi),
                    mt == null ? "" : mt.TradeId.ToString(CultureInfo.InvariantCulture),
                    manualAnn == null ? "" : manualAnn.EventType,
                    mt == null ? "" : mt.Direction,
                    mt == null ? "" : mt.Status,
                    mt == null ? "" : CsvNumber(mt.EntryPrice),
                    mt == null || !mt.HasExit ? "" : CsvNumber(mt.ExitPrice),
                    mt == null || !mt.HasExit || String.IsNullOrEmpty(mt.ExitReason) ? "" : CsvText(mt.ExitReason),
                    mt == null || !mt.HasGrossTicks ? "" : CsvNumber(mt.GrossTicks),
                    mt == null || !mt.HasNetPnlDollars ? "" : mt.NetPnlDollars.ToString("F2", CultureInfo.InvariantCulture),
                    mt == null || String.IsNullOrEmpty(mt.ExitMode) ? "" : CsvText(mt.ExitMode));
            }
            return csv.ToString();
        }

        private Dictionary<int, ManualTradeAnnotation> LoadManualTrades(
            out List<ManualTradeRecord> matchedTrades, out string sourceFile)
        {
            matchedTrades = new List<ManualTradeRecord>();
            sourceFile = "";
            var byBar = new Dictionary<int, ManualTradeAnnotation>();
            if (m_SnapshotsByBar.Count == 0) return byBar;

            string contract = Bars == null || Bars.Info == null ? "" : (Bars.Info.Name ?? "").Trim();
            List<string> candidates = new List<string>();
            if (!String.IsNullOrWhiteSpace(ManualTradeFile))
            {
                if (File.Exists(ManualTradeFile)) candidates.Add(ManualTradeFile);
            }
            else if (!String.IsNullOrWhiteSpace(ManualTradeDirectory) && Directory.Exists(ManualTradeDirectory))
            {
                try
                {
                    string[] files = Directory.GetFiles(ManualTradeDirectory, "ManualTrades_*.csv");
                    Array.Sort(files, delegate(string left, string right) {
                        int byWrite = File.GetLastWriteTimeUtc(right).CompareTo(File.GetLastWriteTimeUtc(left));
                        return byWrite != 0 ? byWrite : String.CompareOrdinal(right, left);
                    });
                    candidates.AddRange(files);
                }
                catch (Exception error)
                {
                    Output.WriteLine("Range Bar Diagnostic: manual trade scan failed: " + error.Message);
                    return byBar;
                }
            }

            if (candidates.Count == 0) return byBar;

            // Index snapshots by timestamp for fast exact matching on large charts.
            var byTime = new Dictionary<DateTime, List<DiagnosticSnapshot>>();
            int maxBarNumber = Int32.MinValue;
            foreach (KeyValuePair<int, DiagnosticSnapshot> entry in m_SnapshotsByBar)
            {
                DiagnosticSnapshot s = entry.Value;
                if (s.BarNumber > maxBarNumber) maxBarNumber = s.BarNumber;
                List<DiagnosticSnapshot> bucket;
                if (!byTime.TryGetValue(s.Time, out bucket))
                {
                    bucket = new List<DiagnosticSnapshot>();
                    byTime[s.Time] = bucket;
                }
                bucket.Add(s);
            }

            bool explicitFile = !String.IsNullOrWhiteSpace(ManualTradeFile);
            for (int fileIdx = 0; fileIdx < candidates.Count; fileIdx++)
            {
                string path = candidates[fileIdx];
                List<ManualTradeRecord> parsed = ParseManualTradeFile(path);
                if (parsed == null) continue;
                if (parsed.Count == 0)
                {
                    // If the newest run was explicitly cleared (header-only CSV), do not resurrect stale runs.
                    if (explicitFile || fileIdx == 0)
                    {
                        sourceFile = path;
                        return byBar;
                    }
                    continue;
                }

                // Require contract match when known.
                if (!String.IsNullOrEmpty(contract))
                {
                    bool anyContractMatch = false;
                    foreach (ManualTradeRecord tr in parsed)
                    {
                        if (String.Equals(tr.Contract, contract, StringComparison.OrdinalIgnoreCase))
                        {
                            anyContractMatch = true;
                            break;
                        }
                    }
                    if (!anyContractMatch && !explicitFile) continue;
                }

                var matched = new List<ManualTradeRecord>();
                foreach (ManualTradeRecord tr in parsed)
                {
                    if (!String.IsNullOrEmpty(contract) && !String.IsNullOrEmpty(tr.Contract) &&
                        !String.Equals(tr.Contract, contract, StringComparison.OrdinalIgnoreCase))
                        continue;
                    int entryBarNum = MatchEntryBarNumber(tr, byTime);
                    if (entryBarNum < 0) continue;
                    tr.MatchedEntryBarNumber = entryBarNum;
                    if (tr.HasExit)
                        tr.MatchedExitBarNumber = MatchExitBarNumber(tr, entryBarNum, byTime);
                    matched.Add(tr);
                }

                if (matched.Count > 0 || explicitFile)
                {
                    sourceFile = path;
                    matchedTrades = matched;
                    PopulateManualTradeAnnotations(matched, byBar, maxBarNumber);
                    return byBar;
                }
            }

            return byBar;
        }

        private List<ManualTradeRecord> ParseManualTradeFile(string path)
        {
            var results = new List<ManualTradeRecord>();
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream))
                {
                    string headerLine = reader.ReadLine();
                    if (String.IsNullOrWhiteSpace(headerLine)) return results;
                    List<string> headers = ParseCsvLine(headerLine);
                    var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < headers.Count; i++)
                        col[headers[i].Trim()] = i;

                    if (!col.ContainsKey("EntryTime") || !col.ContainsKey("EntryPrice") || !col.ContainsKey("Direction"))
                        return null;

                    int tradeId = 0;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (String.IsNullOrWhiteSpace(line)) continue;
                        List<string> fields = ParseCsvLine(line);
                        DateTime entryTime;
                        double entryPrice, entryOpen, entryHigh, entryLow;
                        if (!TryGetDateTime(fields, col, "EntryTime", out entryTime)) continue;
                        if (!TryGetDouble(fields, col, "EntryPrice", out entryPrice)) continue;
                        if (!TryGetDouble(fields, col, "EntryOpen", out entryOpen)) entryOpen = entryPrice;
                        if (!TryGetDouble(fields, col, "EntryHigh", out entryHigh)) entryHigh = entryPrice;
                        if (!TryGetDouble(fields, col, "EntryLow", out entryLow)) entryLow = entryPrice;

                        tradeId++;
                        var rec = new ManualTradeRecord();
                        rec.TradeId = tradeId;
                        rec.Contract = GetField(fields, col, "Contract").Trim();
                        rec.Direction = GetField(fields, col, "Direction").Trim();
                        rec.Status = GetField(fields, col, "Status").Trim();
                        int entryIdx;
                        rec.EntryBarIndex = TryGetInt(fields, col, "EntryBarIndex", out entryIdx) ? entryIdx : -1;
                        rec.EntryTime = entryTime;
                        rec.EntryPrice = entryPrice;
                        rec.EntryOpen = entryOpen;
                        rec.EntryHigh = entryHigh;
                        rec.EntryLow = entryLow;
                        rec.ExitMode = GetField(fields, col, "ExitMode").Trim();

                        DateTime exitTime;
                        double exitPrice;
                        int exitIdx;
                        if (TryGetDateTime(fields, col, "ExitTime", out exitTime) &&
                            TryGetDouble(fields, col, "ExitPrice", out exitPrice))
                        {
                            rec.HasExit = true;
                            rec.ExitTime = exitTime;
                            rec.ExitPrice = exitPrice;
                            rec.ExitBarIndex = TryGetInt(fields, col, "ExitBarIndex", out exitIdx) ? exitIdx : -1;
                            rec.ExitReason = GetField(fields, col, "ExitReason").Trim();
                        }

                        double grossTicks;
                        if (TryGetDouble(fields, col, "GrossTicks", out grossTicks))
                        {
                            rec.HasGrossTicks = true;
                            rec.GrossTicks = grossTicks;
                        }
                        double netPnl;
                        if (TryGetDouble(fields, col, "NetPnlDollars", out netPnl))
                        {
                            rec.HasNetPnlDollars = true;
                            rec.NetPnlDollars = netPnl;
                        }
                        results.Add(rec);
                    }
                }
            }
            catch (Exception error)
            {
                Output.WriteLine("Range Bar Diagnostic: could not read manual trade file " + path + ": " + error.Message);
                return null;
            }
            return results;
        }

        private int MatchEntryBarNumber(ManualTradeRecord trade, Dictionary<DateTime, List<DiagnosticSnapshot>> byTime)
        {
            List<DiagnosticSnapshot> bucket;
            if (!byTime.TryGetValue(trade.EntryTime, out bucket)) return -1;

            const double eps = 1e-4;
            DiagnosticSnapshot best = null;
            int bestIndexDelta = Int32.MaxValue;
            int expectedBar = trade.EntryBarIndex >= 0 ? trade.EntryBarIndex + 1 : -1;
            foreach (DiagnosticSnapshot s in bucket)
            {
                if (Math.Abs(s.Close - trade.EntryPrice) > eps ||
                    Math.Abs(s.Open - trade.EntryOpen) > eps ||
                    Math.Abs(s.High - trade.EntryHigh) > eps ||
                    Math.Abs(s.Low - trade.EntryLow) > eps)
                    continue;
                int delta = expectedBar >= 0 ? Math.Abs(s.BarNumber - expectedBar) : 0;
                if (best == null || delta < bestIndexDelta ||
                    (delta == bestIndexDelta && s.BarNumber < best.BarNumber))
                {
                    best = s;
                    bestIndexDelta = delta;
                }
            }
            return best == null ? -1 : best.BarNumber;
        }

        private int MatchExitBarNumber(ManualTradeRecord trade, int entryBarNumber,
                                       Dictionary<DateTime, List<DiagnosticSnapshot>> byTime)
        {
            if (trade.EntryBarIndex >= 0 && trade.ExitBarIndex >= trade.EntryBarIndex)
            {
                int expectedExitBar = entryBarNumber + (trade.ExitBarIndex - trade.EntryBarIndex);
                DiagnosticSnapshot exact;
                if (m_SnapshotsByBar.TryGetValue(expectedExitBar, out exact) && exact.Time == trade.ExitTime)
                    return expectedExitBar;
            }

            List<DiagnosticSnapshot> bucket;
            if (!byTime.TryGetValue(trade.ExitTime, out bucket)) return -1;

            int expected = (trade.EntryBarIndex >= 0 && trade.ExitBarIndex >= trade.EntryBarIndex)
                ? entryBarNumber + (trade.ExitBarIndex - trade.EntryBarIndex)
                : entryBarNumber;
            DiagnosticSnapshot best = null;
            int bestDelta = Int32.MaxValue;
            foreach (DiagnosticSnapshot s in bucket)
            {
                if (s.BarNumber < entryBarNumber) continue;
                int delta = Math.Abs(s.BarNumber - expected);
                if (best == null || delta < bestDelta)
                {
                    best = s;
                    bestDelta = delta;
                }
            }
            return best == null ? -1 : best.BarNumber;
        }

        private void PopulateManualTradeAnnotations(List<ManualTradeRecord> trades,
            Dictionary<int, ManualTradeAnnotation> byBar, int maxBarNumber)
        {
            foreach (ManualTradeRecord tr in trades)
            {
                int entryBar = tr.MatchedEntryBarNumber;
                if (entryBar < 0) continue;
                int exitBar = tr.MatchedExitBarNumber;
                if (exitBar == entryBar)
                {
                    byBar[entryBar] = new ManualTradeAnnotation { Trade = tr, EventType = "ENTRY_EXIT" };
                }
                else if (exitBar > entryBar)
                {
                    byBar[entryBar] = new ManualTradeAnnotation { Trade = tr, EventType = "ENTRY" };
                    for (int b = entryBar + 1; b < exitBar; b++)
                    {
                        if (m_SnapshotsByBar.ContainsKey(b))
                            byBar[b] = new ManualTradeAnnotation { Trade = tr, EventType = "IN_TRADE" };
                    }
                    byBar[exitBar] = new ManualTradeAnnotation { Trade = tr, EventType = "EXIT" };
                }
                else
                {
                    byBar[entryBar] = new ManualTradeAnnotation { Trade = tr, EventType = "ENTRY" };
                    if (String.Equals(tr.Status, "Open", StringComparison.OrdinalIgnoreCase))
                    {
                        for (int b = entryBar + 1; b <= maxBarNumber; b++)
                        {
                            if (m_SnapshotsByBar.ContainsKey(b) && !byBar.ContainsKey(b))
                                byBar[b] = new ManualTradeAnnotation { Trade = tr, EventType = "IN_TRADE" };
                        }
                    }
                }
            }
        }

        private void AppendManualTradesSummary(StringBuilder text, List<DiagnosticSnapshot> rangeSnapshots,
            List<ManualTradeRecord> allMatchedTrades, Dictionary<int, ManualTradeAnnotation> manualByBar,
            string sourceFile)
        {
            text.AppendLine("MANUAL TRADES SUMMARY");
            if (String.IsNullOrEmpty(sourceFile))
            {
                text.AppendLine("Source: NONE (no matching ManualTrades_*.csv found for this chart)");
                text.AppendLine();
                return;
            }

            text.AppendLine("Source: " + Path.GetFileName(sourceFile));
            var inRangeIds = new HashSet<int>();
            foreach (DiagnosticSnapshot s in rangeSnapshots)
            {
                ManualTradeAnnotation ann;
                if (manualByBar.TryGetValue(s.BarNumber, out ann))
                    inRangeIds.Add(ann.Trade.TradeId);
            }

            var inRangeTrades = new List<ManualTradeRecord>();
            int closedCount = 0, openCount = 0, wins = 0, losses = 0;
            double totalTicks = 0, totalDollars = 0;
            foreach (ManualTradeRecord tr in allMatchedTrades)
            {
                if (!inRangeIds.Contains(tr.TradeId)) continue;
                inRangeTrades.Add(tr);
                if (tr.HasExit)
                {
                    closedCount++;
                    if (tr.HasGrossTicks) totalTicks += tr.GrossTicks;
                    if (tr.HasNetPnlDollars)
                    {
                        totalDollars += tr.NetPnlDollars;
                        if (tr.NetPnlDollars > 0) wins++;
                        else if (tr.NetPnlDollars < 0) losses++;
                    }
                }
                else
                {
                    openCount++;
                }
            }

            text.AppendFormat(CultureInfo.InvariantCulture,
                "Matched in range: {0} trade(s) ({1} closed, {2} open/other; {3}W/{4}L; Gross {5:+0.##;-0.##;0}t; Net {6})\n",
                inRangeTrades.Count, closedCount, openCount, wins, losses, totalTicks,
                FormatSignedDollars(totalDollars));

            foreach (ManualTradeRecord tr in inRangeTrades)
            {
                DiagnosticSnapshot entrySnap;
                string entryContext = "";
                if (m_SnapshotsByBar.TryGetValue(tr.MatchedEntryBarNumber, out entrySnap))
                {
                    entryContext = string.Format(CultureInfo.InvariantCulture,
                        " | Entry 8/24 sep {0:F1}t, slopes {1:F1}°/{2:F1}°",
                        entrySnap.Separation824, entrySnap.FastSlope, entrySnap.SlowSlope);
                }

                if (tr.HasExit)
                {
                    string exitBarText = tr.MatchedExitBarNumber >= 0
                        ? tr.MatchedExitBarNumber.ToString(CultureInfo.InvariantCulture)
                        : "off-chart";
                    text.AppendFormat(CultureInfo.InvariantCulture,
                        "  #{0} [{1} | {2}] Entry bar {3} ({4:HH:mm:ss.fff}) @ {5:F2} -> Exit bar {6} ({7:HH:mm:ss.fff}) @ {8:F2} | {9:+0.##;-0.##;0}t ({10}) | {11}{12}\n",
                        tr.TradeId, tr.Direction, tr.Status, tr.MatchedEntryBarNumber, tr.EntryTime, tr.EntryPrice,
                        exitBarText, tr.ExitTime, tr.ExitPrice,
                        tr.HasGrossTicks ? tr.GrossTicks : 0,
                        tr.HasNetPnlDollars ? FormatSignedDollars(tr.NetPnlDollars) : "N/A",
                        tr.ExitReason, entryContext);
                }
                else
                {
                    text.AppendFormat(CultureInfo.InvariantCulture,
                        "  #{0} [{1} | {2}] Entry bar {3} ({4:HH:mm:ss.fff}) @ {5:F2} | {6}{7}\n",
                        tr.TradeId, tr.Direction, tr.Status, tr.MatchedEntryBarNumber, tr.EntryTime, tr.EntryPrice,
                        tr.ExitMode, entryContext);
                }
            }
            text.AppendLine();
        }

        private static string FormatManualTradeBarLine(ManualTradeAnnotation ann)
        {
            ManualTradeRecord tr = ann.Trade;
            if (tr.HasExit)
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "Manual Trade: #{0} {1} {2} @ {3:F2} -> {4:F2} ({5:+0.##;-0.##;0}t, {6}, {7})",
                    tr.TradeId, tr.Direction.ToUpperInvariant(), ann.EventType,
                    tr.EntryPrice, tr.ExitPrice,
                    tr.HasGrossTicks ? tr.GrossTicks : 0,
                    tr.HasNetPnlDollars ? FormatSignedDollars(tr.NetPnlDollars) : "N/A",
                    tr.ExitReason);
            }
            return string.Format(CultureInfo.InvariantCulture,
                "Manual Trade: #{0} {1} {2} @ {3:F2} ({4}, {5})",
                tr.TradeId, tr.Direction.ToUpperInvariant(), ann.EventType,
                tr.EntryPrice, tr.Status, tr.ExitMode);
        }

        private static string FormatSignedDollars(double value)
        {
            return (value < 0 ? "-$" : value > 0 ? "+$" : "$") +
                Math.Abs(value).ToString("F2", CultureInfo.InvariantCulture);
        }

        private static List<string> ParseCsvLine(string line)
        {
            var fields = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            current.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        current.Append(ch);
                    }
                }
                else
                {
                    if (ch == ',')
                    {
                        fields.Add(current.ToString());
                        current.Length = 0;
                    }
                    else if (ch == '"' && current.Length == 0)
                    {
                        inQuotes = true;
                    }
                    else
                    {
                        current.Append(ch);
                    }
                }
            }
            fields.Add(current.ToString());
            return fields;
        }

        private static string GetField(List<string> fields, Dictionary<string, int> col, string name)
        {
            int index;
            if (!col.TryGetValue(name, out index) || index < 0 || index >= fields.Count) return "";
            return fields[index] ?? "";
        }

        private static bool TryGetDouble(List<string> fields, Dictionary<string, int> col, string name, out double value)
        {
            return Double.TryParse(GetField(fields, col, name).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryGetInt(List<string> fields, Dictionary<string, int> col, string name, out int value)
        {
            return Int32.TryParse(GetField(fields, col, name).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryGetDateTime(List<string> fields, Dictionary<string, int> col, string name, out DateTime value)
        {
            string raw = GetField(fields, col, name).Trim();
            if (DateTime.TryParseExact(raw, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
                return true;
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        private class ForwardOutcome
        {
            public int Direction;
            public double EntryPrice;
            public int HorizonBars;
            public int BarsAvailable;
            public bool Complete;
            public double MfeTicks;
            public double MaeTicks;
            public double TargetTicks;
            public double StopTicks;
            public string Result;
        }

        private ForwardOutcome GetForwardOutcome(List<DiagnosticSnapshot> snapshots,
                                                  int index, int direction)
        {
            ForwardOutcome result = new ForwardOutcome();
            result.Direction = direction;
            result.EntryPrice = snapshots[index].Close;
            result.HorizonBars = Math.Max(1, OutcomeHorizonBars);
            result.TargetTicks = Math.Max(0, OutcomeTargetTicks);
            result.StopTicks = Math.Max(0, OutcomeStopTicks);
            result.BarsAvailable = Math.Min(result.HorizonBars, snapshots.Count - index - 1);
            result.Complete = result.BarsAvailable == result.HorizonBars;
            result.MfeTicks = 0;
            result.MaeTicks = 0;
            result.Result = direction == 0 ? "NO_DIRECTION" :
                            result.Complete ? "NONE" : "INCOMPLETE";
            if (direction == 0) return result;

            // All values are recorded in ticks against the same entry price.
            // The range-bar OHLC sequence is unknown, so when both exits occur
            // in a bar the conservative research label is stop-first.
            double tickSize = 0.25;
            if (Bars.Info.MinMove > 0 && Bars.Info.PriceScale > 0)
                tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            for (int forward = 1; forward <= result.BarsAvailable; forward++)
            {
                DiagnosticSnapshot future = snapshots[index + forward];
                double favorable = direction > 0
                    ? (future.High - result.EntryPrice) / tickSize
                    : (result.EntryPrice - future.Low) / tickSize;
                double adverse = direction > 0
                    ? (future.Low - result.EntryPrice) / tickSize
                    : (result.EntryPrice - future.High) / tickSize;
                result.MfeTicks = Math.Max(result.MfeTicks, favorable);
                result.MaeTicks = Math.Min(result.MaeTicks, adverse);
                bool hitTarget = result.TargetTicks > 0 && favorable >= result.TargetTicks;
                bool hitStop = result.StopTicks > 0 && adverse <= -result.StopTicks;
                if (hitStop) { result.Result = hitTarget ? "BOTH_STOP_FIRST" : "STOP"; break; }
                if (hitTarget) { result.Result = "TARGET"; break; }
            }
            return result;
        }

        private string CsvNumber(double value)
        {
            return value.ToString("F6", CultureInfo.InvariantCulture);
        }

        private string CsvText(string value)
        {
            return "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        }

        private void ShowDiagnosticWindow(string text, string title)
        {
            try
            {
                if (m_DiagnosticWindow == null || m_DiagnosticWindow.IsDisposed)
                {
                    m_DiagnosticWindow = new Form();
                    m_DiagnosticWindow.Width = 900;
                    m_DiagnosticWindow.Height = 700;
                    m_DiagnosticWindow.StartPosition = FormStartPosition.CenterScreen;
                    m_DiagnosticWindow.FormClosed += OnDiagnosticWindowClosed;
                    SplitContainer layout = new SplitContainer();
                    layout.Dock = DockStyle.Fill;
                    layout.Orientation = Orientation.Horizontal;
                    layout.SplitterDistance = 145;
                    layout.IsSplitterFixed = true;
                    TableLayoutPanel notesLayout = new TableLayoutPanel();
                    notesLayout.Dock = DockStyle.Fill;
                    notesLayout.ColumnCount = 1;
                    notesLayout.RowCount = 3;
                    notesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
                    notesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                    notesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
                    Label notesLabel = new Label();
                    notesLabel.Text = "Notes / interpretation (saved at the top of the range report):";
                    notesLabel.Dock = DockStyle.Fill;
                    notesLayout.Controls.Add(notesLabel, 0, 0);
                    m_SaveNotesButton = new Button();
                    m_SaveNotesButton.Text = "Save Notes";
                    m_SaveNotesButton.Width = 100;
                    m_SaveNotesButton.Anchor = AnchorStyles.Right;
                    m_SaveNotesButton.Click += OnSaveNotesClicked;
                    m_NotesText = new TextBox();
                    m_NotesText.Multiline = true;
                    m_NotesText.ReadOnly = false;
                    m_NotesText.Enabled = true;
                    m_NotesText.TabStop = true;
                    m_NotesText.AcceptsReturn = true;
                    m_NotesText.AcceptsTab = true;
                    m_NotesText.ShortcutsEnabled = true;
                    m_NotesText.WordWrap = true;
                    m_NotesText.ScrollBars = ScrollBars.Vertical;
                    m_NotesText.BackColor = System.Drawing.Color.LemonChiffon;
                    m_NotesText.ForeColor = System.Drawing.Color.Black;
                    m_NotesText.BorderStyle = BorderStyle.FixedSingle;
                    m_NotesText.Dock = DockStyle.Fill;
                    notesLayout.Controls.Add(m_NotesText, 0, 1);
                    notesLayout.Controls.Add(m_SaveNotesButton, 0, 2);
                    layout.Panel1.Controls.Add(notesLayout);
                    m_DiagnosticText = new TextBox();
                    m_DiagnosticText.Multiline = true;
                    m_DiagnosticText.ReadOnly = true;
                    m_DiagnosticText.WordWrap = false;
                    m_DiagnosticText.ScrollBars = ScrollBars.Both;
                    m_DiagnosticText.Dock = DockStyle.Fill;
                    m_DiagnosticText.Font = new System.Drawing.Font(
                        "Consolas", 9.0f, System.Drawing.FontStyle.Regular);
                    layout.Panel2.Controls.Add(m_DiagnosticText);
                    m_DiagnosticWindow.Controls.Add(layout);
                }
                m_DiagnosticWindow.Text = title;
                m_DiagnosticText.Text = text;
                m_DiagnosticText.SelectionStart = 0;
                m_DiagnosticText.SelectionLength = 0;
                m_DiagnosticText.ScrollToCaret();
                // MultiCharts reliably routes keyboard input to a modal form,
                // whereas modeless forms created from a study mouse event can
                // show a caret without receiving typed characters.
                // A completed selection must be obvious even when other
                // application windows currently have focus.
                m_DiagnosticWindow.TopMost = true;
                m_DiagnosticWindow.BringToFront();
                m_DiagnosticWindow.Activate();
                m_DiagnosticWindow.ShowDialog();
            }
            catch (Exception exception)
            {
                Output.WriteLine("Range Bar Diagnostic window failed: " +
                                 exception.Message);
            }
        }

        private void OnDiagnosticWindowClosed(object sender, FormClosedEventArgs args)
        {
            m_DiagnosticWindow = null;
            m_DiagnosticText = null;
            m_NotesText = null;
            m_SaveNotesButton = null;
        }

        private void OnSaveNotesClicked(object sender, EventArgs args)
        {
            if (m_ActiveRangeSnapshots == null || m_ActiveRangeSnapshots.Count == 0)
            {
                if (m_DiagnosticText != null)
                    m_DiagnosticText.Text =
                        "Select two bars with Alt+D before saving a range report.";
                return;
            }
            m_ActiveRangeExportPath = ExportRangeReport(m_ActiveRangeSnapshots,
                m_ActiveRangeManualByBar, m_ActiveRangeManualSource,
                m_NotesText == null ? "" : m_NotesText.Text,
                m_ActiveRangeExportPath);
            if (m_ActiveRangeExportPath.Length > 0 && m_DiagnosticText != null)
            {
                m_DiagnosticText.Text = m_ActiveRangeReport + "\r\n\r\n" +
                    "Report saved with notes: " + m_ActiveRangeExportPath + "\r\n" +
                    "Alt+D-click a new first bar to begin another range.";
            }
        }

        private void ClearActiveRange()
        {
            m_ActiveRangeSnapshots = null;
            m_ActiveRangeManualByBar = null;
            m_ActiveRangeManualSource = "";
            m_ActiveRangeReport = "";
            m_ActiveRangeExportPath = "";
            if (m_NotesText != null)
                m_NotesText.Text = "";
        }

        private void ShowFirstSelectionNotice(DateTime time, double price)
        {
            ClearFirstSelectionNotice();
            try
            {
                m_FirstSelectionNotice = DrwText.Create(new ChartPoint(time, price),
                    "rangebar1selected\nPlease select the second range bar.");
                if (m_FirstSelectionNotice == null) return;
                m_FirstSelectionNotice.Color = System.Drawing.Color.DodgerBlue;
                m_FirstSelectionNotice.Size = 10;
                m_FirstSelectionNotice.HStyle = ETextStyleH.Center;
                m_FirstSelectionNotice.VStyle = ETextStyleV.Above;
            }
            catch { m_FirstSelectionNotice = null; }
        }

        private void ClearFirstSelectionNotice()
        {
            if (m_FirstSelectionNotice == null) return;
            try { m_FirstSelectionNotice.Delete(); }
            catch { }
            m_FirstSelectionNotice = null;
        }

        private void ShowCompletionNotice(DateTime time, double price)
        {
            ClearCompletionNotice();
            try
            {
                m_CompletionNotice = DrwText.Create(new ChartPoint(time, price),
                    "Selection complete\nOpening diagnostic window...");
                if (m_CompletionNotice == null) return;
                m_CompletionNotice.Color = System.Drawing.Color.ForestGreen;
                m_CompletionNotice.Size = 10;
                m_CompletionNotice.HStyle = ETextStyleH.Center;
                m_CompletionNotice.VStyle = ETextStyleV.Above;
            }
            catch { m_CompletionNotice = null; }
        }

        private void ClearCompletionNotice()
        {
            if (m_CompletionNotice == null) return;
            try { m_CompletionNotice.Delete(); }
            catch { }
            m_CompletionNotice = null;
        }

        protected override void Destroy()
        {
            ClearFirstSelectionNotice();
            ClearCompletionNotice();
        }
        // SELECTIVE824_ENGINE_BEGIN
        // Kept identical to the indicator engine; verified by check_diagnostic_selective824.py.
        // Arrays are newest first. Result: +1/-1 = EMA8, +2/-2 = EMA24,
        // +3/-3 = both on the same bar. Direction is the sign; zero means no signal.
        private static class Selective824Rules
        {
            public static void ValidateConfirmations(double minimumFastSlope, int rsiLength, double minimumRsi)
            {
                if (!Finite(minimumFastSlope) || minimumFastSlope < -90 || minimumFastSlope >= 90)
                    throw new ArgumentException("MinimumCurrent8SlopeDegrees must be in [-90, 90).");
                if (rsiLength < 1)
                    throw new ArgumentException("RsiLength must be at least one.");
                if (!Finite(minimumRsi) || minimumRsi < 0 || minimumRsi > 100)
                    throw new ArgumentException("Minimum8DirectionalRsi must be in [0, 100].");
            }

            public static int ApplyConfirmations(int signal, double[] fast, double tickSize,
                double currentRsi, double minimumFastSlope, bool useRsi, double minimumRsi)
            {
                if (signal == 0 || Math.Abs(signal) > 3 || fast == null || fast.Length < 4 ||
                    !Finite(tickSize) || tickSize <= 0 || !Finite(fast[0]) || !Finite(fast[3]) ||
                    !Finite(minimumFastSlope) || minimumFastSlope < -90 || minimumFastSlope >= 90 ||
                    !Finite(minimumRsi) || minimumRsi < 0 || minimumRsi > 100) return 0;
                int direction = Math.Sign(signal);
                if (direction * Angle(fast, 0, tickSize) < minimumFastSlope) return 0;
                int sources = Math.Abs(signal);
                // RSI confirms only EMA8. Preserve EMA24 when both sources qualify.
                double alignedRsi = direction > 0 ? currentRsi : 100 - currentRsi;
                if (useRsi && (!Finite(alignedRsi) || alignedRsi < minimumRsi - 1e-10))
                    sources &= ~1;
                return direction * sources;
            }

            public static bool ValidTime(int hhmm)
            {
                return hhmm >= 0 && hhmm <= 2359 && hhmm % 100 < 60;
            }

            public static bool InWindow(DateTime time, int start, int end)
            {
                if (!ValidTime(start) || !ValidTime(end) || start >= end) return false;
                int minute = time.Hour * 60 + time.Minute;
                return minute >= (start / 100) * 60 + start % 100 &&
                       minute < (end / 100) * 60 + end % 100;
            }

            public static double Angle(double[] ema, int back, double tickSize)
            {
                return Math.Atan2(ema[back] - ema[back + 3], 3 * tickSize) * 180.0 / Math.PI;
            }

            private static bool Finite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            public static int Evaluate(double[] fast, double[] slow, double tickSize,
                double open, double low, double high, double close,
                double priorLow, double olderLow, double priorHigh, double olderHigh,
                DateTime time, int start, int end, double minimum8Gap, double minimum24Slope)
            {
                if (!InWindow(time, start, end) || fast == null || slow == null ||
                    fast.Length < 10 || slow.Length < 10 || !Finite(tickSize) || tickSize <= 0 ||
                    !Finite(open) || !Finite(low) || !Finite(high) || !Finite(close) ||
                    !Finite(priorLow) || !Finite(olderLow) || !Finite(priorHigh) || !Finite(olderHigh) ||
                    !Finite(minimum8Gap) || minimum8Gap < 4 || !Finite(minimum24Slope) ||
                    minimum24Slope < 0 || minimum24Slope >= 90 ||
                    low > Math.Min(open, close) || high < Math.Max(open, close)) return 0;
                double rangeTicks = (high - low) / tickSize;
                if (Math.Abs(rangeTicks - 6.0) > 0.00001) return 0;
                for (int i = 0; i < 10; i++)
                    if (!Finite(fast[i]) || !Finite(slow[i])) return 0;
                int direction = fast[0] > slow[0] ? 1 : fast[0] < slow[0] ? -1 : 0;
                if (direction == 0) return 0;

                double bestFast = Double.NegativeInfinity;
                double bestSlow = Double.NegativeInfinity;
                double slowAverage = 0, gapAverage = 0;
                for (int back = 0; back < 7; back++)
                {
                    double f = direction * Angle(fast, back, tickSize);
                    double s = direction * Angle(slow, back, tickSize);
                    bestFast = Math.Max(bestFast, f);
                    bestSlow = Math.Max(bestSlow, s);
                    if (back < 5)
                    {
                        slowAverage += s;
                        gapAverage += Math.Abs(fast[back] - slow[back]) / tickSize;
                    }
                }
                slowAverage /= 5;
                gapAverage /= 5;
                double currentFast = direction * Angle(fast, 0, tickSize);
                double currentSlow = direction * Angle(slow, 0, tickSize);

                // Original EMA8 gates plus the tighter current eleven-tick gap.
                double currentGap = Math.Abs(fast[0] - slow[0]) / tickSize;
                double penetration = (direction > 0 ? fast[0] - low : high - fast[0]) / tickSize;
                double comparable = Math.Round(penetration / 0.5) * 0.5;
                bool depthPass = penetration >= 0 && penetration < 1 || comparable >= 1 && comparable <= 4.5;
                double displacement = direction > 0 ? (Math.Min(priorLow, olderLow) - low) / tickSize :
                                                    (high - Math.Max(priorHigh, olderHigh)) / tickSize;
                bool eight = currentGap >= Math.Max(minimum8Gap, rangeTicks * 0.5) &&
                    bestFast >= 39 && bestSlow >= 39 && low <= fast[0] && high >= fast[0] &&
                    direction * (close - fast[0]) >= 0 && direction * (close - open) >= 0 &&
                    depthPass && displacement >= 1;

                // Original EMA24 gates plus current three-bar slow slope >=30.
                double minimumGap24 = currentFast >= 20 ? 2 : 3;
                bool twentyfour = bestFast >= 18 && slowAverage >= 20 && currentSlow >= minimum24Slope &&
                    gapAverage >= minimumGap24 && low <= slow[0] + tickSize && high >= slow[0] - tickSize &&
                    direction * (close - slow[0]) > 0 && direction * (close - open) > 0;
                int sources = (eight ? 1 : 0) | (twentyfour ? 2 : 0);
                return direction * sources;
            }
        }
        // SELECTIVE824_ENGINE_END
        // SELECTIVE824_RSI_BEGIN
        // Close-based Wilder RSI, seeded by the first Length completed changes.
        // This matches the research rather than relying on a platform RSI variant.
        private sealed class Selective824WilderRsi
        {
            private int m_Length, m_Count, m_LastBar;
            private bool m_HasClose;
            private double m_PreviousClose, m_Gain, m_Loss;
            public double Value { get; private set; }

            public void Reset(int length)
            {
                if (length < 1) throw new ArgumentException("RSI length must be positive.");
                m_Length = length;
                m_Count = 0;
                m_LastBar = Int32.MinValue;
                m_HasClose = false;
                m_PreviousClose = m_Gain = m_Loss = 0;
                Value = Double.NaN;
            }

            public void Update(int bar, double close)
            {
                if (m_Length < 1 || bar <= m_LastBar || Double.IsNaN(close) || Double.IsInfinity(close)) return;
                m_LastBar = bar;
                if (!m_HasClose)
                {
                    m_PreviousClose = close;
                    m_HasClose = true;
                    return;
                }
                double delta = close - m_PreviousClose;
                m_PreviousClose = close;
                double gain = Math.Max(delta, 0), loss = Math.Max(-delta, 0);
                if (m_Count < m_Length)
                {
                    m_Gain += gain;
                    m_Loss += loss;
                    m_Count++;
                    if (m_Count < m_Length) return;
                    m_Gain /= m_Length;
                    m_Loss /= m_Length;
                }
                else
                {
                    m_Gain = (m_Gain * (m_Length - 1) + gain) / m_Length;
                    m_Loss = (m_Loss * (m_Length - 1) + loss) / m_Length;
                }
                Value = m_Gain + m_Loss > 0 ? 100 * m_Gain / (m_Gain + m_Loss) : 50;
            }
        }
        // SELECTIVE824_RSI_END
    }
}
