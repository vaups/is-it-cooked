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

- **Overview**: the verdict, six health cards and what to fix, worst first. Each finding has numbered steps and buttons that open the official driver or support page, copy a command, or open the right page of the app.
- **Time range and crash timeline**: look at the last 24 hours, 7, 30, 90 or 180 days, all time, a date, or since your GPU driver, BIOS or Windows upgrade. A chart of crashes per day marks each update. If crashes stopped or started after one, the app says so.
- **Crashes & errors**: blue screens, freezes and GPU driver crashes, with the driver that crashed. No WinDbg needed.
- **Hardware**: live CPU, GPU, Memory, Storage, Power and Fans tabs: per-core temperatures, power and clocks, GPU hot spot and memory temperature, drives, voltages and fans. Every reading shows current, min and max. **Record** saves them to a CSV file.
- **Power watch**: for a PC that cuts out with no blue screen and nothing in the logs. It keeps the last power, load and temperature readings through a power cut, so the next hard reset shows what the PC was doing: under load, overheated, at idle or frozen.
- **GPU quick checks**: a screen plugged into the motherboard, a card in a slow PCIe slot, a laptop on battery, or an NVIDIA power limit turned down. The GPU tab shows the PCIe link and what's holding the card back.
- **GPU check**: press Start, play for 5 to 60 minutes, press Stop. It says in a few words what held the card back: heat, power, a slow slot, full video memory, the CPU, or nothing (*Full speed*). Every check is kept, so you can compare before and after a fix, pin, add a note, export one or open a friend's. Checks show on the crash timeline.
- **BIOS & drivers**: your board or PC model, BIOS, GPU and chipset driver versions with dates, whether a BIOS update is worth it, and a button that opens your maker's BIOS page.
- **Stability tests**: CPU (all cores, or one core at a time), Memory and Drives, each ending in PASS or FAIL. The Drives tab also shows each drive's health, temperature and whether apps can write to it.
- **Games**: Counter-Strike 2's crashes with their likely cause (GPU driver, unstable RAM, out of memory or an overlay) and the fix. A read-only checklist (Game Mode, GPU scheduling, power plan, overlays, RGB tools, temperatures in game, the memory test). An autoexec builder that backs up the old `autoexec.cfg` and can restore it.
- **Settings**: theme, update check and time range. **About & support**: version, license, tutorial, bug reports and Ko-fi.
- **Stays up to date**: installs a new version in one click, after checking it against the checksum GitHub publishes.
- **No telemetry, no account, no ads.** Free.

## Install

1. Download **IsItCooked-Setup.exe** from the [latest release](../../releases/latest).
2. Run it. Windows may say *"Windows protected your PC"* because the app isn't code-signed. Click **More info → Run anyway**.
3. Follow the wizard. Keep **Install the sensor driver** ticked to get CPU temperatures, voltages and fans.

Needs 64-bit Windows 10 or 11. Prefer not to install anything? The same release has **IsItCooked.exe**, a single portable file.

New here? The **[tutorial](docs/TUTORIAL.md)** gets you going in 5 minutes, then goes as deep as you like.

## Screenshots

| Crashes & errors | Hardware > GPU | GPU check |
|---|---|---|
| ![Crashes & errors: the crash timeline above the list of crashes and errors](docs/images/crashes.png) | ![Hardware, GPU tab: tiles, a live graph and the sensor list](docs/images/gpu.png) | ![Stability tests, GPU tab: a GPU check that was heat-limited, with its steps, the change since the last check, and charts of clock, temperature and load](docs/images/gpu-check.png) |
| **Games > Checklist** | **Stability tests > CPU** | **BIOS & drivers** |
| ![Games, Checklist tab: Counter-Strike 2 settings and temperatures in game](docs/images/games.png) | ![Stability tests, CPU tab: test options, result and a table of cores](docs/images/cpu-test.png) | ![BIOS & drivers: board, BIOS and driver versions with dates](docs/images/drivers.png) |
| **Installer** | | |
| ![The installer wizard](docs/images/installer.png) | | |

## FAQ

**Is it safe?**
It reads logs and sensors and never changes Windows settings on its own. It goes online for three things only:

- the update check when it starts (you can turn it off in **Settings**)
- an update, when you click **Update now**. It must match the SHA-256 checksum GitHub published.
- the PawnIO sensor driver, when you ask for it. Its signature is checked before it runs.

Nothing about your PC is sent anywhere. Web pages open in your browser only when you click. Everything the app reads, writes and opens is listed in [SECURITY.md](SECURITY.md#what-the-app-does-and-doesnt-do), and the code is all here to read.

**How do I update?**
When a new version is out, a banner on the Overview says so. Click **Update now**: the app downloads it, checks it and reopens as the new version, installed or portable. **Settings** has **Check now** and a **Check at startup** switch. (Version 1.0.0 can't update itself: download the latest release once by hand.)

**Why does Windows or my antivirus warn about it?**
New programs that aren't code-signed (signing certificates cost money every year) get the SmartScreen warning. Some antivirus tools also flag unknown installers by mistake. If that happens, please [open an issue](../../issues).

**What does it do to Counter-Strike 2?**
It never opens the game's process or its memory, injects nothing and draws no overlay. It reads Windows' logs, CS2's crash dumps and its config folder. The only game file it writes is `autoexec.cfg`, when you click **Save** or **Restore**, after backing up the old one. It never edits Steam's files.

**Where are my GPU checks kept?**
On your PC only, one small file per check in `%LOCALAPPDATA%\IsItCooked\GpuChecks`. The newest 50 are kept, plus any you pin. They're never sent anywhere, and the uninstaller removes them. **Export** copies one to Documents for you to send.

**Why does it ask for administrator rights?**
Crash dumps, drive health and CPU sensors need them. Without admin rights it still runs in *Limited mode* and shows what it can.

**What is PawnIO?**
A small, signed, open-source driver that lets hardware monitors read CPU temperature, per-core power, motherboard voltages and fans. LibreHardwareMonitor uses it too. It's optional, and you can remove it any time from *Settings > Apps*.

**Mac, Linux, ARM laptops?**
No. It needs 64-bit Windows 10 or 11.

## Build it yourself

You need 64-bit Windows 10 or 11, Git, and the free [.NET SDK](https://dotnet.microsoft.com/download), 10.0.404 or a later 10.0 version (`winget install Microsoft.DotNet.SDK.10`). Visual Studio isn't needed. The first build downloads the pinned libraries from NuGet.

```powershell
git clone https://github.com/vaups/is-it-cooked.git
cd is-it-cooked
.\build.ps1
```

It builds, runs the unit tests and puts these in `dist\`:

| File | What it is |
|---|---|
| `IsItCooked.exe` | The app as one portable file |
| `IsItCooked-Setup.exe` | The installer |
| `IsItCooked-<version>.zip` | The installer with a short README and the third-party notices, for sharing |
| `cli\IsItCookedCli.exe` | A command-line build for testing, with its libraries |

Build options and test switches are in [CONTRIBUTING.md](CONTRIBUTING.md#testing-your-change). The app runs on the .NET Framework 4.8 that comes with Windows, so the people you share it with don't need to install anything.

## Contributing

Bug reports, testing on different hardware, better explanations and code are all welcome. Start with **[CONTRIBUTING.md](CONTRIBUTING.md)**. Please follow the [code of conduct](CODE_OF_CONDUCT.md), and report security issues privately ([SECURITY.md](SECURITY.md)).

## Support the project

If Is It Cooked? saved your PC (or your sanity), you can **[buy me a coffee on Ko-fi](https://ko-fi.com/vaups)**. Totally optional: the app stays free.

## License and credits

Released under the **GNU General Public License v3.0** (see [LICENSE](LICENSE)): use it, change it and share it freely. If you share a modified version, it has to stay open source under the same license. Sensors come from [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) and other open-source parts, listed with their licenses in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
