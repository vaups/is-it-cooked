// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using IsItCooked.Components;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    /// <summary>
    /// The autoexec builder. The form starts from the player's file; the preview is exactly what Save writes; Save and Restore
    /// ask first and back up the current file. Writes only the game's config folder, only on a click. Whether the game runs
    /// comes from Windows' process list (<see cref="GameProfile.IsRunning"/>); the game itself is never touched.
    /// </summary>
    public partial class AutoexecTab : UserControl, IGameTab
    {
        GameInstall game;
        string folder;
        /// <summary>The file as last read (empty when there is none); null when it couldn't be read.</summary>
        string loaded;
        List<SettingRow> rows = new List<SettingRow>();
        AutoexecPlan plan;
        bool busy;
        int reading;
        bool freshPending;

        public AutoexecTab()
        {
            InitializeComponent();
            LaunchOption.Text = Autoexec.LaunchOption;
            // Back on the tab: the file may have been edited, or the game started, meanwhile.
            IsVisibleChanged += (s, e) => { if (IsVisible && game != null) Reload(false); };
        }

        public void Show(GameInstall found)
        {
            bool same = folder != null && string.Equals(folder, found.ConfigFolder, StringComparison.OrdinalIgnoreCase);
            game = found;
            folder = found.ConfigFolder;
            PasteHint.Text = "Steam › " + found.Profile.Name + " › Properties › Launch options";
            if (!same) loaded = null;
            Reload(!same);
        }

        /// <summary>
        /// Reads the file, the backups and whether the game runs. <paramref name="fresh"/> fills the form from the file again;
        /// otherwise the player's unsaved edits are kept and applied to the file as it is now.
        /// </summary>
        async void Reload(bool fresh)
        {
            if (game == null) return;
            freshPending |= fresh;
            int me = ++reading;
            string f = folder;
            var profile = game.Profile;
            AutoexecRead read = null;
            List<AutoexecBackup> backups = null;
            bool running = false;
            await Task.Run(() =>
            {
                read = Autoexec.Read(f);
                backups = Autoexec.Backups(f);
                running = profile.IsRunning();
            });
            if (me != reading) return;   // a newer read is on its way
            fresh = freshPending;
            freshPending = false;

            RunningNote.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            ShowBackups(backups);
            Loading.Visibility = Visibility.Collapsed;
            if (read.Error != null)
            {
                loaded = null;
                rows = new List<SettingRow>();
                Rows.ItemsSource = null;
                FormPanel.Visibility = Visibility.Collapsed;
                ProblemText.Text = read.Error;
                ProblemPanel.Visibility = Visibility.Visible;
                Update();
                return;
            }
            ProblemPanel.Visibility = Visibility.Collapsed;
            FormPanel.Visibility = Visibility.Visible;
            // The form is built again only when the file changed (and the player has no edits), so a Rescan or coming back
            // to the tab never moves the keyboard focus or loses what was typed.
            bool changed = loaded == null || read.Text != loaded;
            loaded = read.Text;
            if (fresh || rows.Count == 0 || (changed && !rows.Any(r => r.Edited)))
            {
                var file = AutoexecText.Parse(loaded);
                rows = Autoexec.Cs2.Select(s => new SettingRow(s, file.Value(s.Command), Update)).ToList();
                Rows.ItemsSource = rows;
            }
            Update();
        }

        /// <summary>The new text from the form, the preview, the count of changes and the rejected values.</summary>
        void Update()
        {
            PreviewPanel.Visibility = loaded == null ? Visibility.Collapsed : Visibility.Visible;
            if (loaded == null)
            {
                plan = null;
                Preview.Text = "";
                ChangesText.Text = "";
                SaveButton.IsEnabled = false;
                return;
            }
            var byCommand = rows.ToDictionary(r => r.Setting.Command);
            plan = Autoexec.Plan(loaded, rows.Select(r => r.Setting), s => byCommand[s.Command].Input);
            foreach (var r in rows) r.IsInvalid = plan.Invalid.Contains(r.Setting);
            if (Preview.Text != plan.Text) Preview.Text = plan.Text;
            ChangesText.Text = plan.Changes > 0 ? Dates.Count(plan.Changes, "change") : "";
            SaveButton.IsEnabled = !busy && plan.Changes > 0 && plan.Invalid.Count == 0;
        }

        void ShowBackups(List<AutoexecBackup> backups)
        {
            var now = DateTime.Now;
            var items = backups.Select(b => new BackupView(b, now)).ToList();
            var old = BackupPick.ItemsSource as List<BackupView>;
            string selected = BackupPick.SelectedItem is BackupView ? ((BackupView)BackupPick.SelectedItem).Name : null;
            // A new backup (after a save or restore) is picked, so Restore undoes the last change; otherwise the pick stays.
            bool added = old == null || items.Count > 0 && !old.Any(o => o.Name == items[0].Name);
            BackupPick.ItemsSource = items;
            BackupPick.SelectedItem = (added ? null : items.FirstOrDefault(i => i.Name == selected)) ?? items.FirstOrDefault();
            var visible = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            BackupPick.Visibility = visible;
            RestoreButton.Visibility = visible;
            RestoreButton.IsEnabled = !busy;
        }

        async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (busy || plan == null || loaded == null || plan.Changes == 0 || plan.Invalid.Count > 0) return;
            string f = folder, expected = loaded, text = plan.Text;
            var now = DateTime.Now;
            string path = Autoexec.PathIn(f);
            string backup = File.Exists(path) ? Autoexec.NextBackupName(f, now) : null;
            NoteRunning();
            if (!await Dialogs.Confirm("Save autoexec.cfg?", path + (backup == null ? "" : "\n\nBackup: " + backup), "Save", "Cancel")) return;

            SetBusy(true);
            AutoexecResult result = null;
            await Task.Run(() => result = Autoexec.Save(f, expected, text, now));
            SetBusy(false);
            SetStatus(result.Ok ? Tone.Good : Tone.Warn, result.Ok ? "Saved" : result.Error);
            // Saved: the form starts again from the new file. Not saved: the edits stay, on top of the file as it is now.
            Reload(result.Ok);
        }

        async void Restore_Click(object sender, RoutedEventArgs e)
        {
            var pick = BackupPick.SelectedItem as BackupView;
            if (busy || pick == null || folder == null) return;
            string f = folder;
            var now = DateTime.Now;
            string path = Autoexec.PathIn(f);
            string backup = File.Exists(path) ? Autoexec.NextBackupName(f, now) : null;
            NoteRunning();
            if (!await Dialogs.Confirm("Restore autoexec.cfg?", path + "\n\nFrom: " + pick.Name + (backup == null ? "" : "\nBackup: " + backup),
                                       "Restore", "Cancel")) return;

            SetBusy(true);
            AutoexecResult result = null;
            await Task.Run(() => result = Autoexec.Restore(f, pick.Name, now));
            SetBusy(false);
            SetStatus(result.Ok ? Tone.Good : Tone.Warn, result.Ok ? "Restored" : result.Error);
            Reload(true);
        }

        void Copy_Click(object sender, RoutedEventArgs e)
        {
            CopyStatus.Text = ClipboardText.Copy(Autoexec.LaunchOption) ? "Copied" : "Couldn't copy";
        }

        /// <summary>Checks again whether the game runs, right before a write (it may have started since the tab was opened).</summary>
        void NoteRunning()
        {
            RunningNote.Visibility = game != null && game.Profile.IsRunning() ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetBusy(bool on)
        {
            busy = on;
            Rows.IsEnabled = !on;
            RestoreButton.IsEnabled = !on;
            Update();
        }

        void SetStatus(Tone tone, string text)
        {
            StatusIcon.Symbol = ToneSymbolConverter.For(tone);
            StatusIcon.Foreground = Brand.For(tone);
            StatusText.Foreground = Brand.For(tone);
            StatusText.Text = text;
            StatusPanel.Visibility = Visibility.Visible;
        }

        /// <summary>One setting in the form (bindings need properties).</summary>
        public sealed class SettingRow : ObservableObject
        {
            readonly Action changed;
            string text;
            ChoiceView selected;
            bool invalid;

            public SettingRow(AutoexecSetting setting, string fileValue, Action changed)
            {
                Setting = setting;
                this.changed = changed;
                Original = (fileValue ?? "").Trim();
                if (IsChoice)
                {
                    Options = new[] { new ChoiceView("", "Unchanged") }
                        .Concat(setting.Choices.Select(c => new ChoiceView(c.Value, c.Label))).ToList();
                    // A value the game doesn't know selects nothing: it stays as the file has it until the player picks one.
                    string v = Original.Length == 0 ? "" : setting.Normalize(Original);
                    selected = v == null ? null : Options.First(o => o.Value == v);
                }
                else text = Original;
            }

            public AutoexecSetting Setting { get; }
            /// <summary>The value in the file when the form was filled, or "".</summary>
            public string Original { get; }
            public string Label { get { return Setting.Label; } }
            public string Tip { get { return Setting.Range == null ? Setting.Why : Setting.Why + "\n" + Setting.Range; } }
            public bool IsChoice { get { return Setting.Kind == AutoexecKind.Choice; } }
            public bool IsNumber { get { return !IsChoice; } }
            public List<ChoiceView> Options { get; }
            public string Problem { get { return Setting.Range ?? "Unknown value"; } }

            public string Text
            {
                get { return text; }
                set { if (SetProperty(ref text, value)) changed(); }
            }

            public ChoiceView Selected
            {
                get { return selected; }
                set { if (SetProperty(ref selected, value)) changed(); }
            }

            public bool IsInvalid
            {
                get { return invalid; }
                set { SetProperty(ref invalid, value); }
            }

            /// <summary>What the form says for this setting; blank is "unchanged".</summary>
            public string Input { get { return IsChoice ? (selected == null ? Original : selected.Value) : text; } }

            public bool Edited { get { return (Input ?? "").Trim() != Original; } }
        }

        public sealed class ChoiceView
        {
            public ChoiceView(string value, string label) { Value = value; Label = label; }
            public string Value { get; }
            public string Label { get; }
            /// <summary>What screen readers say for the item.</summary>
            public override string ToString() { return Label; }
        }

        public sealed class BackupView
        {
            public BackupView(AutoexecBackup b, DateTime now)
            {
                Name = b.Name;
                Label = Dates.Short(b.Time, now) + ", " + b.Time.ToString("HH:mm:ss") + (b.Number > 1 ? " (" + b.Number + ")" : "");
            }

            public string Name { get; }
            public string Label { get; }
            public override string ToString() { return Label; }
        }
    }
}
