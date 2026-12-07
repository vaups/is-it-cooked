Is It Cooked? - find out before it is
=====================================

A free, open-source PC health & stability checker.
Source code, updates and help: https://github.com/vaups/is-it-cooked
Like it? Buy me a coffee: https://ko-fi.com/vaups

What it does
- Explains crashes and blue screens in plain English, with a timeline
- Shows live temperatures, power, clock speeds and fan speeds
- Checks your drives' health and remaining life
- Runs CPU, memory and drive stability tests
- Shows your BIOS and driver versions, with a link to your board's BIOS downloads
- Counter-Strike 2: crash help, a performance checklist and an autoexec builder
- Gives your PC a verdict: not cooked, getting toasty, or cooked, with steps to fix each problem

How to install
1. Run IsItCooked-Setup.exe.
2. Windows may say "Windows protected your PC" because the app isn't code-signed.
   Click "More info", then "Run anyway".
3. Follow the steps. It installs just for your Windows account, so no admin password
   is needed - unless you tick the optional sensor driver, then Windows asks for permission.

Needs 64-bit Windows 10 or 11.
To remove it: Settings > Apps > Installed apps > Is It Cooked?

Tips
- Start on the Overview page for the verdict.
- Save your work before running the stability tests - an unstable PC can crash during them.
- When a new version is out, the app tells you. Click "Update now" to get it.

Open-source parts it uses (full list in THIRD-PARTY-NOTICES.txt)
- Sensor library: LibreHardwareMonitorLib (MPL-2.0)
  https://github.com/LibreHardwareMonitor/LibreHardwareMonitor
- Window and controls: WPF UI (MIT)
  https://github.com/lepoco/wpfui
- Optional sensor driver: PawnIO (downloaded from its official page only if you tick it)
  https://pawnio.eu  -  https://github.com/namazso/PawnIO
