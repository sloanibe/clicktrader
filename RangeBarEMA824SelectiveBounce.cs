using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // RangeBar-8-24 EMA Selective Bounce: plot both EMAs and mark every qualifying
    // completed six-tick bar.
    // Both setups use the same 06:45-14:00 chart-time window. No daily entry
    // limit, virtual-position lock, profit/stop simulation, or order submission.
    [SameAsSymbol(true)]
    [UpdateOnEveryTick(true)]
    [RecoverDrawings(false)]
    public class RangeBarEMA824SelectiveBounce : IndicatorObject
    {
        private const int RequiredHistory = 10;
        private XAverage m_FastEMA;
        private XAverage m_SlowEMA;
        private IPlotObject m_FastPlot;
        private IPlotObject m_SlowPlot;
        private int m_LastSignalBar;
        private readonly Selective824WilderRsi m_Rsi = new Selective824WilderRsi();
        private readonly List<IDrawObject> m_DisplayDrawings = new List<IDrawObject>();

        [Input] public bool ShowDisplay { get; set; }
        [Input] public bool ShowEMALines { get; set; }
        [Input] public int StartTime { get; set; }
        [Input] public int EndTime { get; set; }
        [Input] public double Minimum8SeparationTicks { get; set; }
        [Input] public double Minimum24SlopeDegrees { get; set; }
        [Input] public double MinimumCurrent8SlopeDegrees { get; set; }
        [Input] public bool Use8RsiFilter { get; set; }
        [Input] public int RsiLength { get; set; }
        [Input] public double Minimum8DirectionalRsi { get; set; }

        public RangeBarEMA824SelectiveBounce(object ctx) : base(ctx)
        {
            ShowDisplay = true;
            ShowEMALines = true;
            StartTime = 645;
            EndTime = 1400;
            Minimum8SeparationTicks = 11.0;
            Minimum24SlopeDegrees = 30.0;
            MinimumCurrent8SlopeDegrees = 40.0;
            Use8RsiFilter = true;
            RsiLength = 28;
            Minimum8DirectionalRsi = 60.0;
        }

        protected override void Create()
        {
            m_FastEMA = new XAverage(this);
            m_SlowEMA = new XAverage(this);
            m_FastPlot = AddPlot(new PlotAttributes("8 EMA", EPlotShapes.Line,
                Color.MediumSeaGreen, Color.Empty, 2, 0, true));
            m_SlowPlot = AddPlot(new PlotAttributes("24 EMA", EPlotShapes.Line,
                Color.DarkViolet, Color.Empty, 2, 0, true));
        }

        protected override void StartCalc()
        {
            ClearDisplayDrawings();
            RangeBarEMA824SelectiveBounceRules.ValidateConfirmations(
                MinimumCurrent8SlopeDegrees, RsiLength, Minimum8DirectionalRsi);
            m_Rsi.Reset(RsiLength);
            if (!RangeBarEMA824SelectiveBounceRules.ValidTime(StartTime) ||
                !RangeBarEMA824SelectiveBounceRules.ValidTime(EndTime) || StartTime >= EndTime)
                throw new ArgumentException("Use a same-day StartTime/EndTime in HHmm format, with start before end.");
            if (Double.IsNaN(Minimum8SeparationTicks) || Double.IsInfinity(Minimum8SeparationTicks) ||
                Minimum8SeparationTicks < 4.0)
                throw new ArgumentException("Minimum8SeparationTicks must be at least the baseline four ticks.");
            if (Double.IsNaN(Minimum24SlopeDegrees) || Double.IsInfinity(Minimum24SlopeDegrees) ||
                Minimum24SlopeDegrees < 0 || Minimum24SlopeDegrees >= 90)
                throw new ArgumentException("Minimum24SlopeDegrees must be between zero and 90 degrees, excluding 90.");
            m_FastEMA.Length = 8;
            m_FastEMA.Price = Bars.Close;
            m_SlowEMA.Length = 24;
            m_SlowEMA.Price = Bars.Close;
        }

        protected override void CalcBar()
        {
            // Update once per completed bar across all hours, even while hidden.
            // Forming bars and repeated close callbacks cannot advance RSI.
            if (Bars.Status == EBarState.Close)
                m_Rsi.Update(Bars.CurrentBar, Bars.Close[0]);
            // Lines remain visible outside the entry window and can update on
            // the live bar. Signal arrows require a completed bar below.
            m_FastPlot.Set(ShowDisplay && ShowEMALines ? m_FastEMA[0] : Double.NaN);
            m_SlowPlot.Set(ShowDisplay && ShowEMALines ? m_SlowEMA[0] : Double.NaN);
            if (!ShowDisplay)
            {
                ClearDisplayDrawings();
                return;
            }
            if (Bars.Status != EBarState.Close || Bars.CurrentBar < RequiredHistory ||
                m_LastSignalBar == Bars.CurrentBar) return;

            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (tickSize <= 0) tickSize = 0.25;
            double[] fast = new double[RequiredHistory];
            double[] slow = new double[RequiredHistory];
            for (int back = 0; back < RequiredHistory; back++)
            {
                fast[back] = m_FastEMA[back];
                slow[back] = m_SlowEMA[back];
            }
            int signal = RangeBarEMA824SelectiveBounceRules.Evaluate(fast, slow, tickSize,
                Bars.Open[0], Bars.Low[0], Bars.High[0], Bars.Close[0],
                Bars.Low[1], Bars.Low[2], Bars.High[1], Bars.High[2],
                Bars.Time[0], StartTime, EndTime, Minimum8SeparationTicks, Minimum24SlopeDegrees);
            signal = RangeBarEMA824SelectiveBounceRules.ApplyConfirmations(signal, fast, tickSize,
                m_Rsi.Value, MinimumCurrent8SlopeDegrees, Use8RsiFilter, Minimum8DirectionalRsi);
            if (signal != 0) DrawSignal(signal, tickSize);
        }

        // DISPLAY_BEGIN
        private void DrawSignal(int signal, double tickSize)
        {
            if (m_LastSignalBar == Bars.CurrentBar) return;
            int direction = signal > 0 ? 1 : -1;
            int sources = Math.Abs(signal);
            Color color = sources == 1 ? Color.MediumSeaGreen :
                          sources == 2 ? Color.DarkViolet : Color.DarkOrange;
            string text = sources == 1 ? "8" : sources == 2 ? "24" : "8+24";
            double arrowPrice = direction > 0 ? Bars.Low[0] - 2 * tickSize : Bars.High[0] + 2 * tickSize;
            IArrowObject arrow = DrwArrow.Create(new ChartPoint(Bars.CurrentBar, arrowPrice), direction < 0);
            if (arrow != null)
            {
                arrow.Color = color;
                arrow.Size = 4;
                m_DisplayDrawings.Add(arrow);
            }
            m_LastSignalBar = Bars.CurrentBar;
            double labelPrice = direction > 0 ? Bars.Low[0] - 4 * tickSize : Bars.High[0] + 4 * tickSize;
            ITextObject label = DrwText.Create(new ChartPoint(Bars.CurrentBar, labelPrice), text);
            if (label == null) return;
            label.Color = color;
            label.Size = 9;
            label.HStyle = ETextStyleH.Center;
            label.VStyle = direction > 0 ? ETextStyleV.Below : ETextStyleV.Above;
            m_DisplayDrawings.Add(label);
        }
        // DISPLAY_END

        private void ClearDisplayDrawings()
        {
            foreach (IDrawObject drawing in m_DisplayDrawings)
            {
                if (drawing == null) continue;
                try { drawing.Delete(); }
                catch { }
            }
            m_DisplayDrawings.Clear();
            m_LastSignalBar = 0;
        }

        protected override void Destroy()
        {
            ClearDisplayDrawings();
        }
    }

    // ENGINE_BEGIN
    // Arrays are newest first. Result: +1/-1 = EMA8, +2/-2 = EMA24,
    // +3/-3 = both on the same bar. Direction is the sign; zero means no signal.
    internal static class RangeBarEMA824SelectiveBounceRules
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
    // ENGINE_END

    // RSI_BEGIN
    // Close-based Wilder RSI, seeded by the first Length completed changes.
    // This matches the research rather than relying on a platform RSI variant.
    internal sealed class Selective824WilderRsi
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
    // RSI_END
}
