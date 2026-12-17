using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;

namespace ExilePulse
{
    internal static class Program
    {
        private const int HOTKEY_ACT_HUD = 1002;
        private const int HOTKEY_TRADE_HUD = 1003;
        private const int HOTKEY_CHEAT_HUD = 1004;
        private const int HOTKEY_TOOLBAR = 1005;
        private const int HOTKEY_CHAT_HUD = 1006;

        private static System.Windows.Application _app;
        private static DataRepository _repo;
        private static ClientLogWatcher _logWatcher;
        private static ChatRoomService _chatService;
        private static StashOAuthService _stashService;
        private static LocalBridgeServer _server;

        // Lazy-initialized HUD windows to keep idle RAM low
        private static OverlayWindow _overlay;
        private static ActHudWindow _actHud;
        private static TradeHudWindow _tradeHud;
        private static ChatHudWindow _chatHud;
        private static CheatSheetWindow _cheatHud;
        private static ToolbarWindow _toolbar;

        private static NotifyIcon _trayIcon;
        private static ToolStripMenuItem _gameOnlyMenuItem;
        private static HwndSource _hotkeySink;
        private static IntPtr _kbHookHandle = IntPtr.Zero;
        private static NativeMethods.LowLevelKeyboardProc _kbHookProc;
        private static string _lastClipboardItem = "";

        [STAThread]
        public static int Main(string[] args)
        {
            string rootDir = ResolveProjectRoot();
            bool selfTest = false;
            bool demoOverlay = false;
            bool openBrowser = false;

            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)) selfTest = true;
                    if (string.Equals(a, "--demo-overlay", StringComparison.OrdinalIgnoreCase)) demoOverlay = true;
                    if (string.Equals(a, "--open-web", StringComparison.OrdinalIgnoreCase)) openBrowser = true;
                }
            }

            if (selfTest)
            {
                return RunSelfTest(rootDir);
            }

            try
            {
                return RunInteractive(rootDir, demoOverlay, openBrowser);
            }
            catch (Exception ex)
            {
                try
                {
                    File.WriteAllText(Path.Combine(rootDir, "companion", "bin", "crash.log"), ex.ToString(), Encoding.UTF8);
                }
                catch { }
                return 99;
            }
        }

        private static OverlayWindow GetOverlay()
        {
            if (_overlay == null)
            {
                _overlay = new OverlayWindow(_repo, delegate { return _server != null ? _server.BaseUrl : "http://127.0.0.1:48290"; });
            }
            return _overlay;
        }

        private static ActHudWindow GetActHud()
        {
            if (_actHud == null)
            {
                _actHud = new ActHudWindow(_repo);
                if (_logWatcher != null && !string.IsNullOrEmpty(_logWatcher.CurrentZone))
                {
                    _actHud.OnZoneDetected(_logWatcher.CurrentZone);
                }
            }
            return _actHud;
        }

        private static TradeHudWindow GetTradeHud()
        {
            if (_tradeHud == null)
            {
                _tradeHud = new TradeHudWindow(_repo, _logWatcher, delegate
                {
                    if (_toolbar != null) _toolbar.UpdateWhisperBadge(_logWatcher.GetActiveWhisperCount());
                });
            }
            return _tradeHud;
        }

        private static ChatHudWindow GetChatHud()
        {
            if (_chatHud == null)
            {
                _chatHud = new ChatHudWindow(_chatService);
            }
            return _chatHud;
        }

        private static CheatSheetWindow GetCheatHud()
        {
            if (_cheatHud == null)
            {
                _cheatHud = new CheatSheetWindow(_repo);
            }
            return _cheatHud;
        }

        private static int RunInteractive(string rootDir, bool demoOverlay, bool openBrowser)
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "ExilePulse_SingleInstance_Mutex_PoE2", out createdNew))
            {
                if (!createdNew)
                {
                    try { Process.Start(new ProcessStartInfo("http://127.0.0.1:" + LocalBridgeServer.DefaultPort) { UseShellExecute = true }); } catch { }
                    return 0;
                }

                _app = new System.Windows.Application();
                _app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                _repo = new DataRepository(rootDir);
                _logWatcher = new ClientLogWatcher();
                _chatService = new ChatRoomService();
                _stashService = new StashOAuthService(_repo, LocalBridgeServer.DefaultPort);

                // Only create the tiny floating toolbar eagerly; all 5 heavy HUDs are lazy-created on demand!
                _toolbar = new ToolbarWindow(
                    delegate { ShowOverlayWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : ""); },
                    delegate { ShowWaystoneSample(); },
                    delegate { ToggleWindow(GetActHud()); },
                    delegate { ToggleWindow(GetTradeHud()); },
                    delegate { ToggleWindow(GetChatHud()); },
                    delegate { ToggleWindow(GetCheatHud()); },
                    delegate { OpenWebDashboard(); }
                );

                _logWatcher.ZoneChanged += delegate(string zone)
                {
                    _app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_actHud != null) _actHud.OnZoneDetected(zone);
                    });
                };

                _logWatcher.WhisperReceived += delegate(TradeWhisperEvent ev)
                {
                    _app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        GetTradeHud().OnWhisperAdded(ev);
                        if (_toolbar != null) _toolbar.UpdateWhisperBadge(_logWatcher.GetActiveWhisperCount());
                    });
                };

                _chatService.MessageAdded += delegate(ChatMessage msg)
                {
                    _app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_chatHud != null) _chatHud.OnMessageAdded(msg);
                    });
                };

                _server = new LocalBridgeServer(
                    _repo,
                    _logWatcher,
                    _chatService,
                    _stashService,
                    delegate { return _lastClipboardItem; },
                    delegate(string text)
                    {
                        _app.Dispatcher.BeginInvoke((Action)delegate
                        {
                            ShowOverlayWithText(text);
                        });
                    },
                    delegate(string hudName)
                    {
                        _app.Dispatcher.BeginInvoke((Action)delegate
                        {
                            HandleHudToggleRequest(hudName);
                        });
                    },
                    LocalBridgeServer.DefaultPort);

                bool serverStarted = _server.StartWithFallback(10);
                if (serverStarted && _server.Port != LocalBridgeServer.DefaultPort)
                {
                    _stashService.UpdateRedirectPort(_server.Port);
                }

                SetupTrayIcon(_app, serverStarted);
                RegisterGlobalHotkeys();
                InstallSmartCtrlDHook();

                _toolbar.Show();

                if (openBrowser)
                {
                    OpenWebDashboard();
                }

                if (demoOverlay && _repo.Samples.Count > 0)
                {
                    _app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        ShowOverlayWithText(_repo.Samples[0].text);
                    });
                }

                _app.Exit += delegate
                {
                    Cleanup();
                };

                _app.Run();
                return 0;
            }
        }

        private static void InstallSmartCtrlDHook()
        {
            _kbHookProc = KeyboardHookCallback;
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                _kbHookHandle = NativeMethods.SetWindowsHookEx(
                    NativeMethods.WH_KEYBOARD_LL,
                    _kbHookProc,
                    NativeMethods.GetModuleHandle(curModule.ModuleName),
                    0);
            }
        }

        private static IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam == (IntPtr)NativeMethods.WM_KEYDOWN || wParam == (IntPtr)NativeMethods.WM_SYSKEYDOWN))
            {
                int vkCode = Marshal.ReadInt32(lParam);
                if (vkCode == (int)NativeMethods.VK_D &&
                    NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL) &&
                    !NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT) &&
                    !NativeMethods.IsKeyDown(NativeMethods.VK_MENU))
                {
                    bool onlyInGame = _repo != null && _repo.Prefs != null && _repo.Prefs.onlyInGameCtrlD;
                    if (!onlyInGame || NativeMethods.IsPoE2Foreground())
                    {
                        if (_app != null)
                        {
                            _app.Dispatcher.BeginInvoke((Action)delegate
                            {
                                HandleCtrlDPriceCheck();
                            });
                        }
                        return (IntPtr)1; // Swallow Ctrl+D only when handled for PoE2
                    }
                    // Otherwise pass Ctrl+D cleanly to Chrome, VS Code, etc.!
                }
            }
            return NativeMethods.CallNextHookEx(_kbHookHandle, nCode, wParam, lParam);
        }

        private static void HandleHudToggleRequest(string hudName)
        {
            string h = (hudName ?? "toolbar").ToLowerInvariant();
            if (h == "act") ToggleWindow(GetActHud());
            else if (h == "trade") ToggleWindow(GetTradeHud());
            else if (h == "chat") ToggleWindow(GetChatHud());
            else if (h == "cheat") ToggleWindow(GetCheatHud());
            else if (h == "waystone") ShowWaystoneSample();
            else if (h == "price") ShowOverlayWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : "");
            else ToggleWindow(_toolbar);
        }

        private static void ShowWaystoneSample()
        {
            foreach (SampleItemData s in _repo.Samples)
            {
                if (s.id != null && s.id.IndexOf("waystone", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ShowOverlayWithText(s.text);
                    return;
                }
            }
            if (_repo.Samples.Count > 0) ShowOverlayWithText(_repo.Samples[0].text);
        }

        private static string ResolveProjectRoot()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            DirectoryInfo dir = new DirectoryInfo(exeDir);
            for (int i = 0; i < 5 && dir != null; i++)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "data")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "web")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            return Environment.CurrentDirectory;
        }

        private static void SetupTrayIcon(System.Windows.Application app, bool serverStarted)
        {
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = CreateTrayIconBitmap();
            _trayIcon.Text = "ExilePulse PoE2 Overlay (Ctrl+D)";
            _trayIcon.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem openWebItem = new ToolStripMenuItem("웹 대시보드 열기 (상세 시세 · 액트 · 지도 · 거래)");
            openWebItem.Click += delegate { OpenWebDashboard(); };
            menu.Items.Add(openWebItem);

            ToolStripMenuItem toolbarItem = new ToolStripMenuItem("통합 미니 툴바 토글 (Ctrl+Shift+Space)");
            toolbarItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(_toolbar); }); };
            menu.Items.Add(toolbarItem);

            menu.Items.Add(new ToolStripSeparator());

            _gameOnlyMenuItem = new ToolStripMenuItem("PoE2 창에서만 Ctrl+D 작동 (브라우저 충돌 방지)");
            _gameOnlyMenuItem.CheckOnClick = true;
            _gameOnlyMenuItem.Checked = _repo.Prefs != null && _repo.Prefs.onlyInGameCtrlD;
            _gameOnlyMenuItem.Click += delegate
            {
                if (_repo.Prefs != null)
                {
                    _repo.Prefs.onlyInGameCtrlD = _gameOnlyMenuItem.Checked;
                    _repo.SavePrefs(_repo.Prefs);
                }
            };
            menu.Items.Add(_gameOnlyMenuItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem testOverlayItem = new ToolStripMenuItem("시세 · 크래프팅 오버레이 미리보기");
            testOverlayItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke((Action)delegate
                {
                    ShowOverlayWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : "");
                });
            };
            menu.Items.Add(testOverlayItem);

            ToolStripMenuItem waystoneItem = new ToolStripMenuItem("경로석(지도) 위험 옵션 체커 미리보기");
            waystoneItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ShowWaystoneSample(); }); };
            menu.Items.Add(waystoneItem);

            ToolStripMenuItem actHudItem = new ToolStripMenuItem("미니 액트 가이드 HUD 토글 (Ctrl+Shift+G)");
            actHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetActHud()); }); };
            menu.Items.Add(actHudItem);

            ToolStripMenuItem tradeHudItem = new ToolStripMenuItem("거래 귓속말 도우미 HUD 토글 (Ctrl+Shift+T)");
            tradeHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetTradeHud()); }); };
            menu.Items.Add(tradeHudItem);

            ToolStripMenuItem chatHudItem = new ToolStripMenuItem("유배자 수다방 HUD 토글 (Ctrl+Shift+C)");
            chatHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetChatHud()); }); };
            menu.Items.Add(chatHudItem);

            ToolStripMenuItem cheatHudItem = new ToolStripMenuItem("PoE2 치트시트 HUD 토글 (Ctrl+Shift+H)");
            cheatHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetCheatHud()); }); };
            menu.Items.Add(cheatHudItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem pickLogItem = new ToolStripMenuItem("PoE2 Client.txt 경로 직접 지정...");
            pickLogItem.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "Path of Exile 2 logs\\Client.txt 선택";
                    ofd.Filter = "Client.txt|Client.txt|Text files|*.txt|All files|*.*";
                    if (ofd.ShowDialog() == DialogResult.OK)
                    {
                        _logWatcher.SetLogFile(ofd.FileName);
                        _trayIcon.ShowBalloonTip(2500, "ExilePulse", "Client.txt 연동 완료: " + Path.GetFileName(ofd.FileName), ToolTipIcon.Info);
                    }
                }
            };
            menu.Items.Add(pickLogItem);

            ToolStripMenuItem reloadItem = new ToolStripMenuItem("게임 데이터 핫-업데이트 확인");
            reloadItem.Click += delegate
            {
                string msg;
                _repo.CheckAndApplyRemoteUpdate(out msg);
                app.Dispatcher.BeginInvoke((Action)delegate { if (_cheatHud != null) _cheatHud.RenderContent(); });
                _trayIcon.ShowBalloonTip(2500, "ExilePulse", msg, ToolTipIcon.Info);
            };
            menu.Items.Add(reloadItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("종료");
            exitItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke((Action)delegate { app.Shutdown(); });
            };
            menu.Items.Add(exitItem);

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += delegate { OpenWebDashboard(); };
            if (serverStarted)
            {
                _trayIcon.ShowBalloonTip(3000, "ExilePulse v" + AppInfo.Version + " 실행됨",
                    string.Format("PoE2 창에서 Ctrl+D · 로컬 웹: 127.0.0.1:{0}", _server.Port), ToolTipIcon.Info);
            }
            else
            {
                _trayIcon.ShowBalloonTip(4000, "ExilePulse 로컬 포트 경고",
                    "48290~48299 포트를 열 수 없어 오버레이 단독 모드로 실행됩니다: " + _server.LastError, ToolTipIcon.Warning);
            }
        }

        private static Icon CreateTrayIconBitmap()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(20, 24, 34));
                using (Pen goldPen = new Pen(Color.FromArgb(223, 184, 107), 2.5f))
                {
                    g.DrawRectangle(goldPen, 2, 2, 27, 27);
                }
                using (Font f = new Font("Segoe UI", 11, System.Drawing.FontStyle.Bold))
                using (Brush b = new SolidBrush(Color.FromArgb(243, 207, 130)))
                {
                    g.DrawString("EP", f, b, 3, 5);
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }

        private static void RegisterGlobalHotkeys()
        {
            HwndSourceParameters p = new HwndSourceParameters("ExilePulseHotkeySink");
            p.Width = 0;
            p.Height = 0;
            p.WindowStyle = 0;
            _hotkeySink = new HwndSource(p);
            _hotkeySink.AddHook(WndProc);

            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_ACT_HUD, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_G);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_TRADE_HUD, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_T);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_CHEAT_HUD, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_H);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_TOOLBAR, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_SPACE);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_CHAT_HUD, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_C);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_ACT_HUD) { ToggleWindow(GetActHud()); handled = true; }
                else if (id == HOTKEY_TRADE_HUD) { ToggleWindow(GetTradeHud()); handled = true; }
                else if (id == HOTKEY_CHEAT_HUD) { ToggleWindow(GetCheatHud()); handled = true; }
                else if (id == HOTKEY_TOOLBAR) { ToggleWindow(_toolbar); handled = true; }
                else if (id == HOTKEY_CHAT_HUD) { ToggleWindow(GetChatHud()); handled = true; }
            }
            return IntPtr.Zero;
        }

        private static void HandleCtrlDPriceCheck()
        {
            NativeMethods.POINT pt;
            NativeMethods.GetCursorPos(out pt);
            string prevClip = TryGetClipboardText();

            // Perform SendInput + clipboard polling on background worker so WPF UI thread never freezes!
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { NativeMethods.SendCtrlC(); } catch { }

                string captured = "";
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    Thread.Sleep(35);
                    string cur = "";
                    try
                    {
                        _app.Dispatcher.Invoke((Action)delegate { cur = TryGetClipboardText(); });
                    }
                    catch { }

                    if (!string.IsNullOrEmpty(cur) && cur != prevClip && ItemParser.LooksLikePoEItem(cur))
                    {
                        captured = cur;
                        break;
                    }
                    if (attempt == 5 && ItemParser.LooksLikePoEItem(cur))
                    {
                        captured = cur;
                    }
                }

                if (string.IsNullOrEmpty(captured))
                {
                    if (!string.IsNullOrEmpty(_lastClipboardItem)) captured = _lastClipboardItem;
                    else if (_repo.Samples.Count > 0) captured = _repo.Samples[0].text;
                }

                if (!string.IsNullOrEmpty(captured))
                {
                    _lastClipboardItem = captured;
                    ParsedItem parsed = ItemParser.Parse(captured, _repo.ModWeights, _repo.Waystones, _repo.GetEnabledWaystoneRuleSet());
                    if (parsed != null && _app != null)
                    {
                        _app.Dispatcher.BeginInvoke((Action)delegate
                        {
                            GetOverlay().ShowForItem(parsed, pt.X, pt.Y);
                        });
                    }
                }
            });
        }

        private static void ShowOverlayWithText(string rawText)
        {
            NativeMethods.POINT pt;
            NativeMethods.GetCursorPos(out pt);
            string text = !string.IsNullOrEmpty(rawText)
                ? rawText
                : (_repo.Samples.Count > 0 ? _repo.Samples[0].text : "");
            if (string.IsNullOrEmpty(text)) return;

            _lastClipboardItem = text;
            ParsedItem parsed = ItemParser.Parse(text, _repo.ModWeights, _repo.Waystones, _repo.GetEnabledWaystoneRuleSet());
            if (parsed != null)
            {
                GetOverlay().ShowForItem(parsed, pt.X, pt.Y);
            }
        }

        private static void ToggleWindow(Window win)
        {
            if (win == null) return;
            if (win.IsVisible) win.Hide();
            else { win.Show(); win.Activate(); }
        }

        private static string TryGetClipboardText()
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    if (System.Windows.Clipboard.ContainsText())
                        return System.Windows.Clipboard.GetText();
                    return "";
                }
                catch { Thread.Sleep(15); }
            }
            return "";
        }

        private static void OpenWebDashboard()
        {
            string url = _server != null ? _server.BaseUrl : ("http://127.0.0.1:" + LocalBridgeServer.DefaultPort);
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        private static void Cleanup()
        {
            if (_kbHookHandle != IntPtr.Zero)
            {
                try { NativeMethods.UnhookWindowsHookEx(_kbHookHandle); } catch { }
                _kbHookHandle = IntPtr.Zero;
            }
            if (_hotkeySink != null)
            {
                try
                {
                    NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HOTKEY_ACT_HUD);
                    NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HOTKEY_TRADE_HUD);
                    NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HOTKEY_CHEAT_HUD);
                    NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HOTKEY_TOOLBAR);
                    NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HOTKEY_CHAT_HUD);
                    _hotkeySink.Dispose();
                }
                catch { }
            }
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            if (_logWatcher != null) _logWatcher.Dispose();
            if (_server != null) _server.Dispose();
        }

        private static int RunSelfTest(string rootDir)
        {
            StringBuilder log = new StringBuilder();
            Action<string> emit = delegate(string line)
            {
                log.AppendLine(line);
                try { Console.WriteLine(line); } catch { }
            };
            string logPath = Path.Combine(rootDir, "companion", "bin", "selftest.log");

            emit("=== ExilePulse v" + AppInfo.Version + " Full Verification Self-Test ===");
            DataRepository repo = new DataRepository(rootDir);
            if (repo.Manifest == null || repo.ModWeights.rules.Count == 0 || repo.Waystones.rules.Count == 0)
            {
                emit("FAIL: Data repository incomplete.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 1;
            }
            emit(string.Format("[PASS] Data v{0} loaded (onlyInGameCtrlD={1})", repo.Manifest.dataVersion, repo.Prefs.onlyInGameCtrlD));

            // 1. Test real Trade API stat filter payload generation
            ParsedItem ring = ItemParser.Parse(repo.Samples[0].text, repo.ModWeights, repo.Waystones, null);
            Dictionary<string, object> payload = PriceEngine.BuildTradeSearchPayload(ring, false);
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            string payloadJson = js.Serialize(payload);
            if (!payloadJson.Contains("explicit.stat_3299347043") || !payloadJson.Contains("\"min\":118"))
            {
                emit("FAIL: Trade stat filter mapping missing expected Life stat filter: " + payloadJson);
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 2;
            }
            emit("[PASS] Trade API Stat Filter Mapping -> mapped Life>=118 & active mods into query.stats[0].filters");

            // 2. Test Waystone custom rule filtering (CI disables extra_chaos)
            HashSet<string> ciRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ele_weakness", "less_recovery", "monster_crit", "burning_ground", "monster_speed" };
            SampleItemData wsSample = null;
            foreach (SampleItemData s in repo.Samples) { if (s.id.Contains("waystone")) { wsSample = s; break; } }
            ParsedItem wsDefault = ItemParser.Parse(wsSample.text, repo.ModWeights, repo.Waystones, null);
            ParsedItem wsCi = ItemParser.Parse(wsSample.text, repo.ModWeights, repo.Waystones, ciRules);
            if (wsCi.WarnDangerCount >= wsDefault.WarnDangerCount)
            {
                emit("FAIL: Waystone custom rule set did not filter out disabled extra_chaos rule.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 3;
            }
            emit(string.Format("[PASS] Waystone Prefs Filtering -> Default Warn={0}, CI Warn={1}", wsDefault.WarnDangerCount, wsCi.WarnDangerCount));

            // 3. Test Chat Security (reserved nickname & phishing URL blocking)
            ChatRoomService chat = new ChatRoomService();
            string err;
            ChatMessage impersonate = chat.PostMessage("general", "u1", "시스템", "", "테스트", "", "", "", out err);
            if (impersonate != null || string.IsNullOrEmpty(err))
            {
                emit("FAIL: Reserved nickname '시스템' was not blocked!");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 4;
            }
            ChatMessage phish = chat.PostMessage("general", "u2", "유저A", "", "무료 오브 받기 https://evil.test", "", "", "", out err);
            if (phish != null || string.IsNullOrEmpty(err))
            {
                emit("FAIL: External phishing URL was not blocked!");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 5;
            }
            emit("[PASS] Chat Anti-Impersonation & Phishing URL Filter blocked invalid messages cleanly");

            // 4. Test CORS Whitelist Security & /api/prefs + /api/data/update
            int testPort = 48297;
            StashOAuthService stashTest = new StashOAuthService(repo, testPort);
            using (ClientLogWatcher lw = new ClientLogWatcher())
            using (LocalBridgeServer srv = new LocalBridgeServer(repo, lw, chat, stashTest, delegate { return ring.RawText; }, null, null, testPort))
            {
                if (!srv.Start())
                {
                    emit("FAIL: Bridge failed to start on " + testPort);
                    File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                    return 6;
                }

                // Evil external Origin must get 403 Forbidden
                bool blockedEvilOrigin = false;
                try
                {
                    HttpWebRequest evilReq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + testPort + "/api/status");
                    evilReq.Headers.Add("Origin", "https://evil-site.example");
                    using (HttpWebResponse r = (HttpWebResponse)evilReq.GetResponse()) { }
                }
                catch (WebException wex)
                {
                    HttpWebResponse er = wex.Response as HttpWebResponse;
                    if (er != null && er.StatusCode == HttpStatusCode.Forbidden) blockedEvilOrigin = true;
                }
                if (!blockedEvilOrigin)
                {
                    emit("FAIL: External evil Origin was NOT rejected with 403!");
                    File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                    return 7;
                }

                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers.Add("Origin", "http://127.0.0.1:" + testPort);
                    string prefsGet = wc.DownloadString("http://127.0.0.1:" + testPort + "/api/prefs");
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string updResp = wc.UploadString("http://127.0.0.1:" + testPort + "/api/data/update", "POST", "{}");
                    string stashStatus = wc.DownloadString("http://127.0.0.1:" + testPort + "/api/stash/auth/status");
                    string stashTabs = wc.DownloadString("http://127.0.0.1:" + testPort + "/api/stash/tabs");
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string stashEval = wc.UploadString("http://127.0.0.1:" + testPort + "/api/stash/evaluate", "POST", "{}");
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string farmResp = wc.UploadString("http://127.0.0.1:" + testPort + "/api/stash/demo/farm-run", "POST", "{}");

                    if (!prefsGet.Contains("\"onlyInGameCtrlD\"") || !updResp.Contains("\"ok\":true") ||
                        !stashStatus.Contains("\"redirectUri\"") || !stashTabs.Contains("tab_currency") ||
                        !stashEval.Contains("\"totalDiv\"") || !farmResp.Contains("\"recentDrops\""))
                    {
                        emit("FAIL: Stash or prefs endpoints failed.");
                        File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                        return 8;
                    }
                    emit("[PASS] Stash OAuth 2.1 Status, Tabs, Net Worth Valuation & Farm-Run Profit Tracker OK");
                }
            }

            emit("=== ALL v" + AppInfo.Version + " SELF-TESTS PASSED ===");
            File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
            return 0;
        }
    }
}
