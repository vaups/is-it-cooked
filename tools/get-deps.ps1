# SPDX-License-Identifier: GPL-3.0-or-later
# Downloads the sensor library and its dependencies from nuget.org into lib\ (run once before build.ps1).
# Versions are pinned and every DLL is checked against a SHA-256 hash, so a build always uses exactly these files.
# Files that are already present with the right hash are kept (no download). Use -Force to fetch everything again.
param([switch]$Force)
$ErrorActionPreference = 'Stop'
$lib = Join-Path (Split-Path $PSScriptRoot -Parent) 'lib'

# Id, version, file inside the package (.NET Framework build), expected SHA-256 of that file, license
$deps = @(
    @('LibreHardwareMonitorLib', '0.9.7-pre785', 'runtimes/win-x64/lib/net472/LibreHardwareMonitorLib.dll', '9BBCAF34353170D8DD69EC56E1D7A4C57D9AF342812F31156064FE9CDA12B15E', 'MPL-2.0'),
    @('DiskInfoToolkit', '2.2.2', 'lib/net472/DiskInfoToolkit.dll', 'C62918DE0578E5B05B3647708EBA512484D181804733F91941F9B3D2E64B4AB8', 'MPL-2.0'),
    @('RAMSPDToolkit-NDD', '1.6.4', 'lib/net472/RAMSPDToolkit-NDD.dll', '6948C06AE2BE5F84E413436A7EEF3FA0315061EEC17A127F6C20DDAFC08C8702', 'MPL-2.0'),
    @('BlackSharp.Core', '1.2.5', 'lib/net472/BlackSharp.Core.dll', '29CC51AFB1D66DB67C79BCE54E92A45C7B7BC6B3DC8896E1F8E95839F43F6A19', 'MPL-2.0'),
    @('HidSharp', '2.6.4', 'lib/netstandard2.0/HidSharp.dll', '79F2BC8DDFF102E6DBEDE84B2C211A3AEA2ED675BF762FA0F02ECB65F61EE812', 'Apache-2.0'),
    @('System.Memory', '4.6.3', 'lib/net462/System.Memory.dll', 'D5E8E4866F9CFA66F7765660F84B210198893E55335487AFE5EBDA342C0E913D', 'MIT'),
    @('System.Buffers', '4.6.1', 'lib/net462/System.Buffers.dll', '2D78D770C9CB997199154AE8C018B9F1D1EFBC86729F7264DDE6DBAD2A12CAC3', 'MIT'),
    @('System.Numerics.Vectors', '4.6.1', 'lib/net462/System.Numerics.Vectors.dll', '20C2FA81B8C70D651099D762954F285FD4F942E63B2D7217C145DAB8D4B2F4C9', 'MIT'),
    @('System.Runtime.CompilerServices.Unsafe', '6.1.2', 'lib/net462/System.Runtime.CompilerServices.Unsafe.dll', '08CBD7278B66F1E68425A82D4B97181A4130D93E3DD91831407ABA7212CCDACF', 'MIT'),
    @('System.Threading.AccessControl', '11.0.0', 'lib/net462/System.Threading.AccessControl.dll', '4EAC351B33FC1423920BBBEFEE128B38EEC811A53E57B4DBD1103BEFCC989BFA', 'MIT')
)

[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force $lib | Out-Null
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('isitcooked-deps-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $tmp | Out-Null
try {
    foreach ($d in $deps) {
        $id, $version, $inner, $sha, $license = $d
        $name = Split-Path $inner -Leaf
        $target = Join-Path $lib $name
        if (-not $Force -and (Test-Path $target) -and (Get-FileHash $target -Algorithm SHA256).Hash -eq $sha) { "ok       $name"; continue }
        $lid = $id.ToLowerInvariant(); $lv = $version.ToLowerInvariant()
        $pkg = Join-Path $tmp "$lid.$lv.nupkg"
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$lid/$lv/$lid.$lv.nupkg" -OutFile $pkg -UseBasicParsing
        $zip = [IO.Compression.ZipFile]::OpenRead($pkg)
        try {
            $entry = $zip.GetEntry($inner)
            if (-not $entry) { throw "$inner was not found in $id $version" }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
        }
        finally { $zip.Dispose() }
        $got = (Get-FileHash $target -Algorithm SHA256).Hash
        if ($got -ne $sha) { Remove-Item $target -Force; throw "SHA-256 mismatch for $name from $id $version (got $got)" }
        "fetched  $name  ($id $version, $license)"
    }
}
finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
"All dependencies are in $lib"
