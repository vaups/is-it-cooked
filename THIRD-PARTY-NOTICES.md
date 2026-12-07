# Third-party notices

Is It Cooked? is licensed under GPL-3.0-or-later (see [LICENSE](LICENSE)). The parts below keep their own licenses.

## Libraries in the app

`IsItCooked.exe` embeds these unmodified libraries, and the installer carries that same exe. The build gets them from NuGet at the versions pinned in the `packages.lock.json` files. The source of each is at the link shown.

| Library | Version | License | Copyright | Source |
|---|---|---|---|---|
| WPF UI (WPF-UI) | 4.3.0 | MIT | Copyright (C) 2021-2026 Leszek Pomianowski and WPF UI Contributors | https://github.com/lepoco/wpfui |
| WPF UI Abstractions (WPF-UI.Abstractions) | 4.3.0 | MIT | Copyright (C) 2021-2026 Leszek Pomianowski and WPF UI Contributors | https://github.com/lepoco/wpfui |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | (c) .NET Foundation and Contributors | https://github.com/CommunityToolkit/dotnet |
| LibreHardwareMonitorLib | 0.9.7-pre785 | MPL-2.0 | LibreHardwareMonitor | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| DiskInfoToolkit | 2.2.2 | MPL-2.0 | Florian K. | https://github.com/Blacktempel/DiskInfoToolkit |
| RAMSPDToolkit-NDD | 1.6.4 | MPL-2.0 | Florian K. | https://github.com/Blacktempel/RAMSPDToolkit |
| BlackSharp.Core | 1.2.5 | MPL-2.0 | Florian K. | https://github.com/Blacktempel/BlackSharp |
| HidSharp | 2.6.4 | Apache-2.0 | Copyright 2010-2025 James F. Bellinger | https://software.seekye.com/hidsharp |
| System.Memory | 4.6.3 | MIT | © Microsoft Corporation | https://github.com/dotnet/maintenance-packages |
| System.Buffers | 4.6.1 | MIT | © Microsoft Corporation | https://github.com/dotnet/maintenance-packages |
| System.Numerics.Vectors | 4.6.1 | MIT | © Microsoft Corporation | https://github.com/dotnet/maintenance-packages |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 | MIT | © Microsoft Corporation | https://github.com/dotnet/maintenance-packages |
| System.Threading.Tasks.Extensions | 4.6.3 | MIT | © Microsoft Corporation | https://github.com/dotnet/maintenance-packages |
| System.Threading.AccessControl | 11.0.0 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.CodeDom | 11.0.0 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.Security.AccessControl | 6.0.0 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.Security.Principal.Windows | 5.0.0 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.ComponentModel.Annotations | 5.0.0 | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Microsoft.Bcl.AsyncInterfaces | 10.0.1 | MIT | © Microsoft Corporation | https://github.com/dotnet/dotnet |

The MIT license text in the Microsoft packages reads "Copyright (c) .NET Foundation and Contributors".

Parts inside those libraries:

- **WPF UI** includes the Fluent UI System Icons fonts (MIT, Copyright (c) 2020 Microsoft Corporation) and code from VirtualizingWrapPanel (MIT, Copyright (c) 2019 S. Bäumlisberger), dotnet/wpf (MIT, .NET Foundation and Contributors) and microsoft-ui-xaml (MIT, Microsoft Corporation). See its `ThirdPartyNotices.txt`.
- **LibreHardwareMonitorLib** includes compiled [PawnIO modules](https://github.com/namazso/PawnIO.Modules) (LGPL-2.1-or-later, Copyright (C) 2023 namazso). They run only inside the PawnIO driver, when it is installed.
- **DiskInfoToolkit** includes the PCI ID list (`pci.ids`, copyright Martin Mares and Albert Pool) and the USB ID list (`usb.ids`, from linux-usb.org). Both are GPL-2.0-or-later or BSD-3-Clause.

`IsItCookedCli.exe`, the command-line build for testing, isn't in releases. It keeps the sensor and System.* libraries above next to it.

License texts:

- **MIT**: https://opensource.org/license/mit
- **MPL-2.0** (Mozilla Public License 2.0): https://mozilla.org/MPL/2.0/
- **Apache-2.0**: https://www.apache.org/licenses/LICENSE-2.0
- **LGPL-2.1**: https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html
- **BSD-3-Clause**: https://opensource.org/license/bsd-3-clause

## Build tools

[PolySharp](https://github.com/Sergio0694/PolySharp) 1.17.1 (MIT, Copyright (c) 2026 Sergio Pedri) generates a few small helper types at build time, so newer C# features work on .NET Framework. That code is compiled into the app, the installer and the uninstaller.

Not in what you download: the .NET SDK, Microsoft.NETFramework.ReferenceAssemblies (build only) and MSTest (tests only).

## Not included: the PawnIO driver

The optional PawnIO sensor driver (https://pawnio.eu, GPL-2.0, source: https://github.com/namazso/PawnIO) is **not** shipped with this app. When you ask for it, the app downloads the official installer from https://github.com/namazso/PawnIO.Setup/releases and runs it only after checking its signature.
