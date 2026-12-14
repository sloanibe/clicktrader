using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // RangeBarEma8PinBarLabeler (Combined 7-Tick 8 EMA Bounce + Refined Pin Bar Labeler)
    //
    // Combines two complementary trend-continuation setups on 7-tick MES range bars:
    //   1) E#  (Gold/Amber)  : V4 2-bar 8 EMA pullback bounces (A+, A, B; optional R1/R3)
    //   2) P#  (Blue/Purple) : Refined 8 EMA pin bars (Yellow 8 EMA, First-in-Run, PB1/PB2)
    //
    // Defaults reflect our 30-day robustness findings:
    //   - US Open sweet spot: 06:30 - 08:00 PT (configurable via StartTime / EndTime)
    //   - Yellow 8 EMA required (|EMA8 - EMA24| >= 3t and 3-bar 8 EMA slope > 20 deg)
    //   - First pin bar per EMA run only (skips tired repeat pins)
    //   - PB1 & PB2 pin bars only (skips negative-expectancy PB0 dojis by default)
    //   - Morning plan displays selected entries only. Optional comparison uses the
    //     preceding bar duration to test +14 on the opener in a separate replay.
    //   - UseMorningPlan=false restores the legacy runner/fixed review.
    //
    // Grading (either vocally in chat by referencing E# / P# IDs + Alt+R to sync, or on-chart):
    //   Alt+G + Left-Click -> GOOD (Green)
    //   Alt+B + Left-Click -> BAD  (Red)
    //   Alt+M + Left-Click -> MISSED (Cyan)
    //   Alt+U + Left-Click -> UNDO / remove MISSED
    //   Alt+R + Left-Click -> Reload CSV edited in chat
    //
    // Visual / research labeler only — submits NO orders.
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    [MouseEvents(true)]
    [UpdateOnEveryTick(true)]
    public class RangeBarEma8PinBarLabeler : IndicatorObject
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        private const int FastEmaLength = 8;
        private const int SlowEmaLength = 24;
        private const int HistoryCapacity = 160;
        private const int SnapToleranceBars = 2;
        private const int AnomalyCooldownBars = 120;

        // --- Display & Session Inputs ---
        [Input] public bool ShowDisplay { get; set; }
        [Input] public bool ShowHud { get; set; }
        [Input] public bool ShowDetails { get; set; }
        [Input] public bool ShowOverlaps { get; set; }
        [Input] public int StartTime { get; set; }
        [Input] public int EndTime { get; set; }
        [Input] public int ExpectedRangeTicks { get; set; }

        // --- Signal Selection Inputs ---
        [Input] public bool ShowEma8Bounces { get; set; }
        [Input] public bool IncludeEma8B { get; set; }
        [Input] public bool ShowEma8Research { get; set; }
        [Input] public bool ShowPinBars { get; set; }

        // --- Yellow 8 EMA & Pin Bar Refinement Inputs ---
        [Input] public bool RequireYellowEma8 { get; set; }
        [Input] public bool RequireYellowPriorBar { get; set; }
        [Input] public bool FirstPinOnly { get; set; }
        [Input] public int MaxPinRunBars { get; set; }
        [Input] public bool AllowPB0 { get; set; }
        [Input] public bool AllowPB1 { get; set; }
        [Input] public bool AllowPB2 { get; set; }
        [Input] public bool ShowPinNearMisses { get; set; }
        [Input] public double MinPinGapTicks { get; set; }

        // --- Unified Replay Simulation Inputs ---
        [Input] public bool UseRunnerExit { get; set; }
        [Input] public int TargetTicks { get; set; }
        [Input] public int StopTicks { get; set; }
        [Input] public string FeedbackDirectory { get; set; }

        // Display choices only. Neither replay changes the raw marker IDs or grades.
        [Input] public bool UseMorningPlan { get; set; }
        [Input] public bool ShowSkipped { get; set; }
        [Input] public bool ShowTiming { get; set; }

        private XAverage m_FastEMA;
        private XAverage m_SlowEMA;
        private IPlotObject m_SignalPlot;
        private CombinedDrawer m_Drawer;
        private bool m_Registered;

        private double m_TickSize;
        private string m_ContractName;
        private string m_CsvPath;
        private int m_LastClosedBar;
        private bool m_InitialSyncDone;
        private string m_LastActionText;

        private CombinedEngine m_Engine;
        private readonly Dictionary<int, CombinedBarSnap> m_BarsByIndex = new Dictionary<int, CombinedBarSnap>();
        private readonly Dictionary<int, CombinedMark> m_MarksByBar = new Dictionary<int, CombinedMark>();
        private readonly Dictionary<string, SavedFeedbackRow> m_SavedByKey = new Dictionary<string, SavedFeedbackRow>();
        private int m_NextEmaId;
        private int m_NextPinId;
        private int m_NextManualId;

        public RangeBarEma8PinBarLabeler(object ctx) : base(ctx)
        {
            ShowDisplay = true;
            ShowHud = true;
            ShowDetails = true;
            ShowOverlaps = false;
            UseMorningPlan = true;
            ShowSkipped = false;
            ShowTiming = false;

            // Default to the US Open sweet spot (Pacific chart time)
            StartTime = 630;
            EndTime = 800;
            ExpectedRangeTicks = 7;

            // Both complementary setup engines enabled by default
            ShowEma8Bounces = true;
            IncludeEma8B = true;
            ShowEma8Research = false;
            ShowPinBars = true;

            // Validated pin-bar refinements enabled by default
            RequireYellowEma8 = true;
            RequireYellowPriorBar = false;
            FirstPinOnly = true;
            MaxPinRunBars = 0; // 0 = no bar-count cap; set to 10 for early-run-only review
            AllowPB0 = false;
            AllowPB1 = true;
            AllowPB2 = true;
            ShowPinNearMisses = true;
            MinPinGapTicks = 10.0; // 3t white space at wick on 7-tick bar (try 9.0 for 2t air)

            // Legacy replay settings. Both morning replays also use StopTicks.
            UseRunnerExit = true;
            TargetTicks = 7;
            StopTicks = 14;

            FeedbackDirectory = @"C:\rangebar_diagnostics\ema8_pinbar_feedback";
        }

        protected override void Create()
        {
            m_FastEMA = new XAverage(this);
            m_SlowEMA = new XAverage(this);
            m_SignalPlot = AddPlot(new PlotAttributes(
                "8 EMA + Pin Bar Labeler", EPlotShapes.Point,
                Color.Goldenrod, Color.Empty, 1, 0, true));
            m_Drawer = new CombinedDrawer();
        }

        protected override void StartCalc()
        {
            if (!CombinedEngine.ValidTime(StartTime) ||
                !CombinedEngine.ValidTime(EndTime) || StartTime >= EndTime)
                throw new ArgumentException("StartTime and EndTime must be valid same-day HHmm values with StartTime < EndTime.");

            if (ExpectedRangeTicks <= 0)
                throw new ArgumentException("ExpectedRangeTicks must be positive (7 for 7-tick range bars).");

            if (!m_Registered)
            {
                ChartCustomDraw.Register(m_Drawer);
                m_Registered = true;
            }

            m_FastEMA.Length = FastEmaLength;
            m_FastEMA.Price = Bars.Close;
            m_SlowEMA.Length = SlowEmaLength;
            m_SlowEMA.Price = Bars.Close;

            m_TickSize = Bars.Info.PriceScale == 0
                ? 0.25
                : (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (m_TickSize <= 0 || Double.IsNaN(m_TickSize) || Double.IsInfinity(m_TickSize))
                m_TickSize = 0.25;

            m_ContractName = String.IsNullOrWhiteSpace(Bars.Info.Name) ? "UNKNOWN" : Bars.Info.Name.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
                m_ContractName = m_ContractName.Replace(c, '_');

            m_CsvPath = Path.GetFullPath(Path.Combine(
                FeedbackDirectory, "CombinedFeedback_" + m_ContractName + ".csv"));

            m_Engine = new CombinedEngine(BuildConfig(), m_TickSize);
            m_BarsByIndex.Clear();
            m_MarksByBar.Clear();
            m_SavedByKey.Clear();
            m_LastClosedBar = -1;
            m_InitialSyncDone = false;
            m_NextEmaId = 1;
            m_NextPinId = 1;
            m_NextManualId = 1;
            m_LastActionText = "Ready (reference E#/P# in chat + Alt+R, or Alt+G/B/M/U+Click)";

            LoadExistingCsv();
            PublishDrawings();
        }

        private CombinedConfig BuildConfig()
        {
            CombinedConfig cfg = new CombinedConfig();
            cfg.StartTime = StartTime;
            cfg.EndTime = EndTime;
            cfg.ExpectedRangeTicks = ExpectedRangeTicks;
            cfg.ShowEma8Bounces = ShowEma8Bounces;
            cfg.IncludeEma8B = IncludeEma8B;
            cfg.ShowEma8Research = ShowEma8Research;
            cfg.ShowPinBars = ShowPinBars;
            cfg.RequireYellowEma8 = RequireYellowEma8;
            cfg.RequireYellowPriorBar = RequireYellowPriorBar;
            cfg.FirstPinOnly = FirstPinOnly;
            cfg.MaxPinRunBars = MaxPinRunBars;
            cfg.AllowPB0 = AllowPB0;
            cfg.AllowPB1 = AllowPB1;
            cfg.AllowPB2 = AllowPB2;
            cfg.ShowPinNearMisses = ShowPinNearMisses;
            cfg.MinPinGapTicks = MinPinGapTicks;
            cfg.UseRunnerExit = UseRunnerExit;
            cfg.TargetTicks = Math.Max(1, TargetTicks);
            cfg.StopTicks = Math.Max(1, StopTicks);
            return cfg;
        }

        protected override void CalcBar()
        {
            double ema8 = m_FastEMA[0];
            double ema24 = m_SlowEMA[0];

            if (Bars.Status != EBarState.Close)
            {
                if (!m_InitialSyncDone && m_LastClosedBar >= 0 && Bars.LastBarOnChart)
                {
                    m_InitialSyncDone = true;
                    SaveCsv();
                    PublishDrawings();
                }
                return;
            }

            int barIndex = Bars.FullSymbolData.Current - 1;
            if (barIndex < 0 || barIndex <= m_LastClosedBar) return;
            m_LastClosedBar = barIndex;

            m_SignalPlot.Set(Double.NaN);

            CombinedBarSnap snap = new CombinedBarSnap();
            snap.BarIndex = barIndex;
            snap.Time = Bars.Time[0];
            snap.Open = Bars.Open[0];
            snap.High = Bars.High[0];
            snap.Low = Bars.Low[0];
            snap.Close = Bars.Close[0];
            snap.Ema8 = ema8;
            snap.Ema24 = ema24;
            snap.RangeTicks = (snap.High - snap.Low) / m_TickSize;
            snap.SepTicks = Math.Abs(ema8 - ema24) / m_TickSize;
            snap.Slope8 = Bars.CurrentBar >= 3 ? CombinedEngine.Angle(m_FastEMA[0], m_FastEMA[3], 3, m_TickSize) : 0.0;
            snap.Slope24 = Bars.CurrentBar >= 3 ? CombinedEngine.Angle(m_SlowEMA[0], m_SlowEMA[3], 3, m_TickSize) : 0.0;
            snap.YellowEma8 = CombinedEngine.IsYellowEma8(ema8, ema24, snap.Slope8, m_TickSize);

            if (CombinedEngine.InWindow(snap.Time, StartTime, EndTime))
                m_BarsByIndex[barIndex] = snap;

            bool resolved;
            CombinedMark mark = m_Engine.Push(snap, out resolved);

            string key = snap.Key;
            SavedFeedbackRow saved;
            bool hasSaved = m_SavedByKey.TryGetValue(key, out saved);

            if (mark != null)
            {
                if (hasSaved)
                {
                    mark.Id = saved.Id;
                    mark.Label = saved.Label;
                    mark.Notes = saved.Notes;
                    mark.UpdatedAt = saved.UpdatedAt;
                }
                else
                {
                    mark.Id = AllocateId(mark.SetupType);
                }
                m_MarksByBar[barIndex] = mark;
                if (IsMarkVisible(mark))
                    m_SignalPlot.Set(mark.Direction > 0 ? snap.Low : snap.High);
            }
            else if (hasSaved && saved.Source == "Manual")
            {
                CombinedMark manual = new CombinedMark();
                manual.Id = !String.IsNullOrEmpty(saved.Id) ? saved.Id : AllocateId("MANUAL");
                manual.SetupType = "MANUAL";
                manual.SubType = "Manual";
                manual.Source = "Manual";
                manual.Label = saved.Label;
                manual.Notes = saved.Notes;
                manual.UpdatedAt = saved.UpdatedAt;
                manual.Bar = snap;
                manual.Direction = saved.Direction != 0 ? saved.Direction : CombinedEngine.BarColor(snap);
                manual.ReplayStatus = "ReviewOnly";
                m_MarksByBar[barIndex] = manual;
            }

            if (Bars.LastBarOnChart)
            {
                if (!m_InitialSyncDone || mark != null || resolved)
                {
                    m_InitialSyncDone = true;
                    SaveCsv();
                    PublishDrawings();
                }
            }
        }

        private string AllocateId(string setupType)
        {
            if (setupType == "EMA8") return "E" + (m_NextEmaId++).ToString(CultureInfo.InvariantCulture);
            if (setupType == "PIN") return "P" + (m_NextPinId++).ToString(CultureInfo.InvariantCulture);
            return "M" + (m_NextManualId++).ToString(CultureInfo.InvariantCulture);
        }

        private bool IsMarkVisible(CombinedMark m)
        {
            if (!ShowDisplay || m == null) return false;
            if (m.Source == "Manual") return true;
            if (UseMorningPlan) return m.Plan.Taken || ShowSkipped ||
                (ShowOverlaps && m.Plan.Reason == "Overlap");
            if (!ShowOverlaps && m.ReplayStatus == "Overlap") return false;
            return true;
        }

        private static bool IsKeyHeld(Keys argsKeys, Keys key)
        {
            return (argsKeys & Keys.KeyCode) == key || (GetAsyncKeyState((int)key) & 0x8000) != 0;
        }

        protected override void OnMouseEvent(MouseClickArgs arg)
        {
            if (arg.buttons != MouseButtons.Left || m_Engine == null) return;
            bool altHeld = (arg.keys & Keys.Alt) != 0 || IsKeyHeld(arg.keys, Keys.Menu);
            if (!altHeld) return;

            if (IsKeyHeld(arg.keys, Keys.R))
            {
                ReloadGradesFromCsv();
                m_LastActionText = "Reloaded CSV grades";
                PublishDrawings();
                return;
            }

            if (arg.data_number != ExecInfo.BaseDataNumber) return;

            bool good = IsKeyHeld(arg.keys, Keys.G);
            bool bad = IsKeyHeld(arg.keys, Keys.B);
            bool missed = IsKeyHeld(arg.keys, Keys.M);
            bool undo = IsKeyHeld(arg.keys, Keys.U);
            if ((good ? 1 : 0) + (bad ? 1 : 0) + (missed ? 1 : 0) + (undo ? 1 : 0) != 1) return;

            int clickBar = arg.bar_number;
            CombinedMark target = FindNearestMark(clickBar, SnapToleranceBars);

            if (missed)
            {
                CombinedBarSnap snap;
                if (!m_BarsByIndex.TryGetValue(clickBar, out snap)) return;
                CombinedMark existing;
                if (m_MarksByBar.TryGetValue(clickBar, out existing))
                {
                    if (UseMorningPlan && !IsMarkVisible(existing))
                    {
                        m_LastActionText = existing.Id + " skipped (" + existing.Plan.Reason + ") - enable ShowSkipped";
                        PublishDrawings();
                    }
                    return;
                }
                CombinedMark manual = new CombinedMark();
                manual.Id = AllocateId("MANUAL");
                manual.SetupType = "MANUAL";
                manual.SubType = "Manual";
                manual.Source = "Manual";
                manual.Label = "MISSED";
                manual.Notes = "Marked on chart";
                manual.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                manual.Bar = snap;
                manual.Direction = CombinedEngine.BarColor(snap);
                if (manual.Direction == 0) manual.Direction = snap.Ema8 >= snap.Ema24 ? 1 : -1;
                manual.ReplayStatus = "ReviewOnly";
                m_MarksByBar[clickBar] = manual;
                m_LastActionText = manual.Id + " marked MISSED";
                SaveCsv();
                PublishDrawings();
                return;
            }

            if (target == null) return;

            if (undo)
            {
                if (target.Source == "Manual")
                {
                    m_MarksByBar.Remove(target.Bar.BarIndex);
                    m_LastActionText = target.Id + " removed";
                }
                else
                {
                    target.Label = "UNGRADED";
                    target.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                    m_LastActionText = target.Id + " reset to UNGRADED";
                }
            }
            else
            {
                target.Label = good ? "GOOD" : "BAD";
                target.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                m_LastActionText = target.Id + " marked " + target.Label;
            }

            SaveCsv();
            PublishDrawings();
        }

        private CombinedMark FindNearestMark(int barIndex, int tolerance)
        {
            CombinedMark best = null;
            int bestDist = Int32.MaxValue;
            for (int d = -tolerance; d <= tolerance; d++)
            {
                CombinedMark m;
                if (m_MarksByBar.TryGetValue(barIndex + d, out m) && IsMarkVisible(m))
                {
                    int dist = Math.Abs(d);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = m;
                    }
                }
            }
            return best;
        }

        private void PublishDrawings()
        {
            if (m_Drawer == null) return;
            if (!ShowDisplay)
            {
                m_Drawer.Publish(new CombinedDrawer.DrawItem[0], "");
                ChartCustomDraw.ReDraw();
                return;
            }

            List<CombinedDrawer.DrawItem> items = new List<CombinedDrawer.DrawItem>();
            int emaShown = 0, pinShown = 0, goodCnt = 0, badCnt = 0, missCnt = 0;
            int wins = 0, losses = 0;
            double grossTicks = 0.0;

            foreach (CombinedMark m in m_MarksByBar.Values)
            {
                if (!IsMarkVisible(m)) continue;

                if (m.SetupType == "EMA8") emaShown++;
                else if (m.SetupType == "PIN") pinShown++;

                if (m.Label == "GOOD") goodCnt++;
                else if (m.Label == "BAD") badCnt++;
                else if (m.Label == "MISSED") missCnt++;

                if (m.ReplayStatus != "Overlap" && m.ReplayStatus != "ReviewOnly" && m.ReplayStatus != "Open" && m.ExitTicks.HasValue)
                {
                    grossTicks += m.ExitTicks.Value;
                    if (m.ExitTicks.Value > 0) wins++;
                    else if (m.ExitTicks.Value < 0) losses++;
                }

                string text = m.Id;
                if (ShowDetails && m.Source != "Manual")
                {
                    text += " " + m.SubType;
                    if (m.SetupType == "PIN" && m.PinReach < 0) text += "~";
                    if (m.SetupType == "PIN" && !FirstPinOnly && m.PinInRun > 1) text += " #" + m.PinInRun;
                }
                bool skipped = UseMorningPlan && m.Plan != null && !m.Plan.Taken;
                if (UseMorningPlan && m.Plan != null)
                {
                    if (skipped) text += " " + m.Plan.Reason;
                    else text += (m.Plan.Number == 1 ? " Open" : " R" + m.Plan.Number) + " +" + m.Plan.Target;
                }
                else if (m.ReplayStatus == "Overlap") text += "*";
                if (ShowTiming && m.TimingUsable)
                {
                    text += String.Format(CultureInfo.InvariantCulture, " {0:0.###}s", m.TriggerSec);
                    if (UseMorningPlan && m.Comparison.Number == 1 && m.Comparison.Target == 14) text += " test14";
                }

                Color bg;
                Color fg = Color.White;
                if (m.Label == "GOOD") bg = Color.SeaGreen;
                else if (m.Label == "BAD") bg = Color.Firebrick;
                else if (m.Label == "MISSED") bg = Color.DarkCyan;
                else if (skipped) bg = Color.SlateGray;
                else if (m.SetupType == "EMA8")
                {
                    bg = m.SubType == "A+" || m.SubType == "A"
                        ? Color.FromArgb(212, 140, 0)
                        : Color.FromArgb(184, 134, 11);
                    fg = Color.Black;
                }
                else
                {
                    bg = m.Direction > 0
                        ? Color.FromArgb(30, 82, 160)
                        : Color.FromArgb(120, 66, 148);
                }

                CombinedDrawer.DrawItem item = new CombinedDrawer.DrawItem();
                item.BarIndex = m.Bar.BarIndex;
                item.Time = m.Bar.Time;
                item.Price = m.Direction > 0 ? m.Bar.Low : m.Bar.High;
                item.Direction = m.Direction;
                item.Text = text;
                item.Bg = bg;
                item.Fg = fg;
                items.Add(item);
            }

            items.Sort(delegate(CombinedDrawer.DrawItem a, CombinedDrawer.DrawItem b)
            {
                return a.BarIndex.CompareTo(b.BarIndex);
            });

            string hud = "";
            if (ShowHud && UseMorningPlan && m_Engine != null)
            {
                MorningReplay plan = m_Engine.Plan;
                hud = String.Format(CultureInfo.InvariantCulture,
                    "8EMA+Pin  |  Morning SIM  {0:0000}-{1:0000}  |  +12 / day +7  |  {2} entries  {3}/{4} goals  {5:+0;-0;0}t",
                    StartTime, EndTime, plan.Entries, plan.Goals, plan.Days, plan.Total);
                if (plan.IsOpen) hud += "  OPEN";
                if (plan.Unresolved > 0) hud += "  Unresolved " + plan.Unresolved;
                if (ShowTiming) hud += "  |  Test +14 " + m_Engine.Comparison.Total + "t";
                if (!m_LastActionText.StartsWith("Ready")) hud += "  |  " + m_LastActionText;
            }
            else if (ShowHud)
            {
                string mode = UseRunnerExit ? "Runner(OppBar/-" + StopTicks + "t)" : "+" + TargetTicks + "/-" + StopTicks + "t";
                int resolved = wins + losses;
                double wr = resolved > 0 ? 100.0 * wins / resolved : 0.0;
                hud = String.Format(CultureInfo.InvariantCulture,
                    "8EMA+Pin [{0:0000}-{1:0000}]  E:{2}  P:{3}  Sim({4}): {5}/{6} ({7:F1}%) {8:+0;-0;0}t  |  G:{9} B:{10} M:{11}  |  {12}",
                    StartTime, EndTime, emaShown, pinShown, mode, wins, resolved, wr, grossTicks,
                    goodCnt, badCnt, missCnt, m_LastActionText);
            }

            m_Drawer.Publish(items.ToArray(), hud);
            ChartCustomDraw.ReDraw();
        }

        private const string CsvHeader =
            "Id,SetupType,SubType,Contract,BarIndex,Time,Direction,Label,Source," +
            "Open,High,Low,Close,EMA8,EMA24,Slope8,Slope24,SepTicks,YellowEma8," +
            "PinBody,PinTail,PinReach,PinGap,PinBarsAligned,PinInRun," +
            "OppBars,Box30Ticks,Box50Ticks,Box100Ticks,Run24Bars," +
            "ReplayMode,ReplayStatus,BlockedById,ExitTicks,UpdatedAt,Notes";

        private void LoadExistingCsv()
        {
            if (!File.Exists(m_CsvPath)) return;
            try
            {
                using (StreamReader reader = new StreamReader(m_CsvPath))
                {
                    string header = reader.ReadLine();
                    if (header != CsvHeader) return;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (String.IsNullOrWhiteSpace(line)) continue;
                        string[] cols = SplitCsvLine(line);
                        if (cols.Length < 36) continue;
                        SavedFeedbackRow row = new SavedFeedbackRow();
                        row.Id = cols[0];
                        row.SetupType = cols[1];
                        row.Direction = cols[6] == "Long" ? 1 : (cols[6] == "Short" ? -1 : 0);
                        row.Label = cols[7];
                        row.Source = cols[8];
                        row.UpdatedAt = cols[34];
                        row.Notes = cols[35];

                        DateTime t;
                        double o, h, l, c;
                        if (!DateTime.TryParseExact(cols[5], "yyyy-MM-dd HH:mm:ss.fff",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                        if (!Double.TryParse(cols[9], NumberStyles.Float, CultureInfo.InvariantCulture, out o) ||
                            !Double.TryParse(cols[10], NumberStyles.Float, CultureInfo.InvariantCulture, out h) ||
                            !Double.TryParse(cols[11], NumberStyles.Float, CultureInfo.InvariantCulture, out l) ||
                            !Double.TryParse(cols[12], NumberStyles.Float, CultureInfo.InvariantCulture, out c)) continue;

                        string key = CombinedBarSnap.MakeKey(t, o, h, l, c);
                        m_SavedByKey[key] = row;

                        UpdateNextIdCounter(row.Id);
                    }
                }
            }
            catch (Exception ex)
            {
                Output.WriteLine("RangeBarEma8PinBarLabeler CSV load warning: " + ex.Message);
            }
        }

        private void ReloadGradesFromCsv()
        {
            m_SavedByKey.Clear();
            LoadExistingCsv();
            foreach (CombinedMark m in m_MarksByBar.Values)
            {
                SavedFeedbackRow saved;
                if (m_SavedByKey.TryGetValue(m.Bar.Key, out saved))
                {
                    if (!String.IsNullOrEmpty(saved.Id)) m.Id = saved.Id;
                    m.Label = saved.Label;
                    m.Notes = saved.Notes;
                    m.UpdatedAt = saved.UpdatedAt;
                }
            }
        }

        private void UpdateNextIdCounter(string id)
        {
            if (String.IsNullOrEmpty(id) || id.Length < 2) return;
            int num;
            if (!Int32.TryParse(id.Substring(1), out num) || num <= 0) return;
            if (id[0] == 'E') m_NextEmaId = Math.Max(m_NextEmaId, num + 1);
            else if (id[0] == 'P') m_NextPinId = Math.Max(m_NextPinId, num + 1);
            else if (id[0] == 'M') m_NextManualId = Math.Max(m_NextManualId, num + 1);
        }

        private void SaveCsv()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(m_CsvPath));
                List<CombinedMark> list = new List<CombinedMark>(m_MarksByBar.Values);
                list.Sort(delegate(CombinedMark a, CombinedMark b)
                {
                    return a.Bar.BarIndex.CompareTo(b.Bar.BarIndex);
                });

                string tmp = m_CsvPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (StreamWriter writer = new StreamWriter(tmp, false, Encoding.UTF8))
                    {
                        writer.WriteLine(CsvHeader);
                        string replayMode = UseRunnerExit ? "Runner" : "Fixed";
                        foreach (CombinedMark m in list)
                        {
                            CombinedBarSnap b = m.Bar;
                            writer.WriteLine(String.Format(CultureInfo.InvariantCulture,
                                "{0},{1},{2},{3},{4},{5:yyyy-MM-dd HH:mm:ss.fff},{6},{7},{8}," +
                                "{9:F4},{10:F4},{11:F4},{12:F4},{13:F4},{14:F4},{15:F2},{16:F2},{17:F2},{18}," +
                                "{19},{20},{21},{22:F2},{23},{24}," +
                                "{25},{26:F2},{27:F2},{28:F2},{29}," +
                                "{30},{31},{32},{33},{34},{35}",
                                m.Id, m.SetupType, m.SubType, m_ContractName, b.BarIndex, b.Time,
                                m.Direction > 0 ? "Long" : "Short", m.Label, m.Source,
                                b.Open, b.High, b.Low, b.Close, b.Ema8, b.Ema24,
                                m.Direction * b.Slope8, m.Direction * b.Slope24, b.SepTicks, b.YellowEma8 ? 1 : 0,
                                m.PinBody, m.PinTail, m.PinReach, m.PinGap, m.PinBarsAligned, m.PinInRun,
                                m.OppBars, m.Box30Ticks, m.Box50Ticks, m.Box100Ticks, m.Run24Bars,
                                replayMode, m.ReplayStatus, m.BlockedById ?? "",
                                m.ExitTicks.HasValue ? m.ExitTicks.Value.ToString("F2", CultureInfo.InvariantCulture) : "",
                                m.UpdatedAt ?? "", EscapeCsv(m.Notes ?? "")));
                        }
                    }
                    if (File.Exists(m_CsvPath)) File.Replace(tmp, m_CsvPath, null);
                    else File.Move(tmp, m_CsvPath);

                    // A separate audit preserves the legacy feedback schema and existing manual work.
                    string path = Path.Combine(Path.GetDirectoryName(m_CsvPath), "MorningPlan_" + m_ContractName + ".csv");
                    using (StreamWriter audit = new StreamWriter(tmp, false, Encoding.UTF8))
                    {
                        audit.WriteLine(MorningLog.Header);
                        foreach (CombinedMark mark in list)
                            if (mark.Plan != null) audit.WriteLine(MorningLog.Row(mark));
                    }
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                finally
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
            }
            catch (Exception ex)
            {
                Output.WriteLine("RangeBarEma8PinBarLabeler CSV save warning: " + ex.Message);
            }
        }

        private static string EscapeCsv(string s)
        {
            if (String.IsNullOrEmpty(s)) return "";
            if (s.IndexOfAny(new char[] { ',', '"', '\r', '\n' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static string[] SplitCsvLine(string line)
        {
            List<string> cols = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else cur.Append(ch);
                }
                else
                {
                    if (ch == ',') { cols.Add(cur.ToString()); cur.Length = 0; }
                    else if (ch == '"') inQuotes = true;
                    else cur.Append(ch);
                }
            }
            cols.Add(cur.ToString());
            return cols.ToArray();
        }

        protected override void Destroy()
        {
            if (m_Registered && m_Drawer != null)
            {
                ChartCustomDraw.Unregister(m_Drawer);
                m_Registered = false;
            }
        }

        private sealed class SavedFeedbackRow
        {
            public string Id, SetupType, Label, Source, UpdatedAt, Notes;
            public int Direction;
        }

        // Fast viewport-clipped custom drawer with anti-overlap lane stacking
        private sealed class CombinedDrawer : IChartCustomDrawer
        {
            public struct DrawItem
            {
                public int BarIndex;
                public int Direction;
                public DateTime Time;
                public double Price;
                public string Text;
                public Color Bg;
                public Color Fg;
            }

            private DrawItem[] m_Items = new DrawItem[0];
            private string m_Hud = "";
            private readonly object m_Gate = new object();

            public void Publish(DrawItem[] items, string hud)
            {
                lock (m_Gate)
                {
                    m_Items = items ?? new DrawItem[0];
                    m_Hud = hud ?? "";
                }
            }

            public void Draw(DrawContext context, EDrawPhases phase)
            {
                if (phase != EDrawPhases.Final || context.graphics == null) return;
                DrawItem[] list;
                string hud;
                lock (m_Gate)
                {
                    list = m_Items;
                    hud = m_Hud;
                }

                var env = context.Environment;
                RectangleF rect = context.DrawRect;
                Graphics g = context.graphics;
                GraphicsState state = g.Save();
                try
                {
                    g.SetClip(rect, CombineMode.Intersect);
                    using (Font font = new Font("Arial", 9.5f, FontStyle.Bold))
                    {
                        List<RectangleF> placed = new List<RectangleF>();
                        foreach (DrawItem item in list)
                        {
                            if ((uint)item.BarIndex >= env.Bars.Count) break;
                            float x = env.BarIndex2PointX((uint)item.BarIndex);
                            if (Single.IsNaN(x) || Single.IsInfinity(x) || x < rect.Left - 80f) continue;
                            if (x > rect.Right + 80f) break;

                            float y = env.ChartPoint2Point(new ChartPoint(item.Time, item.Price)).Y;
                            if (Single.IsNaN(y) || Single.IsInfinity(y) || y < rect.Top || y > rect.Bottom) continue;

                            SizeF sz = g.MeasureString(item.Text, font);
                            float boxW = sz.Width + 6f;
                            float boxH = sz.Height + 4f;
                            float boxY = item.Direction > 0 ? y + 12f : y - boxH - 12f;
                            RectangleF box = new RectangleF(x - boxW / 2f, boxY, boxW, boxH);

                            for (int lane = 0; lane < 5; lane++)
                            {
                                if (!placed.Exists(delegate(RectangleF b) { return b.IntersectsWith(box); })) break;
                                box.Y += (boxH + 2f) * item.Direction;
                            }
                            placed.Add(box);

                            using (SolidBrush bgBrush = new SolidBrush(item.Bg))
                            using (SolidBrush fgBrush = new SolidBrush(item.Fg))
                            using (Pen stemPen = new Pen(bgBrush, 1.5f))
                            {
                                g.DrawLine(stemPen, x, y + 8f * item.Direction, x,
                                    item.Direction > 0 ? box.Top : box.Bottom);
                                g.FillPolygon(bgBrush, new PointF[]
                                {
                                    new PointF(x, y + 2f * item.Direction),
                                    new PointF(x - 5f, y + 10f * item.Direction),
                                    new PointF(x + 5f, y + 10f * item.Direction)
                                });
                                g.FillRectangle(bgBrush, box);
                                g.DrawRectangle(Pens.Black, box.X, box.Y, box.Width, box.Height);
                                g.DrawString(item.Text, font, fgBrush, box.X + 3f, box.Y + 2f);
                            }
                        }

                        if (hud.Length > 0)
                        {
                            SizeF hsz = g.MeasureString(hud, font);
                            RectangleF hbox = new RectangleF(rect.Left + 6f, rect.Bottom - hsz.Height - 12f, hsz.Width + 12f, hsz.Height + 6f);
                            using (SolidBrush hbg = new SolidBrush(Color.FromArgb(215, 22, 30, 46)))
                            {
                                g.FillRectangle(hbg, hbox);
                                g.DrawRectangle(Pens.SteelBlue, hbox.X, hbox.Y, hbox.Width, hbox.Height);
                                g.DrawString(hud, font, Brushes.White, hbox.X + 6f, hbox.Y + 3f);
                            }
                        }
                    }
                }
                finally
                {
                    g.Restore(state);
                }
            }
        }
    }

    internal sealed class CombinedConfig
    {
        public int StartTime = 630;
        public int EndTime = 800;
        public int ExpectedRangeTicks = 7;

        public bool ShowEma8Bounces = true;
        public bool IncludeEma8B = true;
        public bool ShowEma8Research = false;
        public bool ShowPinBars = true;

        public bool RequireYellowEma8 = true;
        public bool RequireYellowPriorBar = false;
        public bool FirstPinOnly = true;
        public int MaxPinRunBars = 0;
        public bool AllowPB0 = false;
        public bool AllowPB1 = true;
        public bool AllowPB2 = true;
        public bool ShowPinNearMisses = true;
        public double MinPinGapTicks = 10.0;

        public bool UseRunnerExit = true;
        public int TargetTicks = 7;
        public int StopTicks = 14;
    }

    internal sealed class CombinedBarSnap
    {
        public int BarIndex;
        public DateTime Time;
        public double Open, High, Low, Close;
        public double Ema8, Ema24;
        public double RangeTicks, SepTicks;
        public double Slope8, Slope24;
        public bool YellowEma8;

        public string Key { get { return MakeKey(Time, Open, High, Low, Close); } }

        public static string MakeKey(DateTime t, double o, double h, double l, double c)
        {
            return String.Format(CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd HH:mm:ss.fff}|{1:F4}|{2:F4}|{3:F4}|{4:F4}", t, o, h, l, c);
        }
    }

    internal sealed class CombinedMark
    {
        public string Id;
        public string SetupType;   // "EMA8", "PIN", "MANUAL"
        public string SubType;     // "A+", "A", "B", "R1", "R3", "PB1", "PB2", "PB0"
        public string Source = "Auto";
        public string Label = "UNGRADED";
        public string Notes = "";
        public string UpdatedAt = "";

        public CombinedBarSnap Bar;
        public int Direction;      // +1 Long, -1 Short

        // Pin bar features
        public int PinBody, PinTail, PinReach, PinBarsAligned, PinInRun;
        public double PinGap;

        // 8 EMA bounce features
        public int OppBars, Run24Bars;
        public double Box30Ticks, Box50Ticks, Box100Ticks;

        // Unified sequential replay state
        public string ReplayStatus = "ReviewOnly"; // "Open", "Target", "Opposite", "Stop", "Overlap", "Unresolved"
        public MorningDecision Plan, Comparison;
        public bool TimingUsable;
        public double? PriorSec, PrevSec, TriggerSec, PullbackSec, ImpulseSec, PaceSec;
        public string BlockedById;
        public double? ExitTicks;
    }

    // Per-candidate decisions stay separate from the original runner/fixed replay.
    internal sealed class MorningDecision
    {
        public string Reason;
        public int Number, Target;
        public int? Pnl, Balance;
        public DateTime? ExitTime;
        public string Status = "";
        public bool Taken { get { return Number > 0; } }
    }

    internal sealed class MorningReplay
    {
        private const int Goal = 7, ExitCost = 2, Budget = 32, MaxTrades = 3;
        private readonly CombinedConfig cfg;
        private readonly double tick;
        private readonly bool compare;
        private MorningDecision active;
        private int direction, trades, balance;
        private double entry;
        private DateTime lastTime;
        private bool halted;
        public int Days, Goals, Entries, Total, Unresolved;
        public bool IsOpen { get { return active != null; } }

        public MorningReplay(CombinedConfig config, double tickSize, bool comparison)
        {
            cfg = config;
            tick = tickSize;
            compare = comparison;
        }

        // Called on every completed bar, including those after the entry window.
        // A bar can close one trade and then qualify as the next entry.
        public bool Advance(CombinedBarSnap b, bool valid, bool missing)
        {
            bool reset = lastTime.Date != b.Time.Date;
            bool bad = reset || missing || !valid || b.Time < lastTime ||
                (b.Time - lastTime).TotalMinutes > 15 || b.Time.Hour >= 13;
            lastTime = b.Time;
            bool changed = false;
            if (active != null && bad)
            {
                active.Status = "Unresolved";
                active = null;
                Unresolved++;
                halted = true;
                changed = true;
            }
            if (reset)
            {
                trades = balance = 0;
                halted = false;
            }
            if (active == null) return changed;
            int high = Move(direction > 0 ? b.High : b.Low);
            int low = Move(direction > 0 ? b.Low : b.High);
            int close = Move(b.Close);
            if (low <= -cfg.StopTicks)
                return Finish(b, "Stop", Math.Min(-cfg.StopTicks, Move(b.Open)) - ExitCost);
            if (high >= active.Target + ExitCost)
                return Finish(b, "Target", active.Target);
            // Strict opposite body. A neutral doji cannot trigger this exit.
            if ((b.Close - b.Open) * direction < 0 && close >= ExitCost)
                return Finish(b, "Opposite", close - ExitCost);
            return false;
        }

        private int Move(double price)
        {
            return (int)Math.Round(direction * (price - entry) / tick);
        }

        private bool Finish(CombinedBarSnap bar, string status, int pnl)
        {
            balance += pnl;
            Total += pnl;
            if (balance >= Goal) Goals++;
            active.Status = status;
            active.ExitTime = bar.Time;
            active.Pnl = pnl;
            active.Balance = balance;
            active = null;
            return true;
        }

        private string SkipReason(CombinedMark m)
        {
            if (active != null) return "Overlap";
            if (halted) return "Unresolved";
            if (balance >= Goal) return "Goal";
            if (trades >= MaxTrades) return "TradeLimit";
            if (balance - cfg.StopTicks - ExitCost < -Budget) return "RiskLimit";
            if (m.Bar.Time.Hour >= 13) return "SessionEnd";
            if (m.SetupType == "EMA8")
            {
                if (m.SubType != "A+" && m.SubType != "A" && m.SubType != "B") return "Research";
            }
            else if (m.SetupType != "PIN" || (m.SubType != "PB1" && m.SubType != "PB2"))
                return "Research";
            if (trades == 0)
            {
                if (m.SetupType != "EMA8") return "WaitEMA";
                if (Math.Min(m.Box30Ticks, Math.Min(m.Box50Ticks, m.Box100Ticks)) < 10) return "Breakout";
            }
            else if (m.Direction * (m.Bar.Ema8 - m.Bar.Ema24) / tick < 10) return "Separation";
            return null;
        }

        public MorningDecision Consider(CombinedMark m)
        {
            string skip = SkipReason(m);
            if (skip != null) return new MorningDecision { Reason = skip };
            bool first = trades == 0;
            bool extend = compare && first && m.TimingUsable && m.TriggerSec >= m.PrevSec;
            if (first) Days++;
            Entries++;
            direction = m.Direction;
            entry = m.Bar.Close;
            active = new MorningDecision {
                Reason = first ? "Open" : "Recovery", Number = ++trades,
                Target = first ? (extend ? 14 : 12) : Goal - balance, Status = "Open"
            };
            return active;
        }
    }

    internal static class MorningLog
    {
        private const string Fields = "Decision,Number,Target,Status,ExitTime,NetTicks,DayNet";
        public const string Header = "Id,Time,Type,Grade,Direction,TimingUsable,Prior2Sec,Prior1Sec,TrigSec,PbSec,ImpSec,Pace6Sec," +
            Fields + ",TestDecision,TestNumber,TestTarget,TestStatus,TestExitTime,TestNetTicks,TestDayNet";

        private static string Result(MorningDecision d)
        {
            if (!d.Taken) return d.Reason + ",,,,,,";
            return String.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:HH:mm:ss.fff},{5},{6}",
                d.Reason, d.Number, d.Target, d.Status, d.ExitTime, d.Pnl, d.Balance);
        }

        public static string Row(CombinedMark m)
        {
            return String.Format(CultureInfo.InvariantCulture,
                "{0},{1:yyyy-MM-dd HH:mm:ss.fff},{2},{3},{4},{5},{6:F3},{7:F3},{8:F3},{9:F3},{10:F3},{11:F3},{12},{13}",
                m.Id, m.Bar.Time, m.SetupType, m.SubType, m.Direction > 0 ? "Long" : "Short",
                m.TimingUsable, m.PriorSec, m.PrevSec, m.TriggerSec, m.PullbackSec, m.ImpulseSec, m.PaceSec,
                Result(m.Plan), Result(m.Comparison));
        }
    }

    // Pure engine shared by the MultiCharts indicator and standalone Python/C# tests.
    internal sealed class CombinedEngine
    {
        private const int RequiredHistory = 120;
        private const int MaxRollingBars = 160;
        private const int AnomalyCooldown = 120;

        private readonly CombinedConfig m_Cfg;
        private readonly double m_Tick;
        private readonly List<CombinedBarSnap> m_Hist = new List<CombinedBarSnap>(MaxRollingBars + 1);

        // Pin-bar run tracking (continuous EMA8/EMA24 alignment within one session)
        private int m_LastBarIndex = -1;
        private DateTime m_LastDate = DateTime.MinValue;
        private int m_Cooldown;
        private int m_EmaSide;
        private int m_BarsAligned;
        private int m_PinsInRun;

        // Unified sequential trade simulator (shared across EMA8 bounces & Pin Bars)
        private CombinedMark m_Active;
        public readonly MorningReplay Plan, Comparison;

        public CombinedEngine(CombinedConfig cfg, double tickSize)
        {
            if (tickSize <= 0 || Double.IsInfinity(tickSize))
                throw new ArgumentException("Invalid tick size.");
            m_Cfg = cfg;
            m_Tick = tickSize;
            Plan = new MorningReplay(cfg, tickSize, false);
            Comparison = new MorningReplay(cfg, tickSize, true);
        }

        public static bool ValidTime(int hhmm)
        {
            return hhmm >= 0 && hhmm <= 2359 && hhmm % 100 < 60;
        }

        public static bool InWindow(DateTime time, int start, int end)
        {
            int mins = time.Hour * 60 + time.Minute;
            return mins >= (start / 100) * 60 + start % 100 &&
                   mins < (end / 100) * 60 + end % 100;
        }

        public static double Angle(double current, double older, int barsBack, double tickSize)
        {
            return Math.Atan2(current - older, barsBack * tickSize) * (180.0 / Math.PI);
        }

        // Exact RangeBarTradingEMAs.cs Yellow rule: |EMA8 - EMA24| >= 3t AND 3-bar 8 EMA slope > 20 deg
        public static bool IsYellowEma8(double ema8, double ema24, double slope8Deg, double tickSize)
        {
            double minSep = 3.0 * tickSize;
            bool bull = (ema8 - ema24) >= minSep && slope8Deg > 20.0;
            bool bear = (ema24 - ema8) >= minSep && slope8Deg < -20.0;
            return bull || bear;
        }

        public static int BarColor(CombinedBarSnap b)
        {
            if (b.Close > b.Open) return 1;
            if (b.Close < b.Open) return -1;
            if (b.High > b.Low)
                return (b.Close - b.Low) > (b.High - b.Close) ? 1 : -1;
            return 0;
        }

        private bool IsValidRangeBar(CombinedBarSnap b)
        {
            bool rangeOk = Math.Abs((b.High - b.Low) / m_Tick - m_Cfg.ExpectedRangeTicks) < 0.001;
            bool closeAtExtreme = Math.Abs(b.Close - b.High) < 1e-6 || Math.Abs(b.Close - b.Low) < 1e-6;
            return rangeOk && closeAtExtreme && b.Open >= b.Low - 1e-6 && b.Open <= b.High + 1e-6;
        }

        public CombinedMark Push(CombinedBarSnap b, out bool resolved)
        {
            resolved = false;
            bool newDay = m_LastDate != DateTime.MinValue && b.Time.Date != m_LastDate;
            bool gapIndex = m_LastBarIndex >= 0 && b.BarIndex != m_LastBarIndex + 1;

            if (newDay || gapIndex)
            {
                if (m_Active != null)
                {
                    m_Active.ReplayStatus = "Unresolved";
                    m_Active = null;
                    resolved = true;
                }
                m_EmaSide = 0;
                m_BarsAligned = 0;
                m_PinsInRun = 0;
            }

            // Advance active simulated position on every closed bar before checking new signals
            if (m_Active != null)
            {
                if (AdvanceActive(b))
                    resolved = true;
            }

            m_LastBarIndex = b.BarIndex;
            m_LastDate = b.Time.Date;

            m_Hist.Add(b);
            if (m_Hist.Count > MaxRollingBars) m_Hist.RemoveAt(0);
            int idx = m_Hist.Count - 1;

            bool inSession = InWindow(b.Time, m_Cfg.StartTime, m_Cfg.EndTime);
            bool validBar = IsValidRangeBar(b);

            resolved |= Plan.Advance(b, validBar, gapIndex);
            resolved |= Comparison.Advance(b, validBar, gapIndex);

            bool warming = m_Cooldown > 0;
            if (warming) m_Cooldown--;

            if (!validBar)
            {
                if (inSession) m_Cooldown = AnomalyCooldown;
                m_EmaSide = 0;
                m_BarsAligned = 0;
                m_PinsInRun = 0;
                return null;
            }

            // Update EMA alignment run counter (resets on EMA cross or outside session)
            if (inSession)
            {
                int side = b.Ema8 > b.Ema24 ? 1 : (b.Ema8 < b.Ema24 ? -1 : 0);
                if (side != m_EmaSide)
                {
                    m_EmaSide = side;
                    m_BarsAligned = 0;
                    m_PinsInRun = 0;
                }
                if (side != 0) m_BarsAligned++;
            }
            else
            {
                m_EmaSide = 0;
                m_BarsAligned = 0;
                m_PinsInRun = 0;
                return null;
            }

            if (warming) return null;

            // Check 8 EMA bounce first (exact V4 rules), then refined 7-tick Pin Bar
            CombinedMark mark = null;
            if (m_Cfg.ShowEma8Bounces)
                mark = EvaluateEma8Bounce(idx);

            if (mark == null && m_Cfg.ShowPinBars)
                mark = EvaluatePinBar(idx);

            if (mark == null) return null;

            MeasureTiming(mark, idx);
            mark.Plan = Plan.Consider(mark);
            mark.Comparison = Comparison.Consider(mark);

            // Register with unified sequential trade simulator
            if (m_Active != null)
            {
                mark.ReplayStatus = "Overlap";
                mark.BlockedById = m_Active.Id;
            }
            else
            {
                mark.ReplayStatus = "Open";
                m_Active = mark;
            }

            return mark;
        }

        private void MeasureTiming(CombinedMark m, int i)
        {
            if (i < 6 || m_Hist[i-6].Time.Date != m.Bar.Time.Date ||
                !InWindow(m_Hist[i-6].Time, m_Cfg.StartTime, m_Cfg.EndTime)) return;
            bool usable = true;
            for (int k = i - 5; k <= i; ++k)
            {
                if (m_Hist[k].BarIndex != m_Hist[k-1].BarIndex + 1) return;
                if (m_Hist[k].Time <= m_Hist[k-1].Time) usable = false;
            }
            m.TimingUsable = usable;
            m.PriorSec = (m_Hist[i-2].Time - m_Hist[i-3].Time).TotalSeconds;
            m.PrevSec = (m_Hist[i-1].Time - m_Hist[i-2].Time).TotalSeconds;
            m.TriggerSec = (m.Bar.Time - m_Hist[i-1].Time).TotalSeconds;
            m.PaceSec = (m.Bar.Time - m_Hist[i-6].Time).TotalSeconds;
            if (m.SetupType == "EMA8" && m.OppBars == 2)
            {
                m.PullbackSec = (m_Hist[i-1].Time - m_Hist[i-3].Time).TotalSeconds;
                m.ImpulseSec = (m_Hist[i-3].Time - m_Hist[i-6].Time).TotalSeconds;
            }
        }

        private bool AdvanceActive(CombinedBarSnap b)
        {
            if (m_Active == null) return false;
            // Allow active trades opened before EndTime to resolve until 13:00 PT same day
            if (b.Time.Date != m_Active.Bar.Time.Date || b.Time.Hour * 100 + b.Time.Minute >= 1300)
            {
                m_Active.ReplayStatus = "Unresolved";
                m_Active = null;
                return true;
            }

            int d = m_Active.Direction;
            double entry = m_Active.Bar.Close;
            double fav = d * ((d > 0 ? b.High : b.Low) - entry) / m_Tick;
            double adv = d * ((d > 0 ? b.Low : b.High) - entry) / m_Tick;
            double cls = d * (b.Close - entry) / m_Tick;
            int barDir = BarColor(b);

            if (adv <= -m_Cfg.StopTicks)
            {
                m_Active.ReplayStatus = "Stop";
                m_Active.ExitTicks = -m_Cfg.StopTicks;
                m_Active = null;
                return true;
            }

            if (m_Cfg.UseRunnerExit)
            {
                // Superpower #1: let winners run until first profitable opposite-color bar close
                if (barDir == -d && cls > 0.0)
                {
                    m_Active.ReplayStatus = "Opposite";
                    m_Active.ExitTicks = cls;
                    m_Active = null;
                    return true;
                }
            }
            else
            {
                if (fav >= m_Cfg.TargetTicks)
                {
                    m_Active.ReplayStatus = "Target";
                    m_Active.ExitTicks = m_Cfg.TargetTicks;
                    m_Active = null;
                    return true;
                }
            }

            return false;
        }

        // --- Signal Set 1: V4 8 EMA Pullback Bounce (A+, A, B; optional R1/R3) ---
        private CombinedMark EvaluateEma8Bounce(int idx)
        {
            if (idx < RequiredHistory - 1) return null;
            CombinedBarSnap cur = m_Hist[idx];

            int d = cur.Ema8 > cur.Ema24 ? 1 : (cur.Ema8 < cur.Ema24 ? -1 : 0);
            if (d == 0 || BarColor(cur) != d) return null;

            if (m_Cfg.RequireYellowEma8 && !cur.YellowEma8) return null;

            double fast = d * cur.Slope8;
            double slow = d * cur.Slope24;
            if (fast < 25.0 || slow < 25.0 || cur.SepTicks < 5.0) return null;

            double gap8 = (d > 0 ? cur.Low - cur.Ema8 : cur.Ema8 - cur.High) / m_Tick;
            double pen8 = -gap8;
            if (gap8 > 1.0 || pen8 > 5.5) return null;
            if (d > 0 ? cur.Close < cur.Ema8 : cur.Close > cur.Ema8) return null;

            int opp = 0;
            for (int k = idx - 1; k >= 0 && opp < 10; k--)
            {
                if (BarColor(m_Hist[k]) == -d) opp++;
                else break;
            }
            if (opp < 1 || opp > 3) return null;

            int run24 = 0;
            for (int k = idx; k >= 0 && run24 < 100; k--)
            {
                if (d > 0 ? m_Hist[k].Low > m_Hist[k].Ema24 : m_Hist[k].High < m_Hist[k].Ema24) run24++;
                else break;
            }
            if (run24 < 5) return null;

            int start = idx - opp - 1;
            if (start < 3) return null;
            DateTime open = cur.Time.Date.AddHours(m_Cfg.StartTime / 100).AddMinutes(m_Cfg.StartTime % 100);
            if (m_Hist[start - 3].Time < open) return null;

            // Measure EMA steps & compression over the pullback
            double min8Step = Double.PositiveInfinity;
            double min24Step = Double.PositiveInfinity;
            double peakSep = m_Hist[start].SepTicks;
            double compression = 0.0;
            for (int k = start + 1; k <= idx; k++)
            {
                CombinedBarSnap prev = m_Hist[k - 1], b = m_Hist[k];
                min8Step = Math.Min(min8Step, d * (b.Ema8 - prev.Ema8) / m_Tick);
                min24Step = Math.Min(min24Step, d * (b.Ema24 - prev.Ema24) / m_Tick);
                peakSep = Math.Max(peakSep, b.SepTicks);
                compression = Math.Max(compression, peakSep - b.SepTicks);
            }

            int pkIdx = FindSwingExtreme(idx, d);
            double box30 = BoxMarginTicks(idx, pkIdx, d, 30);
            double box50 = BoxMarginTicks(idx, pkIdx, d, 50);
            double box100 = BoxMarginTicks(idx, pkIdx, d, 100);

            // Optional V4 R1 / R3 research setups
            if (opp == 1 || opp == 3)
            {
                if (!m_Cfg.ShowEma8Research) return null;
                if (fast < 40.0 || slow < 45.0 || cur.SepTicks < 8.0 ||
                    min8Step <= 0.0 || min24Step <= 0.0 || box30 < 10.0) return null;

                double startClose = m_Hist[start].Close;
                double startGap = d * (startClose - m_Hist[start].Ema8) / m_Tick;
                double deep = 0.0;
                for (int k = start + 1; k <= idx; k++)
                {
                    double ex = d > 0 ? m_Hist[k].Low : m_Hist[k].High;
                    deep = Math.Max(deep, d * (startClose - ex) / m_Tick);
                }

                string rType = null;
                if (opp == 1 && startGap > 0.0 && (100.0 * deep / startGap) >= 125.0) rType = "R1";
                else if (opp == 3 && deep >= 10.0) rType = "R3";
                if (rType == null) return null;

                return BuildEma8Mark(cur, d, rType, opp, box30, box50, box100, run24);
            }

            // Standard 2-bar V4 tier classification (A+, A, B)
            if (box50 < 0.0) return null;

            double impulse = d * (m_Hist[start].Close - m_Hist[start - 3].Close) / m_Tick;
            double impulseSec = (m_Hist[start].Time - m_Hist[start - 3].Time).TotalSeconds;
            double speed = impulseSec > 0.0 ? impulse / impulseSec : 0.0;

            int touch8 = 0, touch24 = 0;
            for (int k = idx - 20; k < idx; k++)
            {
                CombinedBarSnap b = m_Hist[k];
                if (b.Low <= b.Ema8 && b.High >= b.Ema8) touch8++;
                if (b.Low <= b.Ema24 && b.High >= b.Ema24) touch24++;
            }

            double wickClear, bodyClear;
            MeasurePriorSwing(idx, start, d, out wickClear, out bodyClear);

            bool flat = min8Step < 0.20;
            bool crowded = touch24 >= 10 && touch8 >= 10;
            bool strongDrive = impulse >= 12.0 && speed >= 1.0 && compression <= 1.5;
            bool weakSwing = box30 <= 2.0 || wickClear <= 2.0 || bodyClear <= 0.0 ||
                (bodyClear <= 2.0 && flat && !strongDrive);
            bool established = cur.SepTicks >= 10.0 && slow >= 50.0 && min24Step >= 0.75;
            bool nearEight = cur.SepTicks >= 7.5 && fast >= 40.0 && slow >= 40.0 &&
                min8Step > 0.0 && box50 >= 8.0 && bodyClear >= 4.0;
            bool aligned = fast >= 40.0 && slow >= 45.0 && min8Step > 0.0 && min24Step > 0.0;
            double clearance = Math.Min(box30, Math.Min(box50, box100));

            if (fast < 30.0 || slow < 40.0) return null;
            if (cur.SepTicks < 8.0 && !nearEight) return null;
            if (min8Step < -0.5 || min24Step <= 0.0) return null;
            if (weakSwing) return null;
            if (crowded && (cur.SepTicks < 10.0 || flat)) return null;
            if (flat && compression >= 1.5 && !strongDrive && !established) return null;

            string tier;
            if (aligned && cur.SepTicks >= 10.0 && clearance >= 10.0 && min8Step >= 0.5 &&
                compression <= 1.5 && pen8 <= 4.0 && !crowded && bodyClear >= 4.0)
                tier = "A+";
            else if (aligned && (cur.SepTicks >= 10.0 || (cur.SepTicks >= 8.5 && fast >= 55.0)) &&
                box30 >= 8.0 && min8Step >= 0.2 && compression <= 2.0 && !crowded && bodyClear >= 3.0)
                tier = "A";
            else
            {
                if (!m_Cfg.IncludeEma8B) return null;
                tier = "B";
            }

            return BuildEma8Mark(cur, d, tier, opp, box30, box50, box100, run24);
        }

        private CombinedMark BuildEma8Mark(CombinedBarSnap cur, int d, string tier,
            int opp, double box30, double box50, double box100, int run24)
        {
            CombinedMark m = new CombinedMark();
            m.SetupType = "EMA8";
            m.SubType = tier;
            m.Bar = cur;
            m.Direction = d;
            m.OppBars = opp;
            m.Box30Ticks = box30;
            m.Box50Ticks = box50;
            m.Box100Ticks = box100;
            m.Run24Bars = run24;
            return m;
        }

        // --- Signal Set 2: Refined 7-Tick 8 EMA Pin Bar ---
        private CombinedMark EvaluatePinBar(int idx)
        {
            if (idx < 4) return null;
            CombinedBarSnap cur = m_Hist[idx];
            CombinedBarSnap prev = m_Hist[idx - 1];
            if (prev.Time.Date != cur.Time.Date || m_Hist[idx - 4].Time.Date != cur.Time.Date) return null;

            int d = Math.Abs(cur.Close - cur.High) < 1e-6 ? 1 : -1;
            double tip = d > 0 ? cur.Low : cur.High;
            int body = (int)Math.Round(Math.Abs(cur.Close - cur.Open) / m_Tick);
            int tail = (int)Math.Round(Math.Abs(cur.Open - tip) / m_Tick);

            if (tail < 5 || body > 2) return null;

            int reach = (int)Math.Round(d * (prev.Open - tip) / m_Tick);
            int breakout = (int)Math.Round(d * (cur.Close - (d > 0 ? prev.High : prev.Low)) / m_Tick);
            if (reach < -2 || breakout < 1) return null;

            // Directional EMA alignment and slopes (exact V1 definitions)
            double sep = d * (cur.Ema8 - cur.Ema24) / m_Tick;
            if (sep <= 0.0) return null;
            if (d * cur.Slope8 < 60.0 || d * cur.Slope24 < 45.0) return null;

            // White space clear of 8 EMA (Gap >= 10t = 3t air on 7-tick bar)
            double gap = d * (cur.Close - cur.Ema8) / m_Tick;
            if (gap < m_Cfg.MinPinGapTicks) return null;

            // At least 2 preceding bars completely clear of their own 8 EMA
            int clear = 0;
            for (int k = idx - 1; k >= idx - 20 && k >= 0; k--)
            {
                CombinedBarSnap z = m_Hist[k];
                if (d > 0 ? z.Low <= z.Ema8 : z.High >= z.Ema8) break;
                clear++;
            }
            if (clear < 2) return null;

            // Count ALL base qualifying pins in the current EMA run before applying refinements
            int pinOrder = ++m_PinsInRun;

            // Apply our validated refinements
            if (m_Cfg.RequireYellowEma8 && !cur.YellowEma8) return null;
            if (m_Cfg.RequireYellowPriorBar && !prev.YellowEma8) return null;
            if (m_Cfg.FirstPinOnly && pinOrder != 1) return null;
            if (m_Cfg.MaxPinRunBars > 0 && m_BarsAligned > m_Cfg.MaxPinRunBars) return null;
            if (!m_Cfg.ShowPinNearMisses && reach < 0) return null;
            if (body == 0 && !m_Cfg.AllowPB0) return null;
            if (body == 1 && !m_Cfg.AllowPB1) return null;
            if (body == 2 && !m_Cfg.AllowPB2) return null;

            CombinedMark m = new CombinedMark();
            m.SetupType = "PIN";
            m.SubType = "PB" + body.ToString(CultureInfo.InvariantCulture);
            m.Bar = cur;
            m.Direction = d;
            m.PinBody = body;
            m.PinTail = tail;
            m.PinReach = reach;
            m.PinGap = gap;
            m.PinBarsAligned = m_BarsAligned;
            m.PinInRun = pinOrder;
            return m;
        }

        private int FindSwingExtreme(int endExclusive, int d)
        {
            int start = Math.Max(0, endExclusive - 14);
            if (start >= endExclusive) return Math.Max(0, endExclusive - 1);
            int best = start;
            for (int k = start + 1; k < endExclusive; k++)
            {
                if (d > 0) { if (m_Hist[k].High >= m_Hist[best].High) best = k; }
                else { if (m_Hist[k].Low <= m_Hist[best].Low) best = k; }
            }
            return best;
        }

        private double BoxMarginTicks(int idx, int pkIdx, int d, int lookback)
        {
            int boxEnd = idx - 10;
            int boxStart = boxEnd - lookback;
            if (boxStart < 0 || boxEnd <= boxStart || pkIdx < 0) return -999.0;

            if (d > 0)
            {
                double hi = m_Hist[boxStart].High;
                for (int k = boxStart + 1; k < boxEnd; k++)
                    if (m_Hist[k].High > hi) hi = m_Hist[k].High;
                return (m_Hist[pkIdx].High - hi) / m_Tick;
            }
            else
            {
                double lo = m_Hist[boxStart].Low;
                for (int k = boxStart + 1; k < boxEnd; k++)
                    if (m_Hist[k].Low < lo) lo = m_Hist[k].Low;
                return (lo - m_Hist[pkIdx].Low) / m_Tick;
            }
        }

        private void MeasurePriorSwing(int idx, int start, int d, out double wickClear, out double bodyClear)
        {
            wickClear = Double.PositiveInfinity;
            bodyClear = Double.PositiveInfinity;
            for (int k = start - 2; k >= Math.Max(2, start - 30); k--)
            {
                double peak = d > 0 ? m_Hist[k].High : -m_Hist[k].Low;
                double l2 = d > 0 ? m_Hist[k - 2].High : -m_Hist[k - 2].Low;
                double l1 = d > 0 ? m_Hist[k - 1].High : -m_Hist[k - 1].Low;
                double r1 = d > 0 ? m_Hist[k + 1].High : -m_Hist[k + 1].Low;
                double r2 = d > 0 ? m_Hist[k + 2].High : -m_Hist[k + 2].Low;
                if (peak < l2 || peak < l1 || peak <= r1 || peak <= r2) continue;

                double bestWick = Double.NegativeInfinity;
                double bestClose = Double.NegativeInfinity;
                for (int j = k + 1; j <= idx; j++)
                {
                    bestWick = Math.Max(bestWick, d > 0 ? m_Hist[j].High : -m_Hist[j].Low);
                    bestClose = Math.Max(bestClose, d * m_Hist[j].Close);
                }
                wickClear = (bestWick - peak) / m_Tick;
                bodyClear = (bestClose - peak) / m_Tick;
                return;
            }
        }
    }
}
