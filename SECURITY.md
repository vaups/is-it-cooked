# Security policy

Is It Cooked? runs with administrator rights when you allow it, reads crash dumps and event logs, and can download and run two programs: its own updates and the PawnIO driver installer. Security reports are taken seriously.

## Supported versions

Only the latest release gets fixes. Please update before reporting.

## Reporting a vulnerability

Please **don't open a public issue** for security problems. Instead, [report it privately](https://github.com/vaups/is-it-cooked/security/advisories/new) through GitHub (the repository's **Security and quality** tab, then **Report a vulnerability**). Include:

- what an attacker could do, and how (steps or a proof of concept)
- the app version and Windows version

You'll get a reply as soon as possible. A fix is released first, then the problem is disclosed.

## What the app does and doesn't do

No telemetry or analytics, and no accounts. Nothing about your PC is sent anywhere. It never changes Windows settings on its own, and never downloads or flashes a BIOS: fixes are explained, and you apply them.

### Network

The app goes online for three things only:

- **Update check.** When the app starts (turn it off with **Check at startup** in *Settings*) or when you click **Check now**, it asks GitHub's API for this repository's latest release. Drafts and pre-releases are never offered. Besides your IP address, which any web request reveals, the request carries only the app's version, in the User-Agent header.
- **Update download.** When you click **Update now**, it downloads the new file, only from this repository's releases. It runs it only if its SHA-256 matches the checksum GitHub published for that file and its version matches the release (see [`Updater.cs`](src/IsItCooked.Core/Updates/Updater.cs)). If GitHub published no checksum, it opens the release page instead. The checksum catches a broken or tampered download. The app isn't code-signed, so, like any unsigned app that updates itself, it trusts what is published on this repository's releases page.
- **Sensor driver.** When you ask for it (in the installer or with **Get more sensors...**), it downloads `PawnIO_setup.exe` from PawnIO's official GitHub releases. It runs the file only if its Authenticode signature is valid and was issued to PawnIO's author (see [`PawnIo.cs`](src/IsItCooked.Core/Drivers/PawnIo.cs)).

The command-line switches `--update-check`, `--update-download` and `--get-pawnio` do the same, and never run what they download. `.\build.ps1 -CheckLinks` opens every web link the app can show; it's for maintainers and isn't part of the app.

### What it writes

| What | Where | When |
|---|---|---|
| Settings: `Theme`, `TimeRange`, `CheckForUpdates`, `PowerWatch` | `HKEY_CURRENT_USER\Software\IsItCooked` | When you pick a theme or a time range, or switch **Check at startup** or **Power watch** |
| Each GPU driver and BIOS version it has seen, with the date | `HKEY_CURRENT_USER\Software\IsItCooked\Seen` | During a scan, when it first sees one. This is how it can date a BIOS update. |
| Reports | Where you choose (Documents by default), `IsItCooked-report-<date>-<time>.txt` | When you click **Save report** |
| Sensor recordings | Documents, `IsItCooked-sensors-<date>-<time>.csv` | While **Record** is on |
| GPU checks: one sensor reading a second and whether the game was in front, the GPU's name, driver and BIOS version, the game's exe name (`cs2.exe`) and your note | `%LOCALAPPDATA%\IsItCooked\GpuChecks`, one CSV file per check. The newest 50 are kept, plus any you pin. | When a GPU check stops (Stability tests > GPU, or `--gpu-check`), and when you pin, note or delete one |
| Power watch: one line a second with the time, CPU and GPU power, load and temperature, and the +12V, +5V and +3.3V rails. Nothing that names you or the PC. | `%LOCALAPPDATA%\IsItCooked\PowerWatch`, one file per start, about 1 MB at most. Deleted when you switch it off or close the app; a file is only left behind when the PC or the app was cut off. The newest 20 are kept. | While **Power watch** is on (Hardware > Power) |
| An exported GPU check | Documents, `IsItCooked-gpu-check-<date>-<time>.csv` | When you click **Export** |
| Drive test data | `IsItCooked_disktest.tmp` at the root of the tested drive (`%TEMP%` for the Windows drive) | During a drive test; deleted when it ends |
| PawnIO installer | `%TEMP%\IsItCooked\PawnIO_setup.exe` | When you ask for the driver; deleted if the signature check fails |
| Updates | `%TEMP%\IsItCooked\update` | When you click **Update now**. The downloaded exe is deleted at the next start; the installer's `update.log` stays until you uninstall. |
| The old exe, during a portable update | `IsItCooked.exe.old`, next to `IsItCooked.exe` | When a portable copy updates itself; deleted at the next start |
| CS2's `autoexec.cfg`, its backups and a temporary file | CS2's `game\csgo\cfg` folder | Only when you click **Save** or **Restore** and confirm (see below) |
| The app, `Uninstall.exe`, *Is It Cooked* shortcuts on the desktop and Start menu, and the *Settings > Apps* entry (`HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\IsItCooked`) | `%LocalAppData%\Programs\IsItCooked` (or the folder you choose) | When you install or update |

The uninstaller removes the app, its shortcuts, the *Settings > Apps* entry, `HKEY_CURRENT_USER\Software\IsItCooked`, the GPU checks in `%LOCALAPPDATA%\IsItCooked`, the PawnIO installer and `%TEMP%\IsItCooked\update`. It keeps your reports, recordings, exported checks and CS2 files.

GPU checks are never sent anywhere. **Open file...** shows someone else's check and only reads it: the file is never changed, run or added to your list, and its note is shown as plain text. While it records, a check reads Windows' GPU usage counters and the process list every 5 seconds to find the game, and which program's window is in front every second; it never opens the game's process. PawnIO stays installed: remove it in *Settings > Apps*.

To date driver and Windows updates the app also reads Windows' own records (event logs, `C:\Windows\INF\setupapi.dev*.log`, the installed-updates list and the registry). It only reads them. For the chipset driver's version it reads the installed apps list.

### What it opens

Nothing opens until you click.

- **Web pages** open in your normal browser. Links in findings, the Games checklist and the BIOS & drivers page come from one reviewed list of official vendor pages ([`LinkTable.cs`](src/IsItCooked.Core/Recommendations/LinkTable.cs)), with no tracking parameters. The About page links to this repository and Ko-fi ([`AppInfo.cs`](src/IsItCooked.Core/AppInfo.cs)). **What's new** opens a release page of this repository. If the PawnIO download fails, the app offers to open https://pawnio.eu. The app itself never fetches any of these pages.
- **Verify game files** hands `steam://validate/730` to Steam, which checks Counter-Strike 2's files.
- The Games checklist's **Settings** buttons open a page of Windows Settings (`ms-settings:`).
- `LinkTable.CanOpen` allows only `https://`, `steam://validate/` and `ms-settings:` links for findings and the checklist.
- **Copy** buttons only copy text, such as a command for you to paste into PowerShell. The app never runs it.
- **Restart as admin** reopens the app, and Windows asks for permission.
- The PawnIO installer and updates run only after the checks above.

### Counter-Strike 2

The Games page reads Steam's library list (`libraryfolders.vdf`, `appmanifest_730.acf`), CS2's crash dumps and its config folder. It never opens the game's process or memory, injects nothing and draws no overlay; it only checks Windows' process list for `cs2.exe`. The one game file it writes is `autoexec.cfg`. Before it writes, the old file is copied next to it as `autoexec.cfg.<date>-<time>.bak`, and a backup is never overwritten. **Restore** puts any backup back, after backing up the current file. If the file changed since the app read it, **Save** stops and says so. It never edits Steam's files: the launch option is shown for you to copy.

### BIOS downloads

The **BIOS downloads** button on the BIOS & drivers page puts your board or PC model in the address of your maker's support page. For Dell, it puts the PC's service tag (serial number) in the address instead, because that's how Dell's site finds the right BIOS; the button's tooltip says so. The serial number is read only when you click, and is never stored, shown or logged.
