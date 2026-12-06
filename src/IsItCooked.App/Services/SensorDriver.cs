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
                await Dialogs.Inform(Title, "The PawnIO sensor driver is already installed.\n\nCPU temperature, per-core power and voltages need the app to run as administrator: use 'Restart as admin' in the sidebar.");
                return;
            }
            if (!await Dialogs.Confirm(Title,
                "CPU temperature, per-core power, motherboard voltages and most fans need PawnIO, a free, open-source, signed sensor driver.\n\n" +
                "Download it from PawnIO's official GitHub page and install it now? The download's signature is checked first, then Windows asks for permission.\n\n" +
                "(Alternative: run HWiNFO64 with 'Shared Memory Support' turned on - the app picks it up automatically.)",
                "Download and install", "Cancel"))
                return;

            string setup = null;
            var log = new List<string>();
            var state = AppState.Current;
            state.Background("Downloading the sensor driver", () => setup = PawnIo.Download(null, log.Add), async ok =>
            {
                if (setup == null)
                {
                    if (await Dialogs.Confirm(Title, string.Join("\n", log) + "\n\nOpen " + PawnIo.Website + " to download it yourself?", "Open the website", "Cancel"))
                        Links.Open(PawnIo.Website);
                    return;
                }
                try
                {
                    Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true });
                    state.Status = "Sensor driver installer opened. Restart the app as administrator when it finishes.";
                }
                catch (Exception ex) { state.Status = "Sensor driver not installed: " + ex.Message; }
            });
        }
    }
}
