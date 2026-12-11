using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // RangeBarManualStyleLab (Exploratory Visual Lab Indicator)
    // Preemptively previews and marks two clean, non-spaghetti range-bar pullback setups:
    //   1. Primary  (8 EMA):  Breakout + established run + exact 2-bar pullback to sloping 8 EMA + color flip.
    //   2. Secondary (24 EMA): Breakout + orderly first pullback (allowing up to 1 slight noise bar,
    //                          capped depth & streak, 24 EMA not flattening sharply) + color flip.
    //
    // Purely visual / exploratory: does not submit broker orders.
    [SameAsSymbol(true)]
    [UpdateOnEveryTick(true)]
    [RecoverDrawings(false)]
    public class RangeBarManualStyleLab : IndicatorObject
    {
        private const int FastEmaLength = 8;
        private const int SlowEmaLength = 24;
        private const int HistoryCapacity = 160;

        private XAverage m_FastEMA;
        private XAverage m_SlowEMA;
        private IPlotObject m_FastPlot;
        private IPlotObject m_SlowPlot;

        private readonly List<LabBarSnapshot> m_History = new List<LabBarSnapshot>();
        private readonly List<IDrawObject> m_SignalDrawings = new List<IDrawObject>();
        private readonly List<IDrawObject> m_ArmedDrawings = new List<IDrawObject>();

        private int m_LastClosedBar;
        private LabActiveSetup m_ActiveSetup;

        // --- Simple, clean user inputs ---
        [Input] public bool ShowDisplay { get; set; }
        [Input] public bool ShowEMALines { get; set; }
        [Input] public int StartTime { get; set; }
        [Input] public int EndTime { get; set; }
        [Input] public bool Enable8EmaSignals { get; set; }
        [Input] public bool Enable24EmaSignals { get; set; }
        [Input] public bool ShowPreemptiveArmed { get; set; }
        [Input] public bool ShowStopAndTargetLines { get; set; }
        [Input] public bool ShowOneBarTargetLine { get; set; }
        [Input] public bool EnforceOneActiveSetup { get; set; }

        // Selectivity knobs (transparent, orthogonal parameters)
        // MinEstablishedRunBars for 8 EMA: 0 = baseline, 11 = standard (recommended), 20 = strict.
        [Input] public int MinEstablishedRunBars { get; set; }
        [Input] public double Min8SlopeDegrees { get; set; }
        [Input] public double Min8BreakoutTicks { get; set; }
        [Input] public double Min24SlopeDegrees { get; set; }
        [Input] public double Max24PullbackTicks { get; set; }
        [Input] public double Min24SlopeRetentionPct { get; set; }
        [Input] public double Min24BreakoutTicks { get; set; }

        public RangeBarManualStyleLab(object ctx) : base(ctx)
        {
            ShowDisplay = true;
            ShowEMALines = false; // Default false so it overlays cleanly on RangeBarTradingEMAs
            StartTime = 630;
            EndTime = 1100;
            Enable8EmaSignals = true;
            Enable24EmaSignals = true;
            ShowPreemptiveArmed = true;
            ShowStopAndTargetLines = true;
            ShowOneBarTargetLine = true;
            EnforceOneActiveSetup = true;

            MinEstablishedRunBars = 11;
            Min8SlopeDegrees = 40.0;
            Min8BreakoutTicks = 21.0;
            Min24SlopeDegrees = 20.0;
            Max24PullbackTicks = 24.0;
            Min24SlopeRetentionPct = 40.0;
            Min24BreakoutTicks = 5.0;
        }

        protected override void Create()
        {
            m_FastEMA = new XAverage(this);
            m_SlowEMA = new XAverage(this);
            m_FastPlot = AddPlot(new PlotAttributes("Lab 8 EMA", EPlotShapes.Line,
                Color.Yellow, Color.Empty, 2, 0, true));
            m_SlowPlot = AddPlot(new PlotAttributes("Lab 24 EMA", EPlotShapes.Line,
                Color.Black, Color.Empty, 2, 0, true));
        }

        protected override void StartCalc()
        {
            ClearAllDrawings();
            m_History.Clear();
            m_LastClosedBar = -1;
            m_ActiveSetup = null;

            if (!RangeBarManualStyleLabEngine.ValidTime(StartTime) ||
                !RangeBarManualStyleLabEngine.ValidTime(EndTime) || StartTime >= EndTime)
                throw new ArgumentException("StartTime and EndTime must be valid same-day HHmm values with StartTime < EndTime.");

            m_FastEMA.Length = FastEmaLength;
            m_FastEMA.Price = Bars.Close;
            m_SlowEMA.Length = SlowEmaLength;
            m_SlowEMA.Price = Bars.Close;
        }

        protected override void CalcBar()
        {
            double tickSize = GetTickSize();

            if (ShowDisplay && ShowEMALines)
            {
                m_FastPlot.Set(m_FastEMA[0], Color.Yellow);
                m_SlowPlot.Set(m_SlowEMA[0], Color.Black);
            }
            else
            {
                m_FastPlot.Set(Double.NaN, Color.Transparent);
                m_SlowPlot.Set(Double.NaN, Color.Transparent);
            }

            if (!ShowDisplay)
            {
                ClearAllDrawings();
                return;
            }

            LabRuleConfig cfg = BuildConfig();

            // 1. On completed bar: record snapshot, resolve active setup, evaluate confirmed signals
            if (Bars.Status == EBarState.Close && Bars.CurrentBar != m_LastClosedBar)
            {
                m_LastClosedBar = Bars.CurrentBar;
                ClearArmedDrawings();

                LabBarSnapshot snap = BuildClosedSnapshot(tickSize);
                AppendHistory(snap);

                // Resolve active simulated setup on this newly completed bar before checking for new entries
                if (m_ActiveSetup != null)
                {
                    if (RangeBarManualStyleLabEngine.StepActiveSetup(m_ActiveSetup, snap, tickSize))
                        m_ActiveSetup = null;
                }

                // Evaluate confirmed entry on this completed bar
                if (m_History.Count >= RangeBarManualStyleLabEngine.RequiredHistoryBars &&
                    (!EnforceOneActiveSetup || m_ActiveSetup == null))
                {
                    LabSignalResult sig = RangeBarManualStyleLabEngine.EvaluateConfirmed(
                        m_History, m_History.Count - 1, tickSize, cfg);
                    if (sig.Kind != LabSignalKind.None)
                    {
                        DrawConfirmedSignal(sig, snap, tickSize);
                        if (EnforceOneActiveSetup)
                            m_ActiveSetup = RangeBarManualStyleLabEngine.CreateActiveSetup(sig, snap, tickSize);
                    }
                }

                // Immediately preview whether the NEXT forming bar is now preemptively ARMED
                if (ShowPreemptiveArmed && Bars.LastBarOnChart &&
                    m_History.Count >= RangeBarManualStyleLabEngine.RequiredHistoryBars &&
                    (!EnforceOneActiveSetup || m_ActiveSetup == null))
                {
                    double rangeTicks = EstimateRangeTicks(snap, tickSize);
                    LabArmedPreview armed = RangeBarManualStyleLabEngine.EvaluateArmed(
                        m_History, m_History.Count - 1, tickSize, rangeTicks,
                        Double.NaN, Double.NaN, cfg);
                    if (armed.Kind != LabSignalKind.None)
                        DrawArmedPreview(armed, Bars.CurrentBar + 1, tickSize);
                }
                return;
            }

            // 2. On live forming bar: update preemptive ARMED trigger/stop/target levels in real time
            if (ShowPreemptiveArmed && Bars.LastBarOnChart && Bars.Status != EBarState.Close)
            {
                ClearArmedDrawings();
                if (m_History.Count >= RangeBarManualStyleLabEngine.RequiredHistoryBars &&
                    (!EnforceOneActiveSetup || m_ActiveSetup == null))
                {
                    LabBarSnapshot lastClosed = m_History[m_History.Count - 1];
                    double rangeTicks = EstimateRangeTicks(lastClosed, tickSize);
                    LabArmedPreview armed = RangeBarManualStyleLabEngine.EvaluateArmed(
                        m_History, m_History.Count - 1, tickSize, rangeTicks,
                        Bars.High[0], Bars.Low[0], cfg);
                    if (armed.Kind != LabSignalKind.None)
                        DrawArmedPreview(armed, Bars.CurrentBar, tickSize);
                }
            }
        }

        private LabRuleConfig BuildConfig()
        {
            LabRuleConfig cfg = new LabRuleConfig();
            cfg.StartTime = StartTime;
            cfg.EndTime = EndTime;
            cfg.Enable8Ema = Enable8EmaSignals;
            cfg.Enable24Ema = Enable24EmaSignals;
            cfg.MinEstablishedRunBars = Math.Max(0, MinEstablishedRunBars);
            cfg.Min8SlopeDegrees = Min8SlopeDegrees;
            cfg.Min8BreakoutTicks = Min8BreakoutTicks;
            cfg.Min24SlopeDegrees = Min24SlopeDegrees;
            cfg.Max24PullbackTicks = Max24PullbackTicks;
            cfg.Min24SlopeRetention = Min24SlopeRetentionPct / 100.0;
            cfg.Min24BreakoutTicks = Min24BreakoutTicks;
            return cfg;
        }

        private double GetTickSize()
        {
            double tickSize = Bars.Info.PriceScale == 0
                ? 0.25
                : (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            return tickSize > 0 ? tickSize : 0.25;
        }

        private double EstimateRangeTicks(LabBarSnapshot snap, double tickSize)
        {
            double rt = Math.Round((snap.High - snap.Low) / tickSize);
            return rt >= 2.0 && rt <= 40.0 ? rt : 7.0;
        }

        private LabBarSnapshot BuildClosedSnapshot(double tickSize)
        {
            LabBarSnapshot s = new LabBarSnapshot();
            s.BarNumber = Bars.CurrentBar;
            s.Time = Bars.Time[0];
            s.Open = Bars.Open[0];
            s.High = Bars.High[0];
            s.Low = Bars.Low[0];
            s.Close = Bars.Close[0];
            s.Ema8 = m_FastEMA[0];
            s.Ema24 = m_SlowEMA[0];
            s.SepTicks = Math.Abs(s.Ema8 - s.Ema24) / tickSize;
            if (m_History.Count >= 3)
            {
                LabBarSnapshot old = m_History[m_History.Count - 3];
                s.Slope8 = RangeBarManualStyleLabEngine.Angle(s.Ema8, old.Ema8, 3, tickSize);
                s.Slope24 = RangeBarManualStyleLabEngine.Angle(s.Ema24, old.Ema24, 3, tickSize);
            }
            return s;
        }

        private void AppendHistory(LabBarSnapshot snap)
        {
            m_History.Add(snap);
            if (m_History.Count > HistoryCapacity)
                m_History.RemoveAt(0);
        }

        private void DrawConfirmedSignal(LabSignalResult sig, LabBarSnapshot snap, double tickSize)
        {
            int dir = sig.Direction;
            bool is8 = sig.Kind == LabSignalKind.Ema8Bounce;
            Color color = is8
                ? (dir > 0 ? Color.FromArgb(0, 135, 0) : Color.FromArgb(210, 70, 0))
                : Color.DarkViolet;
            string labelText = is8
                ? (dir > 0 ? "8L" : "8S")
                : (dir > 0 ? "24L" : "24S");

            double arrowPrice = dir > 0
                ? snap.Low - 2.0 * tickSize
                : snap.High + 2.0 * tickSize;
            IArrowObject arrow = DrwArrow.Create(new ChartPoint(snap.BarNumber, arrowPrice), dir < 0);
            if (arrow != null)
            {
                arrow.Color = color;
                arrow.Size = 4;
                m_SignalDrawings.Add(arrow);
            }

            double textPrice = dir > 0
                ? snap.Low - 4.5 * tickSize
                : snap.High + 4.5 * tickSize;
            ITextObject lbl = DrwText.Create(new ChartPoint(snap.BarNumber, textPrice), labelText);
            if (lbl != null)
            {
                lbl.Color = color;
                lbl.Size = 9;
                lbl.HStyle = ETextStyleH.Center;
                lbl.VStyle = dir > 0 ? ETextStyleV.Below : ETextStyleV.Above;
                m_SignalDrawings.Add(lbl);
            }

            if (ShowStopAndTargetLines)
            {
                double rangeTicks = EstimateRangeTicks(snap, tickSize);
                double entryPrice = snap.Close;
                double stopPrice = entryPrice - dir * (2.0 * rangeTicks * tickSize);
                double targetPrice = entryPrice + dir * (1.0 * rangeTicks * tickSize);

                AddShortSegment(snap.BarNumber, snap.BarNumber + 3, stopPrice,
                    Color.Firebrick, ETLStyle.ToolDotted, 2, m_SignalDrawings);
                if (ShowOneBarTargetLine)
                {
                    AddShortSegment(snap.BarNumber, snap.BarNumber + 3, targetPrice,
                        Color.SeaGreen, ETLStyle.ToolDotted, 2, m_SignalDrawings);
                }
            }
        }

        private void DrawArmedPreview(LabArmedPreview armed, int targetBar, double tickSize)
        {
            int dir = armed.Direction;
            bool is8 = armed.Kind == LabSignalKind.Ema8Bounce;
            Color triggerColor = is8 ? Color.DarkGoldenrod : Color.DarkCyan;
            string tag = (is8 ? "ARM 8" : "ARM 24") + (dir > 0 ? "L" : "S");

            int leftBar = Math.Max(1, targetBar - 1);
            int rightBar = targetBar + 4;

            // Projected flip-bar completion / entry trigger line
            AddShortSegment(leftBar, rightBar, armed.TriggerPrice,
                triggerColor, ETLStyle.ToolDashed, 2, m_ArmedDrawings);

            ITextObject trigLabel = DrwText.Create(
                new ChartPoint(rightBar, armed.TriggerPrice), tag);
            if (trigLabel != null)
            {
                trigLabel.Color = triggerColor;
                trigLabel.Size = 9;
                trigLabel.HStyle = ETextStyleH.Left;
                trigLabel.VStyle = dir > 0 ? ETextStyleV.Above : ETextStyleV.Below;
                m_ArmedDrawings.Add(trigLabel);
            }

            if (ShowStopAndTargetLines)
            {
                AddShortSegment(leftBar, rightBar, armed.StopPrice,
                    Color.Firebrick, ETLStyle.ToolDotted, 2, m_ArmedDrawings);
                ITextObject stopLabel = DrwText.Create(
                    new ChartPoint(rightBar, armed.StopPrice), "2B SL");
                if (stopLabel != null)
                {
                    stopLabel.Color = Color.Firebrick;
                    stopLabel.Size = 8;
                    stopLabel.HStyle = ETextStyleH.Left;
                    stopLabel.VStyle = dir > 0 ? ETextStyleV.Below : ETextStyleV.Above;
                    m_ArmedDrawings.Add(stopLabel);
                }

                if (ShowOneBarTargetLine)
                {
                    AddShortSegment(leftBar, rightBar, armed.OneBarTargetPrice,
                        Color.SeaGreen, ETLStyle.ToolDotted, 2, m_ArmedDrawings);
                    ITextObject tgtLabel = DrwText.Create(
                        new ChartPoint(rightBar, armed.OneBarTargetPrice), "1B TP");
                    if (tgtLabel != null)
                    {
                        tgtLabel.Color = Color.SeaGreen;
                        tgtLabel.Size = 8;
                        tgtLabel.HStyle = ETextStyleH.Left;
                        tgtLabel.VStyle = dir > 0 ? ETextStyleV.Above : ETextStyleV.Below;
                        m_ArmedDrawings.Add(tgtLabel);
                    }
                }
            }
        }

        private void AddShortSegment(int startBar, int endBar, double price,
            Color color, ETLStyle style, int size, List<IDrawObject> bucket)
        {
            ITrendLineObject line = DrwTrendLine.Create(
                new ChartPoint(startBar, price),
                new ChartPoint(endBar, price));
            if (line == null) return;
            line.ExtLeft = false;
            line.ExtRight = false;
            line.Color = color;
            line.Style = style;
            line.Size = size;
            bucket.Add(line);
        }

        private void ClearArmedDrawings()
        {
            DeleteDrawings(m_ArmedDrawings);
        }

        private void ClearAllDrawings()
        {
            DeleteDrawings(m_ArmedDrawings);
            DeleteDrawings(m_SignalDrawings);
        }

        private static void DeleteDrawings(List<IDrawObject> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                IDrawObject d = list[i];
                if (d == null) continue;
                try { d.Delete(); }
                catch { }
            }
            list.Clear();
        }

        protected override void Destroy()
        {
            ClearAllDrawings();
        }
    }

    internal enum LabSignalKind
    {
        None = 0,
        Ema8Bounce = 1,
        Ema24Bounce = 2
    }

    internal sealed class LabBarSnapshot
    {
        public int BarNumber;
        public DateTime Time;
        public double Open;
        public double High;
        public double Low;
        public double Close;
        public double Ema8;
        public double Ema24;
        public double Slope8;
        public double Slope24;
        public double SepTicks;
    }

    internal sealed class LabRuleConfig
    {
        public int StartTime;
        public int EndTime;
        public bool Enable8Ema;
        public bool Enable24Ema;
        public int MinEstablishedRunBars;
        public double Min8SlopeDegrees;
        public double Min8BreakoutTicks;
        public double Min24SlopeDegrees;
        public double Max24PullbackTicks;
        public double Min24SlopeRetention;
        public double Min24BreakoutTicks;
    }

    internal struct LabSignalResult
    {
        public LabSignalKind Kind;
        public int Direction;
    }

    internal struct LabArmedPreview
    {
        public LabSignalKind Kind;
        public int Direction;
        public double TriggerPrice;
        public double StopPrice;
        public double OneBarTargetPrice;
    }

    internal sealed class LabActiveSetup
    {
        public int Direction;
        public double EntryPrice;
        public double StopPrice;
        public int BarsElapsed;
    }

    // Pure, stateless, zero-spaghetti rule engine.
    // Operates strictly causally on completed bars in history[0 .. idx].
    internal static class RangeBarManualStyleLabEngine
    {
        public const int RequiredHistoryBars = 120;
        private const int SpreadAllowanceTicks = 2;
        private const double MinSlope24ForEma8 = 40.0;
        private const double MinSepTicks = 6.0;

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

        public static double Angle(double current, double older, int barsBack, double tickSize)
        {
            return Math.Atan2(current - older, barsBack * tickSize) * (180.0 / Math.PI);
        }

        private static int BarColor(LabBarSnapshot b)
        {
            if (b.Close > b.Open) return 1;
            if (b.Close < b.Open) return -1;
            // On a range bar, an Open == Close doji closes at either its High (bullish rejection)
            // or its Low (bearish rejection).
            if (b.High > b.Low)
                return (b.Close - b.Low) > (b.High - b.Close) ? 1 : -1;
            return 0;
        }

        private static int FindSwingExtremeIndex(IList<LabBarSnapshot> hist, int endExclusive, int dir)
        {
            int start = Math.Max(0, endExclusive - 14);
            int bestIdx = start;
            for (int k = start + 1; k < endExclusive; k++)
            {
                if (dir > 0)
                {
                    if (hist[k].High >= hist[bestIdx].High) bestIdx = k;
                }
                else
                {
                    if (hist[k].Low <= hist[bestIdx].Low) bestIdx = k;
                }
            }
            return bestIdx;
        }

        private static double Box100BreakoutMarginTicks(IList<LabBarSnapshot> hist, int idx, int pkIdx, int dir, double tickSize)
        {
            int boxStart = idx - 110;
            int boxEnd = idx - 10;
            if (boxStart < 0 || boxEnd <= boxStart) return -999.0;

            if (dir > 0)
            {
                double boxHi = hist[boxStart].High;
                for (int k = boxStart + 1; k < boxEnd; k++)
                    if (hist[k].High > boxHi) boxHi = hist[k].High;
                return (hist[pkIdx].High - boxHi) / tickSize;
            }
            else
            {
                double boxLo = hist[boxStart].Low;
                for (int k = boxStart + 1; k < boxEnd; k++)
                    if (hist[k].Low < boxLo) boxLo = hist[k].Low;
                return (boxLo - hist[pkIdx].Low) / tickSize;
            }
        }

        private static int CountEstablishedRun24(IList<LabBarSnapshot> hist, int idx, int dir)
        {
            int run = 0;
            for (int k = idx; k >= 0 && run < 100; k--)
            {
                bool onTrendSide = dir > 0
                    ? hist[k].Low > hist[k].Ema24
                    : hist[k].High < hist[k].Ema24;
                if (onTrendSide) run++;
                else break;
            }
            return run;
        }

        private static int CountConsecutiveOppositeBars(IList<LabBarSnapshot> hist, int beforeIdx, int dir)
        {
            int opp = 0;
            for (int k = beforeIdx; k >= 0 && opp < 10; k--)
            {
                if (BarColor(hist[k]) == -dir) opp++;
                else break;
            }
            return opp;
        }

        private static double MaxSepLast6(IList<LabBarSnapshot> hist, int idx)
        {
            int start = Math.Max(0, idx - 6);
            double best = 0.0;
            for (int k = start; k <= idx; k++)
                if (hist[k].SepTicks > best) best = hist[k].SepTicks;
            return best;
        }

        // --- Confirmed bar evaluation (runs once per closed bar) ---
        public static LabSignalResult EvaluateConfirmed(IList<LabBarSnapshot> hist, int idx,
            double tickSize, LabRuleConfig cfg)
        {
            LabSignalResult none = new LabSignalResult();
            if (idx < RequiredHistoryBars - 1 || tickSize <= 0) return none;

            LabBarSnapshot cur = hist[idx];
            if (!InWindow(cur.Time, cfg.StartTime, cfg.EndTime)) return none;

            int dir = cur.Ema8 > cur.Ema24 ? 1 : (cur.Ema8 < cur.Ema24 ? -1 : 0);
            if (dir == 0 || BarColor(cur) != dir) return none;

            if (cfg.Enable8Ema && IsConfirmedEma8Bounce(hist, idx, dir, tickSize, cfg))
            {
                LabSignalResult res = new LabSignalResult();
                res.Kind = LabSignalKind.Ema8Bounce;
                res.Direction = dir;
                return res;
            }

            if (cfg.Enable24Ema && IsConfirmedEma24Bounce(hist, idx, dir, tickSize, cfg))
            {
                LabSignalResult res = new LabSignalResult();
                res.Kind = LabSignalKind.Ema24Bounce;
                res.Direction = dir;
                return res;
            }

            return none;
        }

        private static bool IsConfirmedEma8Bounce(IList<LabBarSnapshot> hist, int idx, int dir,
            double tickSize, LabRuleConfig cfg)
        {
            LabBarSnapshot cur = hist[idx];
            if (dir * cur.Slope8 < cfg.Min8SlopeDegrees || dir * cur.Slope24 < MinSlope24ForEma8) return false;
            if (cur.SepTicks < MinSepTicks) return false;

            // Exact 2 opposite-color pullback bars before the flip bar
            if (CountConsecutiveOppositeBars(hist, idx - 1, dir) != 2) return false;

            // Contact with 8 EMA without buckling through it
            double gap8 = (dir > 0 ? cur.Low - cur.Ema8 : cur.Ema8 - cur.High) / tickSize;
            double pen8 = -gap8;
            bool closeOk = dir > 0 ? cur.Close >= cur.Ema8 : cur.Close <= cur.Ema8;
            if (!closeOk || gap8 > 0.5 || pen8 > 5.0) return false;

            // Out of older 100-bar range + established trend run away from 24 EMA
            int pkIdx = FindSwingExtremeIndex(hist, idx, dir);
            if (Box100BreakoutMarginTicks(hist, idx, pkIdx, dir, tickSize) < cfg.Min8BreakoutTicks)
                return false;
            if (cfg.MinEstablishedRunBars > 0 &&
                CountEstablishedRun24(hist, idx, dir) < cfg.MinEstablishedRunBars)
                return false;

            return true;
        }

        private static bool IsConfirmedEma24Bounce(IList<LabBarSnapshot> hist, int idx, int dir,
            double tickSize, LabRuleConfig cfg)
        {
            LabBarSnapshot cur = hist[idx];
            if (dir * cur.Slope24 < cfg.Min24SlopeDegrees) return false;
            if (MaxSepLast6(hist, idx) < MinSepTicks) return false;

            // Previous bar must be opposite color so current bar is a real color flip
            if (BarColor(hist[idx - 1]) != -dir) return false;

            // Contact with 24 EMA without crashing through it
            double gap24 = (dir > 0 ? cur.Low - cur.Ema24 : cur.Ema24 - cur.High) / tickSize;
            double pen24 = -gap24;
            bool closeOk = dir > 0 ? cur.Close >= cur.Ema24 : cur.Close <= cur.Ema24;
            if (!closeOk || gap24 > 0.5 || pen24 > 4.5) return false;

            // Orderly pullback geometry from recent swing extreme (2 to 7 bars)
            int pkIdx = FindSwingExtremeIndex(hist, idx, dir);
            int barsFromSwing = idx - pkIdx;
            if (barsFromSwing < 2 || barsFromSwing > 7) return false;

            // Breakout beyond older 100-bar range
            if (Box100BreakoutMarginTicks(hist, idx, pkIdx, dir, tickSize) < cfg.Min24BreakoutTicks)
                return false;

            // Allow up to 1 slight noise flutter bar between swing extreme and entry; >= 2 opposite bars total.
            // Include the swing-extreme bar itself if it already reversed to opposite color.
            int countStart = BarColor(hist[pkIdx]) == -dir ? pkIdx : pkIdx + 1;
            int pauseBars = 0;
            int oppBars = 0;
            for (int k = countStart; k < idx; k++)
            {
                int col = BarColor(hist[k]);
                if (col == dir) pauseBars++;
                else if (col == -dir) oppBars++;
            }
            if (pauseBars > 1 || oppBars < 2) return false;

            // Fresh first touch of 24 EMA from this swing (skip 2nd/3rd touches)
            for (int k = pkIdx + 1; k < idx - 1; k++)
            {
                bool touched = dir > 0 ? hist[k].Low <= hist[k].Ema24 : hist[k].High >= hist[k].Ema24;
                if (touched) return false;
            }

            // Cap counter-trend momentum (Nov 6 07:05 rule): <= 3 straight opp bars & capped pullback depth
            if (CountConsecutiveOppositeBars(hist, idx - 1, dir) > 3) return false;
            double pbDepthTicks = (dir > 0 ? hist[pkIdx].High - cur.Low : cur.High - hist[pkIdx].Low) / tickSize;
            if (pbDepthTicks > cfg.Max24PullbackTicks) return false;

            // 24 EMA must not flatten sharply into the touch (slope retention check)
            double d24Now = dir * (cur.Ema24 - hist[idx - 1].Ema24) / tickSize;
            double d24Peak = 0.0;
            for (int k = Math.Max(1, pkIdx); k < idx; k++)
            {
                double step = dir * (hist[k].Ema24 - hist[k - 1].Ema24) / tickSize;
                if (step > d24Peak) d24Peak = step;
            }
            if (d24Peak <= 0.05 || (d24Now / d24Peak) < cfg.Min24SlopeRetention) return false;

            return true;
        }

        // --- Preemptive "ARMED" preview (runs 1 bar early on the live forming bar!) ---
        public static LabArmedPreview EvaluateArmed(IList<LabBarSnapshot> hist, int lastClosedIdx,
            double tickSize, double rangeTicks, double liveHigh, double liveLow, LabRuleConfig cfg)
        {
            LabArmedPreview none = new LabArmedPreview();
            if (lastClosedIdx < RequiredHistoryBars - 1 || tickSize <= 0) return none;

            LabBarSnapshot prev = hist[lastClosedIdx];
            if (!InWindow(prev.Time, cfg.StartTime, cfg.EndTime)) return none;

            int dir = prev.Ema8 > prev.Ema24 ? 1 : (prev.Ema8 < prev.Ema24 ? -1 : 0);
            if (dir == 0) return none;

            // Must currently be sitting on an opposite-color pullback bar waiting for the flip
            if (BarColor(prev) != -dir) return none;

            // Estimate where the next trend-color flip bar will close based on live wick (or prior close)
            double anchorExtreme = dir > 0
                ? (!Double.IsNaN(liveLow) ? liveLow : prev.Close)
                : (!Double.IsNaN(liveHigh) ? liveHigh : prev.Close);
            double triggerPrice = dir > 0
                ? anchorExtreme + rangeTicks * tickSize
                : anchorExtreme - rangeTicks * tickSize;

            // 1. Check preemptive 8 EMA Armed state (just finished 2 opposite bars near 8 EMA)
            if (cfg.Enable8Ema && IsArmedEma8(hist, lastClosedIdx, dir, tickSize, anchorExtreme, cfg))
                return BuildPreview(LabSignalKind.Ema8Bounce, dir, triggerPrice, rangeTicks, tickSize);

            // 2. Check preemptive 24 EMA Armed state (orderly pullback arriving at 24 EMA)
            if (cfg.Enable24Ema && IsArmedEma24(hist, lastClosedIdx, dir, tickSize, anchorExtreme, triggerPrice, cfg))
                return BuildPreview(LabSignalKind.Ema24Bounce, dir, triggerPrice, rangeTicks, tickSize);

            return none;
        }

        private static bool IsArmedEma8(IList<LabBarSnapshot> hist, int lastIdx, int dir,
            double tickSize, double anchorExtreme, LabRuleConfig cfg)
        {
            LabBarSnapshot prev = hist[lastIdx];
            if (dir * prev.Slope8 < cfg.Min8SlopeDegrees - 5.0 || dir * prev.Slope24 < MinSlope24ForEma8 - 5.0)
                return false;
            if (prev.SepTicks < MinSepTicks) return false;
            if (CountConsecutiveOppositeBars(hist, lastIdx, dir) != 2) return false;

            // Already near or touching 8 EMA without having blown way through it
            double dist8 = (dir > 0 ? anchorExtreme - prev.Ema8 : prev.Ema8 - anchorExtreme) / tickSize;
            if (dist8 > 3.5 || dist8 < -5.0) return false;

            int pkIdx = FindSwingExtremeIndex(hist, lastIdx + 1, dir);
            if (Box100BreakoutMarginTicks(hist, lastIdx, pkIdx, dir, tickSize) < cfg.Min8BreakoutTicks)
                return false;
            if (cfg.MinEstablishedRunBars > 0 &&
                CountEstablishedRun24(hist, lastIdx, dir) < cfg.MinEstablishedRunBars)
                return false;

            return true;
        }

        private static bool IsArmedEma24(IList<LabBarSnapshot> hist, int lastIdx, int dir,
            double tickSize, double anchorExtreme, double triggerPrice, LabRuleConfig cfg)
        {
            LabBarSnapshot prev = hist[lastIdx];
            if (dir * prev.Slope24 < cfg.Min24SlopeDegrees) return false;
            if (MaxSepLast6(hist, lastIdx) < MinSepTicks) return false;

            // Approaching or touching 24 EMA without crashing through it
            double dist24 = (dir > 0 ? anchorExtreme - prev.Ema24 : prev.Ema24 - anchorExtreme) / tickSize;
            if (dist24 > 4.5 || dist24 < -4.5) return false;

            int pkIdx = FindSwingExtremeIndex(hist, lastIdx + 1, dir);
            int nextBarsFromSwing = (lastIdx + 1) - pkIdx;
            if (nextBarsFromSwing < 2 || nextBarsFromSwing > 7) return false;
            if (Box100BreakoutMarginTicks(hist, lastIdx, pkIdx, dir, tickSize) < cfg.Min24BreakoutTicks)
                return false;

            int countStart = BarColor(hist[pkIdx]) == -dir ? pkIdx : pkIdx + 1;
            int pauseBars = 0;
            int oppBars = 0;
            for (int k = countStart; k <= lastIdx; k++)
            {
                int col = BarColor(hist[k]);
                if (col == dir) pauseBars++;
                else if (col == -dir) oppBars++;
            }
            if (pauseBars > 1 || oppBars < 2) return false;
            if (CountConsecutiveOppositeBars(hist, lastIdx, dir) > 3) return false;

            for (int k = pkIdx + 1; k < lastIdx; k++)
            {
                bool touched = dir > 0 ? hist[k].Low <= hist[k].Ema24 : hist[k].High >= hist[k].Ema24;
                if (touched) return false;
            }

            double pbDepthTicks = (dir > 0 ? hist[pkIdx].High - anchorExtreme : anchorExtreme - hist[pkIdx].Low) / tickSize;
            if (pbDepthTicks > cfg.Max24PullbackTicks) return false;

            // Project exact 1-bar EMA24 slope if the next flip bar completes at triggerPrice
            double alpha24 = 2.0 / 25.0;
            double projectedEma24 = prev.Ema24 + alpha24 * (triggerPrice - prev.Ema24);
            double d24Now = dir * (projectedEma24 - prev.Ema24) / tickSize;
            double d24Peak = 0.0;
            for (int k = Math.Max(1, pkIdx); k <= lastIdx; k++)
            {
                double step = dir * (hist[k].Ema24 - hist[k - 1].Ema24) / tickSize;
                if (step > d24Peak) d24Peak = step;
            }
            if (d24Peak <= 0.05 || (d24Now / d24Peak) < cfg.Min24SlopeRetention) return false;

            return true;
        }

        private static LabArmedPreview BuildPreview(LabSignalKind kind, int dir, double triggerPrice,
            double rangeTicks, double tickSize)
        {
            LabArmedPreview p = new LabArmedPreview();
            p.Kind = kind;
            p.Direction = dir;
            p.TriggerPrice = triggerPrice;
            p.StopPrice = triggerPrice - dir * (2.0 * rangeTicks * tickSize);
            p.OneBarTargetPrice = triggerPrice + dir * (1.0 * rangeTicks * tickSize);
            return p;
        }

        // --- Simple active-setup resolver (prevents duplicate signals before current trade resolves) ---
        public static LabActiveSetup CreateActiveSetup(LabSignalResult sig, LabBarSnapshot entryBar, double tickSize)
        {
            double rangeTicks = Math.Round((entryBar.High - entryBar.Low) / tickSize);
            if (rangeTicks < 2.0 || rangeTicks > 40.0) rangeTicks = 7.0;

            LabActiveSetup setup = new LabActiveSetup();
            setup.Direction = sig.Direction;
            setup.EntryPrice = entryBar.Close;
            // Fixed 2-bar stop (plus 2-tick spread allowance) so intrabar wicks don't whipsaw exit state
            setup.StopPrice = entryBar.Close - sig.Direction * ((2.0 * rangeTicks + SpreadAllowanceTicks) * tickSize);
            setup.BarsElapsed = 0;
            return setup;
        }

        // Returns true once the active setup has resolved (hit fixed 2-bar stop or closed profitable on opposite bar)
        public static bool StepActiveSetup(LabActiveSetup setup, LabBarSnapshot bar, double tickSize)
        {
            setup.BarsElapsed++;
            double spread = SpreadAllowanceTicks * tickSize;
            double eps = tickSize * 1e-6;
            int d = setup.Direction;

            double adverseQuote = (d > 0 ? bar.Low : bar.High) - d * spread;
            if (d * (adverseQuote - setup.StopPrice) <= eps)
                return true;

            double closeQuote = bar.Close - d * spread;
            if (BarColor(bar) == -d && d * (closeQuote - setup.EntryPrice) > eps)
                return true;

            return setup.BarsElapsed >= 60;
        }
    }
}
