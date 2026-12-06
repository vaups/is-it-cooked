# SPDX-License-Identifier: GPL-3.0-or-later
# Builds "Is It Cooked?" with the C# compiler that ships with Windows (.NET Framework 4.x) - no SDK needed.
# Output (dist\):
#   IsItCooked-Setup.exe   installer wizard (share this)          IsItCooked.exe   the app as one portable file
#   IsItCooked-<ver>.zip   installer + README for Discord etc.    cli\             command-line build for testing
# The icon comes from assets\app.ico; regenerate it with assets\make-icon.ps1 after editing assets\logo.svg.
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Join-Path $PSScriptRoot 'src'
$lib = Join-Path $PSScriptRoot 'lib'
$assets = Join-Path $PSScriptRoot 'assets'
$out = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $out | Out-Null
$common = @('/nologo', '/codepage:65001', '/optimize+', '/unsafe', '/platform:x64', '/r:System.dll', '/r:System.Core.dll', '/r:System.Management.dll',
            '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Xml.dll', '/r:System.Web.Extensions.dll', "/r:$lib\LibreHardwareMonitorLib.dll")
$icon = "/win32icon:$assets\app.ico"
$logo = "/resource:$assets\logo-256.png,logo.png"
$all = Get-ChildItem $src -Filter *.cs | ForEach-Object FullName
$engine = Get-ChildItem $src -Filter *.cs | Where-Object Name -notlike 'MainForm*' | ForEach-Object FullName

& $csc @common /target:exe /define:CLI $icon "/out:$out\IsItCookedCli.exe" @engine
if ($LASTEXITCODE -ne 0) { throw 'CLI build failed' }
New-Item -ItemType Directory -Force "$out\cli" | Out-Null; Copy-Item "$lib\*.dll" "$out\cli" -Force; Move-Item "$out\IsItCookedCli.exe" "$out\cli\IsItCookedCli.exe" -Force
if ($args -contains '-CliOnly') { return }

# Single-file GUI: sensor DLLs + logo embedded as resources. (PawnIO is downloaded on request, never bundled.)
$res = @(Get-ChildItem "$lib\*.dll" | ForEach-Object { "/resource:$($_.FullName),lib.$($_.Name)" })
& $csc @common /target:winexe "/win32manifest:$PSScriptRoot\app.manifest" $icon $logo "/out:$out\IsItCooked.exe" @res @all
if ($LASTEXITCODE -ne 0) { throw 'GUI build failed' }
"Built: $out\IsItCooked.exe"

# Setup wizard (per-user, no admin): the same source builds Uninstall.exe (no payload) and
# IsItCooked-Setup.exe (IsItCooked.exe + Uninstall.exe embedded). AnyCPU so 32-bit Windows gets a friendly message.
$obj = Join-Path $PSScriptRoot 'obj'
New-Item -ItemType Directory -Force $obj | Out-Null
$setupArgs = @('/nologo', '/codepage:65001', '/optimize+', '/platform:anycpu', '/target:winexe', "/win32manifest:$PSScriptRoot\setup\setup.manifest", $icon,
               '/r:System.dll', '/r:System.Core.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:Microsoft.CSharp.dll')
$setupSrc = @("$PSScriptRoot\setup\Setup.cs", "$src\MainForm.Theme.cs", "$src\PawnIo.cs")
& $csc @setupArgs "/out:$obj\Uninstall.exe" @setupSrc
if ($LASTEXITCODE -ne 0) { throw 'Uninstaller build failed' }
& $csc @setupArgs $logo "/resource:$out\IsItCooked.exe,payload.IsItCooked.exe" "/resource:$obj\Uninstall.exe,payload.Uninstall.exe" "/out:$out\IsItCooked-Setup.exe" @setupSrc
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed' }
"Built: $out\IsItCooked-Setup.exe"

# Share package for Discord etc.: the installer + a short README, zipped (stays under Discord's 10 MB free upload limit).
$v = (Get-Item "$out\IsItCooked-Setup.exe").VersionInfo
$zip = Join-Path $out ("IsItCooked-{0}.{1}.{2}.zip" -f $v.FileMajorPart, $v.FileMinorPart, $v.FileBuildPart)
Copy-Item "$PSScriptRoot\setup\README-for-friends.txt" "$obj\README.txt" -Force
Copy-Item "$PSScriptRoot\THIRD-PARTY-NOTICES.md" "$obj\THIRD-PARTY-NOTICES.txt" -Force
Compress-Archive -Path "$out\IsItCooked-Setup.exe", "$obj\README.txt", "$obj\THIRD-PARTY-NOTICES.txt" -DestinationPath $zip -Force
"Built: $zip"
