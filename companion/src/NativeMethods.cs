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

        public static void SendCtrlC()
        {
            // Release any modifier/trigger keys (Ctrl+D, Alt+E, Alt+Q) before cleanly sending Ctrl+C
            INPUT[] inputs = new INPUT[9];
            inputs[0] = MakeKey((ushort)VK_D, true);
            inputs[1] = MakeKey((ushort)VK_E, true);
            inputs[2] = MakeKey((ushort)VK_Q, true);
            inputs[3] = MakeKey((ushort)VK_MENU, true);
            inputs[4] = MakeKey((ushort)VK_SHIFT, true);
            inputs[5] = MakeKey((ushort)VK_CONTROL, false);
            inputs[6] = MakeKey((ushort)VK_C, false);
            inputs[7] = MakeKey((ushort)VK_C, true);
            inputs[8] = MakeKey((ushort)VK_CONTROL, true);
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static bool SendClipboardAsPoEChat()
        {
            IntPtr poeHwnd = FindPoE2Window();
            if (poeHwnd == IntPtr.Zero) return false;

            SetForegroundWindow(poeHwnd);
            Thread.Sleep(55);

            // Enter -> Ctrl+V -> Enter (1 click = 1 single chat message)
            INPUT[] openChat = new INPUT[] { MakeKey((ushort)VK_RETURN, false), MakeKey((ushort)VK_RETURN, true) };
            SendInput((uint)openChat.Length, openChat, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(35);

            INPUT[] paste = new INPUT[]
            {
                MakeKey((ushort)VK_CONTROL, false),
                MakeKey((ushort)VK_V, false),
                MakeKey((ushort)VK_V, true),
                MakeKey((ushort)VK_CONTROL, true)
            };
            SendInput((uint)paste.Length, paste, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(35);

            INPUT[] commit = new INPUT[] { MakeKey((ushort)VK_RETURN, false), MakeKey((ushort)VK_RETURN, true) };
            SendInput((uint)commit.Length, commit, Marshal.SizeOf(typeof(INPUT)));
            return true;
        }

        public static bool SendStashSearchRegexToPoE()
        {
            IntPtr poeHwnd = FindPoE2Window();
            if (poeHwnd == IntPtr.Zero) return false;

            SetForegroundWindow(poeHwnd);
            Thread.Sleep(55);

            // Ctrl+F -> Ctrl+V (focuses stash search box & pastes regex — 1 click = 1 search fill)
            INPUT[] focusSearch = new INPUT[]
            {
                MakeKey((ushort)VK_CONTROL, false),
                MakeKey((ushort)VK_F, false),
                MakeKey((ushort)VK_F, true),
                MakeKey((ushort)VK_CONTROL, true)
            };
            SendInput((uint)focusSearch.Length, focusSearch, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(45);

            INPUT[] paste = new INPUT[]
            {
                MakeKey((ushort)VK_CONTROL, false),
                MakeKey((ushort)VK_V, false),
                MakeKey((ushort)VK_V, true),
                MakeKey((ushort)VK_CONTROL, true)
            };
            SendInput((uint)paste.Length, paste, Marshal.SizeOf(typeof(INPUT)));
            return true;
        }

        public static void SetClickThrough(IntPtr hwnd, bool enabled)
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            if (enabled) SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
            else SetWindowLong(hwnd, GWL_EXSTYLE, (ex & ~WS_EX_TRANSPARENT) | WS_EX_TOOLWINDOW);
        }

        private static INPUT MakeKey(ushort vk, bool keyUp)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.U.ki.wVk = vk;
            input.U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            return input;
        }
    }
}
