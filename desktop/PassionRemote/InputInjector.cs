using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    internal enum RemoteMouseEventType : byte
    {
        Move = 0,
        LeftDown = 1,
        LeftUp = 2,
        RightDown = 3,
        RightUp = 4,
        MiddleDown = 5,
        MiddleUp = 6,
        Wheel = 7,
        HWheel = 8
    }

    internal enum RemoteKeyEventType : byte
    {
        KeyDown = 0,
        KeyUp = 1,
        UnicodeChar = 2
    }

    internal enum RemoteSpecialAction : byte
    {
        WinD = 1,
        AltTab = 2,
        TaskManager = 3,
        LockPC = 4,
        WinR = 5
    }

    internal static class InputInjector
    {
        public static void InjectMouse(int monitorIndex, RemoteMouseEventType evt, ushort nx, ushort ny, short wheelDelta)
        {
            Rectangle monBounds = ScreenCaptureEngine.GetMonitorBounds(monitorIndex);
            int px = monBounds.X + (int)Math.Round((nx / 65535.0) * Math.Max(0, monBounds.Width - 1));
            int py = monBounds.Y + (int)Math.Round((ny / 65535.0) * Math.Max(0, monBounds.Height - 1));

            int vx = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            int vy = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            int vw = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
            int vh = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
            if (vw <= 1) vw = 1920;
            if (vh <= 1) vh = 1080;

            int absX = (int)Math.Round(((px - vx) * 65535.0) / Math.Max(1, vw - 1));
            int absY = (int)Math.Round(((py - vy) * 65535.0) / Math.Max(1, vh - 1));
            if (absX < 0) absX = 0;
            if (absX > 65535) absX = 65535;
            if (absY < 0) absY = 0;
            if (absY > 65535) absY = 65535;

            uint flags = NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK;
            uint mouseData = 0;

            switch (evt)
            {
                case RemoteMouseEventType.LeftDown:
                    flags |= NativeMethods.MOUSEEVENTF_LEFTDOWN;
                    break;
                case RemoteMouseEventType.LeftUp:
                    flags |= NativeMethods.MOUSEEVENTF_LEFTUP;
                    break;
                case RemoteMouseEventType.RightDown:
                    flags |= NativeMethods.MOUSEEVENTF_RIGHTDOWN;
                    break;
                case RemoteMouseEventType.RightUp:
                    flags |= NativeMethods.MOUSEEVENTF_RIGHTUP;
                    break;
                case RemoteMouseEventType.MiddleDown:
                    flags |= NativeMethods.MOUSEEVENTF_MIDDLEDOWN;
                    break;
                case RemoteMouseEventType.MiddleUp:
                    flags |= NativeMethods.MOUSEEVENTF_MIDDLEUP;
                    break;
                case RemoteMouseEventType.Wheel:
                    flags |= NativeMethods.MOUSEEVENTF_WHEEL;
                    mouseData = unchecked((uint)(int)wheelDelta);
                    break;
                case RemoteMouseEventType.HWheel:
                    flags |= NativeMethods.MOUSEEVENTF_HWHEEL;
                    mouseData = unchecked((uint)(int)wheelDelta);
                    break;
            }

            var input = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                U = new NativeMethods.InputUnion
                {
                    mi = new NativeMethods.MOUSEINPUT
                    {
                        dx = absX,
                        dy = absY,
                        mouseData = mouseData,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            };

            NativeMethods.SendInput(1, new[] { input }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        public static void InjectKey(RemoteKeyEventType evt, ushort vk, ushort scan, ushort unicodeChar)
        {
            if (evt == RemoteKeyEventType.UnicodeChar)
            {
                if (unicodeChar == 0) return;
                var inputs = new NativeMethods.INPUT[2];
                inputs[0] = new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_KEYBOARD,
                    U = new NativeMethods.InputUnion
                    {
                        ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = unicodeChar,
                            dwFlags = NativeMethods.KEYEVENTF_UNICODE
                        }
                    }
                };
                inputs[1] = new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_KEYBOARD,
                    U = new NativeMethods.InputUnion
                    {
                        ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = unicodeChar,
                            dwFlags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP
                        }
                    }
                };
                NativeMethods.SendInput(2, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                return;
            }

            if (scan == 0 && vk != 0)
            {
                scan = (ushort)NativeMethods.MapVirtualKey(vk, 0);
            }

            uint flags = 0;
            if (IsExtendedKey(vk)) flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
            if (evt == RemoteKeyEventType.KeyUp) flags |= NativeMethods.KEYEVENTF_KEYUP;

            var input = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = scan,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            };

            NativeMethods.SendInput(1, new[] { input }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        public static void ExecuteSpecialAction(RemoteSpecialAction action)
        {
            switch (action)
            {
                case RemoteSpecialAction.WinD:
                    SendCombo(0x5B, 0x44); // LWin + D
                    break;
                case RemoteSpecialAction.AltTab:
                    SendCombo(0x12, 0x09); // Alt + Tab
                    break;
                case RemoteSpecialAction.TaskManager:
                    SendCombo3(0x11, 0x10, 0x1B); // Ctrl + Shift + Esc
                    break;
                case RemoteSpecialAction.LockPC:
                    NativeMethods.LockWorkStation();
                    break;
                case RemoteSpecialAction.WinR:
                    SendCombo(0x5B, 0x52); // LWin + R
                    break;
            }
        }

        private static void SendCombo(ushort modVk, ushort keyVk)
        {
            InjectKey(RemoteKeyEventType.KeyDown, modVk, 0, 0);
            Thread.Sleep(25);
            InjectKey(RemoteKeyEventType.KeyDown, keyVk, 0, 0);
            Thread.Sleep(25);
            InjectKey(RemoteKeyEventType.KeyUp, keyVk, 0, 0);
            Thread.Sleep(25);
            InjectKey(RemoteKeyEventType.KeyUp, modVk, 0, 0);
        }

        private static void SendCombo3(ushort mod1, ushort mod2, ushort keyVk)
        {
            InjectKey(RemoteKeyEventType.KeyDown, mod1, 0, 0);
            InjectKey(RemoteKeyEventType.KeyDown, mod2, 0, 0);
            Thread.Sleep(25);
            InjectKey(RemoteKeyEventType.KeyDown, keyVk, 0, 0);
            Thread.Sleep(25);
            InjectKey(RemoteKeyEventType.KeyUp, keyVk, 0, 0);
            InjectKey(RemoteKeyEventType.KeyUp, mod2, 0, 0);
            InjectKey(RemoteKeyEventType.KeyUp, mod1, 0, 0);
        }

        private static bool IsExtendedKey(ushort vk)
        {
            switch (vk)
            {
                case 0x21: // PageUp
                case 0x22: // PageDown
                case 0x23: // End
                case 0x24: // Home
                case 0x25: // Left
                case 0x26: // Up
                case 0x27: // Right
                case 0x28: // Down
                case 0x2D: // Insert
                case 0x2E: // Delete
                case 0x5B: // LWin
                case 0x5C: // RWin
                case 0x5D: // Apps
                case 0x6F: // Divide
                case 0x90: // NumLock
                case 0xA3: // RControl
                case 0xA5: // RMenu (RAlt)
                    return true;
                default:
                    return false;
            }
        }

        public static string GetClipboardTextSta()
        {
            string result = "";
            var t = new Thread(() =>
            {
                try
                {
                    if (Clipboard.ContainsText())
                        result = Clipboard.GetText() ?? "";
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(1000);
            return result;
        }

        public static void SetClipboardTextSta(string text)
        {
            if (text == null) return;
            var t = new Thread(() =>
            {
                try
                {
                    Clipboard.SetText(text);
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(1000);
        }
    }
}
