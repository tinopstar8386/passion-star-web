$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Resolve-Path (Join-Path $scriptDir "..\..")
$outExe = Join-Path $rootDir "PassionRemote.exe"
$icoPath = Join-Path $scriptDir "PassionRemote.ico"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Cannot find .NET Framework C# compiler at $csc"
}

# Generate crisp PNG-in-ICO app icon (64x64)
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 64, 64
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$r = 16; $d = $r * 2
$path.AddArc(2, 2, $d, $d, 180, 90)
$path.AddArc(62 - $d, 2, $d, $d, 270, 90)
$path.AddArc(62 - $d, 62 - $d, $d, $d, 0, 90)
$path.AddArc(2, 62 - $d, $d, $d, 90, 90)
$path.CloseFigure()

$grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 0, 0, 64, 64), ([System.Drawing.Color]::FromArgb(14, 165, 233)), ([System.Drawing.Color]::FromArgb(79, 70, 229)), 45.0
$g.FillPath($grad, $path)

$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 3.6
$scr = New-Object System.Drawing.Drawing2D.GraphicsPath
$scr.AddArc(12, 14, 10, 10, 180, 90)
$scr.AddArc(42, 14, 10, 10, 270, 90)
$scr.AddArc(42, 30, 10, 10, 0, 90)
$scr.AddArc(12, 30, 10, 10, 90, 90)
$scr.CloseFigure()
$g.DrawPath($pen, $scr)
$g.DrawLine($pen, 25, 47, 39, 47)
$g.DrawLine($pen, 32, 40, 32, 47)

$dot = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(52, 211, 153))
$g.FillEllipse($dot, 27, 22, 10, 10)

$pngMs = New-Object System.IO.MemoryStream
$bmp.Save($pngMs, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $pngMs.ToArray()

$icoMs = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $icoMs
$bw.Write([uint16]0) # reserved
$bw.Write([uint16]1) # icon type
$bw.Write([uint16]1) # image count
$bw.Write([byte]64)  # width
$bw.Write([byte]64)  # height
$bw.Write([byte]0)   # color count
$bw.Write([byte]0)   # reserved
$bw.Write([uint16]1) # planes
$bw.Write([uint16]32) # bpp
$bw.Write([uint32]$pngBytes.Length)
$bw.Write([uint32]22) # offset
$bw.Write($pngBytes)
$bw.Flush()
[System.IO.File]::WriteAllBytes($icoPath, $icoMs.ToArray())

$bw.Dispose(); $icoMs.Dispose(); $pngMs.Dispose()
$dot.Dispose(); $pen.Dispose(); $scr.Dispose(); $grad.Dispose(); $path.Dispose(); $g.Dispose(); $bmp.Dispose()

$sources = @(
    "NativeMethods.cs",
    "ModelsAndConfig.cs",
    "CryptoAndTransport.cs",
    "ScreenCaptureEngine.cs",
    "InputInjector.cs",
    "RemoteHostServer.cs",
    "CloudflareTunnelManager.cs",
    "RemoteClientSession.cs",
    "ModernUI.cs",
    "ToastNotificationForm.cs",
    "MiniChatForm.cs",
    "RemoteViewerForm.cs",
    "MainDashboardForm.cs",
    "Program.cs"
) | ForEach-Object { Join-Path $scriptDir $_ }

Write-Host "Compiling PassionRemote.exe..." -ForegroundColor Cyan

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/win32icon:$icoPath",
    "/out:$outExe",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Web.Extensions.dll",
    "/r:System.Net.Http.dll"
) + $sources

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $outExe
Write-Host ("Build succeeded: {0} ({1:N0} bytes)" -f $fi.FullName, $fi.Length) -ForegroundColor Green
