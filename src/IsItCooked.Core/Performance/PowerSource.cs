// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace IsItCooked
{
    /// <summary>Laptop or desktop, and charger or battery. Read-only: nothing here changes a power setting.</summary>
    public static class PowerSource
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;        // 0 battery, 1 charger, 255 unknown
            public byte BatteryFlag;         // 128 no system battery, 255 unknown
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        [DllImport("powrprof.dll")] static extern int PowerDeterminePlatformRoleEx(uint version);

        const uint PlatformRoleV2 = 2;
        const int RoleMobile = 2, RoleSlate = 8;

        /// <summary>True when running on battery. False on the charger, on a desktop, or when Windows can't tell.</summary>
        public static bool OnBattery()
        {
            SYSTEM_POWER_STATUS s;
            return GetSystemPowerStatus(out s) && s.ACLineStatus == 0;
        }

        /// <summary>
        /// A laptop or tablet, as the firmware tells Windows (the same answer Windows uses for its power plans).
        /// Falls back to "has a battery" when that call is missing.
        /// </summary>
        public static bool IsLaptop()
        {
            try
            {
                int role = PowerDeterminePlatformRoleEx(PlatformRoleV2);
                if (role > 0) return role == RoleMobile || role == RoleSlate;
            }
            catch { }
            SYSTEM_POWER_STATUS s;
            return GetSystemPowerStatus(out s) && s.BatteryFlag != 128 && s.BatteryFlag != 255;
        }
    }
}
