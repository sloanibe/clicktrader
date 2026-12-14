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
    // RangeBarEma8Labeler (Interactive 8 EMA Pullback Feedback & Training Tool)
    //
    // Automatically marks candidate 2-opposite-bar 8 EMA pullback setups across
    // the entire loaded chart with sequential ID boxes (1, 2, 3, ...):
    //   Gold = UNGRADED   Green = GOOD   Red = BAD   Cyan = MISSED
    //
    // V4 keeps V3 two-bar grades and adds R1 and R3 displacement research.
    // Grade either in chat by referencing box IDs (then Alt+R + Click to sync),
    // or directly on the chart:
    //   Hold Alt+A + Left-Click near candidate -> mark GOOD (Green)
    //   Hold Alt+S + Left-Click near candidate -> mark BAD  (Red)
    //   Hold Alt+D + Left-Click on any bar     -> mark MISSED (Cyan)
    //   Hold Alt+U + Left-Click near mark      -> undo grade / remove MISSED
    //   Hold Alt+R + Left-Click anywhere       -> reload grades/boxes edited in CSV/chat
    //
    // Saves automatically to C:\rangebar_diagnostics\ema8_feedback\Ema8FeedbackV4_<Contract>.csv
    // and reloads your prior grades & IDs automatically whenever the chart recalculates.
    // Purely visual/exploratory — does not submit orders.
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    [MouseEvents(true)]
    [UpdateOnEveryTick(true)]
    public class RangeBarEma8Labeler : IndicatorObject
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        private const int FastEmaLength = 8;
        private const int SlowEmaLength = 24;
        private const int HistoryCapacity = 160;
        private const int SnapToleranceBars = 2;

        // --- Inputs ---
        [Input] public bool ShowDisplay { get; set; }
        [Input] public bool ShowHud { get; set; }
        [Input] public bool ShowQuality { get; set; }
        [Input] public bool ShowMarginal { get; set; }
        [Input] public bool ShowResearch { get; set; }
        [Input] public bool ShowOverlaps { get; set; }
        [Input] public bool ShowV2Ratings { get; set; }
        [Input] public bool ShowUngraded { get; set; }
        [Input] public int ReplayTargetTicks { get; set; }
        [Input] public int DelayProbeMs { get; set; }
        [Input] public int StartTime { get; set; }
        [Input] public int EndTime { get; set; }
        [Input] public double Min8SlopeDegrees { get; set; }
        [Input] public double Min24SlopeDegrees { get; set; }
        [Input] public double MinSepTicks { get; set; }
        [Input] public double MinBox50Ticks { get; set; }
        [Input] public int MinRun24Bars { get; set; }
        [Input] public string FeedbackDirectory { get; set; }

        private XAverage m_FastEMA;
        private XAverage m_SlowEMA;
        private LabelDrawer m_Drawer;
        private bool m_Registered;

        private double m_TickSize;
        private string m_ContractName;
        private string m_CsvPath;
        private Ema8Simulator m_Simulator;
        private int m_LastClosedBar;
        private int m_FirstCompletedBar;
        private int m_LastCompletedBar;
        private bool m_InitialExportDone;
        private DateTime m_FeedbackStamp;
        private readonly HashSet<string> m_Unmatched = new HashSet<string>();
        private int m_NextId;
        private string m_LastActionText;

        private readonly List<Ema8BarSnap> m_RollingHistory = new List<Ema8BarSnap>();
        private readonly Dictionary<int, Ema8BarSnap> m_CompletedBars = new Dictionary<int, Ema8BarSnap>();
        // Keyed by zero-based chart bar index
        private readonly Dictionary<int, Ema8LabelEntry> m_EntriesByBar = new Dictionary<int, Ema8LabelEntry>();
        // Persisted prior grades reloaded from CSV, keyed by exact bar fingerprint (Time + OHLC)
        private readonly Dictionary<string, PersistedGrade> m_SavedGrades = new Dictionary<string, PersistedGrade>();

        public RangeBarEma8Labeler(object ctx) : base(ctx)
        {
            ShowDisplay = true;
            ShowHud = true;
            ShowUngraded = true;
            ShowQuality = true;
            ShowMarginal = true;
            ShowResearch = true;
            ShowOverlaps = false;
            ShowV2Ratings = false;
            ReplayTargetTicks = 7;
            DelayProbeMs = 500;
            StartTime = 630;
            EndTime = 1100;
            Min8SlopeDegrees = 25.0;
            Min24SlopeDegrees = 25.0;
            MinSepTicks = 5.0;
            MinBox50Ticks = 0.0;
            MinRun24Bars = 5;
            FeedbackDirectory = @"C:\rangebar_diagnostics\ema8_feedback";
        }

        protected override void Create()
        {
            m_FastEMA = new XAverage(this);
            m_SlowEMA = new XAverage(this);
            m_Drawer = new LabelDrawer();
        }

        protected override void StartCalc()
        {
            if (!m_Registered)
            {
                ChartCustomDraw.Register(m_Drawer);
                m_Registered = true;
            }

            if (!RangeBarEma8LabelerEngine.ValidTime(StartTime) ||
                !RangeBarEma8LabelerEngine.ValidTime(EndTime) || StartTime >= EndTime)
                throw new ArgumentException("StartTime and EndTime must be valid same-day HHmm values with StartTime < EndTime.");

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
            m_CsvPath = BuildCsvPath();

            m_Simulator = new Ema8Simulator(DelayProbeMs, ReplayTargetTicks);
            m_RollingHistory.Clear();
            m_CompletedBars.Clear();
            m_EntriesByBar.Clear();
            m_SavedGrades.Clear();
            m_LastClosedBar = -1;
            m_FirstCompletedBar = Int32.MaxValue;
            m_LastCompletedBar = -1;
            m_InitialExportDone = false;
            m_NextId = 1;
            m_LastActionText = "Ready — reference box # in chat (Alt+R+Click to sync) or Alt+A/S/D/U+Click";

            LoadExistingGrades();
            PublishDrawings();
        }

        protected override void CalcBar()
        {
            if (Bars.Status != EBarState.Close) return;

            // FullSymbolData.Current is 1-based; MouseClickArgs.bar_number and BarIndex2PointX are 0-based.
            int barIndex = Bars.FullSymbolData.Current - 1;
            if (barIndex < 0 || barIndex == m_LastClosedBar) return;
            m_LastClosedBar = barIndex;

            Ema8BarSnap snap = CaptureClosedSnapshot(barIndex);
            m_CompletedBars[barIndex] = snap;
            if (barIndex < m_FirstCompletedBar) m_FirstCompletedBar = barIndex;
            if (barIndex > m_LastCompletedBar) m_LastCompletedBar = barIndex;

            m_RollingHistory.Add(snap);
            if (m_RollingHistory.Count > HistoryCapacity)
                m_RollingHistory.RemoveAt(0);

            int histIdx = m_RollingHistory.Count - 1;
            string fp = MakeFingerprint(snap.Time, snap.Open, snap.High, snap.Low, snap.Close);
            PersistedGrade saved;
            bool hasSaved = m_SavedGrades.TryGetValue(fp, out saved);
            if (hasSaved) m_Unmatched.Remove(fp);

            Ema8CandidateConfig cfg = BuildConfig();
            Ema8CandidateEval eval = RangeBarEma8LabelerEngine.Evaluate(m_RollingHistory, histIdx, m_TickSize, cfg);

            bool resolved = m_Simulator.Advance(snap, m_TickSize, EndTime);
            bool research = eval.Displacement.Research != null;
            if (eval.IsCandidate || research)
            {
                Ema8EntrySource source = research ? Ema8EntrySource.Research : Ema8EntrySource.AutoCandidate;
                Ema8LabelEntry entry = BuildEntryFromSnap(snap, eval.Direction, eval, hasSaved ? saved.Source : source);
                if (hasSaved)
                {
                    entry.Id = saved.Id;
                    entry.Label = saved.Label;
                    entry.Notes = saved.Notes;
                    entry.UpdatedAt = saved.UpdatedAt;
                }
                if (entry.Id <= 0) entry.Id = AllocateNextId();
                m_EntriesByBar[barIndex] = entry;
                m_Simulator.Consider(entry);
            }
            else if (hasSaved)
            {
                // Preserve previously saved MISSED marks (or prior GOOD/BAD marks if inputs tightened)
                int dir = saved.Direction != 0 ? saved.Direction : eval.DefaultDirection;
                Ema8CandidateEval features = RangeBarEma8LabelerEngine.ComputeFeatures(m_RollingHistory, histIdx, dir, m_TickSize, StartTime);
                Ema8EntrySource src = saved.Source;
                Ema8LabelEntry entry = BuildEntryFromSnap(snap, dir, features, src);
                entry.Id = saved.Id > 0 ? saved.Id : AllocateNextId();
                entry.Label = saved.Label;
                entry.Notes = saved.Notes;
                entry.UpdatedAt = saved.UpdatedAt;
                m_EntriesByBar[barIndex] = entry;
            }

            if (Bars.LastBarOnChart)
            {
                EnsureAllIdsAssigned();
                if (!m_InitialExportDone || eval.IsCandidate || research || resolved)
                {
                    m_InitialExportDone = true;
                    SaveFeedbackCsv(false);
                }
                PublishDrawings();
            }
        }

        protected override void OnMouseEvent(MouseClickArgs arg)
        {
            try
            {
                HandleClick(arg);
            }
            catch (Exception error)
            {
                Output.WriteLine("RangeBarEma8Labeler click error: " + error.Message);
            }
        }

        private void HandleClick(MouseClickArgs arg)
        {
            if (!ShowDisplay || arg.buttons != MouseButtons.Left) return;
            if (!IsAltHeld(arg.keys)) return;

            bool keyGood = IsHeld(arg.keys, Keys.A);
            bool keyBad = IsHeld(arg.keys, Keys.S);
            bool keyMissed = IsHeld(arg.keys, Keys.D);
            bool keyUndo = IsHeld(arg.keys, Keys.U);
            bool keyReload = IsHeld(arg.keys, Keys.R);

            int heldCount = (keyGood ? 1 : 0) + (keyBad ? 1 : 0) + (keyMissed ? 1 : 0) + (keyUndo ? 1 : 0) + (keyReload ? 1 : 0);
            if (heldCount != 1) return;

            if (keyReload)
            {
                ReloadGradesFromCsvLive();
                return;
            }

            if (arg.data_number != ExecInfo.BaseDataNumber) return;

            if (FeedbackChanged()) ReloadGradesFromCsvLive();
            if (FeedbackChanged() || m_Unmatched.Count != 0)
            {
                m_LastActionText = "Cannot save grades. Load full chart history and Alt+R + Click.";
                PublishDrawings();
                return;
            }

            Ema8BarSnap clickedBar;
            if (!TryFindClickedBar(arg.bar_number, arg.point.Time, arg.point.Price, out clickedBar))
            {
                m_LastActionText = "No completed bar at click location";
                PublishDrawings();
                return;
            }

            if (keyMissed)
            {
                HandleMarkMissed(clickedBar);
                return;
            }

            // Snap to nearest existing candidate/entry within +/- SnapToleranceBars
            Ema8LabelEntry target = FindNearestEntry(clickedBar.BarIndex, SnapToleranceBars);
            if (target == null)
            {
                m_LastActionText = "No candidate near " + clickedBar.Time.ToString("MM/dd HH:mm:ss", CultureInfo.InvariantCulture) +
                                   " (hold Alt+D + Click to add as MISSED)";
                PublishDrawings();
                return;
            }

            string ts = target.Time.ToString("MM/dd HH:mm:ss", CultureInfo.InvariantCulture);
            string dirStr = target.Direction > 0 ? "L" : "S";

            if (keyGood)
            {
                target.Label = Ema8LabelState.Good;
                target.UpdatedAt = DateTime.Now;
                m_LastActionText = "#" + target.Id + " (" + ts + " " + dirStr + ") -> GOOD";
            }
            else if (keyBad)
            {
                target.Label = Ema8LabelState.Bad;
                target.UpdatedAt = DateTime.Now;
                m_LastActionText = "#" + target.Id + " (" + ts + " " + dirStr + ") -> BAD";
            }
            else if (keyUndo)
            {
                if (target.Source == Ema8EntrySource.UserMissed)
                {
                    m_EntriesByBar.Remove(target.BarIndex);
                    m_LastActionText = "#" + target.Id + " (" + ts + " " + dirStr + ") -> REMOVED MISSED";
                }
                else
                {
                    target.Label = Ema8LabelState.Ungraded;
                    target.UpdatedAt = DateTime.Now;
                    m_LastActionText = "#" + target.Id + " (" + ts + " " + dirStr + ") -> UNGRADED";
                }
            }

            SaveFeedbackCsv(true);
            PublishDrawings();
        }

        private void HandleMarkMissed(Ema8BarSnap bar)
        {
            Ema8LabelEntry existing;
            if (m_EntriesByBar.TryGetValue(bar.BarIndex, out existing))
            {
                // Already a candidate on this exact bar -> mark as GOOD
                existing.Label = Ema8LabelState.Good;
                existing.UpdatedAt = DateTime.Now;
                m_LastActionText = bar.Time.ToString("MM/dd HH:mm:ss", CultureInfo.InvariantCulture) +
                                   " already candidate -> GOOD";
                SaveFeedbackCsv(true);
                PublishDrawings();
                return;
            }

            // Build local window ending at bar.BarIndex from m_CompletedBars so we compute exact features
            List<Ema8BarSnap> window = BuildWindowEndingAt(bar.BarIndex, 130);
            int dir = bar.Ema8 > bar.Ema24 ? 1
                    : bar.Ema8 < bar.Ema24 ? -1
                    : RangeBarEma8LabelerEngine.BarColor(bar);
            if (dir == 0) dir = 1;

            Ema8CandidateEval features = window.Count > 0
                ? RangeBarEma8LabelerEngine.ComputeFeatures(window, window.Count - 1, dir, m_TickSize, StartTime)
                : new Ema8CandidateEval();

            Ema8LabelEntry entry = BuildEntryFromSnap(bar, dir, features, Ema8EntrySource.UserMissed);
            entry.Id = AllocateNextId();
            entry.Label = Ema8LabelState.Missed;
            entry.UpdatedAt = DateTime.Now;
            m_EntriesByBar[bar.BarIndex] = entry;

            m_LastActionText = "#" + entry.Id + " (" + bar.Time.ToString("MM/dd HH:mm:ss", CultureInfo.InvariantCulture) +
                               (dir > 0 ? " L" : " S") + ") -> ADDED MISSED";
            SaveFeedbackCsv(true);
            PublishDrawings();
        }

        private int AllocateNextId()
        {
            int id = m_NextId;
            m_NextId++;
            return id;
        }

        private void EnsureAllIdsAssigned()
        {
            int maxExisting = 0;
            foreach (Ema8LabelEntry e in m_EntriesByBar.Values)
                if (e.Id > maxExisting) maxExisting = e.Id;
            if (m_NextId <= maxExisting) m_NextId = maxExisting + 1;

            List<Ema8LabelEntry> missing = new List<Ema8LabelEntry>();
            foreach (Ema8LabelEntry e in m_EntriesByBar.Values)
                if (e.Id <= 0) missing.Add(e);
            if (missing.Count == 0) return;

            missing.Sort(delegate(Ema8LabelEntry a, Ema8LabelEntry b) { return a.BarIndex.CompareTo(b.BarIndex); });
            for (int i = 0; i < missing.Count; i++)
                missing[i].Id = AllocateNextId();
        }

        private void ReloadGradesFromCsvLive()
        {
            m_SavedGrades.Clear();
            LoadExistingGrades();

            // Build fingerprint -> barIndex lookup across all completed chart bars so chat-added MISSED bars attach cleanly
            Dictionary<string, int> fpToBar = new Dictionary<string, int>(m_CompletedBars.Count);
            foreach (Ema8BarSnap s in m_CompletedBars.Values)
                fpToBar[MakeFingerprint(s.Time, s.Open, s.High, s.Low, s.Close)] = s.BarIndex;

            int updated = 0;
            int added = 0;
            foreach (KeyValuePair<string, PersistedGrade> kv in m_SavedGrades)
            {
                int barIndex;
                if (!fpToBar.TryGetValue(kv.Key, out barIndex)) continue;
                m_Unmatched.Remove(kv.Key);
                PersistedGrade pg = kv.Value;

                Ema8LabelEntry existing;
                if (m_EntriesByBar.TryGetValue(barIndex, out existing))
                {
                    if (existing.Label != pg.Label || existing.Notes != pg.Notes || (pg.Id > 0 && existing.Id != pg.Id))
                    {
                        if (pg.Id > 0) existing.Id = pg.Id;
                        existing.Label = pg.Label;
                        existing.Notes = pg.Notes;
                        existing.UpdatedAt = pg.UpdatedAt;
                        updated++;
                    }
                }
                else
                {
                    Ema8BarSnap bar = m_CompletedBars[barIndex];
                    List<Ema8BarSnap> window = BuildWindowEndingAt(barIndex, 130);
                    int dir = pg.Direction != 0 ? pg.Direction : (bar.Ema8 >= bar.Ema24 ? 1 : -1);
                    Ema8CandidateEval features = window.Count > 0
                        ? RangeBarEma8LabelerEngine.ComputeFeatures(window, window.Count - 1, dir, m_TickSize, StartTime)
                        : new Ema8CandidateEval();
                    Ema8LabelEntry entry = BuildEntryFromSnap(bar, dir, features, pg.Source);
                    entry.Id = pg.Id > 0 ? pg.Id : AllocateNextId();
                    entry.Label = pg.Label;
                    entry.Notes = pg.Notes;
                    entry.UpdatedAt = pg.UpdatedAt;
                    m_EntriesByBar[barIndex] = entry;
                    added++;
                }
            }

            EnsureAllIdsAssigned();
            m_LastActionText = "Synced from CSV: " + updated + " updated, " + added + " added";
            Output.WriteLine("RangeBarEma8Labeler: " + m_LastActionText);
            PublishDrawings();
        }

        private List<Ema8BarSnap> BuildWindowEndingAt(int endBarIndex, int maxLen)
        {
            List<Ema8BarSnap> list = new List<Ema8BarSnap>(maxLen);
            int start = Math.Max(m_FirstCompletedBar, endBarIndex - maxLen + 1);
            for (int k = start; k <= endBarIndex; k++)
            {
                Ema8BarSnap s;
                if (m_CompletedBars.TryGetValue(k, out s))
                    list.Add(s);
            }
            return list;
        }

        private bool IsVisible(Ema8LabelEntry e)
        {
            if (!ShowUngraded && e.Label == Ema8LabelState.Ungraded) return false;
            if (!ShowOverlaps && e.Replay.BlockedBy.HasValue) return false;
            if (e.Displacement.Research != null || e.Source == Ema8EntrySource.Research) return ShowResearch;
            return ShowMarginal || (ShowV2Ratings ? e.Quality.Rating : e.Review.Rating) != "Marginal";
        }

        private Ema8LabelEntry FindNearestEntry(int barIndex, int tolerance)
        {
            Ema8LabelEntry exact;
            if (m_EntriesByBar.TryGetValue(barIndex, out exact) && IsVisible(exact)) return exact;

            for (int dist = 1; dist <= tolerance; dist++)
            {
                Ema8LabelEntry left;
                if (m_EntriesByBar.TryGetValue(barIndex - dist, out left) && IsVisible(left)) return left;
                Ema8LabelEntry right;
                if (m_EntriesByBar.TryGetValue(barIndex + dist, out right) && IsVisible(right)) return right;
            }
            return null;
        }

        private bool TryFindClickedBar(int suggestedIndex, DateTime time, double price, out Ema8BarSnap bar)
        {
            Ema8BarSnap suggested;
            if (m_CompletedBars.TryGetValue(suggestedIndex, out suggested) && suggested.Time == time)
            {
                bar = suggested;
                return true;
            }

            // Fallback: check nearby indices around suggestedIndex first (fast O(1))
            if (suggestedIndex >= m_FirstCompletedBar && suggestedIndex <= m_LastCompletedBar)
            {
                for (int d = 0; d <= 3; d++)
                {
                    if (m_CompletedBars.TryGetValue(suggestedIndex - d, out suggested) && suggested.Time == time)
                    {
                        bar = suggested;
                        return true;
                    }
                    if (d > 0 && m_CompletedBars.TryGetValue(suggestedIndex + d, out suggested) && suggested.Time == time)
                    {
                        bar = suggested;
                        return true;
                    }
                }
            }

            bar = null;
            double bestDist = Double.MaxValue;
            for (int k = m_LastCompletedBar; k >= m_FirstCompletedBar; k--)
            {
                Ema8BarSnap cand;
                if (!m_CompletedBars.TryGetValue(k, out cand)) continue;
                if (cand.Time < time) break;
                if (cand.Time != time) continue;
                double dist = price < cand.Low ? cand.Low - price : (price > cand.High ? price - cand.High : 0.0);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bar = cand;
                }
            }
            return bar != null;
        }

        private Ema8BarSnap CaptureClosedSnapshot(int barIndex)
        {
            Ema8BarSnap s = new Ema8BarSnap();
            s.BarIndex = barIndex;
            s.Time = Bars.Time[0];
            s.Open = Bars.Open[0];
            s.High = Bars.High[0];
            s.Low = Bars.Low[0];
            s.Close = Bars.Close[0];
            s.RangeTicks = Math.Round((s.High - s.Low) / m_TickSize, 2);
            s.Ema8 = m_FastEMA[0];
            s.Ema24 = m_SlowEMA[0];
            s.SepTicks = Math.Abs(s.Ema8 - s.Ema24) / m_TickSize;
            if (m_RollingHistory.Count >= 1)
            {
                double secs = (s.Time - m_RollingHistory[m_RollingHistory.Count - 1].Time).TotalSeconds;
                s.DurationSec = secs >= 0 && secs < 3600 ? secs : 0.0;
            }
            if (m_RollingHistory.Count >= 3)
            {
                Ema8BarSnap old = m_RollingHistory[m_RollingHistory.Count - 3];
                s.Slope8 = RangeBarEma8LabelerEngine.Angle(s.Ema8, old.Ema8, 3, m_TickSize);
                s.Slope24 = RangeBarEma8LabelerEngine.Angle(s.Ema24, old.Ema24, 3, m_TickSize);
            }
            return s;
        }

        private Ema8CandidateConfig BuildConfig()
        {
            Ema8CandidateConfig cfg = new Ema8CandidateConfig();
            cfg.StartTime = StartTime;
            cfg.EndTime = EndTime;
            cfg.Min8SlopeDegrees = Min8SlopeDegrees;
            cfg.Min24SlopeDegrees = Min24SlopeDegrees;
            cfg.MinSepTicks = MinSepTicks;
            cfg.MinBox50Ticks = MinBox50Ticks;
            cfg.MinRun24Bars = Math.Max(0, MinRun24Bars);
            return cfg;
        }

        private static Ema8LabelEntry BuildEntryFromSnap(Ema8BarSnap s, int dir,
            Ema8CandidateEval ev, Ema8EntrySource source)
        {
            Ema8LabelEntry e = new Ema8LabelEntry();
            e.BarIndex = s.BarIndex;
            e.Time = s.Time;
            e.Direction = dir;
            e.Label = Ema8LabelState.Ungraded;
            e.Source = source;
            e.Open = s.Open;
            e.High = s.High;
            e.Low = s.Low;
            e.Close = s.Close;
            e.RangeTicks = s.RangeTicks;
            e.Ema8 = s.Ema8;
            e.Ema24 = s.Ema24;
            e.Slope8 = dir * s.Slope8;
            e.Slope24 = dir * s.Slope24;
            e.SepTicks = s.SepTicks;
            e.MaxSep6Ticks = ev.MaxSep6Ticks;
            e.Gap8Ticks = ev.Gap8Ticks;
            e.Pen8Ticks = ev.Pen8Ticks;
            e.OppBars = ev.OppBars;
            e.Box30Ticks = ev.Box30Ticks;
            e.Box50Ticks = ev.Box50Ticks;
            e.Box100Ticks = ev.Box100Ticks;
            e.Run24Bars = ev.Run24Bars;
            e.Displacement = ev.Displacement;
            e.Quality = ev.Quality;
            if (ev.Review != null) e.Review = ev.Review;
            e.BarDurationSec = s.DurationSec;
            e.UpdatedAt = DateTime.MinValue;
            return e;
        }

        // --- CSV Persistence (Auto-Save & Auto-Reload) ---
        private string BuildCsvPath()
        {
            if (String.IsNullOrWhiteSpace(FeedbackDirectory)) return null;
            StringBuilder safe = new StringBuilder();
            for (int i = 0; i < m_ContractName.Length; i++)
            {
                char ch = m_ContractName[i];
                if (Char.IsLetterOrDigit(ch) || ch == '_' || ch == '-') safe.Append(ch);
            }
            string tag = safe.Length > 0 ? safe.ToString() : "UNKNOWN";
            return Path.GetFullPath(Path.Combine(FeedbackDirectory, "Ema8FeedbackV4_" + tag + ".csv"));
        }

        private static string MakeFingerprint(DateTime time, double o, double h, double l, double c)
        {
            return String.Format(CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd HH:mm:ss.fff}|{1:F4}|{2:F4}|{3:F4}|{4:F4}", time, o, h, l, c);
        }

        private bool FeedbackChanged()
        {
            return !String.IsNullOrEmpty(m_CsvPath) &&
                File.GetLastWriteTimeUtc(m_CsvPath) != m_FeedbackStamp;
        }

        private void LoadExistingGrades()
        {
            m_Unmatched.Clear();
            m_FeedbackStamp = DateTime.MinValue;
            if (String.IsNullOrEmpty(m_CsvPath)) return;
            DateTime stamp = File.GetLastWriteTimeUtc(m_CsvPath);
            if (!File.Exists(m_CsvPath))
            {
                m_FeedbackStamp = stamp;
                return;
            }
            try
            {
                using (FileStream fs = new FileStream(m_CsvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs))
                {
                    string header = sr.ReadLine();
                    if (header == null) return;
                    string[] cols = header.Split(',');
                    Dictionary<string, int> map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < cols.Length; i++) map[cols[i].Trim()] = i;

                    int iTime, iDir, iLbl, iSrc, iO, iH, iL, iC, iUpd, iId, iNotes;
                    if (!map.TryGetValue("Time", out iTime) ||
                        !map.TryGetValue("Direction", out iDir) ||
                        !map.TryGetValue("Label", out iLbl) ||
                        !map.TryGetValue("Source", out iSrc) ||
                        !map.TryGetValue("Open", out iO) ||
                        !map.TryGetValue("High", out iH) ||
                        !map.TryGetValue("Low", out iL) ||
                        !map.TryGetValue("Close", out iC))
                        return;
                    if (!map.TryGetValue("UpdatedAt", out iUpd)) iUpd = -1;
                    if (!map.TryGetValue("Id", out iId)) iId = -1;
                    if (!map.TryGetValue("Notes", out iNotes)) iNotes = -1;

                    int loadedGraded = 0;
                    int maxId = 0;
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        string[] p = Ema8Csv.ParseRow(line);
                        if (p.Length <= Math.Max(iC, Math.Max(iLbl, iSrc))) continue;

                        Ema8LabelState lbl = ParseLabel(p[iLbl]);
                        int parsedId = 0;
                        if (iId >= 0 && iId < p.Length)
                            int.TryParse(p[iId].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedId);
                        if (parsedId > maxId) maxId = parsedId;

                        Ema8EntrySource src = p[iSrc].Trim().Equals("UserMissed", StringComparison.OrdinalIgnoreCase)
                            ? Ema8EntrySource.UserMissed
                            : p[iSrc].Trim().Equals("Research", StringComparison.OrdinalIgnoreCase)
                                ? Ema8EntrySource.Research : Ema8EntrySource.AutoCandidate;

                        if (lbl == Ema8LabelState.Ungraded && parsedId <= 0 && src != Ema8EntrySource.UserMissed) continue;

                        DateTime t;
                        double o, h, l, c;
                        if (!DateTime.TryParse(p[iTime], CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                        if (!double.TryParse(p[iO], NumberStyles.Float, CultureInfo.InvariantCulture, out o)) continue;
                        if (!double.TryParse(p[iH], NumberStyles.Float, CultureInfo.InvariantCulture, out h)) continue;
                        if (!double.TryParse(p[iL], NumberStyles.Float, CultureInfo.InvariantCulture, out l)) continue;
                        if (!double.TryParse(p[iC], NumberStyles.Float, CultureInfo.InvariantCulture, out c)) continue;

                        PersistedGrade pg = new PersistedGrade();
                        pg.Id = parsedId;
                        pg.Label = lbl;
                        pg.Direction = p[iDir].Trim().Equals("Long", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
                        pg.Source = src;
                        if (iUpd >= 0 && iUpd < p.Length)
                            DateTime.TryParse(p[iUpd], CultureInfo.InvariantCulture, DateTimeStyles.None, out pg.UpdatedAt);
                        if (iNotes >= 0 && iNotes < p.Length)
                            pg.Notes = p[iNotes].Trim();

                        m_SavedGrades[MakeFingerprint(t, o, h, l, c)] = pg;
                        if (lbl != Ema8LabelState.Ungraded) loadedGraded++;
                    }
                    m_Unmatched.UnionWith(m_SavedGrades.Keys);
                    m_FeedbackStamp = stamp;
                    if (maxId >= m_NextId) m_NextId = maxId + 1;
                    if (loadedGraded > 0)
                    {
                        Output.WriteLine("RangeBarEma8Labeler: reloaded " + loadedGraded + " prior grade(s) from " + m_CsvPath);
                        m_LastActionText = "Reloaded " + loadedGraded + " prior grade(s) from CSV";
                    }
                }
            }
            catch (Exception error)
            {
                Output.WriteLine("RangeBarEma8Labeler: failed to reload prior CSV: " + error.Message);
            }
        }

        private void SaveFeedbackCsv(bool logToOutput)
        {
            if (String.IsNullOrEmpty(m_CsvPath)) return;
            string tmp = null;
            try
            {
                if (m_Unmatched.Count != 0)
                {
                    m_LastActionText = "Save paused: load full chart history to preserve " + m_Unmatched.Count + " missing markers.";
                    Output.WriteLine(m_LastActionText);
                    return;
                }
                EnsureAllIdsAssigned();
                Directory.CreateDirectory(Path.GetDirectoryName(m_CsvPath));
                List<Ema8LabelEntry> sorted = new List<Ema8LabelEntry>(m_EntriesByBar.Values);
                sorted.Sort(delegate(Ema8LabelEntry a, Ema8LabelEntry b)
                {
                    return a.BarIndex.CompareTo(b.BarIndex);
                });

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Id,Contract,BarIndex,Time,Direction,Label,Source,Open,High,Low,Close,RangeTicks," +
                    "EMA8,EMA24,Slope8,Slope24,SepTicks,MaxSep6Ticks,Gap8Ticks,Pen8Ticks,OppBars," +
                    "Box30Ticks,Box50Ticks,Box100Ticks,Run24Bars,BarDurationSec,UpdatedAt,Notes," + Ema8Quality.Header + "," +
                    Ema8Review.Header + "," + Ema8Displacement.Header + "," + Ema8Replay.Header);

                int cGood = 0, cBad = 0, cMissed = 0, cUngraded = 0;
                for (int i = 0; i < sorted.Count; i++)
                {
                    Ema8LabelEntry e = sorted[i];
                    if (e.Label == Ema8LabelState.Good) cGood++;
                    else if (e.Label == Ema8LabelState.Bad) cBad++;
                    else if (e.Label == Ema8LabelState.Missed) cMissed++;
                    else cUngraded++;

                    string upd = e.UpdatedAt == DateTime.MinValue
                        ? ""
                        : e.UpdatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                    string safeNotes = Ema8Csv.QuoteNote(e.Notes);

                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "{0},{1},{2},{3:yyyy-MM-dd HH:mm:ss.fff},{4},{5},{6},{7:F4},{8:F4},{9:F4},{10:F4},{11:F2}," +
                        "{12:F4},{13:F4},{14:F2},{15:F2},{16:F2},{17:F2},{18:F2},{19:F2},{20}," +
                        "{21:F2},{22:F2},{23:F2},{24},{25:F2},{26},{27}",
                        e.Id, m_ContractName, e.BarIndex, e.Time,
                        e.Direction > 0 ? "Long" : "Short",
                        FormatLabel(e.Label),
                        e.Source.ToString(),
                        e.Open, e.High, e.Low, e.Close, e.RangeTicks,
                        e.Ema8, e.Ema24, e.Slope8, e.Slope24, e.SepTicks, e.MaxSep6Ticks,
                        e.Gap8Ticks, e.Pen8Ticks, e.OppBars,
                        e.Box30Ticks, e.Box50Ticks, e.Box100Ticks, e.Run24Bars, e.BarDurationSec, upd, safeNotes);
                    e.Quality.AppendCsv(sb);
                    e.Review.AppendCsv(sb);
                    e.Displacement.AppendCsv(sb, e.Review);
                    e.Replay.AppendCsv(sb);
                    sb.AppendLine();
                }

                if (FeedbackChanged())
                {
                    m_LastActionText = "Feedback changed or unreadable. Alt+R + Click to sync before saving.";
                    Output.WriteLine(m_LastActionText);
                    return;
                }
                tmp = m_CsvPath + ".tmp";
                File.WriteAllText(tmp, sb.ToString());
                if (File.Exists(m_CsvPath)) File.Replace(tmp, m_CsvPath, null);
                else File.Move(tmp, m_CsvPath);
                m_FeedbackStamp = File.GetLastWriteTimeUtc(m_CsvPath);

                if (logToOutput)
                {
                    Output.WriteLine(String.Format(
                        "RangeBarEma8Labeler: {0} | GOOD={1} BAD={2} MISSED={3} LEFT={4} -> {5}",
                        m_LastActionText, cGood, cBad, cMissed, cUngraded, m_CsvPath));
                }
            }
            catch (Exception error)
            {
                Output.WriteLine("RangeBarEma8Labeler: CSV save failed: " + error.Message);
                if (tmp != null)
                {
                    try { File.Delete(tmp); }
                    catch { }
                }
            }
        }

        private static string FormatLabel(Ema8LabelState s)
        {
            if (s == Ema8LabelState.Good) return "GOOD";
            if (s == Ema8LabelState.Bad) return "BAD";
            if (s == Ema8LabelState.Missed) return "MISSED";
            return "UNGRADED";
        }

        private static Ema8LabelState ParseLabel(string text)
        {
            string s = (text ?? "").Trim().ToUpperInvariant();
            if (s == "GOOD") return Ema8LabelState.Good;
            if (s == "BAD") return Ema8LabelState.Bad;
            if (s == "MISSED") return Ema8LabelState.Missed;
            return Ema8LabelState.Ungraded;
        }

        private bool IsAltHeld(Keys eventKeys)
        {
            if ((eventKeys & Keys.Alt) == Keys.Alt) return true;
            try { return (GetAsyncKeyState((int)Keys.Menu) & 0x8000) != 0; }
            catch { return false; }
        }

        private bool IsHeld(Keys eventKeys, Keys key)
        {
            if ((eventKeys & Keys.KeyCode) == key) return true;
            try { return (GetAsyncKeyState((int)key) & 0x8000) != 0; }
            catch { return false; }
        }

        private void PublishDrawings()
        {
            if (m_Drawer == null) return;
            if (!ShowDisplay)
            {
                m_Drawer.Publish(new DrawMark[0], false, "", "");
                if (m_Registered) ChartCustomDraw.ReDraw();
                return;
            }

            List<DrawMark> marks = new List<DrawMark>(m_EntriesByBar.Count);
            int cGood = 0, cBad = 0, cMissed = 0, cLeft = 0;
            foreach (Ema8LabelEntry e in m_EntriesByBar.Values)
            {
                if (e.Label == Ema8LabelState.Good) cGood++;
                else if (e.Label == Ema8LabelState.Bad) cBad++;
                else if (e.Label == Ema8LabelState.Missed) cMissed++;
                else cLeft++;

                if (!IsVisible(e)) continue;

                DrawMark dm = new DrawMark();
                dm.Id = e.Id;
                string rating = ShowV2Ratings ? e.Quality.Rating : e.Review.Rating;
                if (e.Displacement.Research != null) rating = e.Displacement.Research;
                if (rating == "Marginal") rating = "M";
                dm.Rating = ShowQuality ? rating : null;
                if (e.Replay.BlockedBy.HasValue) dm.Rating += "*";
                dm.BarIndex = e.BarIndex;
                dm.Direction = e.Direction;
                dm.Label = e.Label;
                dm.AnchorPrice = e.Direction > 0
                    ? e.Low - 1.5 * m_TickSize
                    : e.High + 1.5 * m_TickSize;
                marks.Add(dm);
            }

            string hudLine1 = String.Format(
                "EMA8 V4  |  GOOD: {0}   BAD: {1}   MISSED: {2}   LEFT: {3}   |   Chat IDs + Alt+R=Sync   (or Alt+A/S/D/U+Click)",
                cGood, cBad, cMissed, cLeft);
            if (ShowQuality) hudLine1 += ShowV2Ratings ? "  |  V2 grades" : "  |  A+ / A / B / M";
            if (ShowQuality && ShowResearch) hudLine1 += " / R1, R3 = Research";
            if (ShowOverlaps) hudLine1 += "  * overlap";
            m_Drawer.Publish(marks.ToArray(), ShowHud, hudLine1, m_LastActionText ?? "");
            if (m_Registered) ChartCustomDraw.ReDraw();
        }

        protected override void Destroy()
        {
            // Never overwrite newer external grades with a stale chart on shutdown.
            if (m_Drawer != null) m_Drawer.Publish(new DrawMark[0], false, "", "");
            if (m_Registered)
            {
                ChartCustomDraw.ReDraw();
                ChartCustomDraw.Unregister(m_Drawer);
                m_Registered = false;
            }
        }

        private sealed class PersistedGrade
        {
            public int Id;
            public Ema8LabelState Label;
            public int Direction;
            public Ema8EntrySource Source;
            public DateTime UpdatedAt;
            public string Notes;
        }

        private sealed class DrawMark
        {
            public int Id;
            public int BarIndex;
            public int Direction;
            public Ema8LabelState Label;
            public double AnchorPrice;
            public string Rating;
        }

        private sealed class LabelDrawer : IChartCustomDrawer
        {
            private readonly object m_Lock = new object();
            private DrawMark[] m_Marks = new DrawMark[0];
            private bool m_ShowHud;
            private string m_HudLine1 = "";
            private string m_HudLine2 = "";

            public void Publish(DrawMark[] marks, bool showHud, string hud1, string hud2)
            {
                lock (m_Lock)
                {
                    m_Marks = marks ?? new DrawMark[0];
                    m_ShowHud = showHud;
                    m_HudLine1 = hud1 ?? "";
                    m_HudLine2 = hud2 ?? "";
                }
            }

            public void Draw(DrawContext context, EDrawPhases phase)
            {
                if (phase != EDrawPhases.Final || context.graphics == null) return;

                DrawMark[] marks;
                bool showHud;
                string hud1, hud2;
                lock (m_Lock)
                {
                    marks = m_Marks;
                    showHud = m_ShowHud;
                    hud1 = m_HudLine1;
                    hud2 = m_HudLine2;
                }

                Graphics g = context.graphics;
                GraphicsState state = g.Save();
                try
                {
                    g.SetClip(context.DrawRect, CombineMode.Intersect);
                    g.SmoothingMode = SmoothingMode.AntiAlias;

                    uint barCount = context.Environment.Bars.Count;
                    float leftClip = context.DrawRect.Left - 30f;
                    float rightClip = context.DrawRect.Right + 30f;

                    using (Font badgeFont = new Font("Arial", 10.5f, FontStyle.Bold))
                    {
                        for (int i = 0; i < marks.Length; i++)
                        {
                            DrawMark m = marks[i];
                            if (m.BarIndex < 0 || (uint)m.BarIndex >= barCount) continue;

                            uint idx = (uint)m.BarIndex;
                            float x = context.Environment.BarIndex2PointX(idx);
                            if (Single.IsNaN(x) || Single.IsInfinity(x) || x < leftClip || x > rightClip) continue;

                            Bar[] bars;
                            context.Environment.Bars.Get(idx, idx + 1, out bars);
                            if (bars == null || bars.Length == 0) continue;

                            float y = context.Environment.ChartPoint2Point(new ChartPoint(bars[0].Time, m.AnchorPrice)).Y;
                            if (Single.IsNaN(y) || Single.IsInfinity(y)) continue;

                            Color fillCol;
                            Color borderCol;
                            if (m.Label == Ema8LabelState.Good)
                            {
                                fillCol = Color.FromArgb(0, 155, 0);
                                borderCol = Color.FromArgb(0, 75, 0);
                            }
                            else if (m.Label == Ema8LabelState.Bad)
                            {
                                fillCol = Color.FromArgb(205, 25, 25);
                                borderCol = Color.FromArgb(105, 0, 0);
                            }
                            else if (m.Label == Ema8LabelState.Missed)
                            {
                                fillCol = Color.FromArgb(0, 145, 190);
                                borderCol = Color.FromArgb(0, 70, 100);
                            }
                            else
                            {
                                fillCol = Color.FromArgb(215, 145, 0);
                                borderCol = Color.FromArgb(110, 70, 0);
                            }

                            string tag = m.Id > 0 ? m.Id.ToString(CultureInfo.InvariantCulture) : "?";

                            if (!String.IsNullOrEmpty(m.Rating))
                                tag += " " + m.Rating;

                            DrawVerticalArrow(g, x, y, m.Direction > 0, fillCol, borderCol);

                            SizeF sz = g.MeasureString(tag, badgeFont);
                            float padX = 5f;
                            float padY = 2.5f;
                            float boxW = Math.Max(22f, sz.Width + padX * 2f);
                            float boxH = sz.Height + padY * 2f;
                            float bx = x - boxW * 0.5f;
                            float by = m.Direction > 0 ? y + 14f : y - 14f - boxH;
                            RectangleF box = new RectangleF(bx, by, boxW, boxH);
                            using (SolidBrush bg = new SolidBrush(fillCol))
                            using (Pen pen = new Pen(borderCol, 1.5f))
                            using (SolidBrush fg = new SolidBrush(Color.White))
                            {
                                g.FillRectangle(bg, box);
                                g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
                                float tx = bx + (boxW - sz.Width) * 0.5f;
                                float ty = by + padY;
                                g.DrawString(tag, badgeFont, fg, tx, ty);
                            }
                        }
                    }

                    if (showHud && !String.IsNullOrEmpty(hud1))
                    {
                        DrawHud(g, context.DrawRect, hud1, hud2);
                    }
                }
                finally
                {
                    g.Restore(state);
                }
            }

            private static void DrawVerticalArrow(Graphics g, float x, float tipY, bool up,
                Color fillCol, Color borderCol)
            {
                float dir = up ? 1f : -1f;
                PointF[] pts = new PointF[]
                {
                    new PointF(x, tipY),
                    new PointF(x - 6f, tipY + dir * 7f),
                    new PointF(x - 2.2f, tipY + dir * 7f),
                    new PointF(x - 2.2f, tipY + dir * 12f),
                    new PointF(x + 2.2f, tipY + dir * 12f),
                    new PointF(x + 2.2f, tipY + dir * 7f),
                    new PointF(x + 6f, tipY + dir * 7f)
                };
                using (SolidBrush brush = new SolidBrush(fillCol))
                using (Pen pen = new Pen(borderCol, 1f))
                {
                    g.FillPolygon(brush, pts);
                    g.DrawPolygon(pen, pts);
                }
            }

            private static void DrawHud(Graphics g, RectangleF rect, string line1, string line2)
            {
                using (Font f1 = new Font("Segoe UI", 9f, FontStyle.Bold))
                using (Font f2 = new Font("Segoe UI", 8.5f, FontStyle.Regular))
                {
                    SizeF s1 = g.MeasureString(line1, f1);
                    SizeF s2 = String.IsNullOrEmpty(line2) ? SizeF.Empty : g.MeasureString(line2, f2);
                    float w = Math.Max(s1.Width, s2.Width) + 16f;
                    float h = s1.Height + (s2.Height > 0 ? s2.Height + 4f : 0f) + 10f;
                    float x = rect.Left + 8f;
                    float y = rect.Top + 26f;

                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(205, 25, 28, 34)))
                    using (Pen pen = new Pen(Color.FromArgb(140, 180, 180, 180), 1f))
                    using (SolidBrush fg1 = new SolidBrush(Color.FromArgb(245, 220, 110)))
                    using (SolidBrush fg2 = new SolidBrush(Color.WhiteSmoke))
                    {
                        g.FillRectangle(bg, x, y, w, h);
                        g.DrawRectangle(pen, x, y, w, h);
                        g.DrawString(line1, f1, fg1, x + 8f, y + 5f);
                        if (s2.Height > 0)
                            g.DrawString(line2, f2, fg2, x + 8f, y + 7f + s1.Height);
                    }
                }
            }
        }
    }

    internal enum Ema8LabelState
    {
        Ungraded = 0,
        Good = 1,
        Bad = 2,
        Missed = 3
    }

    internal enum Ema8EntrySource
    {
        AutoCandidate = 0,
        UserMissed = 1,
        Research = 2
    }

    internal sealed class Ema8BarSnap
    {
        public int BarIndex;
        public DateTime Time;
        public double Open;
        public double High;
        public double Low;
        public double Close;
        public double RangeTicks;
        public double Ema8;
        public double Ema24;
        public double Slope8;
        public double Slope24;
        public double SepTicks;
        public double DurationSec;
    }

    internal sealed class Ema8CandidateConfig
    {
        public int StartTime;
        public int EndTime;
        public double Min8SlopeDegrees;
        public double Min24SlopeDegrees;
        public double MinSepTicks;
        public double MinBox50Ticks;
        public int MinRun24Bars;
    }

    internal struct Ema8CandidateEval
    {
        public Ema8Displacement Displacement;
        public Ema8Quality Quality;
        public Ema8Review Review;
        public bool IsResearch;
        public bool IsCandidate;
        public int Direction;
        public int DefaultDirection;
        public double MaxSep6Ticks;
        public double Gap8Ticks;
        public double Pen8Ticks;
        public int OppBars;
        public double Box30Ticks;
        public double Box50Ticks;
        public double Box100Ticks;
        public int Run24Bars;
    }

    internal sealed class Ema8LabelEntry
    {
        public int Id;
        public int BarIndex;
        public DateTime Time;
        public int Direction;
        public Ema8LabelState Label;
        public Ema8EntrySource Source;
        public string Notes;
        public double Open;
        public double High;
        public double Low;
        public double Close;
        public double RangeTicks;
        public double Ema8;
        public double Ema24;
        public double Slope8;
        public double Slope24;
        public double SepTicks;
        public double MaxSep6Ticks;
        public double Gap8Ticks;
        public double Pen8Ticks;
        public int OppBars;
        public double Box30Ticks;
        public double Box50Ticks;
        public double Box100Ticks;
        public int Run24Bars;
        public Ema8Displacement Displacement;
        public Ema8Quality Quality;
        public Ema8Review Review = new Ema8Review();
        public Ema8Replay Replay = new Ema8Replay();
        public double BarDurationSec;
        public DateTime UpdatedAt;
    }

    // Chat-edited CSV notes may contain commas and escaped double quotes.
    internal static class Ema8Csv
    {
        public static string[] ParseRow(string line)
        {
            if (line.IndexOf('"') < 0) return line.Split(',');
            List<string> fields = new List<string>();
            StringBuilder field = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"' && (quoted || field.Length == 0))
                {
                    if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else quoted = !quoted;
                }
                else if (!quoted && c == ',')
                {
                    fields.Add(field.ToString());
                    field.Length = 0;
                }
                else field.Append(c);
            }
            fields.Add(field.ToString());
            return fields.ToArray();
        }

        public static string QuoteNote(string note)
        {
            if (String.IsNullOrEmpty(note)) return "";
            string text = note.Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.IndexOf(',') < 0 && text.IndexOf('"') < 0) return text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }

    internal struct Ema8Displacement
    {
        public const string Header = "QualityV4,ReasonV4,CloseDisplacementTicks,WickDisplacementTicks,FullDisplacementTicks,SwingDisplacementTicks,StartGapTicks,GapReachedPct";
        public string Research;
        public double? Close, Wick, Full, Swing, Gap, Percent;

        public void AppendCsv(StringBuilder sb, Ema8Review v3)
        {
            string reason = Research == "R1" ? "Gap125" : Research == "R3" ? "Depth10" : v3.Reason;
            sb.AppendFormat(CultureInfo.InvariantCulture, ",{0},{1},{2:F2},{3:F2},{4:F2},{5:F2},{6:F4},{7:F2}",
                Research ?? v3.Rating, reason, Close, Wick, Full, Swing, Gap, Percent);
        }

        public static Ema8Displacement Measure(IList<Ema8BarSnap> bars, int i, int d, double tick, int count)
        {
            Ema8Displacement result = new Ema8Displacement();
            int start = i - count - 1;
            if (start < 0 || count < 1) return result;
            double anchor = d * bars[start].Close;
            double close = Double.NegativeInfinity, wick = Double.NegativeInfinity;
            double priorHigh = Double.NegativeInfinity, swing = Double.NegativeInfinity;
            // Orient both sides as longs. Include the confirmation wick only in full and swing.
            for (int j = start + 1; j <= i; j++)
            {
                Ema8BarSnap b = bars[j];
                double low = d > 0 ? b.Low : -b.High;
                swing = Math.Max(swing, priorHigh - low);
                if (j == i) result.Full = Math.Max(wick, anchor - low) / tick;
                else
                {
                    close = Math.Max(close, anchor - d * b.Close);
                    wick = Math.Max(wick, anchor - low);
                    priorHigh = Math.Max(priorHigh, d > 0 ? b.High : -b.Low);
                }
            }
            result.Close = close / tick;
            result.Wick = wick / tick;
            result.Swing = swing / tick;
            result.Gap = (anchor - d * bars[start].Ema8) / tick;
            if (result.Gap > 0) result.Percent = result.Full / result.Gap * 100;
            return result;
        }

        public string Classify(Ema8BarSnap cur, Ema8CandidateEval ev)
        {
            if (ev.OppBars != 1 && ev.OppBars != 3) return null;
            if (ev.Review.Reason == "PreOpenImpulse" || ev.Review.Reason == "History" ||
                ev.Direction * cur.Slope8 < 40 || ev.Direction * cur.Slope24 < 45 ||
                cur.SepTicks < 8 || ev.Quality.Min8Step <= 0 || ev.Quality.Min24Step <= 0 ||
                ev.Box30Ticks < 10 || ev.Run24Bars < 5) return null;
            if (ev.OppBars == 1 && Percent >= 125) return "R1";
            if (ev.OppBars == 3 && Full >= 10) return "R3";
            return null;
        }
    }

    internal struct Ema8Quality
    {
        public const string Header = "QualityV2,Min8StepTicks,Min24StepTicks,CompressionTicks,ImpulseTicks,SwingAgeBars,ApproachSteps";
        public string Rating;
        public double Min8Step, Min24Step, Compression, Impulse;
        public int SwingAge, ApproachSteps;

        public void AppendCsv(StringBuilder sb)
        {
            if (Rating == null) { sb.Append(",,,,,,,"); return; }
            sb.AppendFormat(CultureInfo.InvariantCulture, ",{0},{1:F3},{2:F3},{3:F3},{4:F2},{5},{6}",
                Rating, Min8Step, Min24Step, Compression, Impulse, SwingAge, ApproachSteps);
        }

        // Use only bars known at the flip. Signed steps are positive in the trend direction.
        public static Ema8Quality Measure(IList<Ema8BarSnap> bars, int i, int dir, double tick,
            int swing, Ema8CandidateEval ev)
        {
            Ema8Quality q = new Ema8Quality();
            int start = i - ev.OppBars - 1; // last bar before the pullback
            if (start < 3 || tick <= 0 || dir == 0) return q;
            Ema8BarSnap cur = bars[i];
            q.SwingAge = i - swing;
            q.Impulse = dir * (bars[start].Close - bars[start - 3].Close) / tick;
            q.Min8Step = q.Min24Step = Double.PositiveInfinity;
            double peakSep = bars[start].SepTicks;
            for (int k = start + 1; k <= i; k++)
            {
                Ema8BarSnap prev = bars[k - 1], b = bars[k];
                q.Min8Step = Math.Min(q.Min8Step, dir * (b.Ema8 - prev.Ema8) / tick);
                q.Min24Step = Math.Min(q.Min24Step, dir * (b.Ema24 - prev.Ema24) / tick);
                peakSep = Math.Max(peakSep, b.SepTicks);
                q.Compression = Math.Max(q.Compression, peakSep - b.SepTicks);
                if (k < i && dir * (b.Close - prev.Close) < 0 &&
                    Math.Abs(b.Close - b.Ema8) < Math.Abs(prev.Close - prev.Ema8))
                    q.ApproachSteps++;
            }

            // Provisional tiers for review. A+ needs clear space across all three boxes.
            double fast = dir * cur.Slope8, slow = dir * cur.Slope24;
            double clearance = Math.Min(ev.Box30Ticks, Math.Min(ev.Box50Ticks, ev.Box100Ticks));
            bool two = ev.OppBars == 2;
            if (two && fast >= 40 && slow >= 45 && cur.SepTicks >= 10 &&
                q.Min8Step > 0 && q.Min24Step > 0 && clearance >= 10)
                q.Rating = "A+";
            else if (two && fast >= 30 && slow >= 40 && cur.SepTicks >= 8 &&
                q.Min8Step >= -0.5 && q.Min24Step >= -0.5 && ev.Box50Ticks >= 0)
                q.Rating = "B";
            else
                q.Rating = "Marginal";
            return q;
        }
    }

    // Entry-time measurements only. No grades, future bars or simulation results.
    internal sealed class Ema8Review
    {
        public const string Header = "QualityV3,ReasonV3,PriorSwing,WickClearTicks,CloseClearTicks,Touches8_20,Touches24_20,ImpulseSec,ImpulseTicksPerSec,SetupSec,SecondsFromOpen";
        public string Rating = "Marginal", Reason = "History";
        public double? Prior, Wick, Body, Speed;
        public double ImpulseSec, SetupSec, SinceOpen;
        public int Touch8, Touch24;

        public void AppendCsv(StringBuilder sb)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture,
                ",{0},{1},{2:F4},{3:F2},{4:F2},{5},{6},{7:F3},{8:F3},{9:F3},{10:F3}",
                Rating, Reason, Prior, Wick, Body, Touch8, Touch24, ImpulseSec, Speed, SetupSec, SinceOpen);
        }

        private static double Extreme(Ema8BarSnap bar, int d)
        {
            return d > 0 ? bar.High : -bar.Low;
        }

        // Find the last confirmed two-sided pivot before the current drive.
        // Compare both the best wick and best close, through the confirmation bar.
        private void MeasureSwing(IList<Ema8BarSnap> bars, int i, int start, int d, double tick)
        {
            for (int k = start - 2; k >= Math.Max(2, start - 30); k--)
            {
                double peak = Extreme(bars[k], d);
                if (peak < Extreme(bars[k-2], d) || peak < Extreme(bars[k-1], d) ||
                    peak <= Extreme(bars[k+1], d) || peak <= Extreme(bars[k+2], d)) continue;
                Prior = d * peak;
                double best = Double.NegativeInfinity, close = Double.NegativeInfinity;
                for (int j = k + 1; j <= i; j++)
                {
                    best = Math.Max(best, Extreme(bars[j], d));
                    close = Math.Max(close, d * bars[j].Close);
                }
                Wick = (best - peak) / tick;
                Body = (close - peak) / tick;
                break;
            }
        }

        public static Ema8Review Measure(IList<Ema8BarSnap> bars, int i, int d, double tick,
            Ema8CandidateEval ev, int opening)
        {
            Ema8Review r = new Ema8Review();
            int start = i - ev.OppBars - 1;
            if (i < 20 || start < 3 || tick <= 0 || d == 0) return r;
            Ema8BarSnap cur = bars[i];
            Ema8Quality q = ev.Quality;
            DateTime open = cur.Time.Date.AddHours(opening / 100).AddMinutes(opening % 100);
            r.SinceOpen = (cur.Time - open).TotalSeconds;
            r.SetupSec = (cur.Time - bars[start].Time).TotalSeconds;
            r.ImpulseSec = (bars[start].Time - bars[start-3].Time).TotalSeconds;
            if (r.ImpulseSec > 0) r.Speed = q.Impulse / r.ImpulseSec;
            for (int k = i-20; k < i; k++)
            {
                Ema8BarSnap b = bars[k];
                if (b.Low <= b.Ema8 && b.High >= b.Ema8) r.Touch8++;
                if (b.Low <= b.Ema24 && b.High >= b.Ema24) r.Touch24++;
            }
            r.MeasureSwing(bars, i, start, d, tick);
            double fast = d * cur.Slope8, slow = d * cur.Slope24;
            bool flat = q.Min8Step < 0.20;
            bool crowded = r.Touch24 >= 10 && r.Touch8 >= 10;
            bool strongDrive = q.Impulse >= 12 && r.Speed >= 1 && q.Compression <= 1.5;
            bool weakSwing = ev.Box30Ticks <= 2 || r.Wick <= 2 || r.Body <= 0 ||
                (r.Body <= 2 && flat && !strongDrive);
            bool established = cur.SepTicks >= 10 && slow >= 50 && q.Min24Step >= 0.75;
            bool nearEight = cur.SepTicks >= 7.5 && fast >= 40 && slow >= 40 &&
                q.Min8Step > 0 && ev.Box50Ticks >= 8 && r.Body >= 4;
            bool aligned = fast >= 40 && slow >= 45 && q.Min8Step > 0 && q.Min24Step > 0;
            double clearance = Math.Min(ev.Box30Ticks, Math.Min(ev.Box50Ticks, ev.Box100Ticks));

            if (bars[start-3].Time < open) r.Reason = "PreOpenImpulse";
            else if (ev.OppBars == 3)
            {
                if (aligned && cur.SepTicks >= 10 && ev.Box30Ticks >= 10 && ev.Box50Ticks >= 10)
                    r.Rating = "Research";
                r.Reason = "ThreeBar";
            }
            else if (ev.OppBars != 2) r.Reason = "Pattern";
            else if (fast < 30 || slow < 40) r.Reason = "Slope";
            else if (cur.SepTicks < 8 && !nearEight) r.Reason = "Separation";
            else if (q.Min8Step < -0.5 || q.Min24Step <= 0) r.Reason = "Buckle";
            else if (weakSwing) r.Reason = "WeakSwing";
            else if (crowded && (cur.SepTicks < 10 || flat)) r.Reason = "Congestion";
            else if (flat && q.Compression >= 1.5 && !strongDrive && !established) r.Reason = "Flattening";
            else if (aligned && cur.SepTicks >= 10 && clearance >= 10 && q.Min8Step >= 0.5 &&
                q.Compression <= 1.5 && ev.Pen8Ticks <= 4 && !crowded && r.Body >= 4)
            {
                r.Rating = "A+";
                r.Reason = "BroadBreakout";
            }
            else if (aligned && (cur.SepTicks >= 10 || (cur.SepTicks >= 8.5 && fast >= 55)) &&
                ev.Box30Ticks >= 8 &&
                q.Min8Step >= 0.2 && q.Compression <= 2 && !crowded && r.Body >= 3)
            {
                r.Rating = "A";
                r.Reason = "LocalBreakout";
            }
            else
            {
                r.Rating = "B";
                r.Reason = nearEight && cur.SepTicks < 8 ? "NearEight" : flat ? (strongDrive ? "FastDrive" : "Flat8") :
                    !aligned ? "Slope" : crowded ? "Congestion" : "LimitedClearance";
            }
            return r;
        }
    }

    // Hypothetical single entries at the signal close. Stop/target prices are
    // independent of learned grades and of any daily recovery sizing.
    internal sealed class Ema8Replay
    {
        public const string Header = "ReplayV4,BlockedById,ExitTime,ExitTicks,ExitMs,FirstProfitMs,NextCloseMs,NextCloseMoveTicks,ExitBar,DelayProbeMs,ProbeCloseMs,ProbeMoveTicks,ReplayTargetTicks,TimingFlag";
        public string Status = "ReviewOnly";
        public int? BlockedBy, ExitBar, ProbeDelay, Target;
        public string TimingFlag;
        public double? ProbeMs, ProbeMove;
        public double? Ticks, ExitMs, FirstProfitMs, NextCloseMs, NextMove;
        public DateTime? ExitTime;

        public void AppendCsv(StringBuilder sb)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture,
                ",{0},{1},{2:yyyy-MM-dd HH:mm:ss.fff},{3:F2},{4:F0},{5:F0},{6:F0},{7:F2},{8},{9},{10:F0},{11:F2},{12},{13}",
                Status, BlockedBy, ExitTime, Ticks, ExitMs, FirstProfitMs, NextCloseMs, NextMove, ExitBar,
                ProbeDelay, ProbeMs, ProbeMove, Target, TimingFlag);
        }
    }

    internal sealed class Ema8Simulator
    {
        private readonly int delay, target;
        public Ema8Simulator(int probeMs, int targetTicks = 7)
        {
            delay = Math.Max(0, probeMs);
            target = Math.Max(1, targetTicks);
        }
        private Ema8LabelEntry active;
        private int count;

        public void Consider(Ema8LabelEntry e)
        {
            if (active != null)
            {
                e.Replay.Status = "Overlap";
                e.Replay.BlockedBy = active.Id;
                return;
            }
            if (e.Displacement.Research == null &&
                (e.Review.Rating == "Marginal" || e.Review.Rating == "Research")) return;
            active = e;
            count = 0;
            e.Replay.Status = "Open";
            e.Replay.ProbeDelay = delay;
            e.Replay.Target = target;
        }

        // Called before considering a new entry on the same closing bar.
        public bool Advance(Ema8BarSnap b, double tick, int end)
        {
            if (active == null) return false;
            Ema8Replay r = active.Replay;
            if (b.Time.Date != active.Time.Date || b.Time.Hour * 100 + b.Time.Minute >= end)
            {
                r.Status = "Unresolved";
                active = null;
                return true;
            }
            int d = active.Direction;
            double elapsed = (b.Time - active.Time).TotalMilliseconds;
            double move = d * (b.Close - active.Close) / tick;
            double best = d * ((d > 0 ? b.High : b.Low) - active.Close) / tick;
            double worst = d * ((d > 0 ? b.Low : b.High) - active.Close) / tick;
            if (++count == 1)
            {
                if (elapsed <= 0) r.TimingFlag = "NonAdvancingTimestamp";
                r.NextCloseMs = elapsed;
                r.NextMove = move;
            }
            // A close-time observation, never a synthetic fill at the requested delay.
            if (!r.ProbeMs.HasValue && elapsed >= delay)
            {
                r.ProbeMs = elapsed;
                r.ProbeMove = move;
            }
            if (!r.FirstProfitMs.HasValue && best > 0) r.FirstProfitMs = elapsed;
            if (worst <= -14 && best >= target) r.Status = "Ambiguous";
            else if (worst <= -14) { r.Status = "Stop"; r.Ticks = -14; }
            else if (best >= target) { r.Status = "Target"; r.Ticks = target; }
            else if (r.FirstProfitMs.HasValue && move >= 0 && d * (b.Close - b.Open) < 0)
            {
                r.Status = "Opposite";
                r.Ticks = move;
            }
            else return false;
            r.ExitTime = b.Time;
            r.ExitMs = elapsed;
            r.ExitBar = count;
            active = null;
            return true;
        }
    }

    internal static class RangeBarEma8LabelerEngine
    {
        public const int RequiredHistoryBars = 120;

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

        public static int BarColor(Ema8BarSnap b)
        {
            if (b.Close > b.Open) return 1;
            if (b.Close < b.Open) return -1;
            if (b.High > b.Low)
                return (b.Close - b.Low) > (b.High - b.Close) ? 1 : -1;
            return 0;
        }

        public static Ema8CandidateEval Evaluate(IList<Ema8BarSnap> hist, int idx, double tickSize, Ema8CandidateConfig cfg)
        {
            Ema8CandidateEval ev = new Ema8CandidateEval();
            if (idx < RequiredHistoryBars - 1 || tickSize <= 0) return ev;

            Ema8BarSnap cur = hist[idx];
            int dir = cur.Ema8 > cur.Ema24 ? 1 : (cur.Ema8 < cur.Ema24 ? -1 : 0);
            ev.DefaultDirection = dir != 0 ? dir : BarColor(cur);
            if (dir == 0 || BarColor(cur) != dir) return ev;
            if (!InWindow(cur.Time, cfg.StartTime, cfg.EndTime)) return ev;

            if (dir * cur.Slope8 < cfg.Min8SlopeDegrees) return ev;
            if (dir * cur.Slope24 < cfg.Min24SlopeDegrees) return ev;
            if (cur.SepTicks < cfg.MinSepTicks) return ev;

            ev = ComputeFeatures(hist, idx, dir, tickSize, cfg.StartTime);
            if (ev.OppBars < 1 || ev.OppBars > 3) return ev;
            if (ev.Gap8Ticks > 1.0 || ev.Pen8Ticks > 5.5) return ev;
            bool closeOk = dir > 0 ? cur.Close >= cur.Ema8 : cur.Close <= cur.Ema8;
            if (!closeOk) return ev;
            if (ev.Run24Bars < cfg.MinRun24Bars) return ev;

            // V4 research uses local clearance. Keep the V3 flags for the comparison study.
            ev.Displacement.Research = ev.Displacement.Classify(cur, ev);
            if (ev.OppBars == 1 || ev.Box50Ticks < cfg.MinBox50Ticks) return ev;

            if (ev.OppBars == 3)
            {
                ev.IsResearch = ev.Review.Rating == "Research";
                return ev;
            }
            ev.IsCandidate = true;
            ev.Direction = dir;
            return ev;
        }

        public static Ema8CandidateEval ComputeFeatures(IList<Ema8BarSnap> hist, int idx, int dir, double tickSize, int opening)
        {
            Ema8CandidateEval ev = new Ema8CandidateEval();
            ev.Direction = dir;
            ev.DefaultDirection = dir;
            if (idx < 0 || idx >= hist.Count || dir == 0 || tickSize <= 0) return ev;

            Ema8BarSnap cur = hist[idx];
            ev.Gap8Ticks = (dir > 0 ? cur.Low - cur.Ema8 : cur.Ema8 - cur.High) / tickSize;
            ev.Pen8Ticks = -ev.Gap8Ticks;

            int sepStart = Math.Max(0, idx - 6);
            double maxSep = 0.0;
            for (int k = sepStart; k <= idx; k++)
                if (hist[k].SepTicks > maxSep) maxSep = hist[k].SepTicks;
            ev.MaxSep6Ticks = maxSep;

            int opp = 0;
            for (int k = idx - 1; k >= 0 && opp < 10; k--)
            {
                if (BarColor(hist[k]) == -dir) opp++;
                else break;
            }
            ev.OppBars = opp;

            int pkIdx = FindSwingExtreme(hist, idx, dir);
            ev.Box30Ticks = BoxMarginTicks(hist, idx, pkIdx, dir, 30, tickSize);
            ev.Box50Ticks = BoxMarginTicks(hist, idx, pkIdx, dir, 50, tickSize);
            ev.Box100Ticks = BoxMarginTicks(hist, idx, pkIdx, dir, 100, tickSize);

            int run = 0;
            for (int k = idx; k >= 0 && run < 100; k--)
            {
                bool onSide = dir > 0 ? hist[k].Low > hist[k].Ema24 : hist[k].High < hist[k].Ema24;
                if (onSide) run++;
                else break;
            }
            ev.Run24Bars = run;
            // Only use bars through the confirmation close.
            ev.Quality = Ema8Quality.Measure(hist, idx, dir, tickSize, pkIdx, ev);
            ev.Review = Ema8Review.Measure(hist, idx, dir, tickSize, ev, opening);
            ev.Displacement = Ema8Displacement.Measure(hist, idx, dir, tickSize, opp);
            return ev;
        }

        private static int FindSwingExtreme(IList<Ema8BarSnap> hist, int endExclusive, int dir)
        {
            int start = Math.Max(0, endExclusive - 14);
            if (start >= endExclusive) return Math.Max(0, endExclusive - 1);
            int best = start;
            for (int k = start + 1; k < endExclusive; k++)
            {
                if (dir > 0) { if (hist[k].High >= hist[best].High) best = k; }
                else { if (hist[k].Low <= hist[best].Low) best = k; }
            }
            return best;
        }

        private static double BoxMarginTicks(IList<Ema8BarSnap> hist, int idx, int pkIdx, int dir, int lookback, double tickSize)
        {
            int boxEnd = idx - 10;
            int boxStart = boxEnd - lookback;
            if (boxStart < 0 || boxEnd <= boxStart || pkIdx < 0) return -999.0;

            if (dir > 0)
            {
                double hi = hist[boxStart].High;
                for (int k = boxStart + 1; k < boxEnd; k++)
                    if (hist[k].High > hi) hi = hist[k].High;
                return (hist[pkIdx].High - hi) / tickSize;
            }
            else
            {
                double lo = hist[boxStart].Low;
                for (int k = boxStart + 1; k < boxEnd; k++)
                    if (hist[k].Low < lo) lo = hist[k].Low;
                return (lo - hist[pkIdx].Low) / tickSize;
            }
        }
    }
}
