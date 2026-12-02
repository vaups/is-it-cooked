# SPDX-License-Identifier: GPL-3.0-or-later
# Renders assets\logo.svg with headless Edge/Chrome (transparent background), then writes
# logo-256.png, logo-64.png and a multi-size app.ico (16-256 px, PNG-compressed) next to this script.
# Only needed when logo.svg changes; build.ps1 uses the generated app.ico / PNGs.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$here = $PSScriptRoot
$browser = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
             "$env:ProgramFiles\Google\Chrome\Application\chrome.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $browser) { throw 'Microsoft Edge or Google Chrome is needed to render the SVG.' }

$tmp = Join-Path $env:TEMP 'isitcooked-icon'
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $tmp | Out-Null
$svgUri = ([Uri](Join-Path $here 'logo.svg')).AbsoluteUri
$html = Join-Path $tmp 'render.html'
Set-Content $html "<html><body style='margin:0;background:transparent'><img src='$svgUri' style='display:block;width:1024px;height:1024px'></body></html>" -Encoding UTF8
$big = Join-Path $tmp 'logo-1024.png'

# Separate profile folder = a separate, short-lived browser instance (never touches the user's open browser).
$argList = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run', '--no-default-browser-check', "--user-data-dir=`"$tmp\profile`"",
             '--force-device-scale-factor=1', '--default-background-color=00000000', '--window-size=1024,1024', "--screenshot=`"$big`"", ([Uri]$html).AbsoluteUri)
Start-Process $browser -ArgumentList $argList -WindowStyle Hidden | Out-Null
for ($i = 0; $i -lt 60 -and -not (Test-Path $big); $i++) { Start-Sleep -Milliseconds 500 }
if (-not (Test-Path $big)) { throw 'The browser did not produce a screenshot.' }
Start-Sleep -Milliseconds 800

$src = [Drawing.Image]::FromFile($big)
function Scaled([int]$s) {
    $bmp = New-Object Drawing.Bitmap $s, $s, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingQuality = 'HighQuality'; $g.SmoothingMode = 'HighQuality'
    $g.Clear([Drawing.Color]::Transparent); $g.DrawImage($src, 0, 0, $s, $s); $g.Dispose()
    return $bmp
}
function Png([int]$s) {
    $bmp = Scaled $s; $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return ,$ms.ToArray()
}
# Classic 32-bit DIB icon entry (BITMAPINFOHEADER + bottom-up BGRA + AND mask). Every Windows API and
# .NET's Icon class can read these; PNG-compressed entries are only safe at 256 px.
function Dib([int]$s) {
    $bmp = Scaled $s
    $data = $bmp.LockBits((New-Object Drawing.Rectangle 0, 0, $s, $s), 'ReadOnly', ([Drawing.Imaging.PixelFormat]::Format32bppArgb))
    $px = New-Object byte[] ($s * $s * 4)
    [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $px, 0, $px.Length)
    $bmp.UnlockBits($data); $bmp.Dispose()
    $maskStride = [int]([Math]::Ceiling($s / 32.0) * 4)
    $ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
    $w.Write([uint32]40); $w.Write([int32]$s); $w.Write([int32]($s * 2)); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]0); $w.Write([uint32]($s * $s * 4 + $maskStride * $s)); $w.Write([int32]0); $w.Write([int32]0); $w.Write([uint32]0); $w.Write([uint32]0)
    for ($y = $s - 1; $y -ge 0; $y--) { $w.Write($px, $y * $s * 4, $s * 4) }
    for ($y = $s - 1; $y -ge 0; $y--) {
        $row = New-Object byte[] $maskStride
        for ($x = 0; $x -lt $s; $x++) { if ($px[($y * $s + $x) * 4 + 3] -eq 0) { $row[$x -shr 3] = $row[$x -shr 3] -bor (0x80 -shr ($x -band 7)) } }
        $w.Write($row)
    }
    return ,$ms.ToArray()
}
[IO.File]::WriteAllBytes((Join-Path $here 'logo-256.png'), (Png 256))
[IO.File]::WriteAllBytes((Join-Path $here 'logo-64.png'), (Png 64))

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @(); foreach ($s in $sizes) { if ($s -eq 256) { $images += ,(Png $s) } else { $images += ,(Dib $s) } }
$ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)          # ICONDIR
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {                                          # ICONDIRENTRY x n
    $s = $sizes[$i]; $d = $images[$i]
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$d.Length); $w.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $images) { $w.Write($d) }
[IO.File]::WriteAllBytes((Join-Path $here 'app.ico'), $ms.ToArray())
$src.Dispose()
Get-Process msedge, chrome -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like "*$tmp*" } | Stop-Process -Force -ErrorAction SilentlyContinue
"Wrote app.ico ($($sizes -join ', ') px), logo-256.png, logo-64.png"
