using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // RangeBar-HeikinAshi Momentum. Visual timing study for a two-second HA
    // chart; range-chart EMA location/direction are supplied by the trader.
    [SameAsSymbol(false)]
    public class RangeBarHeikinAshiMomentum : IndicatorObject
    {
        [Input] public bool ChartBarsAreHeikinAshi { get; set; }
        [Input] public int BaselineBars { get; set; }
        [Input] public int MomentumLength { get; set; }
        [Input] public int SignalLength { get; set; }
        [Input] public double PauseLevel { get; set; }
        [Input] public double RecoveryLevel { get; set; }
        [Input] public double ImpulseLevel { get; set; }
        [Input] public int MinimumPauseBars { get; set; }
        [Input] public int SetupExpiryBars { get; set; }
        [Input] public double MinimumBodyTicks { get; set; }
        // 1 = long timing only, -1 = short timing only, 0 = both.
        [Input] public int SignalDirection { get; set; }
        [Input] public bool ShowLivePreview { get; set; }
        [Input] public bool EnableTimingAlerts { get; set; }
        [Input] public double ResetGapSeconds { get; set; }

        private MomentumEngine m_Engine;
        private IPlotObject m_Momentum, m_Signal, m_Histogram, m_Zero;
        private IPlotObject m_PauseUpper, m_PauseLower, m_RecoveryUpper, m_RecoveryLower;
        private IPlotObject m_Long, m_Short, m_ArmedLong, m_ArmedShort;

        public RangeBarHeikinAshiMomentum(object ctx) : base(ctx)
        {
            ChartBarsAreHeikinAshi = true;
            BaselineBars = 20;
            MomentumLength = 2;
            SignalLength = 3;
            PauseLevel = 15;
            RecoveryLevel = 20;
            ImpulseLevel = 35;
            MinimumPauseBars = 2;
            SetupExpiryBars = 12;
            MinimumBodyTicks = 0.5;
            SignalDirection = 1;
            ShowLivePreview = true;
            EnableTimingAlerts = false;
            ResetGapSeconds = 30;
        }

        protected override void Create()
        {
            m_Histogram = Plot("Body momentum", EPlotShapes.Histogram, Color.SteelBlue, 3);
            m_Momentum = Plot("RangeBar-HeikinAshi Momentum", EPlotShapes.Line, Color.DodgerBlue, 2);
            m_Signal = Plot("Signal", EPlotShapes.Line, Color.Gold, 2);
            m_Zero = Plot("Zero", EPlotShapes.Line, Color.Gray, 1);
            m_PauseUpper = Plot("Pause +", EPlotShapes.Line, Color.DarkGray, 1);
            m_PauseLower = Plot("Pause -", EPlotShapes.Line, Color.DarkGray, 1);
            m_RecoveryUpper = Plot("Long threshold", EPlotShapes.Line, Color.ForestGreen, 1);
            m_RecoveryLower = Plot("Short threshold", EPlotShapes.Line, Color.Firebrick, 1);
            m_ArmedLong = Plot("Long pause armed", EPlotShapes.Point, Color.Orange, 5);
            m_ArmedShort = Plot("Short pause armed", EPlotShapes.Point, Color.Orange, 5);
            m_Long = Plot("LONG timing", EPlotShapes.Point, Color.LimeGreen, 10);
            m_Short = Plot("SHORT timing", EPlotShapes.Point, Color.Red, 10);
        }

        private IPlotObject Plot(string name, EPlotShapes shape, Color color, int width)
        {
            return AddPlot(new PlotAttributes(name, shape, color, Color.Empty, width, 0, true));
        }

        protected override void StartCalc()
        {
            double tick = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            m_Engine = new MomentumEngine(new Settings {
                NativeHA = ChartBarsAreHeikinAshi, Baseline = BaselineBars,
                MomentumPeriod = MomentumLength, SignalPeriod = SignalLength,
                Pause = PauseLevel, Recovery = RecoveryLevel, Impulse = ImpulseLevel,
                PauseBars = MinimumPauseBars, Expiry = SetupExpiryBars,
                MinBodyTicks = MinimumBodyTicks, Direction = SignalDirection,
                GapSeconds = ResetGapSeconds, Tick = tick
            });
        }

        protected override void CalcBar()
        {
            bool closed = Bars.Status == EBarState.Close;
            Reading r = m_Engine.Evaluate(Bars.CurrentBar, Bars.Time[0],
                Bars.Open[0], Bars.High[0], Bars.Low[0], Bars.Close[0], closed);
            bool visible = r.Ready && (closed || ShowLivePreview);
            Color color = Math.Abs(r.Momentum) <= PauseLevel ? Color.DarkGray :
                r.Momentum > 0 ? (r.Momentum > r.Previous ? Color.LimeGreen : Color.SteelBlue) :
                (r.Momentum < r.Previous ? Color.Red : Color.IndianRed);
            m_Histogram.Set(visible ? r.Momentum : Double.NaN, color);
            // The forming bar uses a muted line and never prints timing/armed dots.
            m_Momentum.Set(visible ? r.Momentum : Double.NaN, closed ? Color.DodgerBlue : Color.SlateGray);
            m_Signal.Set(visible ? r.Signal : Double.NaN);
            m_Zero.Set(0);
            m_PauseUpper.Set(PauseLevel); m_PauseLower.Set(-PauseLevel);
            m_RecoveryUpper.Set(RecoveryLevel); m_RecoveryLower.Set(-RecoveryLevel);
            m_ArmedLong.Set(closed && r.ArmedLong ? PauseLevel : Double.NaN);
            m_ArmedShort.Set(closed && r.ArmedShort ? -PauseLevel : Double.NaN);
            m_Long.Set(closed && r.Long ? r.Momentum : Double.NaN);
            m_Short.Set(closed && r.Short ? r.Momentum : Double.NaN);
            if (EnableTimingAlerts && closed && r.NewClose && Alerts.CheckAlertLastBar &&
                Alerts.Enabled && (r.Long || r.Short))
                Alerts.Alert("RangeBar-HeikinAshi Momentum: {0} timing; verify range-chart EMA setup.",
                    r.Long ? "LONG" : "SHORT");
        }

        // ENGINE_BEGIN -- independent of chart APIs so replay tests use this code.
        internal sealed class Settings
        {
            public bool NativeHA = true;
            public int Baseline = 20, MomentumPeriod = 2, SignalPeriod = 3;
            public double Pause = 15, Recovery = 20, Impulse = 35;
            public int PauseBars = 2, Expiry = 12, Direction = 1;
            public double MinBodyTicks = 0.5, GapSeconds = 30, Tick = 0.25;

            public void Validate()
            {
                if (Baseline < 1 || MomentumPeriod < 1 || SignalPeriod < 1 ||
                    PauseBars < 1 || Expiry <= PauseBars || Direction < -1 || Direction > 1 ||
                    !Finite(Pause) || !Finite(Recovery) || !Finite(Impulse) ||
                    !(0 <= Pause && Pause < Recovery && Recovery < Impulse && Impulse < 100) ||
                    !Finite(MinBodyTicks) || MinBodyTicks < 0 ||
                    !Finite(GapSeconds) || GapSeconds <= 0 || !Finite(Tick) || Tick <= 0)
                    throw new ArgumentException("Invalid momentum inputs: require 0 <= Pause < Recovery < Impulse < 100, positive lengths/tick/gap, Expiry > PauseBars and Direction -1/0/1.");
            }
        }

        internal sealed class Reading
        {
            public double Momentum, Signal, Previous, Raw, Body, Scale;
            public bool Ready, Long, Short, ArmedLong, ArmedShort, NewClose;
            public Reading Copy() { return (Reading)MemberwiseClone(); }
        }

        private sealed class Cycle
        {
            public int LastImpulse = -1, PauseStart = -1, PauseCount;
            public bool Armed;
            public Cycle Copy() { return (Cycle)MemberwiseClone(); }
            public void Reset() { LastImpulse = PauseStart = -1; PauseCount = 0; Armed = false; }
        }

        internal sealed class MomentumEngine
        {
            private readonly Settings p;
            private readonly Queue<double> ranges = new Queue<double>();
            private double rangeSum, haOpen, haClose, momentum, signal;
            private bool hasHA, hasMomentum;
            private int lastBar = -1;
            private DateTime lastTime;
            private Cycle longCycle = new Cycle(), shortCycle = new Cycle();
            private Reading lastReading;

            public MomentumEngine(Settings settings) { settings.Validate(); p = settings; }

            public Reading Evaluate(int bar, DateTime time, double open, double high,
                double low, double close, bool completed)
            {
                if (bar == lastBar && completed)
                {
                    Reading duplicate = lastReading.Copy();
                    duplicate.NewClose = false;
                    return duplicate;
                }
                if (bar <= lastBar)
                    throw new ArgumentException("Bars must be evaluated in increasing order; restart calculation for a historical rebuild.");
                if (!Finite(open) || !Finite(high) || !Finite(low) || !Finite(close) ||
                    high < Math.Max(open, close) || low > Math.Min(open, close))
                    throw new ArgumentException("Invalid input OHLC.");

                bool gap = lastBar >= 0 && ((time - lastTime).TotalSeconds > p.GapSeconds ||
                    time < lastTime || bar != lastBar + 1);
                // Compute each preview from the last completed bar, never from the
                // preceding tick. HA recursion also uses completed values only.
                double hc = p.NativeHA ? close : (open + high + low + close) / 4.0;
                double ho = p.NativeHA ? open : hasHA ? (haOpen + haClose) / 2.0 : open;
                double hh = p.NativeHA ? high : Math.Max(high, Math.Max(ho, hc));
                double hl = p.NativeHA ? low : Math.Min(low, Math.Min(ho, hc));
                double scale = Math.Max(p.Tick, !gap && ranges.Count > 0 ? rangeSum / ranges.Count : p.Tick);
                double body = hc - ho;
                // Soft bounded mapping: one baseline-sized body = +/-50.
                // Baseline is HA high-low, NOT raw-price ATR on a native HA chart.
                double raw = 100.0 * body / (scale + Math.Abs(body));
                bool seeded = hasMomentum && !gap;
                double nextMomentum = seeded ? Ema(raw, momentum, p.MomentumPeriod) : raw;
                double nextSignal = seeded ? Ema(nextMomentum, signal, p.SignalPeriod) : nextMomentum;
                bool ready = !gap && ranges.Count >= p.Baseline;
                Cycle nextLong = gap ? new Cycle() : longCycle.Copy();
                Cycle nextShort = gap ? new Cycle() : shortCycle.Copy();
                Reading r = new Reading {
                    Raw = raw, Body = body, Scale = scale, Momentum = nextMomentum,
                    Signal = nextSignal, Previous = seeded ? momentum : nextMomentum, Ready = ready
                };
                if (ready)
                {
                    r.Long = Advance(nextLong, 1, bar, r);
                    r.Short = Advance(nextShort, -1, bar, r);
                    r.ArmedLong = nextLong.Armed && p.Direction >= 0;
                    r.ArmedShort = nextShort.Armed && p.Direction <= 0;
                }
                if (completed)
                {
                    if (gap) { ranges.Clear(); rangeSum = 0; }
                    ranges.Enqueue(hh - hl); rangeSum += hh - hl;
                    if (ranges.Count > p.Baseline) rangeSum -= ranges.Dequeue();
                    haOpen = ho; haClose = hc; hasHA = hasMomentum = true;
                    momentum = nextMomentum; signal = nextSignal;
                    longCycle = nextLong; shortCycle = nextShort;
                    lastBar = bar; lastTime = time;
                    r.NewClose = true; lastReading = r.Copy();
                }
                else
                {
                    // No candidate flags are exposed until the bar completes.
                    r.Long = r.Short = r.ArmedLong = r.ArmedShort = false;
                }
                return r;
            }

            private bool Advance(Cycle cycle, int direction, int bar, Reading r)
            {
                if (p.Direction != 0 && p.Direction != direction) { cycle.Reset(); return false; }
                double value = direction * r.Momentum;
                double previous = direction * r.Previous;
                if (cycle.LastImpulse >= 0 &&
                    (bar - cycle.LastImpulse > p.Expiry ||
                     (cycle.PauseStart >= 0 && bar - cycle.PauseStart > p.Expiry)))
                    cycle.Reset();
                if (value <= -p.Impulse) { cycle.Reset(); return false; }

                // A threshold crossing is considered before a new impulse can
                // overwrite the armed pause. No delayed signal if the cross fails.
                if (cycle.Armed && previous <= p.Recovery && value > p.Recovery &&
                    value > direction * r.Signal && value > previous &&
                    direction * r.Body >= p.MinBodyTicks * p.Tick && direction * r.Body > 0)
                {
                    cycle.Reset();
                    return true;
                }
                if (value >= p.Impulse)
                {
                    cycle.LastImpulse = bar;
                    cycle.PauseStart = -1; cycle.PauseCount = 0; cycle.Armed = false;
                }
                else if (cycle.LastImpulse >= 0)
                {
                    // Allows a shallow positive pause or moderate countertrend
                    // pressure; a deep oversold reading is not required.
                    if (value <= p.Pause)
                    {
                        if (cycle.PauseStart < 0) cycle.PauseStart = bar;
                        cycle.PauseCount++;
                        if (cycle.PauseCount >= p.PauseBars) cycle.Armed = true;
                    }
                    else if (!cycle.Armed)
                    {
                        // Before arming, pause bars must be consecutive.
                        cycle.PauseStart = -1; cycle.PauseCount = 0;
                    }
                }
                return false;
            }

            private static double Ema(double value, double prior, int length)
            {
                return prior + 2.0 / (length + 1.0) * (value - prior);
            }
        }

        private static bool Finite(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }
        // ENGINE_END
    }
}
