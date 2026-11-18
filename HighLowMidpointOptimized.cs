using System;
using System.Collections.Generic;
using System.Drawing;
using PowerLanguage;

namespace PowerLanguage.Indicator
{
    // Self-contained, causal channel. Copy this whole file into a new indicator.
    [SameAsSymbol(true)]
    [UpdateOnEveryTick(true)]
    public class HighLowMidpointOptimized : IndicatorObject
    {
        [Input] public int HighEMALength { get; set; }
        [Input] public int LowEMALength { get; set; }
        [Input] public int MidpointEMALength { get; set; }
        [Input] public bool EnableAdaptation { get; set; }
        [Input] public double MinimumPeriodMultiplier { get; set; }
        [Input] public double MaximumPeriodMultiplier { get; set; }
        [Input] public int OptimizationLookbackBars { get; set; }
        [Input] public int OutcomeBars { get; set; }
        [Input] public double FavorableMoveRanges { get; set; }
        [Input] public double AdverseMoveRanges { get; set; }
        [Input] public int MinimumObservations { get; set; }
        [Input] public double MinimumSuccessRate { get; set; }
        [Input] public double SwitchMargin { get; set; }
        [Input] public int MinimumHoldBars { get; set; }
        [Input] public int AdaptationSmoothingBars { get; set; }
        [Input] public int TrendSlopeBars { get; set; }
        [Input] public double MinimumMidpointSlopeRanges { get; set; }
        [Input] public int EfficiencyLookbackBars { get; set; }
        [Input] public double MinimumEfficiency { get; set; }
        [Input] public double ResetGapMinutes { get; set; }
        [Input] public bool ShowPullbackMarkers { get; set; }
        [Input] public bool PrintAdaptationChanges { get; set; }

        private ChannelEngine m_Engine;
        private IPlotObject m_Upper, m_Lower, m_Midpoint, m_Long, m_Short;

        public HighLowMidpointOptimized(object ctx) : base(ctx)
        {
            HighEMALength = LowEMALength = 8; MidpointEMALength = 24;
            EnableAdaptation = true; MinimumPeriodMultiplier = 0.5; MaximumPeriodMultiplier = 2;
            OptimizationLookbackBars = 400; OutcomeBars = 3;
            FavorableMoveRanges = AdverseMoveRanges = 1;
            MinimumObservations = 8; MinimumSuccessRate = 0.5; SwitchMargin = 0.01;
            MinimumHoldBars = 12; AdaptationSmoothingBars = 8;
            TrendSlopeBars = 3; MinimumMidpointSlopeRanges = 0.03;
            EfficiencyLookbackBars = 12; MinimumEfficiency = 0.2; ResetGapMinutes = 60;
            ShowPullbackMarkers = PrintAdaptationChanges = false;
        }

        protected override void Create()
        {
            m_Upper = Plot("Adaptive high EMA", Color.Blue, 2, EPlotShapes.Line);
            m_Lower = Plot("Adaptive low EMA", Color.Red, 2, EPlotShapes.Line);
            m_Midpoint = Plot("Midpoint EMA", Color.Black, 3, EPlotShapes.Line);
            m_Long = Plot("Long channel rejection", Color.Green, 5, EPlotShapes.Point);
            m_Short = Plot("Short channel rejection", Color.DarkRed, 5, EPlotShapes.Point);
        }

        private IPlotObject Plot(string name, Color color, int width, EPlotShapes shape)
        {
            return AddPlot(new PlotAttributes(name, shape, color, Color.Empty, width, 0, true));
        }

        protected override void StartCalc()
        {
            m_Engine = new ChannelEngine(new Settings {
                HighLength = HighEMALength, LowLength = LowEMALength, MidLength = MidpointEMALength,
                Adaptive = EnableAdaptation, MinFactor = MinimumPeriodMultiplier, MaxFactor = MaximumPeriodMultiplier,
                Window = OptimizationLookbackBars, Horizon = OutcomeBars,
                RewardRanges = FavorableMoveRanges, RiskRanges = AdverseMoveRanges,
                MinSamples = MinimumObservations, MinSuccess = MinimumSuccessRate, Margin = SwitchMargin,
                Hold = MinimumHoldBars, Smoothing = AdaptationSmoothingBars,
                SlopeBars = TrendSlopeBars, MinSlope = MinimumMidpointSlopeRanges,
                EfficiencyBars = EfficiencyLookbackBars, MinEfficiency = MinimumEfficiency,
                GapMinutes = ResetGapMinutes
            });
        }

        protected override void CalcBar()
        {
            bool closed = Bars.Status == EBarState.Close;
            Reading r = m_Engine.Evaluate(Bars.CurrentBar, Bars.Time[0],
                Bars.Open[0], Bars.High[0], Bars.Low[0], Bars.Close[0], closed);
            m_Upper.Set(r.Upper); m_Lower.Set(r.Lower); m_Midpoint.Set(r.Midpoint);
            m_Long.Set(ShowPullbackMarkers && closed && r.LongTouch ? Bars.Low[0] : Double.NaN);
            m_Short.Set(ShowPullbackMarkers && closed && r.ShortTouch ? Bars.High[0] : Double.NaN);
            if (PrintAdaptationChanges && r.NewClose && r.SelectionChanged)
                Output.WriteLine("HighLowMidpointOptimized {0}: NEXT target high/low {1:F2}/{2:F2}; current effective {3:F2}/{4:F2}; midpoint {5}.",
                    Bars.Time[0], Math.Max(1, HighEMALength * r.NextTargetFactor), Math.Max(1, LowEMALength * r.NextTargetFactor),
                    r.HighPeriod, r.LowPeriod, MidpointEMALength);
        }

        // ENGINE_BEGIN -- the tests and data replay execute this exact production engine.
        internal sealed class Settings
        {
            public int HighLength = 8, LowLength = 8, MidLength = 24;
            public bool Adaptive = true;
            public double MinFactor = 0.5, MaxFactor = 2;
            public int Window = 400, Horizon = 3, MinSamples = 8, Hold = 12, Smoothing = 8;
            public double RewardRanges = 1, RiskRanges = 1, MinSuccess = 0.5, Margin = 0.01;
            public int SlopeBars = 3, EfficiencyBars = 12;
            public double MinSlope = 0.03, MinEfficiency = 0.2, GapMinutes = 60;

            public void Validate()
            {
                if (HighLength < 1 || HighLength > 10000 || LowLength < 1 || LowLength > 10000 ||
                    MidLength < 1 || MidLength > 10000 || !Finite(MinFactor) || !Finite(MaxFactor) ||
                    MinFactor < 0.125 || MinFactor > 1 || MaxFactor < 1 || MaxFactor > 8 ||
                    Window < 20 || Window > 100000 || Horizon < 1 || Horizon >= Window ||
                    MinSamples < 1 || MinSamples > Window || Hold < 1 || Smoothing < 1 ||
                    SlopeBars < 1 || SlopeBars > 10000 || EfficiencyBars < 1 || EfficiencyBars > 10000 ||
                    !Positive(RewardRanges) || !Positive(RiskRanges) || !Fraction(MinSuccess) ||
                    !Nonnegative(Margin) || !Nonnegative(MinSlope) || !Fraction(MinEfficiency) ||
                    !Nonnegative(GapMinutes))
                    throw new ArgumentException("Invalid adaptive channel inputs: positive periods/windows/outcome distances; multiplier bounds must contain 1; success/efficiency must be 0..1.");
            }

            public int Warmup { get { return Math.Max(Math.Max(MidLength * 3,
                (int)Math.Ceiling(Math.Max(HighLength, LowLength) * MaxFactor * 3)),
                Math.Max(SlopeBars + 1, EfficiencyBars + 1)); } }
        }

        internal sealed class Reading
        {
            public double Upper, Lower, Midpoint, PreviousUpper, PreviousLower;
            public double HighPeriod, LowPeriod, Factor, TargetFactor, NextTargetFactor;
            public double Slope, Efficiency, Range;
            public int Direction, MaturedOutcomes;
            public bool Ready, LongTouch, ShortTouch, DeepTouch, NewClose, SelectionChanged;
            public Reading Copy() { return (Reading)MemberwiseClone(); }
        }

        // Outcomes always mature after the FULL horizon, even if a barrier was hit early.
        // This prevents early winners from influencing selection ahead of pending losers.
        internal sealed class Episode
        {
            public int Born, Side, Result; // 0 unresolved, +1 favorable, -1 adverse, -2 deep contact.
            public double Entry, Range;
        }

        private sealed class Observation
        {
            public int Matured, Side, Result;
        }

        private sealed class Candidate
        {
            public double Factor, High, Low;
            public readonly List<Episode> Pending = new List<Episode>();
            public readonly Queue<Observation> History = new Queue<Observation>();
            public readonly int[] Counts = new int[2], Wins = new int[2];
            public readonly double[] Totals = new double[2];
            public int LastTouch = Int32.MinValue / 2;

            public void Record(Observation o)
            {
                History.Enqueue(o); Accumulate(o, 1);
            }
            private void Accumulate(Observation o, int sign)
            {
                int side = o.Side > 0 ? 1 : 0;
                Counts[side] += sign;
                if (o.Result == 1) Wins[side] += sign;
                Totals[side] += sign * (o.Result == 1 ? 1 : o.Result == -1 ? -1 : o.Result == -2 ? -0.5 : -0.25);
            }
            public void Expire(int oldest)
            {
                while (History.Count > 0 && History.Peek().Matured < oldest)
                    Accumulate(History.Dequeue(), -1);
            }
        }

        internal sealed class ChannelEngine
        {
            private readonly Settings p;
            private readonly List<Candidate> candidates = new List<Candidate>();
            private readonly Queue<double> midpoints = new Queue<double>(), closes = new Queue<double>();
            private double rawHigh, rawLow, midpoint, averageRange, lastClose;
            private double factor = 1;
            private int observations, lastBar = -1, selected, anchor, lastSwitch = -1000000;
            private DateTime lastTime;
            private Reading lastReading;
            private bool seeded;

            public ChannelEngine(Settings settings)
            {
                // Own a snapshot: callers cannot change the algorithm mid-bar through Settings.
                p = new Settings {
                    HighLength = settings.HighLength, LowLength = settings.LowLength, MidLength = settings.MidLength,
                    Adaptive = settings.Adaptive, MinFactor = settings.MinFactor, MaxFactor = settings.MaxFactor,
                    Window = settings.Window, Horizon = settings.Horizon, MinSamples = settings.MinSamples,
                    Hold = settings.Hold, Smoothing = settings.Smoothing, RewardRanges = settings.RewardRanges,
                    RiskRanges = settings.RiskRanges, MinSuccess = settings.MinSuccess, Margin = settings.Margin,
                    SlopeBars = settings.SlopeBars, EfficiencyBars = settings.EfficiencyBars,
                    MinSlope = settings.MinSlope, MinEfficiency = settings.MinEfficiency, GapMinutes = settings.GapMinutes
                };
                p.Validate();
                // Seven bounded speeds, plus the exact anchor if it isn't already present.
                var factors = new List<double> { 1 };
                for (int n = 0; n < 7; n++)
                {
                    double value = p.MinFactor + n * (p.MaxFactor - p.MinFactor) / 6;
                    if (!factors.Exists(delegate(double f) { return Math.Abs(f - value) < 1e-10; })) factors.Add(value);
                }
                factors.Sort();
                foreach (double value in factors)
                {
                    if (Math.Abs(value - 1) < 1e-10) anchor = candidates.Count;
                    candidates.Add(new Candidate { Factor = value });
                }
                selected = anchor;
            }

            public Reading Evaluate(int bar, DateTime time, double open, double high, double low, double close, bool completed)
            {
                if (bar < lastBar || (seeded && time < lastTime))
                    throw new ArgumentException("Bars must be chronological; restart calculation to rebuild history.");
                if (!Finite(open) || !Finite(high) || !Finite(low) || !Finite(close) ||
                    high < Math.Max(open, close) || low > Math.Min(open, close))
                    throw new ArgumentException("Invalid OHLC.");
                if (bar == lastBar)
                {
                    Reading duplicate = lastReading.Copy(); duplicate.NewClose = duplicate.SelectionChanged = false;
                    return duplicate;
                }
                bool gap = seeded && (bar != lastBar + 1 ||
                    (p.GapMinutes > 0 && (time - lastTime).TotalMinutes > p.GapMinutes));
                // Preview is a pure calculation; even a gap preview must not reset committed history.
                bool useHistory = seeded && !gap;
                double activeFactor = useHistory && p.Adaptive ? factor : 1;
                double oldUpper = useHistory ? Math.Max(rawHigh, rawLow) : high;
                double oldLower = useHistory ? Math.Min(rawHigh, rawLow) : low;
                double nextHigh = useHistory ? Ema(high, rawHigh, Period(p.HighLength, activeFactor)) : high;
                double nextLow = useHistory ? Ema(low, rawLow, Period(p.LowLength, activeFactor)) : low;
                double nextMid = useHistory ? Ema((high + low) / 2, midpoint, p.MidLength) : (high + low) / 2;
                bool ready = useHistory && observations >= p.Warmup;
                double slope = ready ? (midpoint - midpoints.Peek()) / (p.SlopeBars * averageRange) : 0;
                double efficiency = ready ? Efficiency() : 0;
                int direction = ready && efficiency >= p.MinEfficiency && Math.Abs(slope) >= p.MinSlope ? Math.Sign(slope) : 0;
                Reading r = new Reading {
                    Upper = Math.Max(nextHigh, nextLow), Lower = Math.Min(nextHigh, nextLow), Midpoint = nextMid,
                    PreviousUpper = oldUpper, PreviousLower = oldLower, Factor = activeFactor,
                    HighPeriod = Period(p.HighLength, activeFactor), LowPeriod = Period(p.LowLength, activeFactor),
                    TargetFactor = candidates[useHistory ? selected : anchor].Factor,
                    Slope = slope, Efficiency = efficiency, Direction = direction, Ready = ready,
                    Range = useHistory ? averageRange : high - low
                };
                int touch = ready ? Contact(direction, oldUpper, oldLower, lastClose, open, high, low, close) : 0;
                r.LongTouch = completed && touch == 1 && direction > 0;
                r.ShortTouch = completed && touch == 1 && direction < 0;
                r.DeepTouch = completed && touch == -2;
                if (!completed) { r.NextTargetFactor = r.TargetFactor; return r; }

                if (gap) Reset();
                int sequence = observations;
                foreach (Candidate c in candidates)
                {
                    if (useHistory)
                    {
                        // Only bars strictly AFTER a contact can resolve its outcome.
                        for (int n = c.Pending.Count - 1; n >= 0; n--)
                        {
                            Episode e = c.Pending[n];
                            UpdateOutcome(e, high, low, p.RewardRanges, p.RiskRanges);
                            if (sequence - e.Born >= p.Horizon)
                            {
                                c.Record(new Observation { Matured = sequence, Side = e.Side, Result = e.Result });
                                c.Pending.RemoveAt(n); r.MaturedOutcomes++;
                            }
                        }
                        c.Expire(sequence - p.Window + 1);
                        int contact = ready ? Contact(direction, Math.Max(c.High, c.Low), Math.Min(c.High, c.Low),
                            lastClose, open, high, low, close) : 0;
                        // De-duplicate adjacent encounters; one candidate observation per horizon.
                        if (contact != 0 && sequence - c.LastTouch >= p.Horizon)
                        {
                            c.Pending.Add(new Episode { Born = sequence, Side = direction, Entry = close,
                                Range = averageRange, Result = contact == -2 ? -2 : 0 });
                            c.LastTouch = sequence;
                        }
                    }
                    c.High = useHistory ? Ema(high, c.High, Period(p.HighLength, c.Factor)) : high;
                    c.Low = useHistory ? Ema(low, c.Low, Period(p.LowLength, c.Factor)) : low;
                }

                // Today's channel was already calculated. Learning below affects NEXT bar only.
                if (p.Adaptive && sequence - lastSwitch >= p.Hold)
                {
                    int best = Select(direction);
                    if (best != selected) { selected = best; lastSwitch = sequence; r.SelectionChanged = true; }
                }
                r.NextTargetFactor = candidates[selected].Factor;
                factor = p.Adaptive ? Ema(r.NextTargetFactor, activeFactor, p.Smoothing) : 1;
                rawHigh = nextHigh; rawLow = nextLow; midpoint = nextMid;
                averageRange = useHistory ? Ema(high - low, averageRange, 20) : high - low;
                // Zero-range data cannot define range-normalized measurements.
                averageRange = Math.Max(averageRange, 1e-10);
                midpoints.Enqueue(midpoint);
                if (midpoints.Count > p.SlopeBars + 1) midpoints.Dequeue();
                closes.Enqueue(close);
                if (closes.Count > p.EfficiencyBars + 1) closes.Dequeue();
                lastClose = close; lastBar = bar; lastTime = time; observations++;
                seeded = true; r.NewClose = true; lastReading = r.Copy();
                return r;
            }

            private int Select(int direction)
            {
                if (direction == 0) return anchor;
                int side = direction > 0 ? 1 : 0;
                var scores = new double[candidates.Count];
                var eligible = new bool[candidates.Count];
                for (int n = 0; n < candidates.Count; n++)
                {
                    scores[n] = candidates[n].Totals[side] / p.Window;
                    eligible[n] = Eligible(candidates[n], side);
                }
                return ChooseCandidate(scores, eligible, selected, anchor, p.Margin);
            }

            private bool Eligible(Candidate c, int side)
            {
                return c.Counts[side] >= p.MinSamples &&
                    (double)c.Wins[side] / c.Counts[side] >= p.MinSuccess;
            }

            private double Efficiency()
            {
                double first = 0, previous = 0, path = 0; bool initial = true;
                foreach (double close in closes)
                {
                    if (initial) { first = close; initial = false; }
                    else path += Math.Abs(close - previous);
                    previous = close;
                }
                return path > 0 ? Math.Abs(previous - first) / path : 0;
            }

            private void Reset()
            {
                foreach (Candidate c in candidates)
                {
                    c.Pending.Clear(); c.History.Clear(); Array.Clear(c.Counts, 0, 2);
                    Array.Clear(c.Wins, 0, 2); Array.Clear(c.Totals, 0, 2);
                    c.LastTouch = Int32.MinValue / 2;
                }
                midpoints.Clear(); closes.Clear(); observations = 0; factor = 1;
                selected = anchor; lastSwitch = -1000000;
            }
        }

        // +1: extreme is INSIDE the previously known channel and price closes back outside.
        // -2: price penetrated through the far boundary, even if it recovered by the close.
        //  0: no qualifying encounter. The midpoint trend and approach side are also prior data.
        internal static int Contact(int side, double upper, double lower, double previousClose,
            double open, double high, double low, double close)
        {
            if (side > 0 && previousClose >= upper && low <= upper && high >= lower)
            {
                if (low < lower) return -2;
                if (close > open && close > upper) return 1;
            }
            if (side < 0 && previousClose <= lower && high >= lower && low <= upper)
            {
                if (high > upper) return -2;
                if (close < open && close < lower) return 1;
            }
            return 0;
        }

        internal static void UpdateOutcome(Episode e, double high, double low, double reward, double risk)
        {
            if (e.Result != 0) return;
            bool adverse = e.Side > 0 ? low <= e.Entry - risk * e.Range : high >= e.Entry + risk * e.Range;
            bool favorable = e.Side > 0 ? high >= e.Entry + reward * e.Range : low <= e.Entry - reward * e.Range;
            // OHLC cannot determine intrabar order: count a double hit as adverse.
            if (adverse) e.Result = -1;
            else if (favorable) e.Result = 1;
        }

        internal static int ChooseCandidate(double[] scores, bool[] eligible, int selected, int anchor, double margin)
        {
            int incumbent = eligible[selected] ? selected : anchor;
            int best = scores[anchor] > scores[incumbent] ? anchor : incumbent;
            for (int n = 0; n < scores.Length; n++)
                if (eligible[n] && scores[n] > scores[best]) best = n;
            // Returning to the anchor is allowed whenever it clearly beats the incumbent.
            // Other speeds must beat both. Without the anchor exception a once-selected
            // speed could stay stuck while the fixed baseline was demonstrably better.
            double hurdle = best == anchor ? scores[incumbent] : Math.Max(scores[incumbent], scores[anchor]);
            return scores[best] > hurdle + margin ? best : incumbent;
        }

        private static double Period(int length, double multiplier) { return Math.Max(1, length * multiplier); }
        private static double Ema(double price, double previous, double period) { return previous + 2 / (period + 1) * (price - previous); }
        private static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        private static bool Positive(double value) { return Finite(value) && value > 0; }
        private static bool Nonnegative(double value) { return Finite(value) && value >= 0; }
        private static bool Fraction(double value) { return Finite(value) && value >= 0 && value <= 1; }
        // ENGINE_END
    }
}
