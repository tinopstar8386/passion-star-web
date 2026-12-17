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

function New-PassionStarIcon([string]$path, [bool]$isHost) {
    $bmp = New-Object System.Drawing.Bitmap 64, 64
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $bg1 = if ($isHost) { [System.Drawing.Color]::FromArgb(14, 21, 38) } else { [System.Drawing.Color]::FromArgb(15, 30, 54) }
    $bg2 = if ($isHost) { [System.Drawing.Color]::FromArgb(26, 36, 62) } else { [System.Drawing.Color]::FromArgb(22, 48, 82) }

    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 16; $d = $r * 2
    $p.AddArc(2, 2, $d, $d, 180, 90)
    $p.AddArc(62 - $d, 2, $d, $d, 270, 90)
    $p.AddArc(62 - $d, 62 - $d, $d, $d, 0, 90)
    $p.AddArc(2, 62 - $d, $d, $d, 90, 90)
    $p.CloseFigure()

    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 0, 0, 64, 64), $bg1, $bg2, 45.0
    $g.FillPath($grad, $p)

    # Diagonal Passion Star speed streaks
    $st1 = if ($isHost) { [System.Drawing.Color]::FromArgb(56, 189, 248) } else { [System.Drawing.Color]::FromArgb(255, 64, 129) }
    $st2 = if ($isHost) { [System.Drawing.Color]::FromArgb(14, 165, 233) } else { [System.Drawing.Color]::FromArgb(255, 138, 76) }
    $penS1 = New-Object System.Drawing.Pen $st1, 5.2
    $penS1.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $penS1.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($penS1, 9, 46, 36, 28)

    $penS2 = New-Object System.Drawing.Pen $st2, 4.0
    $penS2.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $penS2.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($penS2, 12, 53, 34, 38)

    # Halo ring
    $ringBr = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 10, 10, 44, 44), ([System.Drawing.Color]::FromArgb(255, 152, 67)), ([System.Drawing.Color]::FromArgb(255, 42, 109)), 45.0
    $ringPen = New-Object System.Drawing.Pen $ringBr, 3.4
    $g.DrawEllipse($ringPen, 13, 14, 38, 38)

    function Get-StarPts([double]$cx, [double]$cy, [double]$ro, [double]$ri) {
        $arr = New-Object System.Drawing.PointF[] 10
        for ($i = 0; $i -lt 10; $i++) {
            $ang = -[Math]::PI / 2.0 + $i * [Math]::PI / 5.0
            $rad = if ($i % 2 -eq 0) { $ro } else { $ri }
            $arr[$i] = New-Object System.Drawing.PointF ([float]($cx + [Math]::Cos($ang) * $rad)), ([float]($cy + [Math]::Sin($ang) * $rad))
        }
        return ,$arr
    }

    $outerPts = Get-StarPts 32 33 23.0 10.0
    $midPts   = Get-StarPts 32 33 18.5 8.0
    $corePts  = Get-StarPts 32 33 9.2  4.1

    $darkBr = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(13, 21, 34))
    $g.FillPolygon($darkBr, $outerPts)

    $rimPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(215, 232, 248)), 1.5
    $rimPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPolygon($rimPen, $outerPts)

    $starTop = if ($isHost) { [System.Drawing.Color]::FromArgb(255, 142, 66) } else { [System.Drawing.Color]::FromArgb(72, 206, 255) }
    $starBot = if ($isHost) { [System.Drawing.Color]::FromArgb(255, 34, 96) } else { [System.Drawing.Color]::FromArgb(37, 99, 235) }
    $starBr = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle 12, 12, 42, 42), $starTop, $starBot, 90.0
    $g.FillPolygon($starBr, $midPts)
    $g.FillPolygon($darkBr, $corePts)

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
    $starBr.Dispose(); $rimPen.Dispose(); $darkBr.Dispose(); $ringPen.Dispose(); $ringBr.Dispose()
    $penS2.Dispose(); $penS1.Dispose(); $grad.Dispose(); $p.Dispose(); $g.Dispose(); $bmp.Dispose()
}

# Passion Star custom brand icons (Host: Coral-Pink Star + Cyan Streak; Client: Ice-Blue Star + Coral Streak)
New-PassionStarIcon $hostIcoPath $true
New-PassionStarIcon $clientIcoPath $false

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
