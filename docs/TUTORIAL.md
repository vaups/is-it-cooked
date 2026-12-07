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

Under the cards, **What we found** lists every finding in plain English, worst first.

**Pick a time range.** The app looks at the last 180 days unless you change it. Use **Show** at the top to pick 24 hours, 7, 30 or 90 days, **Everything** Windows still has, or **Since a date...**. When the app can date your GPU driver, BIOS or last Windows upgrade, the list also has choices like **Since NVIDIA driver 581.80 (Nov 20)**. The verdict, cards and findings are worked out again for the range you pick, and a note such as "12 older events hidden" says what's left out. The Crashes & errors page and the saved report use the same range, and the app remembers it.

**The crash timeline** shows crashes and errors per day (per hour for 24 hours, per week or month for long ranges). Red is serious, amber is a warning. Thin blue lines mark GPU driver, BIOS and Windows updates. Point at a bar, or use the arrow keys, to read what happened that day. Click a bar to open its events on the Crashes & errors page.

If crashes stopped after one of those updates, the Overview says so, for example: "No GPU crashes since you installed NVIDIA driver 581.80 on Nov 20 (15 days ago). There were 3 in the 16 days before." Click **Show only events since then** to switch the range. If crashes *started* after an update, it says that too: that update may be the cause.

### 3. "My PC is cooked." Now what?

Try these in order. Most problems are fixed by the first one or two.

| If this is red or amber | Try this first |
|---|---|
| **Stability** | Undo any overclock or undervolt (CPU, GPU, RAM/XMP/EXPO). Update the chipset and GPU drivers. Then run the Memory test (step 4). |
| **Graphics** | Do a clean GPU driver reinstall (use DDU in Safe Mode, then install the latest driver). Reseat the GPU power cable at both ends. Check the GPU hot spot on the **Hardware** page, **GPU** tab. |
| **Hardware errors** | Undo overclocks, update the BIOS, then run the CPU and Memory tests. These errors almost always mean hardware or overclock instability. |
| **Drives** | Free up space so 10–15% stays free. Back up right away if a drive's health isn't "Healthy". If a drive says "only admins can write here", see [Drive tests](#drive-tests). |
| **Temperatures** | Clean the dust out, check that all fans spin, and improve case airflow. Old thermal paste can be replaced. |
| **Windows setup** | Update the BIOS from your motherboard maker's site. Keep one monitoring tool and one RGB tool, and uninstall the rest. |

The **Crashes & errors** page shows each event with its date, for the same time range as the Overview. Click one to see details. Its timeline works like the Overview's: click a bar to jump to that day's events.

### 4. Run your first test

> **Save your work first.** An unstable PC can crash during a test. That's the point of the test, but you don't want to lose anything.

Open **Stability tests**.

1. **Memory** tab: click **Use all free RAM**, set **30** minutes, then **Start**.
2. **CPU** tab: choose **All cores**, set **10** minutes, then **Start**.

**PASS** means no errors were found. **FAIL** means at least one wrong result, and even one error means the PC is not stable at its current settings (usually an overclock, undervolt or memory profile that's too aggressive).

### 5. Keep it up to date

When a new version is out, a banner on the **Overview** page says so. Click **Update now**: the app downloads it, checks it, and reopens as the new version a few seconds later. Clicked **Not now**? The **Update available** line in the sidebar brings the banner back. **Settings** has a **Check for updates** button, and a switch to turn off if you'd rather the app didn't check by itself.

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

### Unlock every sensor

Two things unlock CPU temperature, per-core power, motherboard voltages and most fans:

1. **The PawnIO sensor driver.** Tick it in the installer, or click **Get full CPU/fan/voltage sensors** on the **Hardware** page. The app downloads it from PawnIO's official page, checks its signature, then Windows asks for permission.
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

Random crash while gaming? Click **Record to CSV** on the **Hardware** page before you play. The app saves every reading once a second to your **Documents** folder. After a crash, open the newest `IsItCooked-sensors-*.csv` in Excel and look at the last rows: they show temperatures, clocks and power right before it happened.

### Stability testing like a pro

- **One core at a time** (CPU test) runs one core at full boost, then moves to the next. It's the best way to find a weak core when using PBO / Curve Optimizer or an undervolt. Use 60 seconds per core and run it for 30+ minutes.
- **All cores** gives maximum heat and load. 20–30 minutes is a good check, and longer is more thorough.
- **Memory test**: run it for at least 60 minutes after changing RAM settings. One error = unstable.
- After any test, the log says if Windows recorded **WHEA hardware errors** during it. Those count as a failure too.
- Want to go further? These excellent free tools test even harder: OCCT, y-cruncher and Prime95 (CPU); TestMem5 and MemTest86+ (RAM).

### Drive tests

The **Drives** tab of **Stability tests** writes test data, reads it back and checks every byte. It skips Windows' cache, so it measures the drive itself.

- **Speed drops partway through a big test?** That's the SLC cache running out: fast SSD cache memory used for writes. A fuller drive has a smaller cache.
- **"Normal apps can write?" says NO**: programs that aren't running as admin can't save files at that drive's root, so games and launchers fail with "Access denied". To fix it, run this in an **administrator** PowerShell, replacing `D:` with your drive:

  ```powershell
  icacls D:\ /grant "*S-1-5-11:(OI)(CI)M"
  ```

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
