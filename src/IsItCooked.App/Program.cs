// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IsItCooked
{
    static class Program
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The engine and the sensor libraries are embedded in the exe (deflate-compressed resources "lib.&lt;name&gt;.dll", see
        /// Directory.Build.targets), so the app can be shared as one file. Each library is loaded once and handed out for every
        /// version that asks for it, which is what binding redirects would do if a single exe could have an .exe.config.
        /// </summary>
        static Assembly Resolve(object sender, ResolveEventArgs e)
        {
            string name = new AssemblyName(e.Name).Name;
            if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;   // no translations are shipped
            lock (loaded)
            {
                Assembly a;
                if (loaded.TryGetValue(name, out a)) return a;
                using (var s = typeof(Program).Assembly.GetManifestResourceStream("lib." + name + ".dll"))
                {
                    if (s == null) return null;
                    using (var d = new DeflateStream(s, CompressionMode.Decompress))
                    using (var m = new MemoryStream())
                    {
                        d.CopyTo(m);
                        a = Assembly.Load(m.ToArray());
                    }
                }
                loaded[name] = a;
                return a;
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            // Must come first: nothing from the engine or the libraries can be touched before this is in place.
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            return Run(args);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            if (args.Length > 0) { AttachConsole(-1); return CommandLine.Run(args); }
            Updater.CleanUp();
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            System.Windows.Forms.Application.Run(new MainForm());
            return 0;
        }
    }
}
