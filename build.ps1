# SPDX-License-Identifier: GPL-3.0-or-later
# Builds, tests and packages "Is It Cooked?" with the .NET SDK (the SDK version is pinned in global.json).
# Output (dist\):
#   IsItCooked-Setup.exe   installer wizard (share this)          IsItCooked.exe   the app as one portable file
#   IsItCooked-<ver>.zip   installer + README for Discord etc.    cli\             command-line build for testing
# Options:
#   -Version 2.0.1   build a test copy with another version number (the real one is set in Directory.Build.props)
#   -SkipTests       build and package without running the unit tests
#   -CliOnly         only build dist\cli (quick engine testing)
#   -CheckLinks      only check that every link the app can open still works (goes online; for maintainers)
# The icon comes from assets\app.ico; regenerate it with assets\make-icon.ps1 after editing assets\logo.svg.
[CmdletBinding()]
param([string]$Version, [switch]$SkipTests, [switch]$CliOnly, [switch]$CheckLinks)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'dist'

# No usage data from the build tools.
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK is needed to build. Install it with: winget install Microsoft.DotNet.SDK.10 (see CONTRIBUTING.md).'
}

$common = @('-c', 'Release', '-nologo')
if ($Version) {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "-Version must look like 2.0.1 (major.minor.patch), not '$Version'." }
    $common += "-p:IsItCookedVersion=$Version"
}

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed (exit code $LASTEXITCODE)." }
}

# Where a project's build output ends up (asks MSBuild, so it stays right if the layout changes).
function Get-TargetPath([string]$project) {
    $props = @('-nologo', '-getProperty:TargetPath', '-p:Configuration=Release')
    if ($Version) { $props += "-p:IsItCookedVersion=$Version" }
    $path = (& dotnet msbuild $project @props | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $path -or -not (Test-Path $path)) { throw "Couldn't find the build output of $project." }
    return $path
}

$tests = Join-Path $root 'tests\IsItCooked.Core.Tests\IsItCooked.Core.Tests.csproj'
if ($CheckLinks) {
    $env:ISITCOOKED_CHECK_LINKS = '1'
    Invoke-Dotnet test $tests @common --filter 'TestCategory=Links' --logger 'console;verbosity=detailed'
    return
}

New-Item -ItemType Directory -Force $out | Out-Null
$cliProject = Join-Path $root 'src\IsItCooked.Cli\IsItCooked.Cli.csproj'
if ($CliOnly) { Invoke-Dotnet build $cliProject @common }
else {
    Invoke-Dotnet build (Join-Path $root 'IsItCooked.sln') @common
    if (-not $SkipTests) { Invoke-Dotnet test $tests @common --no-build --filter 'TestCategory!=Links' }
}

# Command-line build for testing: the exe and its libraries, side by side.
$cli = Join-Path $out 'cli'
if (Test-Path $cli) { Remove-Item $cli -Recurse -Force }
New-Item -ItemType Directory $cli | Out-Null
Copy-Item (Join-Path (Split-Path (Get-TargetPath $cliProject)) '*') $cli -Recurse
"Built: $cli\IsItCookedCli.exe"
if ($CliOnly) { return }

# The app as one portable file (the engine and the sensor libraries are inside it), and the installer.
Copy-Item (Get-TargetPath (Join-Path $root 'src\IsItCooked.App\IsItCooked.App.csproj')) (Join-Path $out 'IsItCooked.exe') -Force
"Built: $out\IsItCooked.exe"
$setup = Join-Path $out 'IsItCooked-Setup.exe'
Copy-Item (Get-TargetPath (Join-Path $root 'src\IsItCooked.Setup\IsItCooked.Setup.csproj')) $setup -Force
"Built: $setup"

# Share package for Discord etc.: the installer + a short README, zipped. It must stay under Discord's 10 MB upload limit.
$v = (Get-Item $setup).VersionInfo
$zip = Join-Path $out ('IsItCooked-{0}.{1}.{2}.zip' -f $v.FileMajorPart, $v.FileMinorPart, $v.FileBuildPart)
$stage = Join-Path $root 'artifacts\package'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory $stage | Out-Null
Copy-Item $setup $stage
Copy-Item (Join-Path $root 'src\IsItCooked.Setup\README-for-friends.txt') (Join-Path $stage 'README.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') (Join-Path $stage 'THIRD-PARTY-NOTICES.txt')
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$size = (Get-Item $zip).Length
if ($size -ge 10MB) { throw ('{0} is {1:0.0} MB: it must stay under 10 MB so it can be shared on Discord.' -f (Split-Path $zip -Leaf), ($size / 1MB)) }
'Built: {0} ({1:0.0} MB)' -f $zip, ($size / 1MB)