# Is It Cooked? tutorial

Start with Part 1: it takes about 5 minutes and covers what most people need. Parts 2 and 3 are there when you want to dig deeper.

- [Part 1: The basics](#part-1-the-basics)
- [Part 2: Going deeper](#part-2-going-deeper)
- [Part 3: Power users](#part-3-power-users)

---

## Part 1: The basics

### 1. Install it

1. Download **IsItCooked-Setup.exe** from the [latest release](../../../releases/latest).
2. If Windows says *"Windows protected your PC"*, click **More info → Run anyway**. This happens with any app that isn't code-signed.
3. In the wizard, keep **Install the sensor driver** ticked if you want CPU temperatures, voltages and fan speeds. Windows will ask for permission for that part.
4. Open **Is It Cooked?** from the desktop or Start menu. Click **Yes** if Windows asks for administrator rights: the app can see a lot more that way.

### 2. Read the verdict

The **Overview** page scans your PC (it takes a few seconds) and gives a verdict at the top:

![Overview](images/overview.png)

- 🟢 **Not cooked**: fine.
- 🟡 **Getting toasty**: not urgent, but worth fixing.
- 🔴 **Cooked**: something needs attention.

Each card checks one thing:

| Card | What it checks |
|---|---|
| **Stability** | Blue screens and hard resets (when the PC froze and had to be switched off) |
| **Graphics** | GPU driver crashes, GPU hangs and black screens |
| **Hardware errors** | Errors your CPU, memory controller or PCIe slots reported (called "WHEA" errors) |
| **Drives** | Drive health, free space, and whether apps are allowed to save files |
| **Temperatures** | CPU, GPU and drive temperatures right now |
| **Windows setup** | Old BIOS, risky "tweaks", too many hardware tools fighting each other |

Under the cards, **What we found** lists only what needs fixing, worst first. Click one for the details: what it means, numbered steps to fix it, and buttons. A button may open the official driver or support page in your browser, copy a command for you to paste into PowerShell (run as administrator), or open the right page of the app, such as the Memory test. Nothing opens or runs until you click. **Save full report** writes the same steps and links into the text file.

**Pick a time range.** The app looks at the last 180 days unless you change it. Use the range box at the top to pick 24 hours, 7, 30 or 90 days, **All time** (everything Windows still has), or **Since a date...**. When the app can date your GPU driver, BIOS or last Windows upgrade, the list also has choices like **Since NVIDIA driver 581.80 (Nov 20)**. The verdict, cards and findings are worked out again for the range you pick, and a note such as "12 older hidden" says what's left out. The Crashes & errors page and the saved report use the same range, and the app remembers it.

**The crash timeline** shows crashes and errors per day (per hour for 24 hours, per week or month for long ranges). Red is a crash, amber a warning, grey an app crash. Thin blue lines mark GPU driver, BIOS and Windows updates. Point at a bar, or use the arrow keys, to read what happened that day. Click a bar to open its events on the Crashes & errors page.

If crashes stopped after one of those updates, the Overview says so, for example: "No GPU crashes since NVIDIA driver 581.80 (Nov 20)". Point at it to see how many there were before. Click **Show since then** to switch the range. If crashes *started* after an update, it says that too: that update may be the cause.

### 3. "My PC is cooked." Now what?

Try these in order. Most problems are fixed by the first one or two.

| If this is red or amber | Try this first |
|---|---|
| **Stability** | Undo any overclock or undervolt (CPU, GPU, RAM/XMP/EXPO). Update the chipset and GPU drivers. Then run the Memory test (step 4). |
| **Graphics** | Do a clean GPU driver reinstall (use DDU in Safe Mode, then install the latest driver). Reseat the GPU power cable at both ends. Check the GPU hot spot on the **Hardware** page, **GPU** tab. |
| **Hardware errors** | Undo overclocks, update the BIOS, then run the CPU and Memory tests. These errors almost always mean hardware or overclock instability. |
| **Drives** | Free up space so 10–15% stays free. Back up right away if a drive's health isn't "Healthy". If a drive says "only admins can write here", see [Drive tests](#drive-tests). |
| **Temperatures** | Clean the dust out, check that all fans spin, and improve case airflow. Old thermal paste can be replaced. |
| **Windows setup** | Update the BIOS from your motherboard maker's site (see [BIOS & drivers](#bios--drivers)). Keep one monitoring tool and one RGB tool, and uninstall the rest. |

The **Crashes & errors** page shows each event with its date, for the same time range as the Overview. Click one to see details. Its timeline works like the Overview's: click a bar to jump to that day's events.

### 4. Run your first test

> **Save your work first.** An unstable PC can crash during a test. That's the point of the test, but you don't want to lose anything.

Open **Stability tests**.

1. **Memory** tab: click **All free RAM**, set **30** minutes, then **Start**.
2. **CPU** tab: choose **All cores**, set **10** minutes, then **Start**.

**PASS** means no errors were found. **FAIL** means at least one wrong result, and even one error means the PC is not stable at its current settings (usually an overclock, undervolt or memory profile that's too aggressive).

### 5. Keep it up to date

When a new version is out, a banner on the **Overview** page says so. Click **Update now**: the app downloads it, checks it, and reopens as the new version a few seconds later. Clicked **Not now**? The **● Update** line in the sidebar brings the banner back. **Settings** has a **Check now** button, and a **Check at startup** switch to turn off if you'd rather the app didn't check by itself.

That's the basics. 🎉

---

## Part 2: Going deeper

### The Hardware page

Its tabs, **CPU, GPU, Memory, Storage, Power and Fans**, each have big tiles for the key numbers, a live graph of the last two minutes and a full sensor list. Click a sensor in the list to graph it. Every reading shows:

- **Current**: right now
- **Min / Max**: the lowest and highest since the app started (or since you clicked **Reset min/max**)

Leave the app open while you game, then check **Max**: it shows how hot or power-hungry things got under load.

Rough guide for temperatures under heavy load (check your model's specs; some run hotter by design):

| Part | Comfortable | Getting hot |
|---|---|---|
| Desktop CPU | under ~85 °C | 90 °C+ (some Ryzen chips run up to 95 °C by design) |
| GPU core | under ~80 °C | 85 °C+ |
| GPU hot spot / memory | under ~95 °C | 100 °C+ |
| NVMe SSD | under ~60 °C | 70 °C+ (it will slow down to protect itself) |
| Hard drive | under ~45 °C | 50 °C+ |

### Is the graphics card held back?

Every scan also checks for four common reasons a graphics card runs slower than it should. If one is found, it shows in **What we found** and at the top of the **GPU** tab:

- **Screen on motherboard**: the monitor cable is in the motherboard's port, so games run on the processor's built-in graphics. Move it to the graphics card.
- **GPU at x4 (can do x16)**: the card has fewer PCIe lanes (data lanes to the motherboard) than it can use. It's in a slower slot, not pushed all the way in, or on a riser cable. Skipped while the card is busy, and for AMD cards and laptops, which use fewer lanes on purpose.
- **On battery**: a laptop's graphics card runs much slower without the charger.
- **Power limit 80%**: an NVIDIA card's power limit was turned down, usually in a tuning app such as MSI Afterburner.

On NVIDIA cards the **GPU** tab's sensor list also shows two rows:

- **PCIe link**: the speed and lanes right now, for example `Gen4 x16`. At idle every NVIDIA card drops to Gen1 to save power, so `Gen1 x16 (idle)` is normal. Fewer lanes than the card can use reads like `Gen4 x8 (max x16)`.
- **Limited by**: what's capping the clock right now, such as **Power limit**, **Temperature** or **Idle**. Under a full game load **Power limit** or **Reliability** is normal; **Temperature** or **Overheating** means it needs better cooling.

**Record** saves both as numbers too (`PCIe gen`, `PCIe lanes`, and a 0/1 column for each **Limited by** reason), so you can see them in Excel next to clocks and temperatures.

### BIOS & drivers

This page lists your board (or, for laptops and prebuilt PCs, the model), the BIOS version and date, and the GPU and chipset driver versions with their dates.

Next to the BIOS it says **Update optional** or **Update suggested**. Point at it to see why: a BIOS over 9 months old, or hardware errors and blue screens that BIOS updates often fix, make it suggested.

**BIOS downloads** opens your maker's BIOS page for your exact board or model in your browser. Where the maker's site can't be opened at the exact model, it opens their support search with your model filled in. Point at the button to see which site it opens. For Dell PCs it uses the service tag, so Dell's page shows your exact PC; the tag is read only when you click and isn't kept. The app never downloads or installs a BIOS itself.

**How to update safely** has the steps for your kind of PC. Follow your maker's instructions, and never switch off while the update runs.

### Unlock every sensor

Two things unlock CPU temperature, per-core power, motherboard voltages and most fans:

1. **The PawnIO sensor driver.** Tick it in the installer, or click **Get more sensors** on the **Hardware** page. The app downloads it from PawnIO's official page, checks its signature, then Windows asks for permission.
2. **Administrator rights.** If the sidebar says *Limited mode*, click **Restart as admin**.

Already use HWiNFO64? Turn on **Settings → Shared Memory Support** in HWiNFO and leave it running: Is It Cooked? picks up its readings automatically.

### Crash detective: reading a crash

On the **Crashes & errors** page, rows marked **Crash dump** are blue screens. Click one to see:

- **Bugcheck** is the stop code, for example `0x7E SYSTEM_THREAD_EXCEPTION_NOT_HANDLED`, with a one-line meaning.
- **Fault at** is the driver that crashed, for example `nvlddmkm.sys+0x26c151`. `nvlddmkm.sys` is the NVIDIA driver, `amdkmdag.sys` is AMD graphics, and `ntoskrnl.exe` is Windows itself (often a sign of RAM or overclock trouble).
- **Stack** lists the drivers that were running when it crashed, newest first.

Some other event types:

- **Live kernel event** (for example `0x141`, `0x1B8`): Windows recorded a GPU hang or black screen and recovered. Not a crash by itself, but several in a row point at the graphics driver or card.
- **Hard reset with no crash dump**: the PC froze or lost power and had to be switched off. Common causes are a hard freeze, a power cut, or a power supply shutting off under load.

Tip: if the same driver shows up in every crash, that driver (or its hardware) is the suspect. If every crash blames a different driver, suspect RAM or an overclock instead.

### Catch a crash in the act

Random crash while gaming? Click **Record** on the **Hardware** page before you play. The app saves every reading once a second to your **Documents** folder. After a crash, open the newest `IsItCooked-sensors-*.csv` in Excel and look at the last rows: they show temperatures, clocks and power right before it happened.

### Stability testing like a pro

- **One core at a time** (CPU test) runs one core at full boost, then moves to the next. It's the best way to find a weak core when using PBO / Curve Optimizer or an undervolt. Use 60 seconds per core and run it for 30+ minutes.
- **All cores** gives maximum heat and load. 20–30 minutes is a good check, and longer is more thorough.
- **Memory test**: run it for at least 60 minutes after changing RAM settings. One error = unstable.
- After any test, the log says if Windows recorded **WHEA hardware errors** during it. Those count as a failure too.
- Want to go further? These excellent free tools test even harder: OCCT, y-cruncher and Prime95 (CPU); TestMem5 and MemTest86+ (RAM).

### Drive tests

The **Drives** tab of **Stability tests** writes test data, reads it back and checks every byte. It skips Windows' cache, so it measures the drive itself.

- **Speed drops partway through a big test?** That's the SLC cache running out: fast SSD cache memory used for writes. A fuller drive has a smaller cache.
- **"Apps can write" says NO**: programs that aren't running as admin can't save files at that drive's root, so games and launchers fail with "Access denied". To fix it, run this in an **administrator** PowerShell, replacing `D:` with your drive:

  ```powershell
  icacls D:\ /grant "*S-1-5-11:(OI)(CI)M"
  ```

### Counter-Strike 2

The **Games** page finds CS2 through Steam, in any of your Steam libraries. It never touches the game while it runs: no injection, no overlay, nothing in its memory.

**Crashes** lists CS2's crashes in the time range you picked, newest first, each with its likely cause. The app works it out from where the game crashed and from GPU and hardware errors around the same time:

- **GPU driver**: it crashed in the graphics driver, or the driver reset the GPU. Update the driver, and if that doesn't help, remove it with DDU and install it again.
- **Unstable RAM**: a hardware error (WHEA) at the same time, or a memory test that failed. Turn off EXPO/XMP and any overclock, then run the memory test.
- **Out of memory**: Windows ran out of memory for the game. Close other apps and set the page file to *System managed*.
- **An overlay**, such as Discord's or RivaTuner's: it crashed in that overlay. Turn it off.
- **Unknown cause**: click **Verify game files**. Steam checks CS2's files and replaces broken ones.

Click a crash to see what it crashed in and its dump files.

**Checklist** shows how Windows is set up for playing: Game Mode, hardware-accelerated GPU scheduling, the power plan, and which overlays and RGB or monitoring tools are running. Keep the page open while you play and **Hottest in game** shows the highest CPU and GPU temperatures. **Memory test** shows the last memory test's result. Each **Settings** button opens the matching page of Windows Settings: the app only reads, and you make any change yourself.

**Autoexec** writes a few well-known settings to CS2's `autoexec.cfg`: FPS limit, menu FPS limit, FPS counter, max ping, sensitivity, scope sensitivity and volume. Every command is in Valve's current CS2 list, with the game's own limits, and there are no "FPS boost" tricks. Leave a field blank to keep the game's own setting. The box below the form shows exactly what **Save** will write. Before it writes, the app copies the old file to `autoexec.cfg.<date>-<time>.bak` in the same folder, and **Restore** puts any backup back. CS2 runs `autoexec.cfg` when it starts. To make sure it does, copy `+exec autoexec` into Steam: right-click CS2, **Properties**, **Launch options**.

---

## Part 3: Power users

### Installer options

`IsItCooked-Setup.exe` accepts switches, which is handy for setting up several PCs:

| Switch | What it does |
|---|---|
| `/silent` | Install without the wizard (desktop and Start-menu shortcuts included) |
| `/dir:"D:\Apps"` | Install somewhere else (a `IsItCooked` folder is created inside) |
| `/driver` | With `/silent`: also download and install the sensor driver |
| `/log:"C:\path\setup.log"` | Write what setup did to a file |

To uninstall silently: `"%LocalAppData%\Programs\IsItCooked\Uninstall.exe" /uninstall /silent`.

### Where things go

| What | Where |
|---|---|
| The app | `%LocalAppData%\Programs\IsItCooked` (installed just for you) |
| Reports and sensor recordings | your **Documents** folder |
| The downloaded sensor-driver installer | `%TEMP%\IsItCooked` |
| Downloaded updates | `%TEMP%\IsItCooked\update` (cleaned up after updating) |
| Settings (update check, theme, time range) and the GPU driver and BIOS versions the app has seen, with dates | `HKEY_CURRENT_USER\Software\IsItCooked` (the uninstaller removes it) |
| Uninstall entry | *Settings > Apps* (per-user, nothing system-wide) |
| CS2's `autoexec.cfg` and its backups (only after you click **Save** or **Restore**) | CS2's `game\csgo\cfg` folder |

The app never changes Windows settings, and it has no telemetry. It only goes online to check for updates (you can turn that off under **Settings**) and to download what you click for: an update or the sensor driver.

### Command line

When you build from source, `dist\cli\IsItCookedCli.exe` runs everything without a window. It's useful for scripts and testing:

```powershell
IsItCookedCli.exe --report              # inventory + findings
IsItCookedCli.exe --events 90           # crash-related events from the last 90 days
IsItCookedCli.exe --dump                # analyse every file in C:\Windows\Minidump
IsItCookedCli.exe --hw                  # every sensor reading
IsItCookedCli.exe --cpu 600 --cycle 60  # 10-minute core-cycler test, 60 s per core
IsItCookedCli.exe --mem 16384 --passes 5
IsItCookedCli.exe --disk D: --size 4096
```

Exit code `0` means pass and `2` means errors were found.

### Build it and change it

See [CONTRIBUTING.md](../CONTRIBUTING.md). It covers building, how the code is organised, and how to send a pull request.
