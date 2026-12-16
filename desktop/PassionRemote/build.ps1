$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Resolve-Path (Join-Path $scriptDir "..\..")
$outHostExe = Join-Path $rootDir "PassionRemote_Host.exe"
$outClientExe = Join-Path $rootDir "PassionRemote_Client.exe"
$hostIcoPath = Join-Path $scriptDir "PassionRemote_Host.ico"
$clientIcoPath = Join-Path $scriptDir "PassionRemote_Client.ico"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Cannot find .NET Framework C# compiler at $csc"
}

Add-Type -AssemblyName System.Drawing

function New-AppIcon([string]$path, [System.Drawing.Color]$c1, [System.Drawing.Color]$c2, [System.Drawing.Color]$dotColor) {
    $bmp = New-Object System.Drawing.Bitmap 64, 64
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 16; $d = $r * 2
    $p.AddArc(2, 2, $d, $d, 180, 90)
    $p.AddArc(62 - $d, 2, $d, $d, 270, 90)
    $p.AddArc(62 - $d, 62 - $d, $d, $d, 0, 90)
    $p.AddArc(2, 62 - $d, $d, $d, 90, 90)
    $p.CloseFigure()

    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 0, 0, 64, 64), $c1, $c2, 45.0
    $g.FillPath($grad, $p)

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

    $dot = New-Object System.Drawing.SolidBrush $dotColor
    $g.FillEllipse($dot, 27, 22, 10, 10)

    $pngMs = New-Object System.IO.MemoryStream
    $bmp.Save($pngMs, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBytes = $pngMs.ToArray()

    $icoMs = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $icoMs
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]1)
    $bw.Write([byte]64)
    $bw.Write([byte]64)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$pngBytes.Length)
    $bw.Write([uint32]22)
    $bw.Write($pngBytes)
    $bw.Flush()
    [System.IO.File]::WriteAllBytes($path, $icoMs.ToArray())

    $bw.Dispose(); $icoMs.Dispose(); $pngMs.Dispose()
    $dot.Dispose(); $pen.Dispose(); $scr.Dispose(); $grad.Dispose(); $p.Dispose(); $g.Dispose(); $bmp.Dispose()
}

# Host icon: Sleek Modern Carbon Graphite + Ice Cyan
New-AppIcon $hostIcoPath ([System.Drawing.Color]::FromArgb(14, 165, 233)) ([System.Drawing.Color]::FromArgb(24, 24, 27)) ([System.Drawing.Color]::FromArgb(56, 189, 248))
# Client icon: Soft Fresh Mint Green with clean white-mint pulse dot
New-AppIcon $clientIcoPath ([System.Drawing.Color]::FromArgb(52, 211, 153)) ([System.Drawing.Color]::FromArgb(16, 185, 129)) ([System.Drawing.Color]::FromArgb(236, 253, 245))

$sources = @(
    "NativeMethods.cs",
    "ModelsAndConfig.cs",
    "CryptoAndTransport.cs",
    "ScreenCaptureEngine.cs",
    "InputInjector.cs",
    "RemoteHostServer.cs",
    "CloudflareTunnelManager.cs",
    "CloudSyncManager.cs",
    "SelfUpdater.cs",
    "RemoteClientSession.cs",
    "ModernUI.cs",
    "VectorIcons.cs",
    "DeviceDialogs.cs",
    "ToastNotificationForm.cs",
    "MiniChatForm.cs",
    "RemoteViewerForm.cs",
    "MainDashboardForm.cs",
    "ClientAgentForm.cs",
    "Program.cs"
) | ForEach-Object { Join-Path $scriptDir $_ }

function Compile-Target([string]$outExe, [string]$defineFlag, [string]$icoPath, [string]$label) {
    Write-Host "Compiling $label..." -ForegroundColor Cyan
    $argsList = @(
        "/nologo",
        "/target:winexe",
        "/platform:anycpu",
        "/optimize+",
        "/define:$defineFlag",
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
        throw "Compilation failed for $label with exit code $LASTEXITCODE"
    }
    $fi = Get-Item $outExe
    Write-Host ("  OK: {0} ({1:N0} bytes)" -f $fi.FullName, $fi.Length) -ForegroundColor Green
}

Compile-Target $outHostExe   "BUILD_HOST"   $hostIcoPath   "PassionRemote_Host.exe (Host Chủ / Admin)"
Compile-Target $outClientExe "BUILD_CLIENT" $clientIcoPath "PassionRemote_Client.exe (Máy kết nối 1 chiều + Mã ẩn)"
