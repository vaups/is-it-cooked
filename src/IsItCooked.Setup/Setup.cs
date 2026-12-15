// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace IsItCooked.Setup
{
    /// <summary>
    /// Per-user installer (no admin needed). The same source builds two exes:
    ///  - IsItCooked-Setup.exe: has IsItCooked.exe + Uninstall.exe embedded ("payload.*" resources) and shows the wizard.
    ///  - Uninstall.exe: no payload, so it always runs the uninstaller. It is copied into the install folder.
    /// Switches: /silent  /dir:&lt;folder&gt;  /driver  /nodriver  /uninstall  /log:&lt;file&gt;  /test:&lt;folder&gt; (shortcuts go there, no registry entry).
    /// In-app updates use /silent /update /waitpid:&lt;pid&gt; /relaunch: wait for the app to close, replace the files
    /// (no shortcuts or driver), refresh the Settings > Apps entry only if it belongs to this folder, then reopen the app.
    /// </summary>
    static class Installer
    {
        /// <summary>major.minor.patch, from Directory.Build.props (the same number as the app it installs).</summary>
        public static string Version
        {
            get { var v = typeof(Installer).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\IsItCooked";
        public const string SettingsKey = @"Software\IsItCooked";   // the app's own settings and its notes of driver and BIOS versions

        public class Options
        {
            public string Dir;
            public bool Desktop = true, StartMenu = true, Driver;
            public bool Update;        // in-app update: files only, keep the user's shortcuts as they are
            public string TestDir;     // test mode: shortcuts here, no Apps & features entry
        }

        public static bool HasPayload { get { return Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("payload.IsItCooked.exe"); } }

        public static bool DriverInstalled
        {
            get { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO")) return k != null; }
        }

        public static string ExistingDir
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    var v = k == null ? null : k.GetValue("InstallLocation") as string;
                    return string.IsNullOrEmpty(v) ? null : v;
                }
            }
        }

        public static string DefaultDir
        {
            get { return ExistingDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "IsItCooked"); }
        }

        /// <summary>Always install into a folder named IsItCooked, so uninstalling can never touch a user's own folder.</summary>
        public static string Normalize(string dir)
        {
            dir = Path.GetFullPath(dir.Trim().Trim('"')).TrimEnd('\\');
            return string.Equals(Path.GetFileName(dir), "IsItCooked", StringComparison.OrdinalIgnoreCase) ? dir : Path.Combine(dir, "IsItCooked");
        }

        static string ShortcutDir(Options o, bool desktop)
        {
            if (o.TestDir != null) return Path.Combine(o.TestDir, desktop ? "Desktop" : "StartMenu");
            return Environment.GetFolderPath(desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs);
        }

        public static List<Process> Running(string dir)
        {
            var list = new List<Process>();
            foreach (var p in Process.GetProcessesByName("IsItCooked"))
            {
                try { if (string.Equals(Path.GetDirectoryName(p.MainModule.FileName).TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) list.Add(p); }
                catch { }
            }
            return list;
        }

        public static void Close(IEnumerable<Process> procs)
        {
            foreach (var p in procs)
                try { p.CloseMainWindow(); if (!p.WaitForExit(5000)) p.Kill(); p.WaitForExit(3000); } catch { }
        }

        static byte[] Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) throw new FileNotFoundException("This setup file is incomplete (missing " + name + "). Download it again.");
                return ReadAll(s);
            }
        }

        static byte[] ReadAll(Stream s)
        {
            var b = new byte[s.Length];
            int o = 0;
            while (o < b.Length) { int n = s.Read(b, o, b.Length - o); if (n <= 0) break; o += n; }
            return b;
        }

        static void Write(string path, byte[] data)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { File.WriteAllBytes(path, data); return; }
                catch (IOException)
                {
                    if (attempt >= 5) throw new IOException(Path.GetFileName(path) + " is in use. Close the app and run setup again.");
                    Thread.Sleep(1000);
                }
            }
        }

        public static bool Install(Options o, Action<string> log, Action<int> progress)
        {
            try
            {
                progress(5);
                Directory.CreateDirectory(o.Dir);
                log("Installing Is It Cooked? " + Version + " to " + o.Dir);
                byte[] app = Resource("payload.IsItCooked.exe");
                string exe = Path.Combine(o.Dir, "IsItCooked.exe");
                Write(exe, app);
                log("Copied IsItCooked.exe");
                progress(35);
                Write(Path.Combine(o.Dir, "Uninstall.exe"), Resource("payload.Uninstall.exe"));
                log("Copied Uninstall.exe");
                progress(45);
                if (o.Desktop) Shortcut(Path.Combine(ShortcutDir(o, true), "Is It Cooked.lnk"), exe, log);
                if (o.StartMenu) Shortcut(Path.Combine(ShortcutDir(o, false), "Is It Cooked.lnk"), exe, log);
                progress(60);
                if (o.Update) { if (UpdateRegistration(o.Dir, app.Length)) log("Updated the version shown in Settings > Apps."); }
                else if (o.TestDir == null) { Register(o.Dir, app.Length); log("Added it to Settings > Apps (for uninstalling)."); }
                else log("Test mode: no Apps & features entry.");
                progress(70);
                if (o.Driver) InstallDriver(log);
                progress(100);
                log("Done.");
                return true;
            }
            catch (Exception ex)
            {
                log("Setup failed: " + ex.Message);
                return false;
            }
        }

        static void Shortcut(string lnk, string target, Action<string> log)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnk));
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic s = shell.CreateShortcut(lnk);
                s.TargetPath = target;
                s.WorkingDirectory = Path.GetDirectoryName(target);
                s.Description = "Is It Cooked? - PC health & stability checker";
                s.IconLocation = target + ",0";
                s.Save();
                log("Created shortcut " + lnk);
            }
            catch (Exception ex) { log("Could not create shortcut " + lnk + ": " + ex.Message); }
        }

        static void Register(string dir, long size)
        {
            string un = Path.Combine(dir, "Uninstall.exe");
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "Is It Cooked?");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "Is It Cooked?");
                k.SetValue("DisplayIcon", Path.Combine(dir, "IsItCooked.exe"));
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + un + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + un + "\" /uninstall /silent");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(size / 1024) + 64, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }
        }

        /// <summary>Update mode: refresh the existing Settings > Apps entry, but only when it belongs to this folder
        /// (an update must never create an entry, or take over one that points somewhere else).</summary>
        static bool UpdateRegistration(string dir, long size)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey, true))
            {
                var loc = k == null ? null : k.GetValue("InstallLocation") as string;
                if (loc == null || !string.Equals(loc.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
                k.SetValue("DisplayVersion", Version);
                k.SetValue("EstimatedSize", (int)(size / 1024) + 64, RegistryValueKind.DWord);
                return true;
            }
        }

        /// <summary>Downloads PawnIO's official installer, checks its signature (see PawnIo.cs), then runs it.</summary>
        static void InstallDriver(Action<string> log)
        {
            if (DriverInstalled) { log("The sensor driver (PawnIO) is already installed."); return; }
            string path = PawnIo.Download(null, log);
            if (path == null) { log("Sensor driver skipped. You can add it later from the app's CPU page."); return; }
            log("Opening the sensor driver installer. Approve the Windows prompt and follow its steps...");
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }))
                    if (p != null) p.WaitForExit();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                log(ex.NativeErrorCode == 1223 ? "Sensor driver skipped (Windows permission was declined). You can add it later from the app's CPU page."
                                               : "Sensor driver installer failed: " + ex.Message);
                return;
            }
            log(DriverInstalled ? "Sensor driver installed." : "Sensor driver was not installed. You can add it later from the app's CPU page.");
        }

        public static void Uninstall(string dir, bool silent, string testDir)
        {
            dir = dir.TrimEnd('\\');
            bool ours = File.Exists(Path.Combine(dir, "IsItCooked.exe")) || File.Exists(Path.Combine(dir, "Uninstall.exe"));
            if (!silent && MessageBox.Show("Remove the app and its GPU checks from this PC?\n\nYour saved reports and sensor logs in Documents are kept.", "Uninstall Is It Cooked?",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Close(Running(dir));
            var o = new Options { TestDir = testDir };
            foreach (bool desktop in new[] { true, false })
                try { File.Delete(Path.Combine(ShortcutDir(o, desktop), "Is It Cooked.lnk")); } catch { }
            if (testDir == null)
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(SettingsKey, false); } catch { }
            }
            RemoveData(DataDir(testDir));
            try { File.Delete(Path.Combine(Path.GetTempPath(), "IsItCooked", "PawnIO_setup.exe")); } catch { }
            try { Directory.Delete(Path.Combine(Path.GetTempPath(), "IsItCooked", "update"), true); } catch { }
            if (ours)
            {
                try { File.Delete(Path.Combine(dir, "IsItCooked.exe")); } catch { }
                // Uninstall.exe can't delete itself while running: remove it (and the folder, only if empty) a moment after we exit.
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + Path.Combine(dir, "Uninstall.exe") + "\" & rmdir \"" + dir + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            }
            if (!silent)
                MessageBox.Show("Is It Cooked? was removed.\n\nIf you installed the PawnIO sensor driver, it stays installed (other monitoring apps can use it). " +
                    "You can remove it from Settings > Apps > Installed apps.", "Uninstall Is It Cooked?", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>
        /// The app's data folder: %LOCALAPPDATA%\IsItCooked (never %LOCALAPPDATA%\Programs\IsItCooked, the app itself). A test
        /// uninstall (/test:) uses &lt;test folder&gt;\IsItCooked instead, so the real one is left alone.
        /// </summary>
        public static string DataDir(string testDir)
        {
            return testDir != null ? Path.Combine(testDir, "IsItCooked")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IsItCooked");
        }

        /// <summary>Deletes the saved GPU checks and Power watch's files, then the data folder if nothing else is in it.</summary>
        static void RemoveData(string data)
        {
            try { Directory.Delete(Path.Combine(data, "GpuChecks"), true); } catch { }
            try { Directory.Delete(Path.Combine(data, "PowerWatch"), true); } catch { }
            try { Directory.Delete(data, false); } catch { }
        }
    }

    class Wizard : Form
    {
        readonly float k;
        int page;
        readonly string[] steps = { "Welcome", "Options", "Install", "Finish" };
        readonly Panel[] pages = new Panel[4];
        Panel banner;
        Label title, finishText;
        Button back, next, cancel;
        TextBox dirBox, logBox;
        CheckBox desk, start, driver, launch;
        ProgressBar bar;
        bool installing, ok;
        readonly string testDir;
        readonly Image logo = LoadLogo();

        /// <summary>The logo PNG is embedded as resource "logo.png" (copied out so the stream can close).</summary>
        static Image LoadLogo()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"))
                    if (s != null) using (var img = Image.FromStream(s)) return new Bitmap(img);
            }
            catch { }
            return null;
        }

        int S(int px) { return (int)(px * k); }

        public Wizard(int startPage, string dir, string testDir, bool noDriver)
        {
            this.testDir = testDir;
            using (var g = CreateGraphics()) k = g.DpiX / 96f;
            Text = "Is It Cooked? Setup";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Font = new Font("Segoe UI", 10f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(780), S(500));

            banner = new Panel { Dock = DockStyle.Left, Width = S(210), BackColor = Theme.Side };
            banner.Paint += PaintBanner;
            var body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(S(30), S(24), S(30), S(10)) };
            title = new Label { Dock = DockStyle.Top, Height = S(48), Font = new Font("Segoe UI Semibold", 17f), ForeColor = Theme.Text };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = S(52), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, S(10), 0, 0) };
            cancel = Theme.Button("Cancel", false); cancel.Margin = new Padding(S(10), 0, 0, 0);
            next = Theme.Button("Next  >", true); next.Margin = new Padding(S(10), 0, 0, 0); next.MinimumSize = new Size(S(110), 0);
            back = Theme.Button("<  Back", false); back.Margin = new Padding(S(10), 0, 0, 0);
            buttons.Controls.Add(cancel); buttons.Controls.Add(next); buttons.Controls.Add(back);
            cancel.Click += (s, e) => Close();
            back.Click += (s, e) => ShowPage(page - 1);
            next.Click += (s, e) => Next();

            var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            for (int i = 0; i < 4; i++) { pages[i] = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Visible = false }; host.Controls.Add(pages[i]); }
            body.Controls.Add(host); body.Controls.Add(buttons); body.Controls.Add(title);
            Controls.Add(body); Controls.Add(banner);

            BuildWelcome(); BuildOptions(dir, noDriver); BuildInstall(); BuildFinish();
            FormClosing += (s, e) =>
            {
                if (installing) { e.Cancel = true; return; }
                if (page < 3 && !ok && e.CloseReason == CloseReason.UserClosing &&
                    MessageBox.Show(this, "Cancel setup?", "Is It Cooked? Setup", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) e.Cancel = true;
            };
            ShowPage(Math.Max(0, Math.Min(3, startPage)));
        }

        Label Text1(Panel p, string text, int y, int h, Color c)
        {
            var l = new Label { Text = text, Location = new Point(0, y), Size = new Size(S(500), h), ForeColor = c, UseMnemonic = false };
            p.Controls.Add(l); return l;
        }

        void BuildWelcome()
        {
            var p = pages[0];
            Text1(p, "Find out if your PC is cooked - in plain English:", 0, S(26), Theme.Text);
            string[] points =
            {
                "Finds crashes and blue screens, and explains what caused them",
                "Shows live temperatures, power, clock speeds and fans",
                "Checks your drives' health and remaining life",
                "Runs CPU, memory and drive stability tests"
            };
            for (int i = 0; i < points.Length; i++)
            {
                var dot = Text1(p, "●", S(40) + i * S(32), S(26), Theme.Accent); dot.Width = S(20);
                var l = Text1(p, points[i], S(40) + i * S(32), S(26), Theme.Text); l.Left = S(24); l.Width = S(480);
            }
            Text1(p, "It installs just for your Windows account, so you won't need an administrator password " +
                     "(unless you add the optional sensor driver on the next page).", S(178), S(50), Theme.Muted);
            Text1(p, "Click Next to continue.", S(240), S(26), Theme.Muted);
        }

        void BuildOptions(string dir, bool noDriver)
        {
            var p = pages[1];
            Text1(p, "Install folder", 0, S(24), Theme.Muted);
            dirBox = new TextBox { Text = dir, Location = new Point(0, S(26)), Width = S(400), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var browse = Theme.Button("Browse...", false); browse.Location = new Point(S(410), S(23)); browse.AutoSize = true;
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = "Choose where to install it (an IsItCooked folder is created inside it).", ShowNewFolderButton = true })
                    if (d.ShowDialog(this) == DialogResult.OK) dirBox.Text = Installer.Normalize(d.SelectedPath);
            };
            p.Controls.Add(dirBox); p.Controls.Add(browse);
            if (Installer.ExistingDir != null) Text1(p, "Already installed here - this will update it.", S(56), S(22), Theme.Good);

            desk = new CheckBox { Text = "Create a desktop shortcut", Checked = true, Location = new Point(0, S(92)), AutoSize = true, ForeColor = Theme.Text };
            start = new CheckBox { Text = "Add it to the Start menu", Checked = true, Location = new Point(0, S(122)), AutoSize = true, ForeColor = Theme.Text };
            driver = new CheckBox { Text = "Install the sensor driver (recommended)", Location = new Point(0, S(166)), AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 10f) };
            p.Controls.Add(desk); p.Controls.Add(start); p.Controls.Add(driver);
            var info = Text1(p, "Lets the app read CPU temperature, per-core power, motherboard voltages and fan speeds. It uses PawnIO, " +
                "a free, open-source, signed driver: setup downloads it from PawnIO's official GitHub page, checks its signature, then Windows asks for permission.", S(194), S(86), Theme.Muted);
            info.Left = S(20); info.Width = S(480);
            if (Installer.DriverInstalled) { driver.Checked = true; driver.Enabled = false; driver.Text = "Sensor driver is already installed"; }
            else driver.Checked = !noDriver;
            Text1(p, "Space needed: about 7 MB.", S(290), S(24), Theme.Muted);
        }

        void BuildInstall()
        {
            var p = pages[2];
            Text1(p, "Hang tight - this only takes a few seconds.", 0, S(26), Theme.Muted);
            bar = new ProgressBar { Location = new Point(0, S(34)), Size = new Size(S(510), S(10)), Style = ProgressBarStyle.Continuous };
            logBox = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Location = new Point(0, S(58)), Size = new Size(S(510), S(250)),
                BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            p.Controls.Add(bar); p.Controls.Add(logBox);
        }

        void BuildFinish()
        {
            var p = pages[3];
            finishText = Text1(p, "", 0, S(200), Theme.Text);
            launch = new CheckBox { Text = "Open Is It Cooked? now", Checked = true, Location = new Point(0, S(214)), AutoSize = true, ForeColor = Theme.Text };
            p.Controls.Add(launch);
        }

        void ShowPage(int n)
        {
            page = n;
            for (int i = 0; i < 4; i++) pages[i].Visible = i == n;
            title.Text = n == 0 ? "Welcome to Is It Cooked?" : n == 1 ? "Choose options" : n == 2 ? "Installing..." : (ok ? "You're all set" : "Setup didn't finish");
            back.Visible = n == 1;
            cancel.Visible = n < 2;
            next.Enabled = n != 2;
            next.Text = n == 1 ? "Install" : n == 3 ? "Finish" : "Next  >";
            if (n == 3)
            {
                finishText.Text = ok
                    ? "Is It Cooked? " + Installer.Version + " is installed.\n\nOpen it from the desktop or Start menu. The Overview page gives the verdict - not cooked, getting toasty or cooked - and what to do about it.\n\n" +
                      "To remove it later: Settings > Apps > Installed apps > Is It Cooked?"
                    : "Something went wrong:\n\n" + LastLine() + "\n\nNothing else was changed. You can run setup again.";
                finishText.ForeColor = ok ? Theme.Text : Theme.Bad;
                launch.Visible = ok;
            }
            banner.Invalidate();
        }

        string LastLine()
        {
            var lines = logBox.Lines.Where(l => l.Trim().Length > 0).ToArray();
            return lines.Length > 0 ? lines[lines.Length - 1] : "unknown error";
        }

        void Next()
        {
            if (page == 0) { ShowPage(1); return; }
            if (page == 3)
            {
                if (ok && launch.Checked)
                    try { Process.Start(new ProcessStartInfo(Path.Combine(Installer.Normalize(dirBox.Text), "IsItCooked.exe")) { UseShellExecute = true }); } catch { }
                Close();
                return;
            }
            if (page != 1) return;
            string dir;
            try { dir = Installer.Normalize(dirBox.Text); }
            catch { MessageBox.Show(this, "That install folder isn't valid.", "Is It Cooked? Setup"); return; }
            dirBox.Text = dir;
            var running = Installer.Running(dir);
            if (running.Count > 0)
            {
                if (MessageBox.Show(this, "The app is open. Close it so setup can update it?", "Is It Cooked? Setup", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                Installer.Close(running);
            }
            var o = new Installer.Options { Dir = dir, Desktop = desk.Checked, StartMenu = start.Checked, Driver = driver.Enabled && driver.Checked, TestDir = testDir };
            ShowPage(2);
            installing = true;
            var t = new Thread(() =>
            {
                bool result = Installer.Install(o,
                    s => BeginInvoke((Action)(() => logBox.AppendText(s + Environment.NewLine))),
                    v => BeginInvoke((Action)(() => bar.Value = v)));
                BeginInvoke((Action)(() => { installing = false; ok = result; ShowPage(3); }));
            });
            t.IsBackground = true;
            t.Start();
        }

        void PaintBanner(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (logo != null) g.DrawImage(logo, S(22), S(24), S(60), S(60));
            using (var f = new Font("Segoe UI Semibold", 15f)) TextRenderer.DrawText(g, "Is It Cooked?", f, new Point(S(20), S(94)), Theme.Text, TextFormatFlags.NoPrefix);
            using (var f = new Font("Segoe UI", 9f)) TextRenderer.DrawText(g, "Setup  ·  version " + Installer.Version, f, new Point(S(23), S(124)), Theme.Muted);
            for (int i = 0; i < steps.Length; i++)
            {
                int y = S(176) + i * S(42);
                bool done = i < page || (i == 3 && page == 3 && ok);
                Color c = done ? Theme.Good : i == page ? Theme.Accent : Color.FromArgb(80, 84, 92);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, S(24), y + S(5), S(14), S(14));
                if (done) using (var f = new Font("Segoe UI", 7.5f, FontStyle.Bold)) TextRenderer.DrawText(g, "✓", f, new Rectangle(S(24), y + S(5), S(14), S(14)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                using (var f = new Font("Segoe UI", 10.5f, i == page ? FontStyle.Bold : FontStyle.Regular))
                    TextRenderer.DrawText(g, steps[i], f, new Point(S(48), y + S(1)), i == page ? Theme.Text : Theme.Muted);
            }
        }
    }

    static class Program
    {
        static string Arg(string[] args, string name)
        {
            var a = args.FirstOrDefault(x => x.StartsWith(name, StringComparison.OrdinalIgnoreCase));
            return a == null ? null : a.Substring(name.Length).Trim('"');
        }

        static bool Flag(string[] args, string name) { return args.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)); }

        /// <summary>In-app update: the app starts this setup and then closes. Wait for it, so its exe can be replaced.</summary>
        static void WaitForApp(int pid, string dir, Action<string> log)
        {
            try { using (var p = Process.GetProcessById(pid)) if (!p.WaitForExit(30000)) log("The app is still open after 30 seconds."); }
            catch (ArgumentException) { }   // it has already closed
            catch (Exception ex) { log("Couldn't wait for the app to close: " + ex.Message); }
            var still = Installer.Running(dir);
            if (still.Count > 0) { log("Closing the app so it can be updated..."); Installer.Close(still); }
        }

        static void Relaunch(string exe, Action<string> log)
        {
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); log("Opened " + exe); }
            catch (Exception ex) { log("Couldn't reopen the app: " + ex.Message); }
        }

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool silent = Flag(args, "/silent");
            string test = Arg(args, "/test:");
            if (!Installer.HasPayload || Flag(args, "/uninstall"))
            {
                Installer.Uninstall(Path.GetDirectoryName(Application.ExecutablePath), silent, test);
                return 0;
            }
            if (!Environment.Is64BitOperatingSystem)
            {
                if (!silent) MessageBox.Show("Is It Cooked? needs 64-bit Windows 10 or 11.", "Is It Cooked? Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            string dir = Arg(args, "/dir:");
            dir = dir != null ? Installer.Normalize(dir) : Installer.DefaultDir;
            if (silent)
            {
                string logFile = Arg(args, "/log:"), last = "";
                bool update = Flag(args, "/update");
                var o = new Installer.Options { Dir = dir, TestDir = test, Update = update, Desktop = !update, StartMenu = !update, Driver = !update && Flag(args, "/driver") };
                Action<string> log = s => { last = s; if (logFile != null) try { File.AppendAllText(logFile, DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine); } catch { } };
                int pid;
                if (int.TryParse(Arg(args, "/waitpid:"), out pid)) WaitForApp(pid, dir, log);
                bool ok = Installer.Install(o, log, v => { });
                if (update && !ok)
                    MessageBox.Show("Is It Cooked? couldn't update itself:\n\n" + last + "\n\nYour current version still works. You can also download the new version from GitHub.",
                        "Is It Cooked? update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (Flag(args, "/relaunch")) Relaunch(Path.Combine(dir, "IsItCooked.exe"), log);
                return ok ? 0 : 1;
            }
            int startPage;
            int.TryParse(Environment.GetEnvironmentVariable("ISITCOOKED_SETUP_PAGE"), out startPage);
            Application.Run(new Wizard(startPage, dir, test, Flag(args, "/nodriver") || test != null));
            return 0;
        }
    }
}
