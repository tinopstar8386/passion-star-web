@echo off
chcp 65001 >nul
echo ============================================================
echo   PASSION STAR LED SHOW - MO CONG WI-FI / LAN (PORT 5890)
echo ============================================================
echo.
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [!] Can quyen Administrator de mo cong tuong lua Windows.
    echo     Dang tu dong xin quyen Administrator...
    powershell -Command "Start-Process '%~f0' -Verb RunAs"
    exit /b
)

netsh advfirewall firewall delete rule name="PassionLedShow LAN 5890" >nul 2>&1
netsh advfirewall firewall add rule name="PassionLedShow LAN 5890" dir=in action=allow protocol=TCP localport=5890 profile=any

echo.
echo [OK] Da mo cong 5890 thanh cong!
echo      Bay gio dien thoai va laptop cung mang Wi-Fi co the
echo      mo link dieu khien LED Show va dong bo tuc thi 0ms.
echo.
pause
