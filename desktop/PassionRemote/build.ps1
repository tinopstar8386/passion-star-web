$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Resolve-Path (Join-Path $scriptDir "..\..")
$outHostExe = Join-Path $rootDir "PassionRemote_Host.exe"
$outClientExe = Join-Path $rootDir "PassionRemote_Client.exe"
$outWolExe = Join-Path $rootDir "PassionRemote_EnableWoL.exe"
$hostIcoPath = Join-Path $scriptDir "PassionRemote_Host.ico"
$clientIcoPath = Join-Path $scriptDir "PassionRemote_Client.ico"
$wolIcoPath = Join-Path $scriptDir "PassionRemote_EnableWoL.ico"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Cannot find .NET Framework C# compiler at $csc"
}

Add-Type -AssemblyName System.Drawing

function New-PassionStarIcon([string]$path, [string]$variant) {
    $sz = 64
    $bmp = New-Object System.Drawing.Bitmap $sz, $sz
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = 2
    $rad = 16
    $d = $rad * 2
    $w = $sz - $pad * 2

    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($pad, $pad, $d, $d, 180, 90)
    $p.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $p.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $p.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $p.CloseFigure()

    if ($variant -eq "host") {
        $bg1 = [System.Drawing.Color]::FromArgb(255, 107, 74)
        $bg2 = [System.Drawing.Color]::FromArgb(236, 36, 98)
        $cDark = [System.Drawing.Color]::FromArgb(255, 218, 228)
    } elseif ($variant -eq "wol") {
        $bg1 = [System.Drawing.Color]::FromArgb(52, 211, 153)
        $bg2 = [System.Drawing.Color]::FromArgb(5, 150, 105)
        $cDark = [System.Drawing.Color]::FromArgb(209, 250, 229)
    } else {
        $bg1 = [System.Drawing.Color]::FromArgb(56, 189, 248)
        $bg2 = [System.Drawing.Color]::FromArgb(37, 99, 235)
        $cDark = [System.Drawing.Color]::FromArgb(214, 232, 255)
    }
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Rectangle $pad, $pad, $w, $w), $bg1, $bg2, 135.0
    $g.FillPath($grad, $p)

    # Ngôi sao 5 cánh trắng 3D đa diện chiếm 72% khung — cực kỳ rõ ở cả 16x16px trên System Tray!
    $cx = $sz * 0.50
    $cy = $sz * 0.525
    $ro = $sz * 0.37
    $ri = $sz * 0.165
    $pts = New-Object System.Drawing.PointF[] 10
    for ($i = 0; $i -lt 10; $i++) {
        $ang = -[Math]::PI / 2.0 + $i * [Math]::PI / 5.0
        $rr = if ($i % 2 -eq 0) { $ro } else { $ri }
        $pts[$i] = New-Object System.Drawing.PointF ([float]($cx + [Math]::Cos($ang) * $rr)), ([float]($cy + [Math]::Sin($ang) * $rr))
    }

    $center = New-Object System.Drawing.PointF ([float]$cx), ([float]$cy)
    $cLight = [System.Drawing.Color]::White
    $cMid   = [System.Drawing.Color]::FromArgb(245, 247, 255)
    for ($i = 0; $i -lt 5; $i++) {
        $tip = $i * 2
        $lv = ($tip + 9) % 10
        $rv = ($tip + 1) % 10
        $bL = New-Object System.Drawing.SolidBrush ($(if ($i -eq 0 -or $i -eq 4) { $cLight } else { $cMid }))
        $bR = New-Object System.Drawing.SolidBrush ($(if ($i -eq 0 -or $i -eq 1) { $cMid } else { $cDark }))
        $g.FillPolygon($bL, [System.Drawing.PointF[]]@($center, $pts[$lv], $pts[$tip]))
        $g.FillPolygon($bR, [System.Drawing.PointF[]]@($center, $pts[$tip], $pts[$rv]))
        $bL.Dispose(); $bR.Dispose()
    }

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
    $grad.Dispose(); $p.Dispose(); $g.Dispose(); $bmp.Dispose()
}

# Passion Star minimal high-contrast icons (Host: Coral-Pink; Client: Sky-Blue; WoL USB Tool: Emerald-Green)
New-PassionStarIcon $hostIcoPath "host"
New-PassionStarIcon $clientIcoPath "client"
New-PassionStarIcon $wolIcoPath "wol"

$sources = @(
    "NativeMethods.cs",
    "ModelsAndConfig.cs",
    "CryptoAndTransport.cs",
    "ScreenCaptureEngine.cs",
    "RemoteAudioEngine.cs",
    "InputInjector.cs",
    "RemoteHostServer.cs",
    "CloudflareTunnelManager.cs",
    "CloudSyncManager.cs",
    "SelfUpdater.cs",
    "RemoteClientSession.cs",
    "ModernUI.cs",
    "VectorIcons.cs",
    "SeasonalEffects.cs",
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

Write-Host "Compiling PassionRemote_EnableWoL.exe (USB Auto Wake-on-LAN Tool)..." -ForegroundColor Cyan
$wolSrc = Join-Path $scriptDir "EnableWoLTool\EnableWoLProgram.cs"
$wolManifest = Join-Path $scriptDir "EnableWoLTool\app.manifest"
$wolArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/win32icon:$wolIcoPath",
    "/win32manifest:$wolManifest",
    "/out:$outWolExe",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    $wolSrc
)
& $csc @wolArgs
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed for PassionRemote_EnableWoL.exe with exit code $LASTEXITCODE"
}
$wfi = Get-Item $outWolExe
Write-Host ("  OK: {0} ({1:N0} bytes)" -f $wfi.FullName, $wfi.Length) -ForegroundColor Green

# Tự động xuất file passion_remote_version.json cho cơ chế thông báo cập nhật ngầm trên máy Host
$modelsSrc = Get-Content (Join-Path $scriptDir "ModelsAndConfig.cs") -Raw -Encoding UTF8
$verMatch = [regex]::Match($modelsSrc, 'public\s+const\s+string\s+AppVersion\s*=\s*"([^"]+)"')
if ($verMatch.Success) {
    $appVer = $verMatch.Groups[1].Value
    $verJsonPath = Join-Path $rootDir "passion_remote_version.json"
    $manifestObj = @{
        version   = $appVer
        updatedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        notes     = "Tối ưu giảm 85-95% lượt Read/Write Firestore (Heartbeat 5p, Poll rảnh 45s/180s, tự nghỉ 3p khi 429) — chống hết quota ảnh hưởng các trang khác"
    }
    $manifestJson = $manifestObj | ConvertTo-Json -Depth 2
    [System.IO.File]::WriteAllText($verJsonPath, $manifestJson + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("  OK: {0} (v{1})" -f $verJsonPath, $appVer) -ForegroundColor Green
}
