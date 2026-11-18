using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // 2-sec Momentum: ordinary-price pullback timing, with manual range-chart context.
    [SameAsSymbol(false), UpdateOnEveryTick(true), RecoverDrawings(false)]
    public class TwoSecondMomentum : IndicatorObject
    {
        [Input] public int VelocityBars { get; set; }
        [Input] public int SmoothingLength { get; set; }
        [Input] public int BaselineBars { get; set; }
        [Input] public double MinimumExcursionTicks { get; set; }
        [Input] public double ExcursionRangeMultiple { get; set; }
        [Input] public double MinimumImpulseTicks { get; set; }
        [Input] public double ImpulseRangeMultiple { get; set; }
        [Input] public double StallFraction { get; set; }
        [Input] public double MinimumTurnTicks { get; set; }
        [Input] public double TurnRangeMultiple { get; set; }
        [Input] public int SetupExpiryBars { get; set; }
        [Input] public bool RequirePriceConfirmation { get; set; }
        // -1 = short arrows only; 1 = long arrows only; 0 = both.
        [Input] public int SignalDirection { get; set; }
        [Input] public bool ShowLivePreview { get; set; }
        [Input] public bool ShowPriceArrows { get; set; }
        [Input] public bool ShowPriceWarnings { get; set; }
        [Input] public double MarkerOffsetTicks { get; set; }
        [Input] public int MaximumPriceMarkers { get; set; }
        [Input] public bool EnableTimingAlerts { get; set; }

        private MomentumEngine m_Engine;
        private IPlotObject m_Velocity, m_Histogram, m_Zero, m_LongThreshold, m_ShortThreshold;
        private IPlotObject m_LongWarning, m_ShortWarning, m_Long, m_Short;
        private readonly Queue<IDrawObject> m_Drawings = new Queue<IDrawObject>();
        private double m_Tick;

        public TwoSecondMomentum(object ctx) : base(ctx)
        {
            VelocityBars = 3; SmoothingLength = 2; BaselineBars = 20;
            MinimumExcursionTicks = 4; ExcursionRangeMultiple = 1.5;
            MinimumImpulseTicks = 0.5; ImpulseRangeMultiple = 0.25;
            StallFraction = 0.5; MinimumTurnTicks = 0.25; TurnRangeMultiple = 0.1;
            SetupExpiryBars = 12; RequirePriceConfirmation = true; SignalDirection = 0;
            ShowLivePreview = ShowPriceArrows = ShowPriceWarnings = true;
            MarkerOffsetTicks = 2; MaximumPriceMarkers = 1000; EnableTimingAlerts = false;
        }

        protected override void Create()
        {
            m_Histogram = Plot("Velocity histogram", EPlotShapes.Histogram, Color.SteelBlue, 3);
            m_Velocity = Plot("2-sec Momentum (ticks/bar)", EPlotShapes.Line, Color.DodgerBlue, 2);
            m_Zero = Plot("Zero", EPlotShapes.Line, Color.Gray, 1);
            m_LongThreshold = Plot("Long turn threshold", EPlotShapes.Line, Color.DarkGreen, 1);
            m_ShortThreshold = Plot("Short turn threshold", EPlotShapes.Line, Color.Maroon, 1);
            m_LongWarning = Plot("Downward pullback stalling", EPlotShapes.Point, Color.Orange, 6);
            m_ShortWarning = Plot("Upward pullback stalling", EPlotShapes.Point, Color.Orange, 6);
            m_Long = Plot("LONG turn", EPlotShapes.Point, Color.LimeGreen, 10);
            m_Short = Plot("SHORT turn", EPlotShapes.Point, Color.Red, 10);
        }

        private IPlotObject Plot(string name, EPlotShapes shape, Color color, int width)
        {
            return AddPlot(new PlotAttributes(name, shape, color, Color.Empty, width, 0, true));
        }

        protected override void StartCalc()
        {
            ClearDrawings();
            if (Bars.Info.Resolution.Type != EResolution.Second ||
                Bars.Info.Resolution.Size != 2 || Bars.Info.Resolution.ChartType != ChartType.Regular)
                throw new ArgumentException("2-sec Momentum requires ordinary two-second bars. Add it to the regular candlestick chart, not the range or Heikin Ashi chart.");
            if (!Finite(MarkerOffsetTicks) || MarkerOffsetTicks < 0 || MaximumPriceMarkers < 1)
                throw new ArgumentException("MarkerOffsetTicks must be nonnegative and MaximumPriceMarkers positive.");
            m_Tick = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            m_Engine = new MomentumEngine(new Settings {
                VelocityBars = VelocityBars, Smooth = SmoothingLength, Baseline = BaselineBars,
                MinExcursion = MinimumExcursionTicks, ExcursionMultiple = ExcursionRangeMultiple,
                MinImpulse = MinimumImpulseTicks, ImpulseMultiple = ImpulseRangeMultiple,
                StallFraction = StallFraction, MinTurn = MinimumTurnTicks,
                TurnMultiple = TurnRangeMultiple, Expiry = SetupExpiryBars,
                PriceConfirmation = RequirePriceConfirmation, Direction = SignalDirection, Tick = m_Tick
            });
        }

        protected override void CalcBar()
        {
            bool closed = Bars.Status == EBarState.Close;
            Reading r = m_Engine.Evaluate(Bars.CurrentBar, Bars.Time[0],
                Bars.Open[0], Bars.High[0], Bars.Low[0], Bars.Close[0], closed);
            bool visible = r.Ready && (closed || ShowLivePreview);
            Color color = r.VelocityTicks > 0
                ? (r.ChangeTicks < 0 ? Color.Orange : Color.LimeGreen)
                : r.VelocityTicks < 0 ? (r.ChangeTicks > 0 ? Color.Orange : Color.Red) : Color.Gray;
            if (!closed) color = Color.SlateGray;
            m_Histogram.Set(visible ? r.VelocityTicks : Double.NaN, color);
            m_Velocity.Set(visible ? r.VelocityTicks : Double.NaN, closed ? Color.DodgerBlue : Color.SlateGray);
            m_Zero.Set(0);
            m_LongThreshold.Set(r.Ready && SignalDirection >= 0 ? r.LongThresholdTicks : Double.NaN);
            m_ShortThreshold.Set(r.Ready && SignalDirection <= 0 ? -r.ShortThresholdTicks : Double.NaN);
            m_LongWarning.Set(closed && r.LongWarning ? r.VelocityTicks : Double.NaN);
            m_ShortWarning.Set(closed && r.ShortWarning ? r.VelocityTicks : Double.NaN);
            m_Long.Set(closed && r.Long ? r.VelocityTicks : Double.NaN);
            m_Short.Set(closed && r.Short ? r.VelocityTicks : Double.NaN);
            if (!closed || !r.NewClose) return;
            if (ShowPriceWarnings)
            {
                if (r.LongWarning) DrawWarning(1);
                if (r.ShortWarning) DrawWarning(-1);
            }
            if (ShowPriceArrows)
            {
                if (r.Long) DrawArrow(1);
                if (r.Short) DrawArrow(-1);
            }
            if (EnableTimingAlerts && Alerts.Enabled && Alerts.CheckAlertLastBar && (r.Long || r.Short))
                Alerts.Alert("2-sec Momentum: {0} turn; check the range-chart setup.", r.Long ? "LONG" : "SHORT");
        }

        private double MarkerPrice(int direction, double extraTicks)
        {
            return direction > 0 ? Bars.Low[0] - (MarkerOffsetTicks + extraTicks) * m_Tick
                : Bars.High[0] + (MarkerOffsetTicks + extraTicks) * m_Tick;
        }

        private void DrawArrow(int direction)
        {
            // Explicitly target the symbol subchart, not the oscillator pane.
            IArrowObject arrow = DrwArrow.Create(new ChartPoint(Bars.Time[0], MarkerPrice(direction, 0)),
                direction < 0, false);
            if (arrow == null) return;
            arrow.Color = direction > 0 ? Color.LimeGreen : Color.Red;
            arrow.Size = 4;
            KeepDrawing(arrow);
        }

        private void DrawWarning(int direction)
        {
            ITextObject dot = DrwText.Create(new ChartPoint(Bars.Time[0], MarkerPrice(direction, 2)), "\u25cf", false);
            if (dot == null) return;
            dot.Color = Color.Orange; dot.Size = 9;
            dot.HStyle = ETextStyleH.Center;
            dot.VStyle = direction > 0 ? ETextStyleV.Below : ETextStyleV.Above;
            KeepDrawing(dot);
        }

        private void KeepDrawing(IDrawObject drawing)
        {
            m_Drawings.Enqueue(drawing);
            while (m_Drawings.Count > MaximumPriceMarkers) m_Drawings.Dequeue().Delete();
        }

        private void ClearDrawings()
        {
            while (m_Drawings.Count > 0) m_Drawings.Dequeue().Delete();
        }

        // ENGINE_BEGIN -- tests compile this actual engine without chart APIs.
        internal sealed class Settings
        {
            public int VelocityBars = 3, Smooth = 2, Baseline = 20, Expiry = 12, Direction;
            public double Tick = .25, MinExcursion = 4, ExcursionMultiple = 1.5;
            public double MinImpulse = .5, ImpulseMultiple = .25, StallFraction = .5;
            public double MinTurn = .25, TurnMultiple = .1;
            public bool PriceConfirmation = true;

            public void Validate()
            {
                if (VelocityBars < 1 || Smooth < 1 || Baseline < 1 || Expiry < 1 ||
                    Direction < -1 || Direction > 1 || !Positive(Tick) || !Positive(MinExcursion) ||
                    !Positive(MinImpulse) || !Positive(MinTurn) || !Finite(StallFraction) ||
                    StallFraction <= 0 || StallFraction >= 1 || !Nonnegative(ExcursionMultiple) ||
                    !Nonnegative(ImpulseMultiple) || !Nonnegative(TurnMultiple))
                    throw new ArgumentException("Invalid 2-sec Momentum inputs: positive lengths/tick/floors, nonnegative range multiples, 0 < StallFraction < 1, and SignalDirection -1/0/1 required.");
            }
        }

        internal sealed class Reading
        {
            public double VelocityTicks, RawTicks, ChangeTicks, ScaleTicks;
            public double LongThresholdTicks, ShortThresholdTicks, RetreatTicks;
            public bool Ready, NewClose, Long, Short, LongWarning, ShortWarning, LongArmed, ShortArmed;
            public Reading Copy() { return (Reading)MemberwiseClone(); }
        }

        private sealed class Rally
        {
            public bool Tracking, Qualified, Stalled;
            public double Scale, Anchor, ExtremeClose, ExtremePrice, PeakVelocity;
            public int LastProgress;
            public void Reset() { Tracking = Qualified = Stalled = false; }
        }

        internal sealed class MomentumEngine
        {
            private readonly Settings p;
            private readonly Queue<double> closes = new Queue<double>();
            private readonly Queue<double> ranges = new Queue<double>();
            private readonly Rally upward = new Rally(), downward = new Rally();
            private double rangeSum, velocity, previousClose, previousHigh, previousLow;
            private int lastBar = -1, velocitySamples;
            private DateTime lastTime;
            private Reading lastReading;

            public MomentumEngine(Settings settings) { settings.Validate(); p = settings; }

            public Reading Evaluate(int bar, DateTime time, double open, double high,
                double low, double close, bool completed)
            {
                if (!Finite(open) || !Finite(high) || !Finite(low) || !Finite(close) ||
                    high < Math.Max(open, close) || low > Math.Min(open, close))
                    throw new ArgumentException("Invalid ordinary OHLC.");
                if (bar == lastBar && completed)
                {
                    Reading duplicate = lastReading.Copy(); duplicate.NewClose = false; return duplicate;
                }
                if (bar <= lastBar)
                    throw new ArgumentException("Bars must advance; create a new engine for a historical rebuild.");

                // A fixed-bar velocity is only a six-second velocity on contiguous
                // two-second data. Missing bars, sessions and backwards clocks rewarm.
                bool gap = lastBar >= 0 && (bar != lastBar + 1 || (time - lastTime).TotalSeconds != 2);
                bool canMeasure = !gap && closes.Count == p.VelocityBars;
                double scale = !gap && ranges.Count > 0 ? Math.Max(p.Tick, rangeSum / ranges.Count) : p.Tick;
                double raw = canMeasure ? (close - closes.Peek()) / p.VelocityBars : 0;
                bool seeded = !gap && velocitySamples > 0;
                double next = canMeasure ? (seeded ? velocity + 2.0 / (p.Smooth + 1) * (raw - velocity) : raw) : 0;
                Reading r = new Reading {
                    VelocityTicks = next / p.Tick, RawTicks = raw / p.Tick,
                    ChangeTicks = (next - (seeded ? velocity : next)) / p.Tick,
                    ScaleTicks = scale / p.Tick,
                    Ready = canMeasure && ranges.Count >= p.Baseline && velocitySamples + 1 >= p.Smooth,
                    LongThresholdTicks = TurnThreshold(!gap && downward.Tracking ? downward.Scale : scale) / p.Tick,
                    ShortThresholdTicks = TurnThreshold(!gap && upward.Tracking ? upward.Scale : scale) / p.Tick
                };
                if (!completed) return r; // Previews cannot alter EMA, setup or event state.

                if (gap)
                {
                    closes.Clear(); ranges.Clear(); rangeSum = 0; velocitySamples = 0;
                    upward.Reset(); downward.Reset();
                }
                if (r.Ready)
                {
                    // Rally direction +1 times a short; -1 times a long.
                    Advance(upward, 1, bar, close, high, low, next, seeded ? velocity : 0, scale, r);
                    Advance(downward, -1, bar, close, high, low, next, seeded ? velocity : 0, scale, r);
                }
                r.ShortArmed = upward.Qualified; r.LongArmed = downward.Qualified;
                // Keep the firing setup's threshold on its signal candle even
                // though consumption has already cleared that setup's state.
                if (!r.Short) r.ShortThresholdTicks = TurnThreshold(upward.Tracking ? upward.Scale : scale) / p.Tick;
                if (!r.Long) r.LongThresholdTicks = TurnThreshold(downward.Tracking ? downward.Scale : scale) / p.Tick;
                double span = lastBar < 0 || gap ? high - low :
                    Math.Max(high - low, Math.Max(Math.Abs(high - previousClose), Math.Abs(low - previousClose)));
                closes.Enqueue(close);
                if (closes.Count > p.VelocityBars) closes.Dequeue();
                ranges.Enqueue(span); rangeSum += span;
                if (ranges.Count > p.Baseline) rangeSum -= ranges.Dequeue();
                velocity = next;
                if (canMeasure) velocitySamples++;
                previousClose = close; previousHigh = high; previousLow = low;
                lastBar = bar; lastTime = time; r.NewClose = true; lastReading = r.Copy();
                return r;
            }

            private void Advance(Rally rally, int side, int bar, double close, double high,
                double low, double currentVelocity, double previousVelocity, double scale, Reading r)
            {
                int tradeDirection = -side;
                if (p.Direction != 0 && p.Direction != tradeDirection) { rally.Reset(); return; }
                double v = side * currentVelocity, price = side * close;
                bool wasQualified = rally.Qualified;
                if (rally.Tracking && bar - rally.LastProgress > p.Expiry)
                {
                    // An expired setup cannot resurrect until a new momentum episode.
                    rally.Reset();
                    return;
                }
                if (!rally.Tracking)
                {
                    // A new positive episode is necessary after expiry or consumption.
                    if (v <= 0 || side * previousVelocity > 0) return;
                    rally.Tracking = true; rally.Scale = scale;
                    rally.Anchor = side * previousClose; rally.ExtremeClose = price;
                    foreach (double priorClose in closes)
                        rally.Anchor = Math.Min(rally.Anchor, side * priorClose);
                    rally.ExtremePrice = side > 0 ? high : -low;
                    rally.PeakVelocity = v; rally.LastProgress = bar;
                }
                rally.Anchor = Math.Min(rally.Anchor, price);
                rally.ExtremePrice = Math.Max(rally.ExtremePrice, side > 0 ? high : -low);
                if (price > rally.ExtremeClose)
                {
                    rally.ExtremeClose = price; rally.LastProgress = bar;
                }
                rally.PeakVelocity = Math.Max(rally.PeakVelocity, v);
                if (!rally.Qualified)
                {
                    if (v <= 0) { rally.Reset(); return; }
                    rally.Qualified = rally.ExtremeClose - rally.Anchor >=
                        Math.Max(p.MinExcursion * p.Tick, p.ExcursionMultiple * rally.Scale) &&
                        rally.PeakVelocity >= Math.Max(p.MinImpulse * p.Tick, p.ImpulseMultiple * rally.Scale);
                }
                if (!wasQualified) return; // The rally must exist before its failure.

                bool fading = v <= rally.PeakVelocity * p.StallFraction;
                if (!fading) rally.Stalled = false;
                else if (!rally.Stalled && side * r.ChangeTicks < 0)
                {
                    rally.Stalled = true;
                    if (side > 0) r.ShortWarning = true; else r.LongWarning = true;
                }
                bool priceTurn = !p.PriceConfirmation || (side > 0 ? close < previousLow : close > previousHigh);
                if (rally.Stalled && v <= -TurnThreshold(rally.Scale) && priceTurn)
                {
                    if (side > 0) r.Short = true; else r.Long = true;
                    r.RetreatTicks = (rally.ExtremePrice - price) / p.Tick;
                    rally.Reset();
                }
            }

            private double TurnThreshold(double scale) { return Math.Max(p.MinTurn * p.Tick, p.TurnMultiple * scale); }
        }

        private static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        private static bool Positive(double value) { return Finite(value) && value > 0; }
        private static bool Nonnegative(double value) { return Finite(value) && value >= 0; }
        // ENGINE_END
    }
}
