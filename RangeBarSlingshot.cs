using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // RangeBar Slingshot: raw close progress, fast/slow momentum, and same-chart
    // EMA context. No HA transformation or orders. Intended for 4-tick bars.
    [SameAsSymbol(false)]
    [UpdateOnEveryTick(true)]
    public class RangeBarSlingshot : IndicatorObject
    {
        [Input] public int RangeTicks { get; set; }
        [Input] public int MomentumLookback { get; set; }
        [Input] public int FastLength { get; set; }
        [Input] public int CycleLength { get; set; }
        [Input] public int FastEmaLength { get; set; }
        [Input] public int SlowEmaLength { get; set; }
        [Input] public int EmaSlopeBars { get; set; }
        [Input] public double MinimumFastSlopeTicks { get; set; }
        [Input] public double MinimumSlowSlopeTicks { get; set; }
        [Input] public double MinimumEmaSeparationTicks { get; set; }
        [Input] public double EmaTouchToleranceTicks { get; set; }
        [Input] public int TouchLookbackBars { get; set; }
        [Input] public double MaximumSlowPenetrationTicks { get; set; }
        [Input] public double PullbackLevel { get; set; }
        [Input] public double MinimumSeparation { get; set; }
        [Input] public double MinimumCycleStrength { get; set; }
        [Input] public int MinimumLoadBars { get; set; }
        [Input] public int SetupExpiryBars { get; set; }
        [Input] public double ConvergenceBand { get; set; }
        [Input] public int SignalDirection { get; set; }
        [Input] public bool ShowLivePreview { get; set; }
        [Input] public bool ShowStretchHistogram { get; set; }
        [Input] public bool EnableTimingAlerts { get; set; }
        [Input] public double ResetGapMinutes { get; set; }

        private SlingshotEngine m_Engine;
        private IPlotObject m_Fast, m_Cycle, m_Stretch, m_Zero, m_Upper, m_Lower;
        private IPlotObject m_LoadLong, m_LoadShort, m_Long, m_Short, m_ReturnLong, m_ReturnShort;

        public RangeBarSlingshot(object ctx) : base(ctx)
        {
            RangeTicks = 4; MomentumLookback = 2; FastLength = 2; CycleLength = 34;
            FastEmaLength = 8; SlowEmaLength = 24; EmaSlopeBars = 3;
            MinimumFastSlopeTicks = 0.5; MinimumSlowSlopeTicks = 0.25;
            MinimumEmaSeparationTicks = 2; EmaTouchToleranceTicks = 1;
            TouchLookbackBars = 6; MaximumSlowPenetrationTicks = 4;
            PullbackLevel = 20; MinimumSeparation = 25; MinimumCycleStrength = 8;
            MinimumLoadBars = 1; SetupExpiryBars = 12; ConvergenceBand = 3;
            SignalDirection = 0; ShowLivePreview = true; ShowStretchHistogram = false;
            EnableTimingAlerts = false; ResetGapMinutes = 60;
        }

        protected override void Create()
        {
            m_Stretch = Plot("Stretch: fast minus cycle", EPlotShapes.Histogram, Color.Silver, 3);
            m_Cycle = Plot("Directional cycle", EPlotShapes.Line, Color.DodgerBlue, 3);
            m_Fast = Plot("RangeBar Slingshot", EPlotShapes.Line, Color.LimeGreen, 2);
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
            Output.WriteLine("RangeBar Slingshot LEVEL STYLE v2: +{0} DarkBlue, -{0} DarkRed, width 3.", PullbackLevel);
            m_Engine = new SlingshotEngine(new Settings {
                Range = RangeTicks, Lookback = MomentumLookback, FastPeriod = FastLength,
                CyclePeriod = CycleLength, EmaFastPeriod = FastEmaLength, EmaSlowPeriod = SlowEmaLength,
                SlopeBars = EmaSlopeBars, MinFastSlope = MinimumFastSlopeTicks,
                MinSlowSlope = MinimumSlowSlopeTicks, MinEmaGap = MinimumEmaSeparationTicks,
                TouchTolerance = EmaTouchToleranceTicks, TouchBars = TouchLookbackBars,
                MaxPenetration = MaximumSlowPenetrationTicks, Level = PullbackLevel,
                Separation = MinimumSeparation, MinStrength = MinimumCycleStrength,
                LoadBars = MinimumLoadBars, Expiry = SetupExpiryBars, ReturnBand = ConvergenceBand,
                Direction = SignalDirection, GapMinutes = ResetGapMinutes,
                Tick = (double)Bars.Info.MinMove / Bars.Info.PriceScale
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
            m_Fast.Set(visible ? r.Fast : Double.NaN, closed ? Color.LimeGreen : Color.DarkSeaGreen);
            m_Cycle.Set(visible ? r.Cycle : Double.NaN, closed ? cycleColor : Color.SlateGray);
            m_Stretch.Set(visible && ShowStretchHistogram ? r.Fast - r.Cycle : Double.NaN);
            m_Zero.Set(0);
            // Apply both color and weight per bar, including saved instances.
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
                Alerts.Alert("RangeBar Slingshot: {0} release after EMA {1} contact.",
                    r.Long ? "LONG" : "SHORT", r.EntryEma);
        }

        // ENGINE_BEGIN -- tests execute this production calculation without chart APIs.
        internal sealed class Settings
        {
            public int Range = 4, Lookback = 2, FastPeriod = 2, CyclePeriod = 34;
            public int EmaFastPeriod = 8, EmaSlowPeriod = 24, SlopeBars = 3, TouchBars = 6;
            public double MinFastSlope = 0.5, MinSlowSlope = 0.25, MinEmaGap = 2;
            public double TouchTolerance = 1, MaxPenetration = 4;
            public double Level = 20, Separation = 25, MinStrength = 8, ReturnBand = 3;
            public int LoadBars = 1, Expiry = 12, Direction;
            public double Tick = 0.25, GapMinutes = 60;
            public void Validate()
            {
                if (Range < 1 || Lookback < 1 || FastPeriod < 1 || CyclePeriod <= FastPeriod ||
                    EmaFastPeriod < 1 || EmaSlowPeriod <= EmaFastPeriod || SlopeBars < 1 ||
                    TouchBars < 1 || LoadBars < 1 || Expiry <= LoadBars || Direction < -1 || Direction > 1 ||
                    !Nonnegative(MinFastSlope) || !Nonnegative(MinSlowSlope) || !Nonnegative(MinEmaGap) ||
                    !Nonnegative(TouchTolerance) || !Nonnegative(MaxPenetration) ||
                    !Finite(Level) || Level <= 0 || Level >= 100 ||
                    !Finite(MinStrength) || MinStrength <= 0 || MinStrength >= 100 ||
                    !Finite(Separation) || Separation <= 0 || Separation >= 200 ||
                    !Nonnegative(ReturnBand) || ReturnBand >= Separation ||
                    !Finite(Tick) || Tick <= 0 || !Nonnegative(GapMinutes))
                    throw new ArgumentException("Invalid RangeBar Slingshot inputs: positive lengths/range/tick, slower cycle/EMA periods, valid thresholds, Expiry > LoadBars, Direction -1/0/1, and nonnegative tolerances/slopes/gap required.");
            }
            public int Warmup { get { return Math.Max(Math.Max(EmaSlowPeriod * 3, CyclePeriod * 3), Math.Max(Lookback, SlopeBars)); } }
        }

        internal sealed class Reading
        {
            public double Raw, Fast, Cycle, PreviousFast, PreviousCycle, EmaFast, EmaSlow;
            public double FastSlope, SlowSlope, Close, PreviousClose, PreviousEmaFast, PreviousEmaSlow;
            public bool Ready, RangeMatches, TouchFastLong, TouchSlowLong, TouchFastShort, TouchSlowShort;
            public bool LoadedLong, LoadedShort, Long, Short, ReturnLong, ReturnShort, NewClose;
            public int EntryEma;
            public Reading Copy() { return (Reading)MemberwiseClone(); }
        }

        private sealed class Spring
        {
            public int LastImpulse = -1, LoadStart = -1, Count, ReleasedAt = -1, TouchAt = -1, Ema;
            public bool Armed, Released;
            public Spring Copy() { return (Spring)MemberwiseClone(); }
            public void Reset()
            {
                LastImpulse = LoadStart = ReleasedAt = TouchAt = -1; Count = Ema = 0;
                Armed = Released = false;
            }
        }

        internal sealed class SlingshotEngine
        {
            private readonly Settings p;
            private readonly Queue<double> closes = new Queue<double>();
            private readonly Queue<double> fastEmas = new Queue<double>(), slowEmas = new Queue<double>();
            private double fast, cycle, emaFast, emaSlow, lastClose;
            private bool hasValues;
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
                bool gap = lastBar >= 0 && ((p.GapMinutes > 0 && (time - lastTime).TotalMinutes > p.GapMinutes) ||
                    time < lastTime || bar != lastBar + 1);
                bool seeded = hasValues && !gap;
                double displacement = !gap && closes.Count == p.Lookback ?
                    (close - closes.Peek()) / (p.Lookback * p.Range * p.Tick) : 0;
                double raw = 100 * displacement / (1 + Math.Abs(displacement));
                double nextFast = seeded ? Ema(raw, fast, p.FastPeriod) : raw;
                double nextCycle = seeded ? Ema(raw, cycle, p.CyclePeriod) : raw;
                double nextEmaFast = seeded ? Ema(close, emaFast, p.EmaFastPeriod) : close;
                double nextEmaSlow = seeded ? Ema(close, emaSlow, p.EmaSlowPeriod) : close;
                bool ready = !gap && observations >= p.Warmup && fastEmas.Count == p.SlopeBars;
                Reading r = new Reading { Raw = raw, Fast = nextFast, Cycle = nextCycle,
                    PreviousFast = seeded ? fast : nextFast, PreviousCycle = seeded ? cycle : nextCycle,
                    EmaFast = nextEmaFast, EmaSlow = nextEmaSlow, Close = close,
                    PreviousClose = seeded ? lastClose : close,
                    PreviousEmaFast = seeded ? emaFast : nextEmaFast,
                    PreviousEmaSlow = seeded ? emaSlow : nextEmaSlow, Ready = ready,
                    RangeMatches = Math.Abs((high - low) / p.Tick - p.Range) <= 0.001,
                    FastSlope = ready ? (nextEmaFast - fastEmas.Peek()) / (p.SlopeBars * p.Tick) : 0,
                    SlowSlope = ready ? (nextEmaSlow - slowEmas.Peek()) / (p.SlopeBars * p.Tick) : 0 };
                double tolerance = p.TouchTolerance * p.Tick;
                // Use prior completed EMA levels as known-at-bar-open references.
                r.TouchFastLong = Contact(low, high, r.PreviousEmaFast, tolerance) &&
                    r.PreviousClose >= r.PreviousEmaFast - tolerance;
                r.TouchSlowLong = Contact(low, high, r.PreviousEmaSlow, tolerance) &&
                    r.PreviousClose >= r.PreviousEmaSlow - tolerance;
                r.TouchFastShort = Contact(low, high, r.PreviousEmaFast, tolerance) &&
                    r.PreviousClose <= r.PreviousEmaFast + tolerance;
                r.TouchSlowShort = Contact(low, high, r.PreviousEmaSlow, tolerance) &&
                    r.PreviousClose <= r.PreviousEmaSlow + tolerance;
                Spring nextLong = gap || (completed && !r.RangeMatches) ? new Spring() : longSpring.Copy();
                Spring nextShort = gap || (completed && !r.RangeMatches) ? new Spring() : shortSpring.Copy();
                if (ready && (!completed || r.RangeMatches))
                {
                    Advance(nextLong, 1, bar, r); Advance(nextShort, -1, bar, r);
                    r.LoadedLong = nextLong.Armed; r.LoadedShort = nextShort.Armed;
                }
                if (completed)
                {
                    if (gap) { closes.Clear(); fastEmas.Clear(); slowEmas.Clear(); observations = 0; }
                    closes.Enqueue(close); if (closes.Count > p.Lookback) closes.Dequeue();
                    fastEmas.Enqueue(nextEmaFast); slowEmas.Enqueue(nextEmaSlow);
                    if (fastEmas.Count > p.SlopeBars) { fastEmas.Dequeue(); slowEmas.Dequeue(); }
                    fast = nextFast; cycle = nextCycle; emaFast = nextEmaFast; emaSlow = nextEmaSlow;
                    lastClose = close; hasValues = true; observations++;
                    longSpring = nextLong; shortSpring = nextShort;
                    lastBar = bar; lastTime = time; r.NewClose = true; lastReading = r.Copy();
                }
                else r.LoadedLong = r.LoadedShort = r.Long = r.Short = r.ReturnLong = r.ReturnShort = false;
                return r;
            }

            private void Advance(Spring spring, int direction, int bar, Reading r)
            {
                if (p.Direction != 0 && p.Direction != direction) { spring.Reset(); return; }
                double distance = direction * (r.Cycle - r.Fast);
                double previousDistance = direction * (r.PreviousCycle - r.PreviousFast);
                bool returning = direction * (r.Fast - r.PreviousFast) > 0 && distance < previousDistance;
                int anchor = spring.Released ? spring.ReleasedAt : spring.LoadStart >= 0 ? spring.LoadStart : spring.LastImpulse;
                bool context = direction * r.Cycle > 0 && direction * (r.EmaFast - r.EmaSlow) > 0 &&
                    direction * (r.Close - r.EmaSlow) >= -p.MaxPenetration * p.Tick;
                if (!context || (anchor >= 0 && bar - anchor > p.Expiry)) spring.Reset();
                if (!context) return;

                if (spring.Released)
                {
                    if (returning && distance <= p.ReturnBand)
                    {
                        if (direction > 0) r.ReturnLong = true; else r.ReturnShort = true;
                        spring.Reset();
                    }
                    return;
                }
                if (spring.LastImpulse >= 0)
                {
                    bool touchSlow = direction > 0 ? r.TouchSlowLong : r.TouchSlowShort;
                    bool touchFast = direction > 0 ? r.TouchFastLong : r.TouchFastShort;
                    if (touchSlow || touchFast)
                    {
                        spring.TouchAt = bar;
                        spring.Ema = touchSlow ? p.EmaSlowPeriod : p.EmaFastPeriod;
                    }
                }
                if (spring.Armed)
                {
                    bool crossedBack = direction * r.PreviousFast <= -p.Level && direction * r.Fast > -p.Level;
                    double touchedEma = spring.Ema == p.EmaSlowPeriod ? r.PreviousEmaSlow : r.PreviousEmaFast;
                    bool rejection = spring.TouchAt >= 0 && bar - spring.TouchAt <= p.TouchBars &&
                        direction * (r.Close - touchedEma) >= 0 && direction * (r.Close - r.PreviousClose) > 0;
                    if (crossedBack && returning && distance > p.ReturnBand && rejection)
                    {
                        if (direction > 0) r.Long = true; else r.Short = true;
                        r.EntryEma = spring.Ema; spring.Armed = false; spring.Released = true; spring.ReleasedAt = bar;
                        return;
                    }
                    if (distance <= p.ReturnBand) spring.Reset();
                    return;
                }

                bool impulse = direction * r.Cycle >= p.MinStrength && direction * r.Fast >= p.Level &&
                    direction * (r.EmaFast - r.EmaSlow) >= p.MinEmaGap * p.Tick &&
                    direction * r.FastSlope >= p.MinFastSlope && direction * r.SlowSlope >= p.MinSlowSlope &&
                    direction * (r.Close - r.EmaFast) > 0;
                if (impulse)
                {
                    spring.LastImpulse = bar; spring.LoadStart = -1; spring.Count = 0;
                    return;
                }
                bool loaded = spring.LastImpulse >= 0 && direction * r.Fast < -p.Level && distance >= p.Separation;
                if (loaded)
                {
                    if (spring.LoadStart < 0) spring.LoadStart = bar;
                    spring.Count++;
                    if (spring.Count >= p.LoadBars) spring.Armed = true;
                }
                else { spring.LoadStart = -1; spring.Count = 0; }
            }

            private static bool Contact(double low, double high, double ema, double tolerance)
            {
                return low <= ema + tolerance && high >= ema - tolerance;
            }
            private static double Ema(double value, double previous, int length)
            {
                return previous + 2.0 / (length + 1.0) * (value - previous);
            }
        }
        private static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        private static bool Nonnegative(double value) { return Finite(value) && value >= 0; }
        // ENGINE_END
    }
}
