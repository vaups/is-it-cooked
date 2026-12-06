# Third-party notices

Is It Cooked? itself is licensed under GPL-3.0-or-later (see [LICENSE](LICENSE)). The components below keep their own licenses.

Is It Cooked? includes the following unmodified open-source components. The build gets them from NuGet at the exact versions pinned in the `packages.lock.json` files and embeds them in `IsItCooked.exe`. Each component remains under its own license; the source code of each is available at the link shown.

| Component | Version | License | Source |
|---|---|---|---|
| LibreHardwareMonitorLib | 0.9.7-pre785 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| DiskInfoToolkit | 2.2.2 | MPL-2.0 | https://github.com/Blacktempel/DiskInfoToolkit |
| RAMSPDToolkit-NDD | 1.6.4 | MPL-2.0 | https://github.com/Blacktempel/RAMSPDToolkit |
| BlackSharp.Core | 1.2.5 | MPL-2.0 | https://github.com/Blacktempel/BlackSharp |
| HidSharp | 2.6.4 | Apache-2.0 | https://software.seekye.com/hidsharp |
| System.Memory | 4.6.3 | MIT | https://github.com/dotnet/maintenance-packages |
| System.Buffers | 4.6.1 | MIT | https://github.com/dotnet/maintenance-packages |
| System.Numerics.Vectors | 4.6.1 | MIT | https://github.com/dotnet/maintenance-packages |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 | MIT | https://github.com/dotnet/maintenance-packages |
| System.Threading.AccessControl | 11.0.0 | MIT | https://github.com/dotnet/runtime |
| System.CodeDom | 11.0.0 | MIT | https://github.com/dotnet/runtime |
| System.Security.AccessControl | 6.0.0 | MIT | https://github.com/dotnet/runtime |
| System.Security.Principal.Windows | 5.0.0 | MIT | https://github.com/dotnet/runtime |

- **MPL-2.0** (Mozilla Public License 2.0): https://mozilla.org/MPL/2.0/
- **Apache-2.0**: https://www.apache.org/licenses/LICENSE-2.0. HidSharp is Copyright 2010-2025 James F. Bellinger.
- **MIT**: Copyright (c) .NET Foundation and Contributors. https://opensource.org/license/mit

## Build tools

[PolySharp](https://github.com/Sergio0694/PolySharp) 1.17.1 (MIT, Copyright (c) Sergio Pedri) generates a few small helper types at build time so newer C# features work on .NET Framework. That generated code is compiled into the app. Other build-only tools (the .NET SDK, Microsoft.NETFramework.ReferenceAssemblies and the MSTest test framework) aren't included in what you download.

## Not included: the PawnIO driver

The optional PawnIO sensor driver (https://pawnio.eu, GPL-2.0, source: https://github.com/namazso/PawnIO) is **not** shipped with this app. When a user asks for it, the app downloads the official installer from https://github.com/namazso/PawnIO.Setup/releases and runs it only after checking its signature.
