// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;

namespace IsItCooked
{
    /// <summary>
    /// PawnIO is the signed kernel driver that lets the sensor library read CPU temperature, per-core power,
    /// motherboard voltages and most fans. Its installer is NOT shipped with this app: it is downloaded on request
    /// from PawnIO's official GitHub releases and only returned if its Authenticode signature is valid and was
    /// issued to PawnIO's author. Used by both the app and the setup wizard.
    /// </summary>
    public static class PawnIo
    {
        public const string DownloadUrl = "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe";
        public const string Website = "https://pawnio.eu";

        public static bool Installed
        {
            get { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO")) return k != null; }
        }

        /// <summary>Downloads the official installer to %TEMP%\IsItCooked and verifies it. Returns its path, or null (the reason is logged).</summary>
        public static string Download(string folder, Action<string> log)
        {
            string path = Path.Combine(folder ?? Path.Combine(Path.GetTempPath(), "IsItCooked"), "PawnIO_setup.exe");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                log("Downloading the PawnIO sensor driver installer from its official GitHub page...");
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "IsItCooked";
                    wc.DownloadFile(DownloadUrl, path);
                }
            }
            catch (Exception ex) { log("Download failed: " + ex.Message); return null; }

            string signer;
            if (!Verify(path, out signer))
            {
                log("The download failed the signature check (" + signer + "), so it was deleted and not run.");
                try { File.Delete(path); } catch { }
                return null;
            }
            log("Signature checked: signed by " + signer + ".");
            return path;
        }

        /// <summary>True when the file has a valid Authenticode signature (WinVerifyTrust) issued to PawnIO's author.</summary>
        public static bool Verify(string path, out string signer)
        {
            signer = "no signature";
            try { signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)).GetNameInfo(X509NameType.SimpleName, false); }
            catch { return false; }
            if (signer.IndexOf("namazso", StringComparison.OrdinalIgnoreCase) < 0) { signer = "unexpected signer " + signer; return false; }
            int result = VerifyFile(path);
            if (result != 0) { signer += ", but the signature is not valid (0x" + result.ToString("X8") + ")"; return false; }
            return true;
        }

        // ---- WinVerifyTrust with WINTRUST_ACTION_GENERIC_VERIFY_V2 ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        class WinTrustFileInfo
        {
            public uint cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustFileInfo));
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile = IntPtr.Zero;
            public IntPtr pgKnownSubject = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        class WinTrustData
        {
            public uint cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustData));
            public IntPtr pPolicyCallbackData = IntPtr.Zero;
            public IntPtr pSIPClientData = IntPtr.Zero;
            public uint dwUIChoice = 2;          // WTD_UI_NONE
            public uint fdwRevocationChecks = 0; // WTD_REVOKE_NONE
            public uint dwUnionChoice = 1;       // WTD_CHOICE_FILE
            public IntPtr pFile;
            public uint dwStateAction = 0;       // WTD_STATEACTION_IGNORE
            public IntPtr hWVTStateData = IntPtr.Zero;
            public IntPtr pwszURLReference = IntPtr.Zero;
            public uint dwProvFlags = 0x10;      // WTD_REVOCATION_CHECK_NONE
            public uint dwUIContext = 0;
            public IntPtr pSignatureSettings = IntPtr.Zero;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, WinTrustData data);

        static int VerifyFile(string path)
        {
            var info = new WinTrustFileInfo { pcwszFilePath = path };
            IntPtr pInfo = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinTrustFileInfo)));
            try
            {
                Marshal.StructureToPtr(info, pInfo, false);
                return WinVerifyTrust(IntPtr.Zero, new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"), new WinTrustData { pFile = pInfo });
            }
            finally
            {
                Marshal.DestroyStructure(pInfo, typeof(WinTrustFileInfo));
                Marshal.FreeHGlobal(pInfo);
            }
        }
    }
}
