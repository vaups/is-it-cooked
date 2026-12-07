<p align="center">
  <img src="assets/logo.svg" width="128" alt="Is It Cooked? logo: a CPU chip with a flame">
</p>

<h1 align="center">Is It Cooked?</h1>

<p align="center">
  <b>Find out before it is.</b><br>
  A free, open-source PC health &amp; stability checker for Windows 10 and 11.
</p>

<p align="center">
  <a href="https://github.com/vaups/is-it-cooked/actions/workflows/build.yml"><img src="https://github.com/vaups/is-it-cooked/actions/workflows/build.yml/badge.svg" alt="Build status"></a>
  <a href="https://github.com/vaups/is-it-cooked/releases/latest"><img src="https://img.shields.io/github/v/release/vaups/is-it-cooked" alt="Latest release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-blue" alt="License: GPL-3.0"></a>
</p>

<p align="center">
  <a href="../../releases/latest"><b>Download</b></a> ·
  <a href="docs/TUTORIAL.md">Tutorial</a> ·
  <a href="CONTRIBUTING.md">Contribute</a> ·
  <a href="https://ko-fi.com/vaups">Support on Ko-fi</a>
</p>

![The Overview page: a verdict and six health cards](docs/images/overview.png)

Your PC crashed, froze, stutters or runs hot, and you want to know **why**, in plain English. Is It Cooked? reads Windows' crash logs, your hardware sensors and your drives, runs stability tests, and gives your PC a verdict:

| Verdict | Meaning |
|---|---|
| 🟢 **Not cooked** | All good. |
| 🟡 **Getting toasty** | Worth a look soon. |
| 🔴 **Cooked** | Needs attention. The app tells you what to try. |

## What it does

- **Crash detective**: finds blue screens, freezes and GPU driver crashes, and names the driver that crashed. No WinDbg needed.
- **Time filter and crash timeline**: look at the last 24 hours, 7, 30, 90 or 180 days, everything, or since a date. Or pick "since my GPU driver", BIOS or Windows update, when the app can date them. A chart of crashes per day marks each driver, BIOS and Windows update, so "solid since the driver update" is easy to see. If crashes stopped after one, the app says so.
- **Live sensors**: per-core CPU temperature, power and clocks; GPU (including hot spot and memory temperature); RAM, drives, voltage rails and fans. Every reading shows current, min and max.
- **Stability tests**: CPU (all cores, or one core at a time), RAM and drive write tests, each ending in a clear PASS or FAIL.
- **Drive health**: life left, data written, temperatures, and whether normal apps can actually write to each drive.
- **Plain-English findings**: what's wrong, why it matters, and numbered steps to fix it, with buttons that open the official driver or support page, copy a command, or open the right page of the app.
- **BIOS & drivers**: your board or PC model, BIOS version and date, GPU and chipset driver versions, whether a BIOS update is worth it, and a button that opens your maker's BIOS download page.
- **GPU quick checks**: a screen plugged into the motherboard instead of the graphics card, a card in a slow PCIe slot, a laptop on battery, or an NVIDIA power limit turned down. The GPU tab shows the PCIe link and what's holding the card back.
- **Counter-Strike 2**: the **Games** page lists CS2's crashes with their likely cause (GPU driver, unstable RAM, out of memory or an overlay) and the fix, and has a **Verify game files** button. A read-only checklist covers Game Mode, GPU scheduling, power plan, overlays and RGB tools running, temperatures while you play and the memory test. An autoexec builder previews `autoexec.cfg`, backs up the old one and can restore it.
- **Stays up to date**: tells you when a new version is out and installs it in one click, after checking the download against the checksum GitHub publishes.
- **No telemetry, no account, no ads.** Free.

## Install

1. Download **IsItCooked-Setup.exe** from the [latest release](../../releases/latest).
2. Run it. Windows may say *"Windows protected your PC"* because the app isn't code-signed. Click **More info → Run anyway**.
3. Follow the wizard. Tick **Install the sensor driver** to get CPU temperatures, voltages and fans.

Needs 64-bit Windows 10 or 11. Prefer not to install anything? The same release has **IsItCooked.exe**, a single portable file.

New here? The **[tutorial](docs/TUTORIAL.md)** gets you going in 5 minutes, then goes as deep as you like.

## Screenshots

| CPU, per core | GPU | Crash history |
|---|---|---|
| ![CPU page](docs/images/cpu.png) | ![GPU page](docs/images/gpu.png) | ![Crashes page](docs/images/crashes.png) |
| **Drives** | **Stability test** | **Installer** |
| ![Storage page](docs/images/storage.png) | ![CPU test page](docs/images/cpu-test.png) | ![Installer](docs/images/installer.png) |

## FAQ

**Is it safe?**
The app reads logs and sensors and never changes Windows settings on its own. It goes online for two things only: when it starts, it asks GitHub whether there's a newer version (you can turn that off), and it downloads what you click for: an update, which must match the SHA-256 checksum GitHub published for it, or the sensor driver, whose digital signature is checked before it runs. Nothing about your PC is sent anywhere. Buttons that open a driver or support page open it in your browser, only when you click. To date driver and BIOS updates, it keeps a note of each GPU driver and BIOS version it sees, with the date, under `HKEY_CURRENT_USER\Software\IsItCooked\Seen`. That note stays on your PC, and the uninstaller removes it. The code is all here to read.

**How do I update?**
When a new version is out, a banner on the Overview page says so. Click **Update now**: the app downloads it, checks it and reopens as the new version. This works for the installed app and the portable exe. **Settings** has a **Check for updates** button and lets you turn the automatic check off. (Version 1.0.0 came out before this feature. If that's yours, download the latest release once by hand.)

**Why does Windows or my antivirus warn about it?**
New programs that aren't code-signed (signing certificates cost money every year) get the SmartScreen warning. Some antivirus tools also flag unknown installers by mistake. If that happens, please [open an issue](../../issues).

**What does it do to Counter-Strike 2?**
It never opens the game's process or its memory, injects nothing and draws no overlay. It reads Windows' logs, CS2's crash dumps and its config folder. The only game file it writes is `autoexec.cfg`, and only when you click **Save** or **Restore**, after copying the old one to a backup next to it. It never edits Steam's files.

**Why does it ask for administrator rights?**
Crash dumps, drive health and CPU sensors need them. Without admin rights it still runs in *Limited mode* and shows what it can.

**What is PawnIO?**
A small, signed, open-source driver that lets hardware monitors read CPU temperature, per-core power, motherboard voltages and fans. LibreHardwareMonitor uses it too. It's optional, and you can remove it any time from *Settings > Apps*.

**Mac, Linux, ARM laptops?**
No. It needs 64-bit Windows 10 or 11.

## Build it yourself

You need the free [.NET 10 SDK](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.10`). Visual Studio is optional:

```powershell
git clone <this repository's URL>
cd is-it-cooked
.\build.ps1   # builds, runs the tests, and creates dist\IsItCooked.exe, the installer and a share zip
```

The app itself still runs on the .NET Framework 4.8 that comes with Windows, so the people you share it with don't need to install anything.

## Contributing

Bug reports, testing on different hardware, better explanations and code are all welcome. Start with **[CONTRIBUTING.md](CONTRIBUTING.md)**. Please follow the [code of conduct](CODE_OF_CONDUCT.md), and report security issues privately ([SECURITY.md](SECURITY.md)).

## Support the project

If Is It Cooked? saved your PC (or your sanity), you can **[buy me a coffee on Ko-fi](https://ko-fi.com/vaups)**. Totally optional: the app stays free.

## License and credits

Released under the **GNU General Public License v3.0** (see [LICENSE](LICENSE)): use it, change it and share it freely. If you share a modified version, it has to stay open source under the same license. Sensors come from [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) and other open-source parts, listed with their licenses in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
