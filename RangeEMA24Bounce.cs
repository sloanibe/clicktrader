using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // Historical/display-only 24 EMA bounce visualizer. It has no trading,
    // projections, or order-management code.
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    public class RangeEMA24Bounce : IndicatorObject
    {
        private const int FastEmaLength = 8;
        private const int SlowEmaLength = 24;
        private const int SlopeBars = 3;
        private const int FastSlopeLookbackBars = 7;

        [Input] public bool ShowDisplay { get; set; }

        private XAverage m_FastEMA;
        private XAverage m_SlowEMA;
        private int m_LastSignalBar;
        private readonly List<IDrawObject> m_DisplayDrawings =
            new List<IDrawObject>();
        public RangeEMA24Bounce(object ctx) : base(ctx)
        {
            ShowDisplay = true;
        }

        protected override void Create()
        {
            m_FastEMA = new XAverage(this);
            m_SlowEMA = new XAverage(this);
        }

        protected override void StartCalc()
        {
            ClearDisplayDrawings();
            m_FastEMA.Length = FastEmaLength;
            m_FastEMA.Price = Bars.Close;
            m_SlowEMA.Length = SlowEmaLength;
            m_SlowEMA.Price = Bars.Close;
        }

        protected override void CalcBar()
        {
            if (!ShowDisplay)
            {
                ClearDisplayDrawings();
                return;
            }

            // Mark only a completed bar; a live bar is not a historical
            // signal and must not create an early or repeated arrow.
            if (Bars.Status != EBarState.Close ||
                Bars.CurrentBar < SlopeBars + FastSlopeLookbackBars) return;

            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (tickSize <= 0) tickSize = 0.25;

            // Seven fast-slope readings, each spanning three bars, require
            // ten EMA values. Slow slope and separation still average five bars.
            double[] fast = new double[FastSlopeLookbackBars + SlopeBars];
            double[] slow = new double[FastSlopeLookbackBars + SlopeBars];
            for (int back = 0; back < fast.Length; back++)
            {
                fast[back] = m_FastEMA[back];
                slow[back] = m_SlowEMA[back];
            }
            int direction = Range24BounceRules.Evaluate(fast, slow, tickSize,
                Bars.Open[0], Bars.Low[0], Bars.High[0], Bars.Close[0]);
            if (direction == 0) return;
            DrawBounceArrow(direction, tickSize);
        }

        // DISPLAY_BEGIN
        private void DrawBounceArrow(int direction, double tickSize)
        {
            if (m_LastSignalBar == Bars.CurrentBar) return;
            // Bar-number anchoring distinguishes range bars sharing a time
            // and lets the arrow appear as soon as the signal bar completes.
            double arrowPrice = direction > 0 ? Bars.Low[0] - (2 * tickSize)
                                              : Bars.High[0] + (2 * tickSize);
            IArrowObject arrow = DrwArrow.Create(
                new ChartPoint(Bars.CurrentBar, arrowPrice), direction < 0);
            if (arrow != null)
            {
                arrow.Color = Color.DarkViolet;
                arrow.Size = 4;
                m_DisplayDrawings.Add(arrow);
            }
            m_LastSignalBar = Bars.CurrentBar;
            double labelPrice = direction > 0 ? Bars.Low[0] - (4 * tickSize)
                                              : Bars.High[0] + (4 * tickSize);
            ITextObject label = DrwText.Create(new ChartPoint(Bars.CurrentBar, labelPrice), "24");
            if (label == null) return;
            label.Color = Color.DarkViolet;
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
    // Arrays run newest to oldest. All inputs must describe completed bars.
    internal static class Range24BounceRules
    {
        public static int Evaluate(double[] fast, double[] slow, double tickSize,
                                   double open, double low, double high,
                                   double close)
        {
            if (tickSize <= 0 || fast.Length < 10 || slow.Length < 8) return 0;
            bool bullishFastSlope = false, bearishFastSlope = false;
            double slowAverage = 0, separationAverage = 0;
            double currentFastSlope = 0;
            for (int back = 0; back < 7; back++)
            {
                double fastSlope = Math.Atan2(fast[back] - fast[back + 3],
                    3 * tickSize) * 180.0 / Math.PI;
                if (back == 0) currentFastSlope = fastSlope;
                bullishFastSlope |= fastSlope >= 18;
                bearishFastSlope |= fastSlope <= -18;
                if (back < 5)
                {
                    slowAverage += Math.Atan2(slow[back] - slow[back + 3],
                        3 * tickSize) * 180.0 / Math.PI;
                    separationAverage += Math.Abs(fast[back] - slow[back]) / tickSize;
                }
            }
            slowAverage /= 5;
            separationAverage /= 5;
            // Only a current fast slope in the signal direction permits
            // a smaller average gap; historical strength alone does not.
            bool strongCurrentFastSlope = fast[0] > slow[0]
                ? currentFastSlope >= 20 : currentFastSlope <= -20;
            double minimumSeparation = strongCurrentFastSlope ? 2 : 3;
            // One minimum price increment of tolerance outside the bar range.
            if (separationAverage < minimumSeparation || low > slow[0] + tickSize ||
                high < slow[0] - tickSize)
                return 0;

            // EMA conditions establish the trend; touch and a matching body
            // closing on the trend side identify the bounce, with no prior-bar gate.
            if (fast[0] > slow[0] && bullishFastSlope && slowAverage >= 20 &&
                close > slow[0] && close > open)
                return 1;
            if (fast[0] < slow[0] && bearishFastSlope && slowAverage <= -20 &&
                close < slow[0] && close < open)
                return -1;
            return 0;
        }
    }
    // ENGINE_END

}
