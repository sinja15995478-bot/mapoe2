using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ExilePulse
{
    internal static class NativeMethods
    {
        public const int WM_HOTKEY = 0x0312;
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_SYSKEYDOWN = 0x0104;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;

        public const uint VK_A = 0x41;
        public const uint VK_C = 0x43;
        public const uint VK_D = 0x44;
        public const uint VK_E = 0x45;
        public const uint VK_F = 0x46;
        public const uint VK_G = 0x47;
        public const uint VK_H = 0x48;
        public const uint VK_N = 0x4E;
        public const uint VK_Q = 0x51;
        public const uint VK_S = 0x53;
        public const uint VK_T = 0x54;
        public const uint VK_V = 0x56;
        public const uint VK_F5 = 0x74;
        public const uint VK_F6 = 0x75;
        public const uint VK_F9 = 0x78;
        public const uint VK_RETURN = 0x0D;
        public const uint VK_SPACE = 0x20;
        public const uint VK_CONTROL = 0x11;
        public const uint VK_SHIFT = 0x10;
        public const uint VK_MENU = 0x12;

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_TRANSPARENT = 0x00000020;

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        public static string TryGetRunningPoE2Directory()
        {
            try
            {
                Process[] procs = Process.GetProcesses();
                foreach (Process p in procs)
                {
                    try
                    {
                        string pname = p.ProcessName ?? "";
                        if (pname.IndexOf("PathOfExile", StringComparison.OrdinalIgnoreCase) < 0) continue;

                        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                        if (hProc != IntPtr.Zero)
                        {
                            try
                            {
                                StringBuilder sb = new StringBuilder(1024);
                                int cap = sb.Capacity;
                                if (QueryFullProcessImageName(hProc, 0, sb, ref cap) && cap > 0)
                                {
                                    string dir = System.IO.Path.GetDirectoryName(sb.ToString());
                                    if (!string.IsNullOrEmpty(dir)) return dir;
                                }
                            }
                            finally
                            {
                                CloseHandle(hProc);
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        public static bool IsKeyDown(uint vk)
        {
            return (GetAsyncKeyState((int)vk) & 0x8000) != 0;
        }

        public static bool IsPoE2Foreground()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return false;

                StringBuilder sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, sb.Capacity);
                string title = sb.ToString();
                if (title.IndexOf("Path of Exile", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid > 0)
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        string pname = p.ProcessName ?? "";
                        if (pname.IndexOf("PathOfExile", StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static IntPtr FindPoE2Window()
        {
            try
            {
                Process[] procs = Process.GetProcesses();
                foreach (Process p in procs)
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero)
                        {
                            string pname = p.ProcessName ?? "";
                            string title = p.MainWindowTitle ?? "";
                            if (pname.IndexOf("PathOfExile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                title.IndexOf("Path of Exile", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return p.MainWindowHandle;
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return IntPtr.Zero;
        }

        public static bool FocusPoE2Window(out IntPtr poeHwnd)
        {
            poeHwnd = FindPoE2Window();
            if (poeHwnd == IntPtr.Zero) return false;

            IntPtr fg = GetForegroundWindow();
            if (fg != poeHwnd)
            {
                uint curTid = GetCurrentThreadId();
                uint dummyPid;
                uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out dummyPid) : 0;
                uint targetTid = GetWindowThreadProcessId(poeHwnd, out dummyPid);

                bool attachedFg = false;
                bool attachedTarget = false;
                try
                {
                    if (fgTid != 0 && fgTid != curTid) attachedFg = AttachThreadInput(curTid, fgTid, true);
                    if (targetTid != 0 && targetTid != curTid) attachedTarget = AttachThreadInput(curTid, targetTid, true);
                    BringWindowToTop(poeHwnd);
                    SetForegroundWindow(poeHwnd);
                }
                finally
                {
                    if (attachedTarget) AttachThreadInput(curTid, targetTid, false);
                    if (attachedFg) AttachThreadInput(curTid, fgTid, false);
                }
                Thread.Sleep(110);
            }
            else
            {
                Thread.Sleep(35);
            }
            return true;
        }

        private static void SendSingleKey(ushort vk, bool keyUp)
        {
            INPUT[] arr = new INPUT[] { MakeKey(vk, keyUp) };
            SendInput(1, arr, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void PressKey(ushort vk, int holdMs)
        {
            SendSingleKey(vk, false);
            Thread.Sleep(holdMs);
            SendSingleKey(vk, true);
        }

        private static void PressChord(ushort modVk, ushort keyVk, int holdMs)
        {
            SendSingleKey(modVk, false);
            Thread.Sleep(25);
            SendSingleKey(keyVk, false);
            Thread.Sleep(holdMs);
            SendSingleKey(keyVk, true);
            Thread.Sleep(25);
            SendSingleKey(modVk, true);
        }

        private static void ReleaseModifiers()
        {
            INPUT[] rel = new INPUT[]
            {
                MakeKey((ushort)VK_CONTROL, true),
                MakeKey((ushort)VK_SHIFT, true),
                MakeKey((ushort)VK_MENU, true)
            };
            SendInput((uint)rel.Length, rel, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendCtrlC()
        {
            // Release any trigger keys (Ctrl+D, Alt+E, Alt+Q) before cleanly sending held Ctrl+C
            INPUT[] rel = new INPUT[]
            {
                MakeKey((ushort)VK_D, true),
                MakeKey((ushort)VK_E, true),
                MakeKey((ushort)VK_Q, true),
                MakeKey((ushort)VK_MENU, true),
                MakeKey((ushort)VK_SHIFT, true)
            };
            SendInput((uint)rel.Length, rel, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(20);
            PressChord((ushort)VK_CONTROL, (ushort)VK_C, 30);
        }

        public static bool SendClipboardAsPoEChat()
        {
            IntPtr poeHwnd;
            if (!FocusPoE2Window(out poeHwnd)) return false;

            ReleaseModifiers();
            Thread.Sleep(30);

            // Enter -> Ctrl+A -> Ctrl+V -> Enter (held scan-code keystrokes so PoE2 DirectX never drops input!)
            PressKey((ushort)VK_RETURN, 35);
            Thread.Sleep(85);
            PressChord((ushort)VK_CONTROL, (ushort)VK_A, 25);
            Thread.Sleep(25);
            PressChord((ushort)VK_CONTROL, (ushort)VK_V, 35);
            Thread.Sleep(65);
            PressKey((ushort)VK_RETURN, 35);
            return true;
        }

        public static bool SendStashSearchRegexToPoE()
        {
            IntPtr poeHwnd;
            if (!FocusPoE2Window(out poeHwnd)) return false;

            ReleaseModifiers();
            Thread.Sleep(30);

            // Ctrl+F -> Ctrl+A -> Ctrl+V (focuses stash search box, clears old text, pastes regex)
            PressChord((ushort)VK_CONTROL, (ushort)VK_F, 35);
            Thread.Sleep(75);
            PressChord((ushort)VK_CONTROL, (ushort)VK_A, 25);
            Thread.Sleep(25);
            PressChord((ushort)VK_CONTROL, (ushort)VK_V, 35);
            return true;
        }

        public static void SetClickThrough(IntPtr hwnd, bool enabled)
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            if (enabled) SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
            else SetWindowLong(hwnd, GWL_EXSTYLE, (ex & ~WS_EX_TRANSPARENT) | WS_EX_TOOLWINDOW);
        }

        public static void EnsureTopmostNoActivate(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        public static bool IsPoE2ProcessRunning()
        {
            try
            {
                string[] names = new string[] { "PathOfExile_KG", "PathOfExile", "PathOfExileSteam", "PathOfExile_x64", "PathOfExile_x64Steam" };
                foreach (string n in names)
                {
                    Process[] procs = Process.GetProcessesByName(n);
                    if (procs != null && procs.Length > 0) return true;
                }
            }
            catch { }
            return false;
        }

        private static INPUT MakeKey(ushort vk, bool keyUp)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.U.ki.wVk = vk;
            input.U.ki.wScan = (ushort)MapVirtualKey(vk, 0);
            input.U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            return input;
        }
    }
}
