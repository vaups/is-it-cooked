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
3. In the wizard, keep **Install the sensor driver** ticked if you want CPU temperatures, voltages and fan speeds. Windows asks for permission for that part.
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

Under the cards, **What we found** lists only what needs fixing, worst first. Click one to see what it means, numbered steps to fix it, and buttons. A button opens the official driver or support page in your browser, copies a command for you to paste into PowerShell (run as administrator), or opens the right page of the app, such as the Memory test. Point at a button to see which. Nothing opens or runs until you click. **Save report** writes it all to a text file.

The app looks at the last 180 days. To change that, see [Time range and crash timeline](#time-range-and-crash-timeline).

### 3. "My PC is cooked." Now what?

Try these in order. Most problems are fixed by the first one or two.

| If this is red or amber | Try this first |
|---|---|
| **Stability** | Undo any overclock or undervolt (CPU, GPU, RAM/XMP/EXPO). Update the chipset and GPU drivers. Then run the Memory test (step 4). |
| **Graphics** | Do a clean GPU driver reinstall (use DDU in Safe Mode, then install the latest driver). Reseat the GPU power cable at both ends. Check the GPU hot spot on the **Hardware** page, **GPU** tab. |
| **Hardware errors** | Undo overclocks, update the BIOS, then run the CPU and Memory tests. These errors almost always mean hardware or overclock instability. |
| **Drives** | Free up space so 10–15% stays free. Back up right away if a drive's health isn't "Healthy". If a finding says apps can't write to a drive, see [Drive tests](#drive-tests). |
| **Temperatures** | Clean the dust out, check that all fans spin, and improve case airflow. Old thermal paste can be replaced. |
| **Windows setup** | Update the BIOS from your motherboard maker's site (see [BIOS & drivers](#bios--drivers)). Keep one monitoring tool and one RGB tool, and uninstall the rest. |

The **Crashes & errors** page lists every event with its date. Click one to see its details.

### 4. Run your first test

> **Save your work first.** An unstable PC can crash during a test. That's the point of the test, but you don't want to lose anything.

Open **Stability tests**.

1. **Memory** tab: click **All free RAM**, set **30** minutes, then **Start**.
2. **CPU** tab: choose **All cores**, set **10** minutes, then **Start**.

**PASS** means no errors were found. **FAIL** means at least one wrong result, and even one error means the PC is not stable at its current settings (usually an overclock, undervolt or memory profile that's too aggressive).

### 5. Keep it up to date

When a new version is out, a banner on the **Overview** says so. Click **Update now**: the app downloads it, checks it, and reopens as the new version a few seconds later. Clicked **Not now**? The **● Update** line in the sidebar brings the banner back.

That's the basics. 🎉

---

## Part 2: Going deeper

### Time range and crash timeline

The Overview, **Crashes & errors** and the saved report all use one time range: 180 days unless you change it. Pick it in the box on either page, or in **Settings**:

- 24 hours, 7, 30, 90 or 180 days
- **All time**: everything Windows still has
- **Since a date...**: opens a calendar
- **Since NVIDIA driver 581.80 (Nov 20)** and the like, when the app can date your GPU driver, BIOS or last Windows upgrade. These follow the change: after the next driver update, it means the new driver.

The verdict, cards and findings are worked out again for the range, and a note such as "12 older hidden" says what's left out. The app remembers your choice.

**The crash timeline** shows crashes and errors per day (per hour for 24 hours, per week or month for long ranges). Red is a crash, amber a warning, grey an app crash. Thin blue lines mark GPU driver, BIOS and Windows updates. Point at a bar, or use the arrow keys, to read what happened. Click a bar, or press Enter, to open its events on **Crashes & errors**.

If crashes stopped after one of those updates, the Overview says so, for example: "No GPU crashes since NVIDIA driver 581.80 (Nov 20)". Point at it to see how many there were before. **Show since then** switches the range. If crashes *started* after an update, it says that too: that update may be the cause.

### Settings

- **Theme**: System, Light or Dark.
- **Updates**: **Check now** asks GitHub right away. **Check at startup** asks each time the app opens; turn it off if you'd rather it didn't. Only the version number comes back: nothing about your PC is sent.
- **Time range**: the same range as on the Overview. The app opens with the last one you picked.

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

### Is it the power supply?

A power supply has no sensor a program can read (only a few "digital" models with a USB data cable do; theirs show in the **Power** tab's sensor list). And when a PC cuts out, Windows has no time to log anything. So the app looks at two things instead:

- **The rails.** The **Power** tab has a tile for **+12V**, **+5V** and **+3.3V**, as your motherboard measures them. Red means more than 5% off. Many boards measure only some of them; a tile without one shows **n/a**.
- **Power watch.** Switch it on in the **Power** tab and keep the app open (minimised is fine). Every second it saves what the CPU and graphics card draw, how busy and how hot they are, and the rails. After the next hard reset, **Hard resets** on the same tab shows the last readings before the PC died, and a verdict:

| Verdict | What it means | Try |
|---|---|---|
| **Under load** | It died while working hard. That's when a weak power supply or a loose power plug gives up. | Push the GPU and CPU power plugs fully in, at both ends. Lower the GPU power limit to 70%: if the resets stop, it's the power supply or a cable. Then try another power supply. |
| **+12V dropped** | The +12V rail sagged right before the end. | The same. |
| **Overheated** | The CPU or the graphics card was at its limit. | Check the cooler's pump and fans, the dust and the thermal paste. |
| **At idle** | It died doing nothing. Load isn't the cause. | Plug the PC straight into the wall, update the BIOS, then try another power supply. |
| **Froze** | Someone held the power button. A power supply doesn't do that. | Undo overclocks, run the CPU and memory tests. |

**Last reading** is when the last sample was saved. A long gap to **Restart** is the time the PC was off. The verdict narrows it down; it can't prove a power supply is bad. Swapping in a known-good one is still the real test.

Power watch stays on between starts until you switch it off. It writes about 1 MB to `%LOCALAPPDATA%\IsItCooked\PowerWatch` and deletes its file when you close the app: only a watch that was cut off is kept.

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

### Why is my game slow?

The quick checks above look at the PC sitting still. The **GPU check** watches the graphics card while you play and says what held it back.

1. Open **Stability tests > GPU**. Type a note if you like (the map and settings), then click **Start**.
2. Play for 5 minutes or more. It keeps recording when you switch to the game or another page, and stops by itself after 60 minutes. Seconds count while the game is in front or the GPU is at 30% load or more, so time on the desktop doesn't.
3. Click **Stop**. You get a line of numbers (`21 min · GPU 96% · 2,610 of 2,640 MHz · 74 °C (hot spot 86 °C) · 310 of 320 W · VRAM 9.1 of 16 GB`), what held the card back, worst first, and charts of the whole check.

| Verdict | What it means | What to try |
|---|---|---|
| **Overheating** | The card hit its emergency heat limit. | Clean the dust out, check the case fans spin, replace the thermal paste. |
| **Heat-limited 34% of the time** | It slowed down to stay cool. On AMD and Intel cards it says *Probably*: they don't report why they slow down. | Clean the dust out, improve case airflow. If the hot spot is far above the core, replace the thermal paste. |
| **Power brake** | The power supply told the card to slow down. | Check the 12V cable at both ends. Use separate cables, not one split cable. |
| **PCIe Gen3 x8 under load (can do Gen4 x16)** | The slot connection was slower than card and slot allow. | Use the top long slot, push the card all the way in, try without a riser cable, set the slot to Auto in the BIOS. |
| **VRAM full** | Video memory was full. Can cause stutter. | Lower texture quality. |
| **CPU-limited** | One CPU thread was flat out while the GPU waited. | A faster graphics card won't help in this game. |
| **Frame cap or V-Sync on** | The card had time to spare. That's fine. | Nothing. |
| **Full speed** | Nothing held the card back. | Nothing. |

**Prove the fix.** Fix one thing, then run another check in the same game with the same settings. Under the verdicts it says what changed since your last check of that game, and **Compare** shows any two checks side by side: each number better or worse, verdicts that came or went, and driver, BIOS or Windows updates in between. It warns you when the games or the graphics cards differ.

**Past checks** lists every check, newest first. The newest 50 are kept; **Pin** keeps one for good. Each row can also add a **Note**, **Export** a copy to Documents to send to a friend, or **Delete** it. **Open file...** shows a check someone sent you; it's never changed or added to your list.

Checks also show up elsewhere:

- On the crash timeline as diamonds, colored by the verdict. Click one, or press **G** on its column, to open it.
- In **What we found**, when the latest check has a warning and is inside the time range.
- On the **GPU** tab of **Hardware**: the last check's verdict.
- In the saved report, under **GPU CHECK**.

### BIOS & drivers

This page lists your board (or, for laptops and prebuilt PCs, the model), the BIOS version and date, and the GPU and chipset driver versions with their dates. The **Old BIOS** finding has a button that opens it.

Next to the BIOS it says **Update optional** or **Update suggested**. Point at it to see why: a BIOS over 9 months old, or hardware errors and blue screens that BIOS updates often fix, make it suggested.

**BIOS downloads** opens your maker's BIOS page for your exact board or model in your browser. Where the maker's site can't be opened at the exact model, it opens their support search with your model filled in. Point at the button to see which site it opens. For Dell PCs it uses the service tag, so Dell's page shows your exact PC; the tag is read only when you click and isn't kept. The app never downloads or installs a BIOS itself.

**How to update safely** has the steps for your kind of PC. Follow your maker's instructions, and never switch off while the update runs.

### Unlock every sensor

Two things unlock CPU temperature, per-core power, motherboard voltages and most fans:

1. **The PawnIO sensor driver.** Tick it in the installer, or click **Get more sensors...** on the **Hardware** page (**CPU**, **Power** or **Fans** tab). The app downloads it from PawnIO's official page, checks its signature, then Windows asks for permission.
2. **Administrator rights.** If the sidebar says *Limited mode*, click **Restart as admin**.

Already use HWiNFO64? Turn on **Settings → Shared Memory Support** in HWiNFO and leave it running: Is It Cooked? picks up its readings automatically.

### Crash detective: reading a crash

On the **Crashes & errors** page, rows marked **Crash dump** are blue screens. Click one to see:

- **Bugcheck** is the stop code, for example `0x7E SYSTEM_THREAD_EXCEPTION_NOT_HANDLED`, with a one-line meaning.
- **Fault at** is the driver that crashed, for example `nvlddmkm.sys+0x26c151`. `nvlddmkm.sys` is the NVIDIA driver, `amdkmdag.sys` is AMD graphics, and `ntoskrnl.exe` is Windows itself (often a sign of RAM or overclock trouble).
- **Stack** lists the drivers that were running when it crashed, newest first.

Some other event types:

- **Live kernel event** (for example `0x141`, `0x1B8`): Windows recorded a GPU hang or black screen and recovered. Not a crash by itself, but several in a row point at the graphics driver or card.
- **Hard reset with no crash dump**: the PC froze or lost power and had to be switched off. Common causes are a hard freeze, a power cut, or a power supply shutting off under load. [Power watch](#is-it-the-power-supply) tells them apart the next time it happens.

Tick **App crashes** to list programs that crashed too. **Open dump...** reads a crash dump file you pick.

Tip: if the same driver shows up in every crash, that driver (or its hardware) is the suspect. If every crash blames a different driver, suspect RAM or an overclock instead.

### Catch a crash in the act

Random crash while gaming? Click **Record** on the **Hardware** page before you play. The app saves every reading once a second to your **Documents** folder until you click **● Stop recording**. After a crash, open the newest `IsItCooked-sensors-*.csv` in Excel and look at the last rows: they show temperatures, clocks and power right before it happened.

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

**Crashes** lists CS2's crashes in your time range, newest first, each with its likely cause. The app works it out from where the game crashed and from GPU and hardware errors around the same time:

- **GPU driver**: it crashed in the graphics driver, or the driver reset the GPU. Update the driver, and if that doesn't help, remove it with DDU and install it again.
- **Unstable RAM**: a hardware error (WHEA) at the same time, or a memory test that failed. Turn off EXPO/XMP and any overclock, then run the memory test.
- **Out of memory**: Windows ran out of memory for the game. Close other apps and set the page file to *System managed*.
- **An overlay**, such as Discord's or RivaTuner's: it crashed in that overlay. Turn it off.
- **Unknown cause**: click **Verify game files**. Steam checks CS2's files and replaces broken ones.

Click a crash to see what it crashed in and its dump files.

**Checklist** shows how Windows is set up for playing: Game Mode, hardware-accelerated GPU scheduling, the power plan, and which overlays and RGB or monitoring tools are running. Keep the page open while you play and **Hottest in game** shows the highest CPU and GPU temperatures. **Memory test** shows the last memory test's result, and **Open** takes you there. Each **Settings** button opens the matching page of Windows Settings: the app only reads, and you make any change yourself.

**Autoexec** writes a few well-known settings to CS2's `autoexec.cfg`: FPS limit, menu FPS limit, FPS counter, max ping, sensitivity, scope sensitivity and volume. Every command is in Valve's current CS2 list, with the game's own limits, and there are no "FPS boost" tricks. Leave a field blank (**Unchanged**) to keep the game's own setting. The box below the form shows exactly what **Save** will write. Before it writes, the app copies the old file to a backup in the same folder, and **Restore** puts any backup back. CS2 runs `autoexec.cfg` when it starts. To make sure it does, click **Copy** and paste `+exec autoexec` into Steam: right-click CS2, **Properties**, **Launch options**.

---

## Part 3: Power users

### Installer options

`IsItCooked-Setup.exe` accepts switches, which is handy for setting up several PCs:

| Switch | What it does |
|---|---|
| `/silent` | Install without the wizard (desktop and Start-menu shortcuts included) |
| `/dir:"D:\Apps"` | Install somewhere else (an `IsItCooked` folder is created inside) |
| `/driver` | With `/silent`: also download and install the sensor driver |
| `/log:"C:\path\setup.log"` | Write what setup did to a file |

By default it installs to `%LocalAppData%\Programs\IsItCooked`, just for you. To uninstall silently: `"%LocalAppData%\Programs\IsItCooked\Uninstall.exe" /uninstall /silent`.

### Where things go

Reports, sensor recordings and exported GPU checks go to your **Documents** folder. GPU checks are kept in `%LOCALAPPDATA%\IsItCooked\GpuChecks` and Power watch's files in `%LOCALAPPDATA%\IsItCooked\PowerWatch`; the uninstaller removes both. Every file and setting the app writes, and when, is listed in [SECURITY.md](../SECURITY.md#what-it-writes).

### Command line

When you build from source, `dist\cli\IsItCookedCli.exe` runs the scans and tests without a window, for scripts and testing. `--gpu-check 20` records a 20-minute GPU check while you play and saves it with the app's checks; `--gpu-checks` lists them. Its switches are in [CONTRIBUTING.md](../CONTRIBUTING.md#command-line).

### Build it and change it

See [CONTRIBUTING.md](../CONTRIBUTING.md). It covers building, how the code is organised, and how to send a pull request.
