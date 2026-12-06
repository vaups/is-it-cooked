// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace IsItCooked.Services
{
    /// <summary>
    /// In-app updates (see Updater.cs): the banner on the Overview, the notice in the sidebar and the Updates section of
    /// Settings all bind to this. Nothing is downloaded or installed until the user clicks "Update now".
    /// </summary>
    public sealed class UpdateService : ObservableObject
    {
        UpdateInfo pending;
        bool busy, checking, bannerVisible;
        string bannerText = "", installText = "Update now", statusText = "You have version " + Updater.Current + ".";
        Tone statusTone = Tone.Muted;

        public UpdateService()
        {
            CheckCommand = new RelayCommand(() => Check(true), () => CanCheck);
            InstallCommand = new AsyncRelayCommand(InstallAsync, () => CanInstall);
            DismissCommand = new RelayCommand(() => BannerVisible = false);
            NotesCommand = new RelayCommand(() => Links.Open(pending != null ? pending.PageUrl : AppInfo.RepoUrl + "/releases/latest"));
        }

        public IRelayCommand CheckCommand { get; }
        public IAsyncRelayCommand InstallCommand { get; }
        public IRelayCommand DismissCommand { get; }
        public IRelayCommand NotesCommand { get; }

        public UpdateInfo Pending { get { return pending; } }
        public bool IsAvailable { get { return pending != null; } }
        /// <summary>The sidebar notice.</summary>
        public string LinkText { get { return pending == null ? "" : "● Update available: " + pending.Version; } }
        public bool BannerVisible { get { return bannerVisible; } set { SetProperty(ref bannerVisible, value); } }
        public string BannerText { get { return bannerText; } private set { SetProperty(ref bannerText, value); } }
        /// <summary>"Update now", or "Try again" after a failed attempt.</summary>
        public string InstallText { get { return installText; } private set { SetProperty(ref installText, value); } }
        public string StatusText { get { return statusText; } private set { SetProperty(ref statusText, value); } }
        public Tone StatusTone { get { return statusTone; } private set { SetProperty(ref statusTone, value); } }
        public bool Busy { get { return busy; } }
        public bool CanInstall { get { return pending != null && !busy; } }
        public bool CanCheck { get { return !busy && !checking; } }
        public bool CanDismiss { get { return !busy; } }

        void Refresh()
        {
            foreach (var p in new[] { nameof(Pending), nameof(IsAvailable), nameof(LinkText), nameof(Busy), nameof(CanInstall), nameof(CanCheck), nameof(CanDismiss) })
                OnPropertyChanged(p);
            CheckCommand.NotifyCanExecuteChanged();
            InstallCommand.NotifyCanExecuteChanged();
        }

        void SetStatus(string text, Tone tone) { StatusText = text; StatusTone = tone; }

        /// <summary>Asks GitHub in the background. Automatic checks stay quiet unless they find a newer version.</summary>
        public void Check(bool manual)
        {
            if (busy || checking) return;
            checking = true;
            Refresh();
            if (manual) SetStatus("Checking GitHub for a newer version...", Tone.Muted);
            var t = new Thread(() =>
            {
                UpdateInfo u = null; string error = null;
                try { u = Updater.Check(); }
                catch (Exception ex) { error = ex.Message; }
                AppState.Ui(() =>
                {
                    checking = false;
                    Refresh();
                    if (error != null) { if (manual) SetStatus("Couldn't reach GitHub: " + error, Tone.Warn); return; }
                    if (u == null) { if (manual) SetStatus("You're up to date: version " + Updater.Current + " is the latest.", Tone.Good); return; }
                    Show(u, manual);
                });
            });
            t.IsBackground = true;
            t.Name = "Update check";
            t.Start();
        }

        void Show(UpdateInfo u, bool manual)
        {
            pending = u;
            BannerText = "Version " + u.Version + " is out. You have " + Updater.Current + ".";
            InstallText = "Update now";
            SetStatus("Version " + u.Version + " is available. You have " + Updater.Current + ".", Tone.Accent);
            if (!manual) BannerVisible = true;   // a manual check is answered where it was asked, in Settings
            Refresh();
        }

        /// <summary>Downloads and checks the update, then hands over to the new setup (installed) or the new exe (portable) and closes.</summary>
        async Task InstallAsync()
        {
            var u = pending;
            if (u == null || busy) return;
            if (u.AssetUrl == null || string.IsNullOrEmpty(u.Sha256)) { Links.Open(u.PageUrl); return; }   // nothing we can verify: let the user download it
            if (AppState.Current.Tests.AnyRunning &&
                !await Dialogs.Confirm("Is It Cooked? update", "A stability test is running. Updating closes the app and stops it.\n\nUpdate now anyway?", "Update now", "Cancel"))
                return;

            busy = true;
            BannerVisible = true;
            Refresh();
            string last = "";
            Action<string> log = s => { last = s; AppState.Ui(() => SetStatus(s, Tone.Muted)); };
            string file = await Task.Run(() => Updater.Download(u, log, pct => AppState.Ui(() => BannerText = "Downloading version " + u.Version + "...  " + pct + "%")));
            if (file != null)
            {
                BannerText = "Installing version " + u.Version + ". The app will close and reopen...";
                if (Updater.Apply(file, s => last = s))
                {
                    var w = Application.Current == null ? null : Application.Current.MainWindow;
                    if (w != null) w.Close();
                    return;
                }
            }
            busy = false;
            BannerText = last;
            SetStatus(last, Tone.Warn);
            InstallText = "Try again";
            Refresh();
        }
    }
}
