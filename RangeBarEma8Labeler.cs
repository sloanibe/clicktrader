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
    // Grade either in chat by referencing box IDs (then Alt+R + Click to sync),
    // or directly on the chart:
    //   Hold Alt+A + Left-Click near candidate -> mark GOOD (Green)
    //   Hold Alt+S + Left-Click near candidate -> mark BAD  (Red)
    //   Hold Alt+D + Left-Click on any bar     -> mark MISSED (Cyan)
    //   Hold Alt+U + Left-Click near mark      -> undo grade / remove MISSED
    //   Hold Alt+R + Left-Click anywhere       -> reload grades/boxes edited in CSV/chat
    //
    // Saves automatically to C:\rangebar_diagnostics\ema8_feedback\Ema8Feedback_<Contract>.csv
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
        [Input] public bool ShowUngraded { get; set; }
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
        private int m_LastClosedBar;
        private int m_FirstCompletedBar;
        private int m_LastCompletedBar;
        private bool m_InitialExportDone;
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

            Ema8CandidateConfig cfg = BuildConfig();
            Ema8CandidateEval eval = RangeBarEma8LabelerEngine.Evaluate(m_RollingHistory, histIdx, m_TickSize, cfg);

            if (eval.IsCandidate)
            {
                Ema8LabelEntry entry = BuildEntryFromSnap(snap, eval.Direction, eval, Ema8EntrySource.AutoCandidate);
                if (hasSaved)
                {
                    entry.Id = saved.Id;
                    entry.Label = saved.Label;
                    entry.Notes = saved.Notes;
                    entry.UpdatedAt = saved.UpdatedAt;
                }
                if (entry.Id <= 0) entry.Id = AllocateNextId();
                m_EntriesByBar[barIndex] = entry;
            }
            else if (hasSaved && (saved.Label != Ema8LabelState.Ungraded || saved.Source == Ema8EntrySource.UserMissed))
            {
                // Preserve previously saved MISSED marks (or prior GOOD/BAD marks if inputs tightened)
                int dir = saved.Direction != 0 ? saved.Direction : eval.DefaultDirection;
                Ema8CandidateEval features = RangeBarEma8LabelerEngine.ComputeFeatures(m_RollingHistory, histIdx, dir, m_TickSize);
                Ema8EntrySource src = saved.Source == Ema8EntrySource.UserMissed
                    ? Ema8EntrySource.UserMissed
                    : Ema8EntrySource.AutoCandidate;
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
                PublishDrawings();
                if (!m_InitialExportDone)
                {
                    m_InitialExportDone = true;
                    SaveFeedbackCsv(false);
                }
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
                ? RangeBarEma8LabelerEngine.ComputeFeatures(window, window.Count - 1, dir, m_TickSize)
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
                else if (pg.Label != Ema8LabelState.Ungraded || pg.Source == Ema8EntrySource.UserMissed)
                {
                    Ema8BarSnap bar = m_CompletedBars[barIndex];
                    List<Ema8BarSnap> window = BuildWindowEndingAt(barIndex, 130);
                    int dir = pg.Direction != 0 ? pg.Direction : (bar.Ema8 >= bar.Ema24 ? 1 : -1);
                    Ema8CandidateEval features = window.Count > 0
                        ? RangeBarEma8LabelerEngine.ComputeFeatures(window, window.Count - 1, dir, m_TickSize)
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

        private Ema8LabelEntry FindNearestEntry(int barIndex, int tolerance)
        {
            Ema8LabelEntry exact;
            if (m_EntriesByBar.TryGetValue(barIndex, out exact)) return exact;

            for (int dist = 1; dist <= tolerance; dist++)
            {
                Ema8LabelEntry left;
                if (m_EntriesByBar.TryGetValue(barIndex - dist, out left)) return left;
                Ema8LabelEntry right;
                if (m_EntriesByBar.TryGetValue(barIndex + dist, out right)) return right;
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
            return Path.GetFullPath(Path.Combine(FeedbackDirectory, "Ema8Feedback_" + tag + ".csv"));
        }

        private static string MakeFingerprint(DateTime time, double o, double h, double l, double c)
        {
            return String.Format(CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd HH:mm:ss.fff}|{1:F4}|{2:F4}|{3:F4}|{4:F4}", time, o, h, l, c);
        }

        private void LoadExistingGrades()
        {
            if (String.IsNullOrEmpty(m_CsvPath) || !File.Exists(m_CsvPath)) return;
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
                        string[] p = line.Split(',');
                        if (p.Length <= Math.Max(iC, Math.Max(iLbl, iSrc))) continue;

                        Ema8LabelState lbl = ParseLabel(p[iLbl]);
                        int parsedId = 0;
                        if (iId >= 0 && iId < p.Length)
                            int.TryParse(p[iId].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedId);
                        if (parsedId > maxId) maxId = parsedId;

                        Ema8EntrySource src = p[iSrc].Trim().Equals("UserMissed", StringComparison.OrdinalIgnoreCase)
                            ? Ema8EntrySource.UserMissed
                            : Ema8EntrySource.AutoCandidate;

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
                    "Box30Ticks,Box50Ticks,Box100Ticks,Run24Bars,BarDurationSec,UpdatedAt,Notes");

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
                    string safeNotes = SanitizeNotes(e.Notes);

                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "{0},{1},{2},{3:yyyy-MM-dd HH:mm:ss.fff},{4},{5},{6},{7:F4},{8:F4},{9:F4},{10:F4},{11:F2}," +
                        "{12:F4},{13:F4},{14:F2},{15:F2},{16:F2},{17:F2},{18:F2},{19:F2},{20}," +
                        "{21:F2},{22:F2},{23:F2},{24},{25:F2},{26},{27}",
                        e.Id, m_ContractName, e.BarIndex, e.Time,
                        e.Direction > 0 ? "Long" : "Short",
                        FormatLabel(e.Label),
                        e.Source == Ema8EntrySource.UserMissed ? "UserMissed" : "AutoCandidate",
                        e.Open, e.High, e.Low, e.Close, e.RangeTicks,
                        e.Ema8, e.Ema24, e.Slope8, e.Slope24, e.SepTicks, e.MaxSep6Ticks,
                        e.Gap8Ticks, e.Pen8Ticks, e.OppBars,
                        e.Box30Ticks, e.Box50Ticks, e.Box100Ticks, e.Run24Bars, e.BarDurationSec, upd, safeNotes);
                    sb.AppendLine();
                }

                tmp = m_CsvPath + ".tmp";
                File.WriteAllText(tmp, sb.ToString());
                if (File.Exists(m_CsvPath)) File.Replace(tmp, m_CsvPath, null);
                else File.Move(tmp, m_CsvPath);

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

        private static string SanitizeNotes(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            return text.Replace(",", ";").Replace("\r", " ").Replace("\n", " ").Trim();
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

                if (!ShowUngraded && e.Label == Ema8LabelState.Ungraded) continue;

                DrawMark dm = new DrawMark();
                dm.Id = e.Id;
                dm.BarIndex = e.BarIndex;
                dm.Direction = e.Direction;
                dm.Label = e.Label;
                dm.AnchorPrice = e.Direction > 0
                    ? e.Low - 1.5 * m_TickSize
                    : e.High + 1.5 * m_TickSize;
                marks.Add(dm);
            }

            string hudLine1 = String.Format(
                "EMA8 LABELER  |  GOOD: {0}   BAD: {1}   MISSED: {2}   LEFT: {3}   |   Chat IDs + Alt+R=Sync   (or Alt+A/S/D/U+Click)",
                cGood, cBad, cMissed, cLeft);
            m_Drawer.Publish(marks.ToArray(), ShowHud, hudLine1, m_LastActionText ?? "");
            if (m_Registered) ChartCustomDraw.ReDraw();
        }

        protected override void Destroy()
        {
            if (m_InitialExportDone) SaveFeedbackCsv(false);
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
        UserMissed = 1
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
        public double BarDurationSec;
        public DateTime UpdatedAt;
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

            ev = ComputeFeatures(hist, idx, dir, tickSize);
            if (ev.OppBars != 2) return ev;
            if (ev.Gap8Ticks > 1.0 || ev.Pen8Ticks > 5.5) return ev;
            bool closeOk = dir > 0 ? cur.Close >= cur.Ema8 : cur.Close <= cur.Ema8;
            if (!closeOk) return ev;
            if (ev.Box50Ticks < cfg.MinBox50Ticks) return ev;
            if (ev.Run24Bars < cfg.MinRun24Bars) return ev;

            ev.IsCandidate = true;
            ev.Direction = dir;
            return ev;
        }

        public static Ema8CandidateEval ComputeFeatures(IList<Ema8BarSnap> hist, int idx, int dir, double tickSize)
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
