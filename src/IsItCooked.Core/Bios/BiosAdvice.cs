// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    /// <summary>
    /// Whether a BIOS update is worth the trouble now. Optional when the BIOS is under 9 months old (the age the "Old BIOS"
    /// finding uses) and nothing in the time range points at firmware: no WHEA hardware errors and no blue screens of the
    /// kinds BIOS updates fix (0x124 WHEA_UNCORRECTABLE_ERROR, 0x9C MACHINE_CHECK_EXCEPTION, 0x101 CLOCK_WATCHDOG_TIMEOUT).
    /// </summary>
    public sealed class BiosAdvice
    {
        public const int OldAfterMonths = 9;
        public static readonly uint[] FirmwareStopCodes = { 0x124, 0x9C, 0x101 };

        BiosAdvice(bool optional, string reason)
        {
            Optional = optional; Reason = reason;
        }

        public bool Optional { get; }
        /// <summary>"Update optional" or "Update suggested".</summary>
        public string Text { get { return Optional ? "Update optional" : "Update suggested"; } }
        /// <summary>Why, for a tooltip: "Under 9 months old, no hardware errors", "14 months old, 3 hardware errors".</summary>
        public string Reason { get; }
        public Tone Tone { get { return Optional ? Tone.Good : Tone.Warn; } }

        /// <summary>The advice, or null when the BIOS date is unknown and nothing points at firmware (nothing to say).</summary>
        public static BiosAdvice Decide(DateTime? biosDate, DateTime now, int firmwareSignals)
        {
            bool old = biosDate.HasValue && biosDate.Value < now.AddMonths(-OldAfterMonths);
            if (!old && firmwareSignals <= 0)
                return biosDate.HasValue ? new BiosAdvice(true, "Under " + OldAfterMonths + " months old, no hardware errors") : null;
            var why = new List<string>();
            if (old) why.Add(Dates.Span(now - biosDate.Value) + " old");
            if (firmwareSignals > 0) why.Add(Dates.Count(firmwareSignals, "hardware error"));
            return new BiosAdvice(false, string.Join(", ", why.ToArray()));
        }

        /// <summary>From the last scan: the advice for events and crash dumps from <paramref name="since"/> on.</summary>
        public static BiosAdvice Decide(DateTime? biosDate, DateTime now, IEnumerable<CrashEvent> events, IEnumerable<DumpInfo> dumps, DateTime since)
        {
            return Decide(biosDate, now, FirmwareSignals(events, dumps, since));
        }

        static readonly Regex StopCode = new Regex(@"0x([0-9A-Fa-f]+)");

        /// <summary>
        /// WHEA hardware errors plus blue screens with a firmware stop code. The same blue screen can show up in the event
        /// log, as a Windows Error Reporting report and as a dump, so those count once: the most any one of them has.
        /// </summary>
        public static int FirmwareSignals(IEnumerable<CrashEvent> events, IEnumerable<DumpInfo> dumps, DateTime since)
        {
            var ev = (events ?? Enumerable.Empty<CrashEvent>()).Where(e => e != null && e.Time >= since).ToList();
            int whea = ev.Count(e => e.Category == "Hardware");
            int logged = ev.Count(e => e.Category == "BSOD" && e.Source == "Microsoft-Windows-WER-SystemErrorReporting" && IsFirmwareCode(CodeOf(e.Summary)));
            int reported = ev.Count(e => e.Category == "BSOD" && e.Source != "Microsoft-Windows-WER-SystemErrorReporting" && IsFirmwareCode((uint)e.Id));
            int dumped = (dumps ?? Enumerable.Empty<DumpInfo>()).Count(d => d != null && (d.CrashTime ?? d.FileTime) >= since && IsFirmwareCode(d.Code));
            return whea + Math.Max(logged, Math.Max(reported, dumped));
        }

        static bool IsFirmwareCode(uint code) { return FirmwareStopCodes.Contains(code & 0x0FFFFFFF); }

        static uint CodeOf(string summary)
        {
            var m = StopCode.Match(summary ?? "");
            uint c;
            return m.Success && uint.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c) ? c : 0;
        }
    }

    /// <summary>One line of the BIOS &amp; drivers page: "BIOS", "F13e · Oct 19 · 1 month old", and a second, quieter line.</summary>
    public sealed class InfoRow
    {
        public InfoRow(string label, string value, string detail = "") { Label = label; Value = value; Detail = detail ?? ""; }
        public string Label { get; }
        public string Value { get; }
        public string Detail { get; }
    }

    /// <summary>What the BIOS &amp; drivers page says, worked out here so it can be tested.</summary>
    public static class DriversView
    {
        /// <summary>Board (or PC), BIOS, one row per graphics card, and the chipset driver.</summary>
        public static List<InfoRow> Rows(PcIdentity pc, DateTime now)
        {
            var rows = new List<InfoRow>();
            if (pc == null) return rows;
            rows.Add(new InfoRow(pc.IsOem || pc.IsVirtual ? "PC" : "Board", Or(pc.Name, "Unknown")));
            rows.Add(new InfoRow("BIOS", Dated(pc.BiosVersion, pc.BiosDate, now)));
            if (pc.Gpus.Count == 0) rows.Add(new InfoRow("GPU driver", "Not found"));
            foreach (var g in pc.Gpus) rows.Add(new InfoRow("GPU driver", Dated(g.FriendlyVersion, g.Date, now), g.Device));
            rows.Add(pc.Chipset == null ? new InfoRow("Chipset driver", "Not found")
                                        : new InfoRow("Chipset driver", Dated(pc.Chipset.Version, pc.Chipset.Date, now), pc.Chipset.Device));
            return rows;
        }

        /// <summary>"F13e · Oct 19 · 1 month old": version, date and age, leaving out what isn't known.</summary>
        public static string Dated(string version, DateTime? date, DateTime now)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(version)) parts.Add(version.Trim());
            if (date.HasValue)
            {
                parts.Add(Dates.Short(date.Value, now));
                if (date.Value <= now) parts.Add(Dates.Span(now - date.Value) + " old");
            }
            return parts.Count == 0 ? "Unknown" : string.Join(" · ", parts.ToArray());
        }

        /// <summary>The flash tool built into each maker's BIOS.</summary>
        public static string FlashTool(string vendor)
        {
            switch (vendor)
            {
                case "ASUS": return "EZ Flash";
                case "MSI": return "M-Flash";
                case "Gigabyte": return "Q-Flash";
                case "ASRock": return "Instant Flash";
                default: return null;
            }
        }

        /// <summary>
        /// How to update safely, in a few steps. A desktop board: the right file on a USB stick, the BIOS's own flash tool,
        /// no power cuts, and XMP/EXPO back on (the update resets it). A laptop or prebuilt: the maker's own updater.
        /// </summary>
        public static List<string> GuideSteps(PcIdentity pc)
        {
            if (pc != null && pc.IsOem)
            {
                var oem = new List<string> { "Download the update for this exact model" };
                if (pc.IsLaptop) oem.Add("Plug in the charger");
                oem.Add("Run it and let the PC restart");
                oem.Add("Don't switch off until it's done");
                return oem;
            }
            string vendor = pc == null ? null : pc.Vendor;
            string tool = FlashTool(vendor);
            return new List<string>
            {
                vendor == "Gigabyte" ? "Download the BIOS for this board and its revision (printed on the board)" : "Download the BIOS for this exact board",
                "Copy it to a USB stick (FAT32)",
                tool != null ? "Restart into the BIOS and open " + tool : "Restart into the BIOS and open its flash tool",
                "Don't switch off until it's done",
                "Turn XMP/EXPO back on",
            };
        }

        static string Or(string value, string fallback) { return string.IsNullOrWhiteSpace(value) ? fallback : value; }
    }
}
