using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // RangeBar-HA-Slingshot: original HA implementation inspired by the video's
    // fast pullback / slower cycle relationship, not its proprietary formula.
    // Apply under a two-second HA chart; judge range-chart EMA context visually.
    [SameAsSymbol(false)]
    public class RangeBarHASlingshot : IndicatorObject
    {
        [Input] public bool ChartBarsAreHeikinAshi { get; set; }
        [Input] public int BaselineBars { get; set; }
        [Input] public int FastLength { get; set; }
        [Input] public int CycleLength { get; set; }
        [Input] public int CycleSlopeBars { get; set; }
        [Input] public double MinimumCycleStrength { get; set; }
        [Input] public double MinimumCycleSlope { get; set; }
        [Input] public double PullbackLevel { get; set; }
        [Input] public double MinimumSeparation { get; set; }
        [Input] public int MinimumLoadBars { get; set; }
        [Input] public int SetupExpiryBars { get; set; }
        [Input] public double ConvergenceBand { get; set; }
        [Input] public double MinimumLoadBodyTicks { get; set; }
        // 0 both; 1 long only; -1 short only. This is NOT a range-chart filter.
        [Input] public int SignalDirection { get; set; }
        [Input] public bool ShowLivePreview { get; set; }
        [Input] public bool ShowStretchHistogram { get; set; }
        [Input] public bool EnableTimingAlerts { get; set; }
        [Input] public double ResetGapSeconds { get; set; }

        private SlingshotEngine m_Engine;
        private IPlotObject m_Fast, m_Cycle, m_Stretch, m_Zero, m_Upper, m_Lower;
        private IPlotObject m_LoadLong, m_LoadShort, m_Long, m_Short, m_ReturnLong, m_ReturnShort;

        public RangeBarHASlingshot(object ctx) : base(ctx)
        {
            ChartBarsAreHeikinAshi = true;
            BaselineBars = 20; FastLength = 2; CycleLength = 21; CycleSlopeBars = 3;
            MinimumCycleStrength = 8; MinimumCycleSlope = 0.5;
            PullbackLevel = 20; MinimumSeparation = 25; MinimumLoadBars = 1;
            SetupExpiryBars = 20; ConvergenceBand = 3; MinimumLoadBodyTicks = 0.5;
            SignalDirection = 0; ShowLivePreview = true; ShowStretchHistogram = false;
            EnableTimingAlerts = false; ResetGapSeconds = 30;
        }

        protected override void Create()
        {
            m_Stretch = Plot("Stretch: fast minus cycle", EPlotShapes.Histogram, Color.Silver, 3);
            m_Cycle = Plot("Directional cycle", EPlotShapes.Line, Color.DodgerBlue, 3);
            m_Fast = Plot("RangeBar-HA-Slingshot", EPlotShapes.Line, Color.LimeGreen, 2);
            m_Zero = Plot("Zero", EPlotShapes.Line, Color.Gray, 1);
            m_Upper = Plot("Short pullback +", EPlotShapes.Line, Color.DarkBlue, 3);
            m_Lower = Plot("Long pullback -", EPlotShapes.Line, Color.DarkRed, 3);
            m_LoadLong = Plot("Long loaded", EPlotShapes.Point, Color.Orange, 5);
            m_LoadShort = Plot("Short loaded", EPlotShapes.Point, Color.Orange, 5);
            m_Long = Plot("LONG release", EPlotShapes.Point, Color.DodgerBlue, 11);
            m_Short = Plot("SHORT release", EPlotShapes.Point, Color.Red, 11);
            m_ReturnLong = Plot("Long return to cycle", EPlotShapes.Point, Color.Gold, 8);
            m_ReturnShort = Plot("Short return to cycle", EPlotShapes.Point, Color.Gold, 8);
        }

        private IPlotObject Plot(string name, EPlotShapes shape, Color color, int width)
        {
            return AddPlot(new PlotAttributes(name, shape, color, Color.Empty, width, 0, true));
        }

        protected override void StartCalc()
        {
            Output.WriteLine("RangeBar-HA-Slingshot LEVEL STYLE v2: +{0} DarkBlue, -{0} DarkRed, width 3.", PullbackLevel);
            m_Engine = new SlingshotEngine(new Settings {
                NativeHA = ChartBarsAreHeikinAshi, Baseline = BaselineBars,
                FastPeriod = FastLength, CyclePeriod = CycleLength, SlopeBars = CycleSlopeBars,
                MinStrength = MinimumCycleStrength, MinSlope = MinimumCycleSlope,
                Level = PullbackLevel, Separation = MinimumSeparation, LoadBars = MinimumLoadBars,
                Expiry = SetupExpiryBars, ReturnBand = ConvergenceBand,
                MinBodyTicks = MinimumLoadBodyTicks, Direction = SignalDirection,
                GapSeconds = ResetGapSeconds, Tick = (double)Bars.Info.MinMove / Bars.Info.PriceScale
            });
        }

        protected override void CalcBar()
        {
            bool closed = Bars.Status == EBarState.Close;
            Reading r = m_Engine.Evaluate(Bars.CurrentBar, Bars.Time[0],
                Bars.Open[0], Bars.High[0], Bars.Low[0], Bars.Close[0], closed);
            bool visible = r.Ready && (closed || ShowLivePreview);
            Color cycleColor = r.Cycle >= MinimumCycleStrength ? Color.DodgerBlue :
                r.Cycle <= -MinimumCycleStrength ? Color.Red : Color.Gray;
            m_Cycle.Set(visible ? r.Cycle : Double.NaN, closed ? cycleColor : Color.SlateGray);
            m_Fast.Set(visible ? r.Fast : Double.NaN, closed ? Color.LimeGreen : Color.DarkSeaGreen);
            m_Stretch.Set(visible && ShowStretchHistogram ? r.Fast - r.Cycle : Double.NaN);
            m_Zero.Set(0);
            // Set width during calculation as well as in the defaults: an
            // existing chart instance may retain its earlier plot weight.
            m_Upper.Set(PullbackLevel, Color.DarkBlue, 3);
            m_Lower.Set(-PullbackLevel, Color.DarkRed, 3);
            m_LoadLong.Set(closed && r.LoadedLong ? -PullbackLevel : Double.NaN);
            m_LoadShort.Set(closed && r.LoadedShort ? PullbackLevel : Double.NaN);
            m_Long.Set(closed && r.Long ? r.Fast : Double.NaN);
            m_Short.Set(closed && r.Short ? r.Fast : Double.NaN);
            m_ReturnLong.Set(closed && r.ReturnLong ? r.Fast : Double.NaN);
            m_ReturnShort.Set(closed && r.ReturnShort ? r.Fast : Double.NaN);
            if (EnableTimingAlerts && closed && r.NewClose && Alerts.Enabled && Alerts.CheckAlertLastBar &&
                (r.Long || r.Short))
                Alerts.Alert("RangeBar-HA-Slingshot: {0} release; verify range-chart EMA setup.",
                    r.Long ? "LONG" : "SHORT");
        }

        // ENGINE_BEGIN -- actual production calculation extracted by the test harness.
        internal sealed class Settings
        {
            public bool NativeHA = true;
            public int Baseline = 20, FastPeriod = 2, CyclePeriod = 21, SlopeBars = 3;
            public double MinStrength = 8, MinSlope = 0.5, Level = 20, Separation = 25;
            public int LoadBars = 1, Expiry = 20, Direction;
            public double ReturnBand = 3, MinBodyTicks = 0.5, Tick = 0.25, GapSeconds = 30;
            public void Validate()
            {
                if (Baseline < 1 || FastPeriod < 1 || CyclePeriod <= FastPeriod || SlopeBars < 1 ||
                    LoadBars < 1 || Expiry <= LoadBars || Direction < -1 || Direction > 1 ||
                    !Finite(MinStrength) || MinStrength <= 0 || MinStrength >= 100 ||
                    !Finite(MinSlope) || MinSlope < 0 || MinSlope >= 200 ||
                    !Finite(Level) || Level <= 0 || Level >= 100 ||
                    !Finite(Separation) || Separation <= 0 || Separation >= 200 ||
                    !Finite(ReturnBand) || ReturnBand < 0 || ReturnBand >= Separation ||
                    !Finite(MinBodyTicks) || MinBodyTicks < 0 ||
                    !Finite(Tick) || Tick <= 0 || !Finite(GapSeconds) || GapSeconds <= 0)
                    throw new ArgumentException("Invalid slingshot inputs: require CycleLength > FastLength, positive lengths/tick/gap, Expiry > LoadBars, Direction -1/0/1, strength/level between 0 and 100, and 0 <= ConvergenceBand < MinimumSeparation < 200.");
            }
        }

        internal sealed class Reading
        {
            public double Raw, Body, Scale, Fast, PreviousFast, Cycle, PreviousCycle, Slope;
            public bool Ready, LoadedLong, LoadedShort, Long, Short, ReturnLong, ReturnShort;
            public bool CanceledLong, CanceledShort, NewClose;
            public Reading Copy() { return (Reading)MemberwiseClone(); }
        }

        private sealed class Spring
        {
            public int LastImpulse = -1, LoadStart = -1, Count, ReleasedAt = -1;
            public bool Armed, Released;
            public Spring Copy() { return (Spring)MemberwiseClone(); }
            public void Reset()
            {
                LastImpulse = LoadStart = ReleasedAt = -1; Count = 0; Armed = Released = false;
            }
        }

        internal sealed class SlingshotEngine
        {
            private readonly Settings p;
            private readonly Queue<double> ranges = new Queue<double>(), cycles = new Queue<double>();
            private double rangeSum, haOpen, haClose, fast, cycle;
            private bool hasHA, hasValues;
            private int lastBar = -1, observations;
            private DateTime lastTime;
            private Spring longSpring = new Spring(), shortSpring = new Spring();
            private Reading lastReading;
            public SlingshotEngine(Settings settings) { settings.Validate(); p = settings; }

            public Reading Evaluate(int bar, DateTime time, double open, double high,
                double low, double close, bool completed)
            {
                if (bar == lastBar && completed)
                {
                    Reading duplicate = lastReading.Copy(); duplicate.NewClose = false; return duplicate;
                }
                if (bar <= lastBar) throw new ArgumentException("Restart calculation before rebuilding historical bars.");
                if (!Finite(open) || !Finite(high) || !Finite(low) || !Finite(close) ||
                    high < Math.Max(open, close) || low > Math.Min(open, close))
                    throw new ArgumentException("Invalid OHLC.");
                bool gap = lastBar >= 0 && ((time - lastTime).TotalSeconds > p.GapSeconds ||
                    time < lastTime || bar != lastBar + 1);
                double hc = p.NativeHA ? close : (open + high + low + close) / 4.0;
                double ho = p.NativeHA ? open : hasHA ? (haOpen + haClose) / 2.0 : open;
                double hh = p.NativeHA ? high : Math.Max(high, Math.Max(ho, hc));
                double hl = p.NativeHA ? low : Math.Min(low, Math.Min(ho, hc));
                double scale = Math.Max(p.Tick, !gap && ranges.Count > 0 ? rangeSum / ranges.Count : p.Tick);
                double body = hc - ho, raw = 100 * body / (scale + Math.Abs(body));
                bool seeded = hasValues && !gap;
                double nextFast = seeded ? Ema(raw, fast, p.FastPeriod) : raw;
                // Parallel EMA of raw body momentum, not a signal EMA of fast.
                double nextCycle = seeded ? Ema(raw, cycle, p.CyclePeriod) : raw;
                bool ready = !gap && observations >= Math.Max(p.Baseline, p.CyclePeriod + p.SlopeBars) &&
                    cycles.Count == p.SlopeBars;
                Reading r = new Reading { Raw = raw, Body = body, Scale = scale, Fast = nextFast,
                    PreviousFast = seeded ? fast : nextFast, Cycle = nextCycle,
                    PreviousCycle = seeded ? cycle : nextCycle, Ready = ready,
                    Slope = ready ? (nextCycle - cycles.Peek()) / p.SlopeBars : 0 };
                Spring nextLong = gap ? new Spring() : longSpring.Copy();
                Spring nextShort = gap ? new Spring() : shortSpring.Copy();
                if (ready)
                {
                    Advance(nextLong, 1, bar, r); Advance(nextShort, -1, bar, r);
                    r.LoadedLong = nextLong.Armed; r.LoadedShort = nextShort.Armed;
                }
                if (completed)
                {
                    if (gap) { ranges.Clear(); cycles.Clear(); rangeSum = 0; observations = 0; }
                    ranges.Enqueue(hh - hl); rangeSum += hh - hl;
                    if (ranges.Count > p.Baseline) rangeSum -= ranges.Dequeue();
                    cycles.Enqueue(nextCycle); if (cycles.Count > p.SlopeBars) cycles.Dequeue();
                    haOpen = ho; haClose = hc; hasHA = hasValues = true;
                    fast = nextFast; cycle = nextCycle; observations++;
                    longSpring = nextLong; shortSpring = nextShort;
                    lastBar = bar; lastTime = time; r.NewClose = true; lastReading = r.Copy();
                }
                else
                {
                    r.LoadedLong = r.LoadedShort = r.Long = r.Short = false;
                    r.ReturnLong = r.ReturnShort = r.CanceledLong = r.CanceledShort = false;
                }
                return r;
            }

            private void Advance(Spring spring, int direction, int bar, Reading r)
            {
                if (p.Direction != 0 && p.Direction != direction) { spring.Reset(); return; }
                double directionalCycle = direction * r.Cycle;
                // Positive distance means the fast line remains on the pullback
                // side of the cycle: below it for longs, above it for shorts.
                double distance = direction * (r.Cycle - r.Fast);
                double priorDistance = direction * (r.PreviousCycle - r.PreviousFast);
                bool returning = direction * (r.Fast - r.PreviousFast) > 0 && distance < priorDistance;
                int anchor = spring.Released ? spring.ReleasedAt :
                    spring.LoadStart >= 0 ? spring.LoadStart : spring.LastImpulse;
                if (directionalCycle <= 0 || (anchor >= 0 && bar - anchor > p.Expiry))
                {
                    if (spring.Armed || spring.Released)
                    {
                        if (direction > 0) r.CanceledLong = true; else r.CanceledShort = true;
                    }
                    spring.Reset();
                }
                if (directionalCycle <= 0) return;

                if (spring.Released)
                {
                    // This is a descriptive return-to-cycle event, not a fill,
                    // guaranteed profit, or an automated exit instruction.
                    if (returning && distance <= p.ReturnBand)
                    {
                        if (direction > 0) r.ReturnLong = true; else r.ReturnShort = true;
                        spring.Reset();
                    }
                    return;
                }
                if (spring.Armed)
                {
                    bool crossedBack = direction * r.PreviousFast <= -p.Level &&
                        direction * r.Fast > -p.Level;
                    if (crossedBack && returning && distance > p.ReturnBand)
                    {
                        if (direction > 0) r.Long = true; else r.Short = true;
                        spring.Armed = false; spring.Released = true; spring.ReleasedAt = bar;
                        return;
                    }
                    // A leap all the way into the cycle is already complete;
                    // do not relabel that late event as an early entry.
                    if (distance <= p.ReturnBand) { spring.Reset(); return; }
                    return;
                }

                bool impulse = directionalCycle >= p.MinStrength &&
                    direction * r.Slope >= p.MinSlope && direction * r.Fast >= p.Level;
                if (impulse)
                {
                    spring.LastImpulse = bar; spring.LoadStart = -1; spring.Count = 0;
                    return;
                }
                bool loaded = spring.LastImpulse >= 0 && direction * r.Fast < -p.Level &&
                    distance >= p.Separation && Math.Abs(r.Body) >= p.MinBodyTicks * p.Tick;
                if (loaded)
                {
                    if (spring.LoadStart < 0) spring.LoadStart = bar;
                    spring.Count++;
                    if (spring.Count >= p.LoadBars) spring.Armed = true;
                }
                else { spring.LoadStart = -1; spring.Count = 0; }
            }

            private static double Ema(double value, double previous, int length)
            {
                return previous + 2.0 / (length + 1.0) * (value - previous);
            }
        }
        private static bool Finite(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }
        // ENGINE_END
    }
}
