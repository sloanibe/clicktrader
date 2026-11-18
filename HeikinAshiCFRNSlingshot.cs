using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // Original HA fast momentum with independently selectable slow cycles.
    // Experimental hybrid, not CFRN's proprietary formula.
    // Apply to the two-second HA chart; range-chart EMA context remains external.
    [SameAsSymbol(false)]
    public class HeikinAshiCFRNSlingshot : IndicatorObject
    {
        [Input] public bool ChartBarsAreHeikinAshi { get; set; }
        [Input] public bool UseOriginalHAFast { get; set; }
        [Input] public int BodyBaselineBars { get; set; }
        [Input] public int BodyFastLength { get; set; }
        // 0 nested stochastic, 1 band-pass, 2 TSI, 3 slower-clock HA body momentum.
        [Input] public int CycleMode { get; set; }
        [Input] public int RawDataSeries { get; set; }
        [Input] public int CycleSeconds { get; set; }
        [Input] public int CycleBodyBaselineBars { get; set; }
        [Input] public int CycleBodyFastLength { get; set; }
        [Input] public int BandPassPeriod { get; set; }
        [Input] public double BandPassBandwidth { get; set; }
        [Input] public double BandPassScaleTicks { get; set; }
        [Input] public int TsiLongLength { get; set; }
        [Input] public int TsiShortLength { get; set; }
        [Input] public bool ShowCycleComparison { get; set; }
        [Input] public int FastLookback { get; set; }
        [Input] public int FastSmoothing { get; set; }
        [Input] public int FastNormalizeLookback { get; set; }
        [Input] public int OutputSmoothing { get; set; }
        [Input] public int SlowLookback { get; set; }
        [Input] public int SlowSmoothing { get; set; }
        [Input] public int SlowNormalizeLookback { get; set; }
        [Input] public int CycleNormalizeLookback { get; set; }
        [Input] public int CycleSmoothing { get; set; }
        [Input] public int CycleSlopeBars { get; set; }
        [Input] public double MinimumCycleSlope { get; set; }
        [Input] public double MinimumPriceRangeTicks { get; set; }
        [Input] public double PullbackLevel { get; set; }
        [Input] public double MinimumSeparation { get; set; }
        [Input] public int MinimumLoadBars { get; set; }
        [Input] public int SetupExpiryBars { get; set; }
        [Input] public double ConvergenceBand { get; set; }
        // 0 both, 1 long, -1 short. Does not read a separate range chart.
        [Input] public int SignalDirection { get; set; }
        [Input] public bool ShowSlowReference { get; set; }
        [Input] public bool ShowLivePreview { get; set; }
        [Input] public bool ShowStretchHistogram { get; set; }
        [Input] public bool EnableTimingAlerts { get; set; }
        [Input] public double ResetGapSeconds { get; set; }

        private SlingshotEngine m_Engine;
        private SlowHAClock m_SlowClock;
        private CompletedSourceCursor m_SourceCursor;
        private string m_SourceMessage;
        private IPlotObject m_Fast, m_Reference, m_Cycle, m_Stretch, m_Zero, m_Upper, m_Lower;
        private IPlotObject m_BandPassComparison, m_TsiComparison, m_StochasticComparison;
        private IPlotObject m_LoadLong, m_LoadShort, m_Long, m_Short, m_ReturnLong, m_ReturnShort;

        public HeikinAshiCFRNSlingshot(object ctx) : base(ctx)
        {
            ChartBarsAreHeikinAshi = true;
            UseOriginalHAFast = true; BodyBaselineBars = 20; BodyFastLength = 2;
            CycleMode = 3; RawDataSeries = 2; CycleSeconds = 10;
            CycleBodyBaselineBars = 20; CycleBodyFastLength = 2;
            BandPassPeriod = 80; BandPassBandwidth = .15; BandPassScaleTicks = 8;
            TsiLongLength = 40; TsiShortLength = 20; ShowCycleComparison = false;
            FastLookback = 10; FastSmoothing = 2; FastNormalizeLookback = 10; OutputSmoothing = 3;
            SlowLookback = 34; SlowSmoothing = 4; SlowNormalizeLookback = 34;
            CycleNormalizeLookback = 23; CycleSmoothing = 12; CycleSlopeBars = 3;
            MinimumCycleSlope = 0.1; MinimumPriceRangeTicks = 2;
            PullbackLevel = 20; MinimumSeparation = 25; MinimumLoadBars = 1;
            SetupExpiryBars = 30; ConvergenceBand = 3; SignalDirection = 0;
            ShowSlowReference = false; ShowLivePreview = true; ShowStretchHistogram = false;
            EnableTimingAlerts = false; ResetGapSeconds = 30;
        }

        protected override void Create()
        {
            m_Stretch = Plot("Fast minus cycle", EPlotShapes.Histogram, Color.Silver, 2);
            m_Reference = Plot("Slow stochastic reference", EPlotShapes.Line, Color.SaddleBrown, 1);
            m_Cycle = Plot("Selected slow cycle (slope color)", EPlotShapes.Line, Color.DodgerBlue, 3);
            m_BandPassComparison = Plot("Compare band-pass cycle", EPlotShapes.Line, Color.SteelBlue, 1);
            m_TsiComparison = Plot("Compare TSI cycle", EPlotShapes.Line, Color.MediumPurple, 1);
            m_StochasticComparison = Plot("Compare prior stochastic cycle", EPlotShapes.Line, Color.SlateGray, 1);
            m_Fast = Plot("HeikinAshi-CFRN Slingshot", EPlotShapes.Line, Color.LimeGreen, 2);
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
            m_Engine = new SlingshotEngine(new Settings {
                NativeHA = ChartBarsAreHeikinAshi, UseOriginalHAFast = UseOriginalHAFast,
                BodyBaseline = BodyBaselineBars, BodyFastPeriod = BodyFastLength, FastLookback = FastLookback,
                CycleSeconds = CycleSeconds, CycleBodyBaseline = CycleBodyBaselineBars,
                CycleBodyPeriod = CycleBodyFastLength,
                CycleMode = CycleMode, BandPassPeriod = BandPassPeriod, BandPassBandwidth = BandPassBandwidth,
                BandPassScaleTicks = BandPassScaleTicks, TsiLong = TsiLongLength, TsiShort = TsiShortLength,
                FastSmoothing = FastSmoothing, FastNormalize = FastNormalizeLookback,
                OutputSmoothing = OutputSmoothing, SlowLookback = SlowLookback,
                SlowSmoothing = SlowSmoothing, SlowNormalize = SlowNormalizeLookback,
                CycleNormalize = CycleNormalizeLookback, CycleSmoothing = CycleSmoothing,
                SlopeBars = CycleSlopeBars, MinSlope = MinimumCycleSlope,
                MinPriceRangeTicks = MinimumPriceRangeTicks, Level = PullbackLevel,
                Separation = MinimumSeparation, LoadBars = MinimumLoadBars,
                Expiry = SetupExpiryBars, ReturnBand = ConvergenceBand, Direction = SignalDirection,
                GapSeconds = ResetGapSeconds, Tick = (double)Bars.Info.MinMove / Bars.Info.PriceScale
            });
            m_SlowClock = new SlowHAClock(CycleSeconds, CycleBodyBaselineBars, CycleBodyFastLength,
                CycleSlopeBars, (double)Bars.Info.MinMove / Bars.Info.PriceScale);
            m_SourceCursor = new CompletedSourceCursor(); m_SourceMessage = null;
            if (RawDataSeries < 1) throw new ArgumentException("RawDataSeries must be at least 1.");
            Output.WriteLine("HeikinAshi-CFRN Slingshot EXPERIMENT v4: cycle mode={0} (0 stochastic / 1 band-pass / 2 TSI / 3 slower HA); original HA fast={1}; band-pass period={2}, bandwidth={3}, scale ticks={4}; TSI={5}/{6}. +{7} DarkBlue / -{7} DarkRed width 3. Not CFRN's proprietary formula.",
                CycleMode, UseOriginalHAFast, BandPassPeriod, BandPassBandwidth, BandPassScaleTicks,
                TsiLongLength, TsiShortLength, PullbackLevel);
            if (CycleMode == 3) Output.WriteLine("Slow HA cycle: {0}s from ordinary 2s Data{1}; baseline={2} slow bars, EMA={3}. Completed candles only; requires matching symbol/feed/session/time zone/quote field. Green is independent.",
                CycleSeconds, RawDataSeries, CycleBodyBaselineBars, CycleBodyFastLength);
        }

        // Positive bars-back offsets only: never read the future portion of loaded
        // history. A still-forming Data2 bar is deferred until its close is known.
        private SlowReading ReadSlowSource(DateTime horizon)
        {
            try
            {
                IInstrument raw = BarsOfData(RawDataSeries);
                if (Bars.Info.Resolution.Type != EResolution.Second || Bars.Info.Resolution.Size != 2 ||
                    raw.Info.Resolution.Type != EResolution.Second || raw.Info.Resolution.Size != 2 ||
                    raw.Info.Resolution.ChartType != ChartType.Regular ||
                    !Object.Equals(raw.Info.Name, Bars.Info.Name) || !Object.Equals(raw.Info.DataFeed, Bars.Info.DataFeed) ||
                    !Object.Equals(raw.Info.TimeZone, Bars.Info.TimeZone) || !Object.Equals(raw.Info.SessionName, Bars.Info.SessionName) ||
                    !Object.Equals(raw.Info.QuoteField, Bars.Info.QuoteField) ||
                    (RawDataSeries == 1 && ChartBarsAreHeikinAshi))
                    throw new ArgumentException("Use matching ordinary 2-second OHLC for RawDataSeries; native HA cannot be the raw source.");
                ISeriesSymbolDataRand full = raw.FullSymbolData;
                m_SourceCursor.Drain(full.Current, raw.Status == EBarState.Close, horizon,
                    delegate(int ago) { return full.Time[ago]; },
                    delegate(int ago) { m_SlowClock.Add(full.Time[ago], full.Open[ago], full.High[ago], full.Low[ago], full.Close[ago]); });
                if (m_SourceMessage != "ok")
                {
                    Output.WriteLine("Slower HA source accepted: ordinary Data{0}. Waiting for complete aligned candles / warmup as needed.", RawDataSeries);
                    m_SourceMessage = "ok";
                }
                return m_SlowClock.At(horizon);
            }
            catch (Exception e)
            {
                string message = "Slow HA cycle unavailable: " + e.Message + " Green remains active; mode 3 timing markers are disabled.";
                if (m_SourceMessage != message) Output.WriteLine(message);
                if (m_SourceMessage == "ok") m_SlowClock.Reset();
                m_SourceMessage = message;
                return null;
            }
        }

        protected override void CalcBar()
        {
            bool closed = Bars.Status == EBarState.Close;
            Reading r = m_Engine.Evaluate(Bars.CurrentBar, Bars.Time[0],
                Bars.Open[0], Bars.High[0], Bars.Low[0], Bars.Close[0], closed,
                CycleMode == 3 ? ReadSlowSource(Bars.Time[0]) : null);
            bool visible = r.Ready && (closed || ShowLivePreview);
            bool fastVisible = r.FastReady && (closed || ShowLivePreview);
            Color cycleColor = r.Slope > MinimumCycleSlope ? Color.DodgerBlue :
                r.Slope < -MinimumCycleSlope ? Color.Red : Color.Gray;
            m_Cycle.Set(visible ? r.Cycle : Double.NaN, closed ? cycleColor : Color.SlateGray);
            m_BandPassComparison.Set(ShowCycleComparison && CycleMode != 1 && r.BandPassReady && (closed || ShowLivePreview) ? r.BandPass : Double.NaN);
            m_TsiComparison.Set(ShowCycleComparison && CycleMode != 2 && r.TsiReady && (closed || ShowLivePreview) ? r.Tsi : Double.NaN);
            m_StochasticComparison.Set(ShowCycleComparison && CycleMode != 0 && r.StochasticReady && (closed || ShowLivePreview) ? r.Stochastic : Double.NaN);
            m_Reference.Set(r.StochasticReady && (closed || ShowLivePreview) && ShowSlowReference ? r.Reference : Double.NaN);
            m_Fast.Set(fastVisible ? r.Fast : Double.NaN, closed ? Color.LimeGreen : Color.DarkSeaGreen);
            m_Stretch.Set(visible && ShowStretchHistogram ? r.Fast - r.Cycle : Double.NaN,
                r.LoadedLong || r.LoadedShort ? Color.Orange : Color.Silver);
            m_Zero.Set(0);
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
                Alerts.Alert("HeikinAshi-CFRN Slingshot: {0} release; verify range-chart EMA context.",
                    r.Long ? "LONG" : "SHORT");
        }

        // ENGINE_BEGIN -- the test harness executes this actual production code.
        internal sealed class Settings
        {
            public bool NativeHA = true;
            public bool UseOriginalHAFast = true;
            public int BodyBaseline = 20, BodyFastPeriod = 2;
            public int CycleMode = 3, BandPassPeriod = 80, TsiLong = 40, TsiShort = 20;
            public int CycleSeconds = 10, CycleBodyBaseline = 20, CycleBodyPeriod = 2;
            public double BandPassBandwidth = .15, BandPassScaleTicks = 8;
            public int FastLookback = 10, FastSmoothing = 2, FastNormalize = 10, OutputSmoothing = 3;
            public int SlowLookback = 34, SlowSmoothing = 4, SlowNormalize = 34;
            public int CycleNormalize = 23, CycleSmoothing = 12, SlopeBars = 3;
            public double MinSlope = 0.1, MinPriceRangeTicks = 2, Tick = .25;
            public double Level = 20, Separation = 25, ReturnBand = 3, GapSeconds = 30;
            public int LoadBars = 1, Expiry = 30, Direction;
            public int FastWarmup
            {
                get { return UseOriginalHAFast ? Math.Max(BodyBaseline, 3 * BodyFastPeriod) :
                    FastLookback + FastNormalize + 3 * (FastSmoothing + OutputSmoothing); }
            }
            public int Warmup
            {
                get { return Math.Max(Math.Max(FastWarmup, SlowLookback), CycleMode == 0 ? StochasticWarmup :
                    CycleMode == 1 ? BandPassWarmup : CycleMode == 2 ? TsiWarmup : FastWarmup) + SlopeBars; }
            }
            public int StochasticWarmup { get { return SlowLookback + Math.Max(CycleNormalize + CycleSmoothing,
                SlowNormalize + 3 * OutputSmoothing) + 3 * SlowSmoothing; } }
            public int BandPassWarmup { get { return 3 * BandPassPeriod; } }
            public int TsiWarmup { get { return 3 * (TsiLong + TsiShort); } }
            public void Validate()
            {
                foreach (int length in new[] { BodyBaseline, BodyFastPeriod, FastLookback, FastSmoothing, FastNormalize, OutputSmoothing,
                    SlowLookback, SlowSmoothing, SlowNormalize, CycleNormalize, CycleSmoothing, SlopeBars,
                    BandPassPeriod, TsiLong, TsiShort, CycleBodyBaseline, CycleBodyPeriod })
                    if (length < 1 || length > 10000) throw new ArgumentException("Lengths must be 1..10000.");
                if (CycleMode < 0 || CycleMode > 3 || CycleSeconds < 4 || CycleSeconds > 120 || CycleSeconds % 2 != 0 || BandPassPeriod < 8 ||
                    !Finite(BandPassBandwidth) || BandPassBandwidth < .01 || BandPassBandwidth > .5 ||
                    !Finite(BandPassScaleTicks) || BandPassScaleTicks <= 0 ||
                    FastLookback < 2 || FastNormalize < 2 || SlowLookback <= FastLookback ||
                    SlowNormalize < 2 || CycleNormalize < 2 || LoadBars < 1 || Expiry <= LoadBars ||
                    Direction < -1 || Direction > 1 || !Finite(MinSlope) || MinSlope <= 0 || MinSlope >= 200 ||
                    !Finite(MinPriceRangeTicks) || MinPriceRangeTicks < 0 || !Finite(Tick) || Tick <= 0 ||
                    !Finite(Level) || Level <= 0 || Level >= 100 || !Finite(Separation) || Separation <= 0 || Separation >= 200 ||
                    !Finite(ReturnBand) || ReturnBand < 0 || ReturnBand >= Separation ||
                    !Finite(GapSeconds) || GapSeconds < 0)
                    throw new ArgumentException("Invalid slingshot inputs: cycle mode 0/1/2/3, cycle seconds even 4..120, band-pass period >= 8, bandwidth .01..0.5, positive scale; slow lookback > fast; positive slope/tick; level 0..100; 0 <= convergence < separation < 200; expiry > load; direction -1/0/1; gap >= 0.");
            }
        }

        internal sealed class Reading
        {
            public double Fast, PreviousFast, Reference, Cycle, PreviousCycle, Slope, FastStage, SlowStage;
            public double BodyRaw, BodyScale, BodyFast, NestedFast;
            public double BandPass, BandPassRaw, Tsi, Stochastic;
            public bool BandPassReady, TsiReady, StochasticReady;
            public bool Ready, FastReady, PriceRangeValid, LoadedLong, LoadedShort, Long, Short, ReturnLong, ReturnShort;
            public bool CanceledLong, CanceledShort, NewClose;
            public Reading Copy() { return (Reading)MemberwiseClone(); }
        }

        internal sealed class SlowReading
        {
            public double Value, Slope, Open, High, Low, Close, HAOpen, HAClose;
            public DateTime End, LastSource;
            public int Generation, Candles;
            public bool Ready;
        }

        internal sealed class CompletedSourceCursor
        {
            private int next;
            public void Drain(int current, bool currentClosed, DateTime horizon,
                Func<int, DateTime> timeAt, Action<int> consume)
            {
                if (current < 1) return;
                // Start near the live calculation horizon. Never visit loaded
                // bars beyond Current, even if the full history already exists.
                if (next == 0) next = Math.Max(1, current - 5);
                while (next <= current)
                {
                    int ago = current - next;
                    if (timeAt(ago) > horizon || (ago == 0 && !currentClosed)) break;
                    consume(ago); next++;
                }
            }
        }

        // Builds ordinary OHLC FIRST, then applies HA on the slower clock.
        // Source timestamps are interval END labels: :02..:10 -> candle ending :10.
        // No invented empty bars, partial initial candles, or aggregation of HA OHLC.
        internal sealed class SlowHAClock
        {
            private readonly int seconds, baseline, period, slopeBars;
            private readonly double tick;
            private readonly Queue<double> ranges = new Queue<double>(), history = new Queue<double>();
            private double rangeSum, haOpen, haClose, value, o, h, l, c;
            private double lastO, lastH, lastL, lastC;
            private int pieces, candles, generation;
            private bool hasHA;
            private DateTime bucketEnd, lastSource;
            private SlowReading last;
            public SlowHAClock(int seconds, int baseline, int period, int slopeBars, double tick)
            {
                if (seconds < 4 || seconds > 120 || seconds % 2 != 0 || baseline < 1 || period < 1 ||
                    slopeBars < 1 || !Finite(tick) || tick <= 0)
                    throw new ArgumentException("Slow HA requires even 4..120 seconds, positive lengths and tick.");
                this.seconds = seconds; this.baseline = baseline; this.period = period;
                this.slopeBars = slopeBars; this.tick = tick;
            }
            public void Reset()
            {
                ranges.Clear(); history.Clear(); rangeSum = 0; hasHA = false;
                pieces = candles = 0; bucketEnd = lastSource = default(DateTime); last = null; generation++;
            }
            public bool Add(DateTime end, double open, double high, double low, double close)
            {
                if (!Finite(open) || !Finite(high) || !Finite(low) || !Finite(close) ||
                    high < Math.Max(open, close) || low > Math.Min(open, close) ||
                    end.Ticks % (2 * TimeSpan.TicksPerSecond) != 0)
                    throw new ArgumentException("Slow source needs valid, aligned ordinary two-second OHLC.");
                if (end == lastSource)
                {
                    if (open != lastO || high != lastH || low != lastL || close != lastC)
                        throw new ArgumentException("Completed ordinary source bar changed; recalculate the study.");
                    return false;
                }
                if (lastSource != default(DateTime) && end < lastSource)
                    throw new ArgumentException("Ordinary source timestamps moved backward; recalculate the study.");
                if (lastSource != default(DateTime) && end - lastSource != TimeSpan.FromSeconds(2)) Reset();
                lastSource = end; lastO = open; lastH = high; lastL = low; lastC = close;
                long width = seconds * TimeSpan.TicksPerSecond;
                DateTime target = new DateTime(((end.Ticks - 1) / width + 1) * width, end.Kind);
                if (target != bucketEnd)
                {
                    bucketEnd = target; pieces = 0; o = open; h = high; l = low;
                }
                h = Math.Max(h, high); l = Math.Min(l, low); c = close; pieces++;
                if (end != bucketEnd || pieces != seconds / 2) return false;
                double hc = (o + h + l + c) / 4;
                double ho = hasHA ? (haOpen + haClose) / 2 : o;
                double hh = Math.Max(h, Math.Max(ho, hc)), hl = Math.Min(l, Math.Min(ho, hc));
                double scale = Math.Max(tick, ranges.Count == 0 ? tick : rangeSum / ranges.Count);
                double body = hc - ho, raw = 100 * body / (scale + Math.Abs(body));
                double next = hasHA ? value + 2.0 / (period + 1) * (raw - value) : raw;
                double slope = history.Count == slopeBars ? (next - history.Peek()) / slopeBars : 0;
                candles++;
                last = new SlowReading { Value = next, Slope = slope, End = end, LastSource = end,
                    Generation = generation, Candles = candles, Open = o, High = h, Low = l, Close = c,
                    HAOpen = ho, HAClose = hc,
                    Ready = candles > Math.Max(baseline, 3 * period) + slopeBars };
                ranges.Enqueue(hh - hl); rangeSum += hh - hl;
                if (ranges.Count > baseline) rangeSum -= ranges.Dequeue();
                history.Enqueue(next); if (history.Count > slopeBars) history.Dequeue();
                haOpen = ho; haClose = hc; value = next; hasHA = true;
                return true;
            }
            public SlowReading At(DateTime horizon)
            {
                if (last == null) return new SlowReading { Generation = generation };
                return new SlowReading { Value = last.Value, Slope = last.Slope, End = last.End,
                    LastSource = lastSource, Generation = generation, Candles = candles,
                    Open = last.Open, High = last.High, Low = last.Low, Close = last.Close,
                    HAOpen = last.HAOpen, HAClose = last.HAClose,
                    Ready = last.Ready && horizon >= lastSource && horizon >= last.End &&
                        (horizon - lastSource).TotalSeconds <= 2 && (horizon - last.End).TotalSeconds <= seconds + 2 };
            }
        }

        // Stores only completed observations. Project includes the candidate
        // observation without inserting it; preview ticks cannot compound.
        internal sealed class Window
        {
            private readonly int priorCount;
            private readonly Queue<double> lows = new Queue<double>(), highs = new Queue<double>();
            public Window(int length) { priorCount = length - 1; }
            public double Project(double low, double high, double value, bool fresh, double fallback, out double span)
            {
                double lo = low, hi = high;
                if (!fresh)
                {
                    foreach (double x in lows) lo = Math.Min(lo, x);
                    foreach (double x in highs) hi = Math.Max(hi, x);
                }
                span = hi - lo;
                return span > 1e-12 ? Math.Max(0, Math.Min(100, 100 * (value - lo) / span)) : fallback;
            }
            public void Commit(double low, double high, bool fresh)
            {
                if (fresh) { lows.Clear(); highs.Clear(); }
                lows.Enqueue(low); highs.Enqueue(high);
                if (lows.Count > priorCount) { lows.Dequeue(); highs.Dequeue(); }
            }
        }

        internal sealed class Mean
        {
            private readonly int priorCount;
            private readonly Queue<double> values = new Queue<double>();
            private double sum;
            public Mean(int length) { priorCount = length - 1; }
            public double Project(double value, bool fresh)
            {
                return fresh ? value : (sum + value) / (values.Count + 1);
            }
            public void Commit(double value, bool fresh)
            {
                if (fresh) { values.Clear(); sum = 0; }
                values.Enqueue(value); sum += value;
                if (values.Count > priorCount) sum -= values.Dequeue();
            }
        }

        internal sealed class SetupTracker
        {
            public int LastImpulse = -1, LoadStart = -1, Count, ReleasedAt = -1;
            public bool Armed, Released;
            public SetupTracker Copy() { return (SetupTracker)MemberwiseClone(); }
            public void Reset() { LastImpulse = LoadStart = ReleasedAt = -1; Count = 0; Armed = Released = false; }
            public void Advance(Settings p, int direction, int bar, Reading r)
            {
                if (p.Direction != 0 && p.Direction != direction) { Reset(); return; }
                int anchor = Released ? ReleasedAt : LoadStart >= 0 ? LoadStart : LastImpulse;
                // Cycle direction comes from slope, not its position above/below
                // zero. A falling cycle above zero can qualify a SHORT setup.
                bool valid = r.PriceRangeValid && direction * r.Slope >= -p.MinSlope &&
                    !(anchor >= 0 && bar - anchor > p.Expiry);
                if (!valid)
                {
                    if (Armed || Released)
                    {
                        if (direction > 0) r.CanceledLong = true; else r.CanceledShort = true;
                    }
                    Reset(); return;
                }
                double distance = direction * (r.Cycle - r.Fast);
                double priorDistance = direction * (r.PreviousCycle - r.PreviousFast);
                bool returning = direction * (r.Fast - r.PreviousFast) > 0 && distance < priorDistance;
                if (Released)
                {
                    if (returning && distance <= p.ReturnBand)
                    {
                        if (direction > 0) r.ReturnLong = true; else r.ReturnShort = true;
                        Reset();
                    }
                    return;
                }
                if (Armed)
                {
                    bool crossed = direction * r.PreviousFast <= -p.Level && direction * r.Fast > -p.Level;
                    if (crossed && returning && distance > p.ReturnBand)
                    {
                        if (direction > 0) r.Long = true; else r.Short = true;
                        Armed = false; Released = true; ReleasedAt = bar; return;
                    }
                    if (distance <= p.ReturnBand) Reset();
                    return;
                }
                bool impulse = direction * r.Slope > p.MinSlope && direction * r.Fast >= p.Level;
                if (impulse) { LastImpulse = bar; LoadStart = -1; Count = 0; return; }
                bool loaded = LastImpulse >= 0 && direction * r.Fast < -p.Level && distance >= p.Separation;
                if (loaded)
                {
                    if (LoadStart < 0) LoadStart = bar;
                    Count++;
                    if (Count >= p.LoadBars) Armed = true;
                }
                else { LoadStart = -1; Count = 0; }
            }
        }

        internal sealed class SlingshotEngine
        {
            private readonly Settings p;
            private readonly Window fastPrice, slowPrice, fastNested, slowNested, cycleNested;
            private readonly Mean triangleFirst, triangleSecond;
            private readonly Queue<double> cycles = new Queue<double>();
            private readonly Queue<double> bodyRanges = new Queue<double>();
            private double haOpen, haClose, fastStage, slowStage, fast, reference, cycle;
            private double bodyRangeSum, bodyFast;
            private readonly double bpAlpha, bpBeta;
            private double sourceClose, sourceClose2, bp1, bp2, tsiMomentum, tsiAbsolute, tsiMomentum2, tsiAbsolute2;
            private double lastFastNested = 50, lastSlowNested = 50, lastCycleNested = 50;
            private bool hasHA, hasValues;
            private int lastBar = -1, observations;
            private DateTime lastTime;
            private SetupTracker longSetup = new SetupTracker(), shortSetup = new SetupTracker();
            private Reading lastReading;
            private int lastSlowGeneration = -1;
            public SlingshotEngine(Settings settings)
            {
                settings.Validate(); p = settings;
                fastPrice = new Window(p.FastLookback); slowPrice = new Window(p.SlowLookback);
                fastNested = new Window(p.FastNormalize); slowNested = new Window(p.SlowNormalize);
                cycleNested = new Window(p.CycleNormalize);
                // Trailing TRIMA convention: for 12 bars use SMA(6) then SMA(7).
                // No centered window, future bars, or historical back-shifting.
                triangleFirst = new Mean((p.CycleSmoothing + 1) / 2);
                triangleSecond = new Mean(p.CycleSmoothing / 2 + 1);
                bpBeta = Math.Cos(2 * Math.PI / p.BandPassPeriod);
                double gamma = 1 / Math.Cos(4 * Math.PI * p.BandPassBandwidth / p.BandPassPeriod);
                bpAlpha = gamma - Math.Sqrt(Math.Max(0, gamma * gamma - 1));
            }

            public Reading Evaluate(int bar, DateTime time, double open, double high, double low, double close, bool completed)
            {
                return Evaluate(bar, time, open, high, low, close, completed, null);
            }

            public Reading Evaluate(int bar, DateTime time, double open, double high, double low, double close, bool completed, SlowReading slow)
            {
                if (bar == lastBar && completed)
                {
                    Reading duplicate = lastReading.Copy(); duplicate.NewClose = false; return duplicate;
                }
                if (bar <= lastBar) throw new ArgumentException("Restart calculation before rebuilding historical bars.");
                if (!Finite(open) || !Finite(high) || !Finite(low) || !Finite(close) ||
                    high < Math.Max(open, close) || low > Math.Min(open, close))
                    throw new ArgumentException("Invalid OHLC.");
                bool gap = lastBar >= 0 && ((p.GapSeconds > 0 && (time - lastTime).TotalSeconds > p.GapSeconds) ||
                    time < lastTime || bar != lastBar + 1);
                bool fresh = !hasValues || gap;
                double hc = p.NativeHA ? close : (open + high + low + close) / 4;
                double ho = p.NativeHA ? open : hasHA ? (haOpen + haClose) / 2 : open;
                double hh = p.NativeHA ? high : Math.Max(high, Math.Max(ho, hc));
                double hl = p.NativeHA ? low : Math.Min(low, Math.Min(ho, hc));
                // Exactly the earlier HA slingshot's green-line calculation:
                // prior completed HA ranges normalize current signed HA body.
                // No stochastic lookback or cycle parameter enters this path.
                double bodyScale = Math.Max(p.Tick, !fresh && bodyRanges.Count > 0 ? bodyRangeSum / bodyRanges.Count : p.Tick);
                double body = hc - ho, bodyRaw = 100 * body / (bodyScale + Math.Abs(body));
                double nextBodyFast = fresh ? bodyRaw : Ema(bodyRaw, bodyFast, p.BodyFastPeriod);
                double fastSpan, slowSpan, ignored;
                double rawFast = fastPrice.Project(hl, hh, hc, fresh, 50, out fastSpan);
                double rawSlow = slowPrice.Project(hl, hh, hc, fresh, 50, out slowSpan);
                double minSpan = Math.Max(1e-12, p.MinPriceRangeTicks * p.Tick);
                bool fastValid = fastSpan >= minSpan, slowValid = slowSpan >= minSpan;
                if (!fastValid) rawFast = 50;
                if (!slowValid) rawSlow = 50;
                double nextFastStage = fresh ? rawFast : Ema(rawFast, fastStage, p.FastSmoothing);
                double nextSlowStage = fresh ? rawSlow : Ema(rawSlow, slowStage, p.SlowSmoothing);
                // A saturated oscillator holds its last normalized value when
                // its rolling range collapses; flat price instead becomes neutral.
                double fn = fastNested.Project(nextFastStage, nextFastStage, nextFastStage, fresh,
                    fresh || !fastValid ? 50 : lastFastNested, out ignored);
                double sn = slowNested.Project(nextSlowStage, nextSlowStage, nextSlowStage, fresh,
                    fresh || !slowValid ? 50 : lastSlowNested, out ignored);
                double cn = cycleNested.Project(nextSlowStage, nextSlowStage, nextSlowStage, fresh,
                    fresh || !slowValid ? 50 : lastCycleNested, out ignored);
                if (!fastValid) fn = 50;
                if (!slowValid) sn = cn = 50;
                double nextFast = fresh ? fn : Ema(fn, fast, p.OutputSmoothing);
                double nextReference = fresh ? sn : Ema(sn, reference, p.OutputSmoothing);
                double triangle = triangleFirst.Project(cn, fresh);
                double stochastic = 2 * triangleSecond.Project(triangle, fresh) - 100;
                // Ehlers two-pole band-pass (price units), then a fixed monotonic
                // compression. Fixed tick scaling cannot create rolling-range
                // denominator turns or alter the underlying extrema's timing.
                double bp = fresh ? 0 : .5 * (1 - bpAlpha) * (hc - sourceClose2) +
                    bpBeta * (1 + bpAlpha) * bp1 - bpAlpha * bp2;
                double bandPass = 100 * bp / (p.BandPassScaleTicks * p.Tick + Math.Abs(bp));
                double change = fresh ? 0 : hc - sourceClose;
                double tm = fresh ? 0 : Ema(change, tsiMomentum, p.TsiLong);
                double ta = fresh ? 0 : Ema(Math.Abs(change), tsiAbsolute, p.TsiLong);
                double tm2 = fresh ? 0 : Ema(tm, tsiMomentum2, p.TsiShort);
                double ta2 = fresh ? 0 : Ema(ta, tsiAbsolute2, p.TsiShort);
                double tsi = ta2 > p.Tick * 1e-9 ? Math.Max(-100, Math.Min(100, 100 * tm2 / ta2)) : 0;
                double nextCycle = p.CycleMode == 0 ? stochastic : p.CycleMode == 1 ? bandPass :
                    p.CycleMode == 2 ? tsi : slow == null ? 0 : slow.Value;
                bool slowSourceValid = slow != null && slow.Ready && slow.End <= time && slow.LastSource <= time &&
                    (time - slow.LastSource).TotalSeconds <= 2 && (time - slow.End).TotalSeconds <= p.CycleSeconds + 2;
                bool ready = !fresh && (p.CycleMode == 3 ? observations >= p.FastWarmup && slowSourceValid :
                    observations >= p.Warmup && cycles.Count == p.SlopeBars);
                double green = p.UseOriginalHAFast ? nextBodyFast : 2 * nextFast - 100;
                Reading r = new Reading {
                    Fast = green, PreviousFast = fresh ? green : p.UseOriginalHAFast ? bodyFast : 2 * fast - 100,
                    Reference = 2 * nextReference - 100, Cycle = nextCycle,
                    PreviousCycle = fresh ? nextCycle : cycle,
                    FastStage = nextFastStage, SlowStage = nextSlowStage,
                    BodyRaw = bodyRaw, BodyScale = bodyScale, BodyFast = nextBodyFast, NestedFast = 2 * nextFast - 100,
                    BandPass = bandPass, BandPassRaw = bp, Tsi = tsi, Stochastic = stochastic,
                    BandPassReady = !fresh && observations >= p.BandPassWarmup + p.SlopeBars,
                    TsiReady = !fresh && observations >= p.TsiWarmup + p.SlopeBars,
                    StochasticReady = !fresh && observations >= p.StochasticWarmup + p.SlopeBars,
                    Slope = ready ? p.CycleMode == 3 ? slow.Slope : (nextCycle - cycles.Peek()) / p.SlopeBars : 0,
                    Ready = ready, FastReady = !fresh && observations >= p.FastWarmup,
                    PriceRangeValid = fastValid && slowValid
                };
                bool resetSetups = fresh || (p.CycleMode == 3 && (!ready || slow.Generation != lastSlowGeneration));
                SetupTracker nextLong = resetSetups ? new SetupTracker() : longSetup.Copy();
                SetupTracker nextShort = resetSetups ? new SetupTracker() : shortSetup.Copy();
                if (ready) { nextLong.Advance(p, 1, bar, r); nextShort.Advance(p, -1, bar, r); }
                if (completed)
                {
                    if (fresh) { cycles.Clear(); bodyRanges.Clear(); bodyRangeSum = 0; observations = 0; }
                    bodyRanges.Enqueue(hh - hl); bodyRangeSum += hh - hl;
                    if (bodyRanges.Count > p.BodyBaseline) bodyRangeSum -= bodyRanges.Dequeue();
                    fastPrice.Commit(hl, hh, fresh); slowPrice.Commit(hl, hh, fresh);
                    fastNested.Commit(nextFastStage, nextFastStage, fresh);
                    slowNested.Commit(nextSlowStage, nextSlowStage, fresh);
                    cycleNested.Commit(nextSlowStage, nextSlowStage, fresh);
                    triangleFirst.Commit(cn, fresh); triangleSecond.Commit(triangle, fresh);
                    cycles.Enqueue(nextCycle); if (cycles.Count > p.SlopeBars) cycles.Dequeue();
                    fastStage = nextFastStage; slowStage = nextSlowStage;
                    fast = nextFast; reference = nextReference; cycle = nextCycle;
                    bodyFast = nextBodyFast;
                    sourceClose2 = fresh ? hc : sourceClose; sourceClose = hc;
                    bp2 = fresh ? 0 : bp1; bp1 = bp;
                    tsiMomentum = tm; tsiAbsolute = ta; tsiMomentum2 = tm2; tsiAbsolute2 = ta2;
                    lastFastNested = fn; lastSlowNested = sn; lastCycleNested = cn;
                    haOpen = ho; haClose = hc; hasHA = hasValues = true;
                    observations++; lastBar = bar; lastTime = time;
                    longSetup = nextLong; shortSetup = nextShort;
                    lastSlowGeneration = slow == null ? -1 : slow.Generation;
                    r.LoadedLong = nextLong.Armed; r.LoadedShort = nextShort.Armed;
                    r.NewClose = true; lastReading = r.Copy();
                }
                else
                {
                    r.Long = r.Short = r.ReturnLong = r.ReturnShort = false;
                    r.CanceledLong = r.CanceledShort = false;
                }
                return r;
            }
            private static double Ema(double value, double previous, int length)
            {
                return previous + 2.0 / (length + 1.0) * (value - previous);
            }
        }
        private static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        // ENGINE_END
    }
}
