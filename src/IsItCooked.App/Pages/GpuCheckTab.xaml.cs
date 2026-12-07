// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using IsItCooked.Services;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxButton = Wpf.Ui.Controls.MessageBoxButton;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace IsItCooked.Pages
{
    /// <summary>
    /// Tests &gt; GPU. Start and Stop a check (it keeps recording on other pages: <see cref="SensorService.CurrentGpuCheck"/>),
    /// then its result, the past checks and the compare view. Files are read and worked out on background threads.
    /// </summary>
    public partial class GpuCheckTab : UserControl
    {
        static readonly CultureInfo En = CultureInfo.InvariantCulture;
        AppState State { get { return AppState.Current; } }
        SensorService Sensors { get { return AppState.Current.Sensors; } }

        // Recording.
        readonly DispatcherTimer startWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        DateTime startClicked;
        bool starting, stopping;

        // What's on screen.
        Shown shown;                     // one check, or null
        GpuCheckComparison comparison;   // two checks, or null
        GpuCheckResult comparedOlder, comparedNewer;
        GpuCheckFile opened;             // a file someone sent (Open file...): read-only, never in the list
        int request;                     // the latest load: older background results are dropped
        bool picking;                    // the compare pickers are being filled in code
        bool shownLatest;                // the newest check was shown once, when the tab first had one

        // Past checks.
        List<CheckRow> rows = new List<CheckRow>();
        /// <summary>Each check's main verdict (null when it couldn't be read), by <see cref="CheckKey"/>. Read once per check.</summary>
        readonly Dictionary<string, GpuVerdict> mains = new Dictionary<string, GpuVerdict>();
        bool filling, fillAgain;

        public GpuCheckTab()
        {
            InitializeComponent();
            GameTile.ToolTip = "Seconds with the game in front, or GPU load " + GpuCheck.CountedLoad.ToString("0", En) + "%+";
            Sensors.GpuCheckUpdated += r => ShowProgress();
            Sensors.GpuCheckFinished += OnFinished;
            State.GpuChecksChanged += OnChecksChanged;
            State.OpenGpuCheckRequested += path => OpenSaved(path);
            startWait.Tick += (s, e) => StartTimedOut();
            // A check started earlier keeps recording on other pages; a check saved from the command line shows up here.
            Loaded += (s, e) => { ShowProgress(); State.ReloadGpuChecks(); };
            ShowList();
            ShowLatestOnce();
        }

        // ---- recording ----

        void Start_Click(object sender, RoutedEventArgs e)
        {
            string note = OneLine(NoteBox.Text);
            if (!Sensors.StartGpuCheck(note)) return;
            starting = true; stopping = false;
            startClicked = DateTime.Now;
            startWait.Start();
            Say(null);
            ShowProgress();
        }

        void Stop_Click(object sender, RoutedEventArgs e)
        {
            stopping = true;
            Sensors.StopGpuCheck();
            ShowProgress();
        }

        /// <summary>Starting reads the PC for a few seconds; if no check appears, SensorService has said why in the status line.</summary>
        void StartTimedOut()
        {
            if (Sensors.CurrentGpuCheck != null || !starting) { startWait.Stop(); return; }
            if ((DateTime.Now - startClicked).TotalSeconds < 30) return;
            startWait.Stop();
            starting = false;
            ShowProgress();
        }

        void ShowProgress()
        {
            var r = Sensors.CurrentGpuCheck;
            if (r != null) { starting = false; startWait.Stop(); }
            bool running = r != null, busy = running || starting;
            StartButton.IsEnabled = !busy;
            StopButton.IsEnabled = running && !stopping;
            NoteBox.IsEnabled = !busy;   // the note goes in at Start; afterwards it's changed with the Note button
            Live.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (!busy) return;
            if (!running)
            {
                ElapsedTile.Show(Tile("Elapsed", "Starting...", "", Tone.Muted));
                GameTile.Show(Tile("Game time", "-", "", Tone.Muted));
                LoadTile.Show(Tile("GPU load", "-", "", Tone.Muted));
                TempTile.Show(Tile("Temperature", "-", "", Tone.Muted));
                return;
            }
            var p = r.Progress;
            ElapsedTile.Show(Tile("Elapsed", Clock(p.Elapsed), stopping ? "Stopping..." : "of " + Clock(TimeSpan.FromSeconds(GpuCheck.MaxSeconds)), Tone.Normal));
            GameTile.Show(Tile("Game time", Clock(TimeSpan.FromSeconds(p.CountedSeconds)), "", Tone.Normal));
            LoadTile.Show(p.Load.HasValue ? Tile("GPU load", p.Load.Value.ToString("0", En) + "%", "", Tone.Normal) : Tile("GPU load", "-", "", Tone.Muted));
            TempTile.Show(p.TempC.HasValue ? Tile("Temperature", p.TempC.Value.ToString("0", En) + " °C", "", Tone.Normal) : Tile("Temperature", "-", "", Tone.Muted));
        }

        void OnFinished(GpuCheckRecorder r, string path)
        {
            starting = stopping = false;
            ShowProgress();
            if (r == null) return;
            if (r.TooShort) { Say("Too short. Play for 5+ min."); return; }   // the note stays, for the next try
            NoteBox.Text = "";
            var file = r.ToFile();
            if (path != null && string.IsNullOrEmpty(file.Info.Path)) file.Info.Path = path;
            Say(path == null ? "Not saved." : null);
            Show(() => file, null);   // AppState reads the list again
        }

        /// <summary>The line under the toolbar: "Too short. Play for 5+ min.", or nothing.</summary>
        void Say(string text)
        {
            Message.Text = text ?? "";
            MessageRow.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---- one check ----

        /// <summary>A check worked out, with the earlier check of the same game and the line saying what changed.</summary>
        sealed class Shown
        {
            public GpuCheckResult Result, Before;
            public string Stats = "", Vs = "";
        }

        /// <summary>Works out a check and its "vs last check" line (background thread).</summary>
        static Shown Prepare(GpuCheckResult r, List<GpuCheckInfo> all, List<SystemChange> changes)
        {
            var s = new Shown { Result = r, Stats = GpuCheck.StatsLine(r.Stats) ?? "" };
            var before = GpuCheckCompare.Previous(r.Info, all);
            if (before == null || SamePath(before.Path, r.Info.Path)) return s;
            var file = GpuCheckStore.Load(before.Path);
            if (file == null) return s;
            s.Before = GpuCheck.Analyze(file);
            s.Vs = GpuCheckCompare.Line(GpuCheckCompare.Compare(s.Before, r, changes)) ?? "";
            return s;
        }

        /// <summary>Reads (<paramref name="read"/>, on a background thread) and shows a check; <paramref name="failed"/> is said when it can't be read.</summary>
        void Show(Func<GpuCheckFile> read, string failed, bool scroll = false)
        {
            int token = ++request;
            var all = State.GpuChecks;
            var changes = State.Changes;
            GpuCheckFile file = null;
            Shown s = null;
            State.Background("Reading GPU check", () =>
            {
                file = read();
                if (file != null) s = Prepare(GpuCheck.Analyze(file), all, changes);
            }, ok =>
            {
                if (token != request) return;
                if (!ok || s == null) { if (failed != null) State.Status = failed; return; }
                if (file.Info.ReadOnly) opened = file;
                ShowResult(s);
                if (scroll) ScrollTo(ResultView);
            });
        }

        void OpenSaved(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            Show(() => GpuCheckStore.Load(path), "Couldn't read this check", scroll: true);
        }

        /// <summary>The newest check, once, when the tab first has one, so the last result is there without a click.</summary>
        void ShowLatestOnce()
        {
            var latest = State.LatestGpuCheck;
            if (shownLatest || latest == null) return;
            shownLatest = true;
            if (shown != null || comparison != null || request > 0) return;
            int token = ++request;
            var all = State.GpuChecks;
            var changes = State.Changes;
            Shown s = null;
            State.Background(null, () => s = Prepare(latest, all, changes), ok =>
            {
                if (token == request && ok && s != null) ShowResult(s);
            });
        }

        void ShowResult(Shown s)
        {
            var r = s.Result;
            var info = r.Info;
            shown = s;
            comparison = null;
            if (!info.ReadOnly && !string.IsNullOrEmpty(info.Path)) mains[CheckKey(info)] = r.Main;
            CompareView.Visibility = Visibility.Collapsed;
            ResultView.Visibility = Visibility.Visible;
            ShowHeader(info);

            StatsText.Text = s.Stats;
            StatsText.Visibility = s.Stats.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Verdicts.Findings = r.Verdicts;
            NoVerdicts.Visibility = r.Verdicts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            VsRow.Visibility = s.Before != null ? Visibility.Visible : Visibility.Collapsed;
            if (s.Before != null)
                VsText.Text = "vs " + Dates.Short(s.Before.Info.Start, DateTime.Now) + ": " + (s.Vs.Length > 0 ? s.Vs : "Same");
            Charts.Show(r);
            MarkShown();
        }

        /// <summary>The result's title and the line under it. Changing a note updates only this, so a compare stays open.</summary>
        void ShowHeader(GpuCheckInfo info)
        {
            ReadOnlyIcon.Visibility = info.ReadOnly ? Visibility.Visible : Visibility.Collapsed;
            ResultTitle.Text = When(info.Start) + (string.IsNullOrWhiteSpace(info.Game) ? "" : " · " + info.Game.Trim());
            // Someone else's file: say so, and which card it's from. The note is shown as plain text, never run or opened.
            var sub = new List<string>();
            if (info.ReadOnly) { sub.Add("Opened file"); if (!string.IsNullOrWhiteSpace(info.Gpu)) sub.Add(info.Gpu.Trim()); }
            if (!string.IsNullOrWhiteSpace(info.Note)) sub.Add(OneLine(info.Note));
            ResultSub.Text = string.Join(" · ", sub);
            ResultSub.Visibility = sub.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(ResultTitle, (info.ReadOnly ? "Opened file: " : "GPU check ") + ResultTitle.Text);
        }

        void HideResult()
        {
            shown = null;
            ResultView.Visibility = Visibility.Collapsed;
            MarkShown();
        }

        void VsCompare_Click(object sender, RoutedEventArgs e)
        {
            if (shown != null && shown.Before != null) Compare(shown.Before.Info, shown.Result.Info);
        }

        // ---- past checks ----

        void OnChecksChanged()
        {
            ShowList();
            var all = State.GpuChecks;
            // The check on screen was deleted: take it away.
            if (shown != null && !shown.Result.Info.ReadOnly && !string.IsNullOrEmpty(shown.Result.Info.Path) && !all.Any(i => SamePath(i.Path, shown.Result.Info.Path)))
                HideResult();
            if (comparison != null && (Gone(comparedOlder, all) || Gone(comparedNewer, all))) CloseCompare();
            else if (comparison != null) FillPickers(comparedOlder.Info, comparedNewer.Info);
            ShowLatestOnce();
        }

        static bool Gone(GpuCheckResult r, List<GpuCheckInfo> all)
        {
            return r != null && !r.Info.ReadOnly && !all.Any(i => SamePath(i.Path, r.Info.Path));
        }

        void ShowList()
        {
            var list = State.GpuChecks ?? new List<GpuCheckInfo>();
            // The same checks (a pin or a note changed): update the rows in place, so the focused button keeps the focus.
            if (rows.Select(r => r.Info.Path).SequenceEqual(list.Select(i => i.Path), StringComparer.OrdinalIgnoreCase))
                for (int i = 0; i < rows.Count; i++) rows[i].Update(list[i]);
            else
            {
                rows = list.Select(i => new CheckRow(i)).ToList();
                CheckList.ItemsSource = rows;
            }
            foreach (var row in rows) { GpuVerdict v; if (mains.TryGetValue(row.Key, out v)) row.SetVerdict(v); }
            NoChecks.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ClearButton.IsEnabled = rows.Count > 0;
            MarkShown();
            FillVerdicts();
        }

        /// <summary>The main verdict of each check not yet read: the list holds headers only.</summary>
        void FillVerdicts()
        {
            if (filling) { fillAgain = true; return; }
            var todo = rows.Where(r => !mains.ContainsKey(r.Key)).Select(r => r.Info).ToList();
            if (todo.Count == 0) return;
            filling = true;
            var found = new Dictionary<string, GpuVerdict>();
            State.Background(null, () =>
            {
                foreach (var info in todo)
                {
                    GpuVerdict main = null;
                    try { var f = GpuCheckStore.Load(info.Path); if (f != null) main = GpuCheck.Analyze(f).Main; } catch { }
                    found[CheckKey(info)] = main;
                }
            }, ok =>
            {
                filling = false;
                foreach (var kv in found) mains[kv.Key] = kv.Value;
                foreach (var row in rows) { GpuVerdict v; if (mains.TryGetValue(row.Key, out v)) row.SetVerdict(v); }
                if (fillAgain) { fillAgain = false; FillVerdicts(); }
            });
        }

        /// <summary>Highlights the rows of the check (or the two checks) on screen.</summary>
        void MarkShown()
        {
            var paths = new List<string>();
            if (comparison != null) { paths.Add(comparedOlder.Info.Path); paths.Add(comparedNewer.Info.Path); }
            else if (shown != null && ResultView.Visibility == Visibility.Visible) paths.Add(shown.Result.Info.Path);
            foreach (var row in rows) row.IsShown = paths.Any(p => SamePath(p, row.Info.Path));
        }

        static CheckRow RowOf(object sender)
        {
            var fe = sender as FrameworkElement;
            return fe == null ? null : fe.DataContext as CheckRow;
        }

        void RowOpen_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row != null) OpenSaved(row.Info.Path);
        }

        /// <summary>This check and the one before it of the same game; else the one next to it in the list, or the opened file.</summary>
        void RowCompare_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            var all = State.GpuChecks;
            int i = all.FindIndex(x => SamePath(x.Path, row.Info.Path));
            var other = GpuCheckCompare.Previous(row.Info, all);
            if (other == null && i >= 0 && i + 1 < all.Count) other = all[i + 1];
            if (other == null && i > 0) other = all[i - 1];
            if (other == null && opened != null) other = opened.Info;
            if (other == null) { State.Status = "No other check"; return; }
            Compare(other, row.Info);
        }

        void RowPin_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            string path = row.Info.Path;
            bool pin = !row.Info.Pinned, done = false;
            State.Background(pin ? "Pinning" : "Unpinning", () => done = GpuCheckStore.SetPinned(path, pin),
                ok => State.ReloadGpuChecks(ok && done ? null : "Couldn't change this check"));
        }

        async void RowNote_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            string note = await AskNote(row.Info.Note);
            if (note == null) return;
            string path = row.Info.Path;
            bool done = false;
            State.Background("Saving the note", () => done = GpuCheckStore.SetNote(path, note), ok =>
            {
                bool saved = ok && done;
                if (saved && shown != null && SamePath(shown.Result.Info.Path, path)) { shown.Result.Info.Note = note; ShowHeader(shown.Result.Info); }
                State.ReloadGpuChecks(saved ? null : "Couldn't change this check");
            });
        }

        void RowExport_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            string path = row.Info.Path, copy = null;
            State.Background("Exporting", () => copy = GpuCheckStore.Export(path), ok =>
            {
                State.Status = ok && copy != null ? "Saved to " + copy : "Couldn't export this check";
            });
        }

        async void RowDelete_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            if (!await Dialogs.Confirm("Delete this check?", row.Title + (row.Info.Pinned ? " (pinned)" : ""), "Delete", "Cancel", safe: true)) return;
            string path = row.Info.Path;
            bool done = false;
            State.Background("Deleting", () => done = GpuCheckStore.Delete(path),
                ok => State.ReloadGpuChecks(ok && done ? null : "Couldn't delete this check"));
        }

        async void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            var all = State.GpuChecks;
            int n = all.Count, pinned = all.Count(i => i.Pinned);
            if (n == 0) return;
            string which = pinned == 0 ? "." : pinned == n ? (n == 1 ? ". It's pinned." : ", all pinned.") : ", including " + pinned + " pinned.";
            if (!await Dialogs.Confirm("Clear all GPU checks?", "Deletes " + Dates.Count(n, "check") + which, "Delete all", "Cancel", safe: true)) return;
            int deleted = 0;
            State.Background("Deleting", () => deleted = GpuCheckStore.ClearAll(),
                ok => State.ReloadGpuChecks(ok && deleted > 0 ? "Deleted " + Dates.Count(deleted, "check") : "Couldn't delete the checks"));
        }

        /// <summary>A check file someone sent: shown read-only, never added to the list. The picker only reads.</summary>
        void OpenFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Open file",
                Filter = "GPU checks (*.csv)|*.csv|All files (*.*)|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                CheckFileExists = true,
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            string path = dlg.FileName;
            Show(() =>
            {
                var f = GpuCheckStore.Open(path);
                if (f != null) f.Info.ReadOnly = true;
                return f;
            }, "Not a GPU check: " + Path.GetFileName(path), scroll: true);
        }

        /// <summary>Asks for a check's note, in the app's dialog style. Null when cancelled; empty removes the note.</summary>
        async Task<string> AskNote(string current)
        {
            var box = new TextBox { Text = current ?? "", MaxLength = 120, Width = 380, PlaceholderText = "Mirage, high settings", ClearButtonEnabled = false };
            AutomationProperties.SetName(box, "Note");
            var dlg = new MessageBox
            {
                Title = "Note",
                Content = box,
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel",
                Owner = Window.GetWindow(this),
                ShowInTaskbar = false,
            };
            AutomationProperties.SetName(dlg, "Note");
            box.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                dlg.TemplateButtonCommand.Execute(MessageBoxButton.Primary);
            };
            dlg.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            var result = await dlg.ShowDialogAsync(true, CancellationToken.None);
            return result == MessageBoxResult.Primary ? OneLine(box.Text) : null;
        }

        // ---- compare ----

        /// <summary>Compares two checks, the older first.</summary>
        void Compare(GpuCheckInfo a, GpuCheckInfo b)
        {
            if (a == null || b == null || Same(a, b)) { RevertPickers(); return; }
            if (b.Start < a.Start) { var t = a; a = b; b = t; }
            FillPickers(a, b);
            int token = ++request;
            var changes = State.Changes;
            var friend = opened;
            GpuCheckResult older = null, newer = null;
            GpuCheckComparison c = null;
            State.Background("Comparing GPU checks", () =>
            {
                older = Read(a, friend);
                newer = Read(b, friend);
                if (older != null && newer != null) c = GpuCheckCompare.Compare(older, newer, changes);
            }, ok =>
            {
                if (token != request) return;
                if (!ok || c == null) { State.Status = "Couldn't read these checks"; RevertPickers(); return; }
                ShowComparison(c, older, newer);
                ScrollTo(CompareView);
            });
        }

        /// <summary>A check worked out: the opened file from memory, a saved one from its file (background thread).</summary>
        static GpuCheckResult Read(GpuCheckInfo info, GpuCheckFile friend)
        {
            if (info.ReadOnly) return friend != null ? GpuCheck.Analyze(friend) : null;   // only one file is open at a time
            var f = GpuCheckStore.Load(info.Path);
            return f == null ? null : GpuCheck.Analyze(f);
        }

        void ShowComparison(GpuCheckComparison c, GpuCheckResult older, GpuCheckResult newer)
        {
            comparison = c;
            comparedOlder = older;
            comparedNewer = newer;
            ResultView.Visibility = Visibility.Collapsed;
            CompareView.Visibility = Visibility.Visible;
            OlderColumn.Header = ColumnName(older.Info, newer.Info);
            NewerColumn.Header = ColumnName(newer.Info, older.Info);

            var notes = (c.Notes ?? new List<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            CompareNotes.ItemsSource = notes;
            CompareNotes.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var stats = (c.Stats ?? new List<GpuStatChange>()).Select(s => new StatRow(s)).ToList();
            StatTable.ItemsSource = stats;
            StatTable.Visibility = stats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var verdicts = (c.Verdicts ?? new List<GpuVerdictChange>()).Select(v => new VerdictRow(v)).ToList();
            VerdictChanges.ItemsSource = verdicts;
            VerdictChanges.Visibility = verdicts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var between = (c.Between ?? new List<string>()).Where(b => !string.IsNullOrWhiteSpace(b)).ToList();
            BetweenList.ItemsSource = between;
            BetweenPanel.Visibility = between.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            CompareCharts.Show(older, newer);
            MarkShown();
        }

        /// <summary>Both pickers: every saved check, and the opened file first when there is one.</summary>
        void FillPickers(GpuCheckInfo older, GpuCheckInfo newer)
        {
            var items = new List<PickItem>();
            if (opened != null) items.Add(new PickItem(opened.Info));
            items.AddRange(State.GpuChecks.Select(i => new PickItem(i)));
            foreach (var x in new[] { older, newer })
                if (x != null && !items.Any(p => p.Is(x))) items.Add(new PickItem(x));
            picking = true;
            OlderPick.ItemsSource = items;
            NewerPick.ItemsSource = items;
            OlderPick.SelectedItem = items.FirstOrDefault(p => p.Is(older));
            NewerPick.SelectedItem = items.FirstOrDefault(p => p.Is(newer));
            picking = false;
        }

        /// <summary>Puts the pickers back to the two checks on screen (the pick was the same check twice, or couldn't be read).</summary>
        void RevertPickers()
        {
            if (comparison == null) return;
            // After the picker's own selection change has finished.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (comparison != null) FillPickers(comparedOlder.Info, comparedNewer.Info);
            }));
        }

        void Pick_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (picking) return;
            var a = OlderPick.SelectedItem as PickItem;
            var b = NewerPick.SelectedItem as PickItem;
            if (a != null && b != null) Compare(a.Info, b.Info);
        }

        void CloseCompare_Click(object sender, RoutedEventArgs e) { CloseCompare(); }

        void CloseCompare()
        {
            comparison = null;
            comparedOlder = comparedNewer = null;
            CompareView.Visibility = Visibility.Collapsed;
            if (shown != null) ResultView.Visibility = Visibility.Visible;
            MarkShown();
        }

        // ---- helpers ----

        /// <summary>Scrolls the page so the top of <paramref name="e"/> shows, once it's laid out.</summary>
        void ScrollTo(FrameworkElement e)
        {
            // A rectangle as tall as the view: the top lands at the top whichever way the page scrolls.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                e.BringIntoView(new Rect(0, 0, Math.Max(1, e.ActualWidth), Math.Max(1, Math.Min(e.ActualHeight, Scroller.ViewportHeight))))));
        }

        static TileState Tile(string label, string value, string sub, Tone tone)
        {
            return new TileState { Label = label, Value = value, Sub = sub ?? "", Tone = tone };
        }

        /// <summary>"12:34": minutes and seconds.</summary>
        static string Clock(TimeSpan t)
        {
            int s = Math.Max(0, (int)t.TotalSeconds);
            return (s / 60).ToString(En) + ":" + (s % 60).ToString("00", En);
        }

        /// <summary>"Dec 6 19:02" (with the year when it isn't this year).</summary>
        static string When(DateTime d) { return Dates.Short(d, DateTime.Now) + " " + d.ToString("HH:mm", En); }

        /// <summary>A column name: "Dec 6", or "Dec 6 19:02" when the other check is from the same day.</summary>
        static string ColumnName(GpuCheckInfo info, GpuCheckInfo other)
        {
            return other != null && other.Start.Date == info.Start.Date ? When(info.Start) : Dates.Short(info.Start, DateTime.Now);
        }

        static string OneLine(string text)
        {
            return string.Join(" ", (text ?? "").Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
        }

        /// <summary>The same check: the opened file (there's only one), or the same saved file.</summary>
        static bool Same(GpuCheckInfo a, GpuCheckInfo b)
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b) || (a.ReadOnly && b.ReadOnly)) return true;
            return !a.ReadOnly && !b.ReadOnly && SamePath(a.Path, b.Path);
        }

        static bool SamePath(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A check, the same across reloads: a pin or a note doesn't change it.</summary>
        static string CheckKey(GpuCheckInfo i) { return (i.Path ?? "") + "|" + i.Start.Ticks + "|" + i.End.Ticks; }

        static string Minutes(GpuCheckInfo i) { return Math.Max(1, (int)Math.Round(i.Duration.TotalMinutes)) + " min"; }

        // ---- rows ----

        /// <summary>A past check in the list.</summary>
        public sealed class CheckRow : ObservableObject
        {
            GpuVerdict verdict;
            bool isShown;

            public CheckRow(GpuCheckInfo info) { Update(info); }

            public GpuCheckInfo Info { get; private set; }
            public string Key { get { return CheckKey(Info); } }
            public string Date { get { return When(Info.Start); } }
            public string Minutes { get { return GpuCheckTab.Minutes(Info); } }
            public string Game { get { return (Info.Game ?? "").Trim(); } }
            public string Note { get { return OneLine(Info.Note); } }
            public string NoteTip { get { return Note.Length == 0 ? null : Note; } }
            public bool Pinned { get { return Info.Pinned; } }
            public SymbolRegular PinSymbol { get { return Pinned ? SymbolRegular.PinOff24 : SymbolRegular.Pin24; } }
            public string PinLabel { get { return Pinned ? "Unpin" : "Pin"; } }
            public string Verdict { get { return verdict == null ? "" : verdict.Title ?? ""; } }
            public bool HasVerdict { get { return verdict != null; } }
            public Tone Tone { get { return verdict == null ? Tone.Muted : Levels.ToTone(verdict.Level); } }
            /// <summary>"Dec 6 19:02 · cs2.exe", for the delete question.</summary>
            public string Title { get { return Date + (Game.Length > 0 ? " · " + Game : ""); } }

            /// <summary>What a screen reader says about the row's buttons: the status in a word, never colour alone.</summary>
            public string Summary
            {
                get
                {
                    var parts = new List<string> { Date, Minutes };
                    if (Game.Length > 0) parts.Add(Game);
                    if (verdict != null) parts.Add(Levels.Word(verdict.Level) + ": " + Verdict);
                    if (Pinned) parts.Add("pinned");
                    if (Note.Length > 0) parts.Add(Note);
                    return string.Join(", ", parts);
                }
            }

            /// <summary>The check on screen.</summary>
            public bool IsShown { get { return isShown; } set { SetProperty(ref isShown, value); } }

            public void Update(GpuCheckInfo info)
            {
                Info = info;
                OnPropertyChanged(string.Empty);
            }

            public void SetVerdict(GpuVerdict v)
            {
                if (ReferenceEquals(v, verdict)) return;
                verdict = v;
                OnPropertyChanged(string.Empty);
            }
        }

        /// <summary>A row of the compare table: "Hot spot", "104 °C", "88 °C", Better.</summary>
        public sealed class StatRow
        {
            public StatRow(GpuStatChange s)
            {
                Label = s.Label ?? "";
                Older = s.Older ?? "";
                Newer = s.Newer ?? "";
                Word = s.Change == GpuChange.Same ? "" : s.Change.ToString();
                Tone = s.Change == GpuChange.Better ? Tone.Good : s.Change == GpuChange.Worse ? Tone.Bad : Tone.Info;
            }

            public string Label { get; }
            public string Older { get; }
            public string Newer { get; }
            public string Word { get; }
            public bool HasWord { get { return Word.Length > 0; } }
            public Tone Tone { get; }
            /// <summary>What a screen reader says for the row.</summary>
            public override string ToString() { return Label + ": " + Older + " to " + Newer + (HasWord ? ", " + Word : ""); }
        }

        /// <summary>A verdict that's new, gone, better or worse: "Heat-limited 34% → 0%", Gone.</summary>
        public sealed class VerdictRow
        {
            public VerdictRow(GpuVerdictChange v)
            {
                string older = Share(v.OlderShare), newer = Share(v.NewerShare);
                string shares = older.Length > 0 && newer.Length > 0 ? older + " → " + newer : older + newer;
                Text = (v.Title ?? "") + (shares.Length > 0 ? " " + shares : "");
                Word = v.Change.ToString();
                // Full speed and a frame cap are good news: their arrival is better, not worse.
                bool good = v.Kind == GpuVerdictKind.FullSpeed || v.Kind == GpuVerdictKind.FrameCap;
                switch (v.Change)
                {
                    case GpuChange.Better: Tone = Tone.Good; break;
                    case GpuChange.Worse: Tone = Tone.Bad; break;
                    case GpuChange.New: Tone = good ? Tone.Good : Tone.Warn; break;
                    case GpuChange.Gone: Tone = good ? Tone.Warn : Tone.Good; break;
                    default: Tone = Tone.Muted; break;
                }
            }

            static string Share(double? s) { return s.HasValue ? Math.Round(s.Value * 100).ToString("0", En) + "%" : ""; }

            public string Text { get; }
            public string Word { get; }
            public Tone Tone { get; }
        }

        /// <summary>A check in the compare pickers.</summary>
        sealed class PickItem
        {
            public PickItem(GpuCheckInfo info)
            {
                Info = info;
                var parts = new List<string> { When(info.Start) };
                if (!string.IsNullOrWhiteSpace(info.Game)) parts.Add(info.Game.Trim());
                parts.Add(GpuCheckTab.Minutes(info));
                if (!string.IsNullOrWhiteSpace(info.Note)) parts.Add(OneLine(info.Note));
                Text = (info.ReadOnly ? "Opened file · " : "") + string.Join(" · ", parts);
            }

            public GpuCheckInfo Info { get; }
            public string Text { get; }
            public bool Is(GpuCheckInfo other) { return Same(Info, other); }
            public override string ToString() { return Text; }
        }
    }
}
