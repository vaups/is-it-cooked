# Contributing to Is It Cooked?

Thanks for wanting to help! You don't need to be a programmer: some of the most useful help is testing on different hardware and making explanations clearer.

## Ways to help

- **Report a bug.** Open an [issue](../../issues/new/choose) with the bug template. A report from *Overview → Save report* helps a lot. Read it first and remove anything you consider private.
- **Test on your hardware.** Different CPUs, GPUs, motherboards and fan controllers expose different sensors. "Here's what my Intel/AMD/whatever PC shows" issues are gold.
- **Improve the words.** Findings, tips and the tutorial should make sense to someone who has never opened a PC. Clearer wording is a great first pull request.
- **Write code.** Pick an issue labelled `good first issue` or `help wanted`, or suggest your own idea first.

For anything bigger than a small fix, **open an issue to discuss it before you start**, so nobody spends a weekend on something that can't be merged.

## Set up (5 minutes)

You need **Windows 10 or 11 (64-bit)**, **PowerShell**, **Git** and the free **.NET 10 SDK**, 10.0.404 or later (`winget install Microsoft.DotNet.SDK.10`). Visual Studio is optional.

```powershell
git clone https://github.com/<your-username>/is-it-cooked.git   # your fork of github.com/vaups/is-it-cooked
cd is-it-cooked
.\build.ps1              # gets the pinned libraries, builds, runs the tests, and puts everything in dist\
.\dist\IsItCooked.exe    # run it
```

If PowerShell refuses to run the script, use `powershell -ExecutionPolicy Bypass -File .\build.ps1`.

Any editor works. Visual Studio, VS Code with the C# Dev Kit, and Rider can all open `IsItCooked.sln`.

## How the code is organised

| Path | What's in it |
|---|---|
| `src/IsItCooked.Core/` | The engine, with no window. Unit-tested where it can be. |
| `…Core/Bios/` | The BIOS & drivers page: what the PC is, whether a BIOS update is worth it, and the maker's BIOS page |
| `…Core/Changes/` | Dates GPU driver, BIOS and Windows updates (setup logs, registry, first-seen notes) and spots crashes that stopped or started after one |
| `…Core/Crashes/` | Crash dump parser and stop-code explanations |
| `…Core/Drivers/` | `PawnIo.cs`: downloads and signature-checks the optional sensor driver |
| `…Core/Events/` | Reads Windows event logs and error reports, and builds the crash list and timeline |
| `…Core/Findings/` | The rules behind the Overview cards and **What we found** |
| `…Core/Games/` | The Games page, one profile per game (CS2 for now): finds it through Steam, its crashes and their likely cause, the checklist, and the autoexec builder with its list of checked commands |
| `…Core/Hardware/` | Inventory and sensors (LibreHardwareMonitor → HWiNFO → Windows/NVML fallbacks), graph history and **Record** |
| `…Core/Health/` | The verdict, the cards and `TimeRange`, the time range the Overview, Crashes & errors and the report share |
| `…Core/Performance/` | The GPU quick checks (screens on the motherboard, PCIe slot width, battery and power limit) and the GPU check: `GpuCheckTypes.cs` (its types), `GpuCheckRecorder.cs` and `GpuProcesses.cs` (recording, and which program used the GPU most), `GpuCheck.cs` (the verdicts), `GpuCheckStore.cs` (the saved checks) and `GpuCheckCompare.cs` (two checks side by side) |
| `…Core/Platform/` | `Native.cs`: Windows and NVML calls |
| `…Core/Recommendations/` | The steps and buttons for each finding (`Advice.cs`), who made each part (`Vendors.cs`), and `LinkTable.cs`, the reviewed list of web pages findings can open |
| `…Core/Reports/` | `HealthReport.cs`: the text from **Save report** |
| `…Core/Settings/` | `AppSettings.cs`: theme and time range |
| `…Core/StressTests/` | The CPU, memory and drive tests |
| `…Core/Updates/` | `Updater.cs`: update check and checksum-verified download and install |
| `…Core/AppInfo.cs` | The app's name, version, GitHub and Ko-fi links |
| `…Core/CommandLine.cs` | The command-line mode |
| `…Core/PageIds.cs` | Page and tab names for `ISITCOOKED_PAGE` |
| `src/IsItCooked.App/` | The window (WPF, with the WPF UI library). `Program.cs` starts it and loads the libraries embedded in the exe (see `Directory.Build.targets`). `MainWindow` holds the sidebar. |
| `…App/Components/` | Building blocks: cards, tiles, finding list, live graph, crash timeline, GPU check charts (`GpuCheckCharts.cs`), range picker, update banner, styles |
| `…App/Pages/` | The pages and their tabs. `GpuCheckTab` is *Stability tests > GPU*. |
| `…App/Services/` | What runs in the background: scans and shared state (`AppState.cs`), sensors, tests, updates, theme, the sensor-driver install, dialogs and links |
| `src/IsItCooked.Cli/` | `IsItCookedCli.exe`, a command-line build for testing |
| `src/IsItCooked.Setup/` | The installer wizard, and the uninstaller in `Uninstall/` |
| `tests/IsItCooked.Core.Tests/` | Unit tests (MSTest) |
| `assets/` | Logo (`logo.svg`), icon, and `make-icon.ps1` to regenerate them |
| `Directory.Build.props` | The version number and settings shared by every project |

## Code rules

1. **.NET Framework 4.8, modern C#.** The app runs on the .NET Framework 4.8 that every Windows 10 and 11 PC already has, so nobody has to install a runtime. Current C# features are fine, but only APIs that exist in .NET Framework 4.8. New source files start with `// SPDX-License-Identifier: GPL-3.0-or-later`. A new library needs a GPL-3.0-compatible license (MIT, BSD, Apache-2.0 or MPL-2.0) and an entry in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md); ask in an issue first.
2. **Never change the user's system on your own, and never send anything about it.** Explain the fix and let the user apply it. The only network access is the update check in `Updater.cs` (it downloads only when the user clicks **Update now**) and the user-requested PawnIO download in `PawnIo.cs`. Web pages open in the browser only on click. Links in findings, the checklist and the BIOS page come from `LinkTable.cs`: official vendor pages, no tracking parameters, each with the date someone last opened it. The app's own GitHub and Ko-fi links are in `AppInfo.cs`. Anything new the app writes, downloads or opens goes in [SECURITY.md](SECURITY.md#what-the-app-does-and-doesnt-do) too.
3. **Fail gracefully.** No admin rights, no NVIDIA GPU, no sensor driver, an old Windows build: the app must keep working and say what's missing, never crash.
4. **Plain English in the UI.** Short sentences and no jargon without an explanation. Write "the GPU driver crashed", not "nvlddmkm raised 0xC0000005".
5. **Fewest words possible.** Every word on screen has to earn its place:
   - Numbers, not sentences: "GPU 29°", not "The GPU is running at a normal temperature of 29 °C".
   - Don't repeat what's already on screen (the time range, a list shown elsewhere).
   - Good news is one word: "None", "Healthy", "Fine".
   - Real plurals ("1 crash", "2 crashes"), never "crash(es)". Leave out zero counts.
   - No instructions in page subtitles or hints. If a control needs explaining, rename it.
   - Lists of findings show only problems and warnings.
   - Details only on click: an expander, a tooltip or a details pane.
   - Status never relies on colour alone: add an icon or a word.

   The saved text report may say more, but follows the same plural rule.
6. **Match the style around you.** Four-space indents, braces on new lines, small focused methods, comments that explain *why*.

## Testing your change

```powershell
.\build.ps1                                         # builds and runs the unit tests
.\dist\cli\IsItCookedCli.exe --cpu 10              # CPU test engine
.\dist\cli\IsItCookedCli.exe --mem 512 --passes 1   # memory test engine
.\dist\cli\IsItCookedCli.exe --hw                   # every sensor reading
.\dist\cli\IsItCookedCli.exe --report               # findings (run as admin for full data)
.\dist\cli\IsItCookedCli.exe --gpu-check 5          # GPU check: start it, then play for 5 minutes
```

`build.ps1` options:

| Option | What it does |
|---|---|
| `-Version 2.0.1` | Builds a copy with another version number (for update tests) |
| `-SkipTests` | Skips the unit tests |
| `-CliOnly` | Builds only `dist\cli` |
| `-CheckLinks` | Opens every web link the app can show (the BIOS pages filled with real models) and reports broken ones. It goes online, so it isn't part of the normal build. |

### Command line

`IsItCookedCli.exe` (and `IsItCooked.exe` started with any of these) runs without a window:

| Switch | What it does |
|---|---|
| `--report` | Inventory and findings with their steps, from the last 365 days |
| `--events [days]` | Crash-related events (default 90 days) |
| `--dump [file]` | Reads one crash dump, or every file in `C:\Windows\Minidump` |
| `--drives` | Each drive's space, health and whether apps can write to it |
| `--sensors` | Readings without LibreHardwareMonitor: Windows, NVML and HWiNFO |
| `--hw` | Every sensor reading |
| `--cpu <sec> [--cycle <secPerCore>]` | CPU test, all cores or one core at a time |
| `--mem <MB> [--passes N]` | Memory test |
| `--disk <X:> [--size MB]` | Drive test |
| `--gpu-check <minutes>` | GPU check for up to 60 minutes: what held the card back. Saved with the app's checks. |
| `--gpu-checks` | The saved GPU checks and their folder |
| `--update-check` | What the update check finds |
| `--update-download` | Also downloads and verifies the update, but never runs it |
| `--get-pawnio [folder]` | Downloads and signature-checks PawnIO's installer, but never runs it |

Exit code `0` means pass or done, `2` errors found, `1` an unknown switch (it prints the list).

### Test switches

Open the pages you changed. These help:

- `ISITCOOKED_PAGE=<page>` (environment variable) opens a page directly: `overview`, `crashes`, `hardware/cpu`, `hardware/gpu`, `hardware/memory`, `hardware/storage`, `hardware/power`, `hardware/fans`, `tests/cpu`, `tests/memory`, `tests/drive`, `tests/gpu`, `settings`, `about`, `drivers`, `games/crashes`, `games/checklist` or `games/autoexec`. `hardware`, `tests` and `games` open the first tab. The numbers from 1.x still work (0 Overview, 1 Crashes, 2-7 the hardware tabs, 8-10 the tests, 11 About).
- `ISITCOOKED_STEAM_ROOT=<folder>` makes the Games page use that folder as Steam instead of the real one. Put `steamapps\libraryfolders.vdf` and `steamapps\appmanifest_730.acf` in it (see `FakeSteam` in `GamesTests.cs`) to try the autoexec builder **without touching your real CS2 files**. Always use it when testing Save or Restore.
- `ISITCOOKED_DATA_DIR=<folder>` makes the app keep its GPU checks in `<folder>\GpuChecks` instead of `%LOCALAPPDATA%\IsItCooked\GpuChecks`, and Power watch its files in `<folder>\PowerWatch`. Use it to try the GPU check, pin, note and delete **without touching your real checks**. To see a row under **Hard resets**, copy a watch file there whose last line is a minute or two before a hard reset in your own System log.
- `ISITCOOKED_UPDATE_FEED=file:///C:/path/feed.json` makes the update check read a local file shaped like GitHub's [latest-release answer](https://docs.github.com/en/rest/releases/releases#get-the-latest-release) instead of asking GitHub. Each asset needs `name`, `browser_download_url` and `digest` (`sha256:<hex>`). Only `file:` URLs work, for the feed and its downloads. To see the banner, build a copy with a lower `-Version` and point it at a feed for your current build.
- `IsItCooked-Setup.exe /test:<folder> /dir:<folder>\inst` runs the real installer but puts shortcuts in `<folder>`, skips the *Settings > Apps* entry and the driver. Remove it again with `Uninstall.exe /uninstall /silent /test:<folder>`: it deletes `<folder>\IsItCooked\GpuChecks`, never your real checks. `/nodriver` hides the driver option.
- `ISITCOOKED_SETUP_PAGE=<0-3>` opens the installer wizard at that page (for screenshots).
- `ISITCOOKED_READ_PC=1` lets the `ReadThisPc` test print what the GPU quick checks see on this PC: `dotnet test tests\IsItCooked.Core.Tests --filter "Name=ReadThisPc" --logger "console;verbosity=detailed"`.
- To try Limited mode on an admin account: `$env:__COMPAT_LAYER='RunAsInvoker'; .\dist\IsItCooked.exe`.

If you can, test both **as administrator** and **without**.

## Sending a pull request

1. Fork the repo and create a branch: `git checkout -b fix/fan-names-on-asus`.
2. Make focused commits with short, imperative messages ("Add NVMe temperature warning", not "stuff").
3. Push and open a pull request. Fill in the template: what changed, how you tested, and which hardware you tested on. Add screenshots for UI changes.
4. GitHub automatically builds your PR and runs the smoke tests. A green check is required.
5. A maintainer reviews it. Small follow-up changes are normal; don't be discouraged!

By contributing, you agree that your contribution is released under the project's license, GPL-3.0-or-later (see [LICENSE](LICENSE)).

## Releasing (maintainers)

1. Update `IsItCookedVersion` in `Directory.Build.props`. It sets the version of every exe and manifest.
2. Commit, then tag and push: `git tag v2.0.0` and `git push origin v2.0.0`. The tag must match the version from step 1. The release job refuses to publish otherwise, because the app compares the two to decide whether an update is newer. A tag like `v2.0.0-beta.1` is published as a pre-release of 2.0.0, for testers.
3. GitHub Actions builds and tests it, checks that both exes carry the tag's version, and publishes a release with the installer, the portable exe and the share zip. Its notes are generated from the commits: edit them on the release page. (Every push to `main` and every pull request runs the same build and tests; only a `v*` tag publishes.)
4. Everyone gets it in the app: the next time they open it, a banner offers the update. The app finds the files by name, so keep them called `IsItCooked-Setup.exe` and `IsItCooked.exe`. Drafts and pre-releases are never offered.

## Questions?

Open an issue. Be kind, and see the [code of conduct](CODE_OF_CONDUCT.md).
