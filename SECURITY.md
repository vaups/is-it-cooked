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

- No telemetry or analytics, and no accounts. Nothing about your PC is sent anywhere.
- It uses the network for two things only:
  - **Update check.** When the app starts (you can turn this off under *Settings*), it asks GitHub's API for this repository's latest release. Besides your IP address, which any web request reveals, the request carries only the app's version, in the User-Agent header. When you click **Update now**, it downloads the new file from this repository's releases, checks that its SHA-256 matches the checksum GitHub published for that file and that its version matches the release, and only then runs it (see [`Updater.cs`](src/IsItCooked.Core/Updates/Updater.cs)). The checksum catches a broken or tampered download. The app isn't code-signed, so, like any unsigned app that updates itself, it trusts what is published on this repository's releases page.
  - **Sensor driver.** When you ask for it, it downloads `PawnIO_setup.exe` from PawnIO's official GitHub releases. It runs the file only if its Authenticode signature is valid and was issued to PawnIO's author (see [`PawnIo.cs`](src/IsItCooked.Core/Drivers/PawnIo.cs)).
- It keeps a few things on your PC, never online: its settings, and a note of each GPU driver and BIOS version it has seen and when (`HKEY_CURRENT_USER\Software\IsItCooked`, removed by the uninstaller). The note is how it can date a BIOS update. To date driver and Windows updates it also reads Windows' own records (event logs, `C:\Windows\INF\setupapi.dev*.log`, the installed-updates list and the registry). It only reads them.
- Web links open in your browser, and only when you click them. They come from one reviewed list of official vendor pages ([`LinkTable.cs`](src/IsItCooked.Core/Recommendations/LinkTable.cs)), with no tracking parameters. The app itself never fetches them.
- Two other kinds of button open something outside the app, also only on a click: **Verify game files** hands `steam://validate/730` to Steam, which checks Counter-Strike 2's files, and the Games checklist's **Settings** buttons open a page of Windows Settings (`ms-settings:`). `LinkTable.CanOpen` allows only these and `https://` links.
- **Counter-Strike 2.** The Games page reads Steam's library list (`libraryfolders.vdf`, `appmanifest_730.acf`), CS2's crash dumps and its config folder. It never opens the game's process or memory, injects nothing and draws no overlay; it only checks Windows' process list for `cs2.exe`. The one file it writes is `autoexec.cfg` in CS2's `game\csgo\cfg` folder, only when you click **Save** or **Restore** and confirm. The old file is first copied next to it as `autoexec.cfg.<date>-<time>.bak`, and **Restore** puts any backup back. It never edits Steam's files: the launch option is shown for you to paste.
- The **BIOS downloads** button on the BIOS & drivers page puts your board or PC model in the address of your maker's support page. For Dell, it puts the PC's service tag (serial number) in the address instead, because that's how Dell's site finds the right BIOS; the button's tooltip says so. The serial number is read only when you click, and is never stored, shown or logged.
- It never changes Windows settings on its own, and never downloads or flashes a BIOS. Fixes are explained, and you apply them.
