// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace IsItCooked.Services
{
    /// <summary>"Get full CPU/fan/voltage sensors...": asks first, downloads PawnIO only on yes, checks it, then starts its installer.</summary>
    public static class SensorDriver
    {
        const string Title = "More sensors";

        public static async Task OfferAsync()
        {
            if (PawnIo.Installed)
            {
                await Dialogs.Inform(Title, "PawnIO is installed. Restart as admin to read the CPU sensors.");
                return;
            }
            if (!await Dialogs.Confirm(Title,
                "Install PawnIO?\n\n" +
                "A free, signed sensor driver for CPU temperature, power, voltages and fans. " +
                "Downloaded from its GitHub page and checked first. Windows asks before it installs.\n\n" +
                "Or run HWiNFO64 with Shared Memory Support.",
                "Install", "Cancel"))
                return;

            string setup = null;
            var log = new List<string>();
            var state = AppState.Current;
            state.Background("Downloading PawnIO", () => setup = PawnIo.Download(null, log.Add), async ok =>
            {
                if (setup == null)
                {
                    if (await Dialogs.Confirm(Title, string.Join("\n", log) + "\n\nOpen " + PawnIo.Website + "?", "Open website", "Cancel"))
                        Links.Open(PawnIo.Website);
                    return;
                }
                try
                {
                    Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true });
                    state.Status = "PawnIO setup opened. Restart as admin when it's done.";
                }
                catch (Exception ex) { state.Status = "PawnIO not installed: " + ex.Message; }
            });
        }
    }
}
