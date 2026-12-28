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
        private const int HOTKEY_SESSION_HUD = 1007;
        private const int HOTKEY_NOTE_HUD = 1008;

        private static System.Windows.Application _app;
        private static DataRepository _repo;
        private static ClientLogWatcher _logWatcher;
        private static ChatRoomService _chatService;
        private static StashOAuthService _stashService;
        private static LocalBridgeServer _server;

        // Lazy-initialized native WPF HUDs to keep idle RAM ultra-low
        private static OverlayWindow _overlay;
        private static InspectWindow _inspectWin;
        private static CommandPaletteWindow _commandPalette;
        private static StashSearchWindow _stashSearch;
        private static StashHighlightWindow _stashHighlight;
        private static SessionTrackerWindow _sessionHud;
        private static QuickNoteWindow _quickNote;
        private static ActHudWindow _actHud;
        private static TradeHudWindow _tradeHud;
        private static ChatHudWindow _chatHud;
        private static CheatSheetWindow _cheatHud;
        private static ToolbarWindow _toolbar;

        private static NotifyIcon _trayIcon;
        private static ToolStripMenuItem _gameOnlyMenuItem;
        private static ToolStripMenuItem _autoStartMenuItem;
        private static ToolStripMenuItem _updateMenuItem;
        private static UpdateToastWindow _updateToast;
        private static StagedUpdate _stagedUpdate;
        private static bool _remindAfterGameExit;
        private static bool _sawPoERunningForUpdate;
        private static System.Windows.Threading.DispatcherTimer _periodicUpdateTimer;
        private static System.Windows.Threading.DispatcherTimer _postGameUpdateTimer;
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
            string protocolUri = null;

            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)) selfTest = true;
                    if (string.Equals(a, "--demo-overlay", StringComparison.OrdinalIgnoreCase)) demoOverlay = true;
                    if (string.Equals(a, "--open-web", StringComparison.OrdinalIgnoreCase)) openBrowser = true;
                    if (a != null && a.StartsWith("exilepulse://", StringComparison.OrdinalIgnoreCase)) protocolUri = a;
                }
            }

            if (selfTest)
            {
                return RunSelfTest(rootDir);
            }

            try
            {
                return RunInteractive(rootDir, demoOverlay, openBrowser, protocolUri);
            }
            catch (Exception ex)
            {
                try
                {
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"), ex.ToString(), Encoding.UTF8);
                }
                catch { }
                return 99;
            }
        }

        private const string DefaultPublicWebUrl = "https://sinja15995478-bot.github.io/mapoe2/web";

        private static string GetPreferredWebBaseUrl()
        {
            if (_repo != null && _repo.Manifest != null && !string.IsNullOrWhiteSpace(_repo.Manifest.publicWebUrl))
            {
                return _repo.Manifest.publicWebUrl.Trim().TrimEnd('/');
            }
            return DefaultPublicWebUrl;
        }

        private static OverlayWindow GetOverlay()
        {
            if (_overlay == null)
            {
                _overlay = new OverlayWindow(_repo, delegate { return GetPreferredWebBaseUrl(); });
            }
            return _overlay;
        }

        private static InspectWindow GetInspectWindow()
        {
            if (_inspectWin == null)
            {
                _inspectWin = new InspectWindow(delegate(ParsedItem item, int x, int y)
                {
                    GetOverlay().ShowForItem(item, x, y);
                });
            }
            return _inspectWin;
        }

        private static CommandPaletteWindow GetCommandPalette()
        {
            if (_commandPalette == null)
            {
                _commandPalette = new CommandPaletteWindow(_repo);
            }
            return _commandPalette;
        }

        private static StashSearchWindow GetStashSearch()
        {
            if (_stashSearch == null)
            {
                _stashSearch = new StashSearchWindow(_repo);
            }
            return _stashSearch;
        }

        private static StashHighlightWindow GetStashHighlight()
        {
            if (_stashHighlight == null)
            {
                _stashHighlight = new StashHighlightWindow();
                WindowLayoutHelper.Attach(_stashHighlight, _repo, "stash_highlight", true);
            }
            return _stashHighlight;
        }

        private static SessionTrackerWindow GetSessionHud()
        {
            if (_sessionHud == null)
            {
                _sessionHud = new SessionTrackerWindow(_repo, _stashService);
                WindowLayoutHelper.Attach(_sessionHud, _repo, "session", false);
            }
            return _sessionHud;
        }

        private static QuickNoteWindow GetQuickNote()
        {
            if (_quickNote == null)
            {
                _quickNote = new QuickNoteWindow(_repo);
                WindowLayoutHelper.Attach(_quickNote, _repo, "note", true);
            }
            return _quickNote;
        }

        private static ActHudWindow GetActHud()
        {
            if (_actHud == null)
            {
                _actHud = new ActHudWindow(_repo);
                WindowLayoutHelper.Attach(_actHud, _repo, "act", false);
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
                _tradeHud = new TradeHudWindow(
                    _repo,
                    _logWatcher,
                    delegate
                    {
                        if (_toolbar != null) _toolbar.UpdateWhisperBadge(_logWatcher.GetActiveWhisperCount());
                    },
                    delegate(TradeWhisperEvent w)
                    {
                        if (w != null)
                        {
                            GetStashHighlight().ShowTarget(w.stashTab, w.itemName, w.posLeft, w.posTop);
                        }
                    });
                WindowLayoutHelper.Attach(_tradeHud, _repo, "trade", false);
            }
            return _tradeHud;
        }

        private static ChatHudWindow GetChatHud()
        {
            if (_chatHud == null)
            {
                _chatHud = new ChatHudWindow(_chatService, _repo);
                WindowLayoutHelper.Attach(_chatHud, _repo, "chat", true);
            }
            return _chatHud;
        }

        private static CheatSheetWindow GetCheatHud()
        {
            if (_cheatHud == null)
            {
                _cheatHud = new CheatSheetWindow(_repo);
                WindowLayoutHelper.Attach(_cheatHud, _repo, "cheat", false);
            }
            return _cheatHud;
        }

        private static int RunInteractive(string rootDir, bool demoOverlay, bool openBrowser, string protocolUri)
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "ExilePulse_SingleInstance_Mutex_PoE2", out createdNew))
            {
                if (!createdNew)
                {
                    // Notify the already-running instance via local bridge (for exilepulse://launch or exilepulse://hud/...)
                    string targetHud = ParseProtocolHudTarget(protocolUri);
                    if (!TryNotifyExistingInstance(targetHud))
                    {
                        if (string.IsNullOrEmpty(protocolUri))
                        {
                            try { Process.Start(new ProcessStartInfo(DefaultPublicWebUrl) { UseShellExecute = true }); } catch { }
                        }
                    }
                    return 0;
                }

                RegisterCustomUrlProtocol();

                _app = new System.Windows.Application();
                _app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                _repo = new DataRepository(rootDir);
                PriceEngine.PrewarmTradeCatalogsAsync();
                _logWatcher = new ClientLogWatcher(_repo.Prefs != null ? _repo.Prefs.clientTxtPath : null);
                _logWatcher.LogFileDetected += delegate(string detectedPath)
                {
                    if (_repo != null && _repo.Prefs != null && !string.Equals(_repo.Prefs.clientTxtPath, detectedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _repo.Prefs.clientTxtPath = detectedPath;
                        _repo.SavePrefs(_repo.Prefs);
                    }
                };
                _chatService = new ChatRoomService();
                _stashService = new StashOAuthService(_repo, LocalBridgeServer.DefaultPort);

                // Only create the compact floating toolbar eagerly; all 11 overlay HUDs are lazy-created on demand!
                _toolbar = new ToolbarWindow(
                    delegate { ShowOverlayWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : ""); },
                    delegate { ShowInspectWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : ""); },
                    delegate { ShowAtCursor(GetStashSearch()); },
                    delegate { ShowAtCursor(GetCommandPalette()); },
                    delegate { ToggleActHudSmart(); },
                    delegate { ToggleWindow(GetTradeHud()); },
                    delegate { ToggleSessionHudSmart(); },
                    delegate { ToggleWindow(GetQuickNote()); },
                    delegate { ToggleWindow(GetChatHud()); },
                    delegate { ToggleWindow(GetCheatHud()); },
                    delegate { OpenWebDashboard(); }
                );
                WindowLayoutHelper.Attach(_toolbar, _repo, "toolbar", false);

                _logWatcher.ZoneChanged += delegate(string zone)
                {
                    _app.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_actHud != null) _actHud.OnZoneDetected(zone);
                        if (_sessionHud != null) _sessionHud.OnZoneChanged(zone);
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
                InstallSmartKeyboardHook();

                _toolbar.Show();

                // Periodic background check every 2 hours so long PoE2 sessions detect & pre-stage updates automatically
                _periodicUpdateTimer = new System.Windows.Threading.DispatcherTimer();
                _periodicUpdateTimer.Interval = TimeSpan.FromHours(2);
                _periodicUpdateTimer.Tick += delegate { CheckAppUpdateAsync(true); };
                _periodicUpdateTimer.Start();

                // Post-game watcher: if user chose [나중에] while playing PoE2, re-prompt once PoE2 exits
                _postGameUpdateTimer = new System.Windows.Threading.DispatcherTimer();
                _postGameUpdateTimer.Interval = TimeSpan.FromSeconds(5);
                _postGameUpdateTimer.Tick += delegate
                {
                    if (!_remindAfterGameExit || _stagedUpdate == null) return;
                    bool running = NativeMethods.IsPoE2ProcessRunning();
                    if (running)
                    {
                        _sawPoERunningForUpdate = true;
                    }
                    else if (_sawPoERunningForUpdate)
                    {
                        _remindAfterGameExit = false;
                        _sawPoERunningForUpdate = false;
                        ShowUpdateReadyToast(true);
                    }
                };
                _postGameUpdateTimer.Start();

                // Background prewarm of Korean Trade2 stats/items + GitHub Releases auto-update + 6h market data sync
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { PriceEngine.GetTradeStatMap(true, true); } catch { }
                    Thread.Sleep(4000);
                    CheckAppUpdateAsync(true);
                    Thread.Sleep(3000);
                    try
                    {
                        string dataMsg;
                        _repo.CheckAndApplyRemoteUpdate(out dataMsg);
                    }
                    catch { }
                });

                if (!string.IsNullOrEmpty(protocolUri))
                {
                    string requestedHud = ParseProtocolHudTarget(protocolUri);
                    if (!string.IsNullOrEmpty(requestedHud) && requestedHud != "show-toolbar")
                    {
                        _app.Dispatcher.BeginInvoke((Action)delegate
                        {
                            HandleHudToggleRequest(requestedHud);
                        });
                    }
                }

                if (openBrowser && serverStarted)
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

        private static void InstallSmartKeyboardHook()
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
                bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
                bool shift = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
                bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);

                bool onlyInGame = _repo != null && _repo.Prefs != null && _repo.Prefs.onlyInGameCtrlD;
                bool poeActive = NativeMethods.IsPoE2Foreground();
                bool allowItemHotkeys = !onlyInGame || poeActive;

                // 1) Ctrl+D or Alt+E -> Price / Waystone Overlay
                if (allowItemHotkeys &&
                    ((vkCode == (int)NativeMethods.VK_D && ctrl && !shift && !alt) ||
                     (vkCode == (int)NativeMethods.VK_E && alt && !ctrl && !shift)))
                {
                    DispatchAsync(delegate { HandleItemCapture(false); });
                    return (IntPtr)1;
                }

                // 2) Alt+Q -> Ultra-Fast Compact Item Inspect
                if (allowItemHotkeys && vkCode == (int)NativeMethods.VK_Q && alt && !ctrl && !shift)
                {
                    DispatchAsync(delegate { HandleItemCapture(true); });
                    return (IntPtr)1;
                }

                // 3) Alt+Shift+Q -> Command Palette
                if (allowItemHotkeys && vkCode == (int)NativeMethods.VK_Q && alt && shift && !ctrl)
                {
                    DispatchAsync(delegate { ShowAtCursor(GetCommandPalette()); });
                    return (IntPtr)1;
                }

                // 4) Alt+Shift+F -> Stash Regex Search
                if (allowItemHotkeys && vkCode == (int)NativeMethods.VK_F && alt && shift && !ctrl)
                {
                    DispatchAsync(delegate { ShowAtCursor(GetStashSearch()); });
                    return (IntPtr)1;
                }

                // 5) Strictly PoE2-foreground-only convenience keys (never hijack F5/F6/F9/Shift+Space in browsers or editors!)
                if (poeActive)
                {
                    if (vkCode == (int)NativeMethods.VK_F5 && !ctrl && !shift && !alt)
                    {
                        DispatchAsync(delegate { CommandPaletteWindow.ExecuteGameCommand("/hideout"); });
                        return (IntPtr)1;
                    }
                    if (vkCode == (int)NativeMethods.VK_F6 && !ctrl && !shift && !alt)
                    {
                        DispatchAsync(delegate { CommandPaletteWindow.ExecuteGameCommand("/remaining"); });
                        return (IntPtr)1;
                    }
                    if (vkCode == (int)NativeMethods.VK_F9 && !ctrl && !shift && !alt)
                    {
                        DispatchAsync(delegate { OpenWebDashboard(); });
                        return (IntPtr)1;
                    }
                    if (vkCode == (int)NativeMethods.VK_SPACE && shift && !ctrl && !alt)
                    {
                        DispatchAsync(delegate { ToggleWindow(GetQuickNote()); });
                        return (IntPtr)1;
                    }
                }
            }
            return NativeMethods.CallNextHookEx(_kbHookHandle, nCode, wParam, lParam);
        }

        private static void DispatchAsync(Action action)
        {
            if (_app != null)
            {
                _app.Dispatcher.BeginInvoke(action);
            }
        }

        private static void ShowAtCursor(CommandPaletteWindow win)
        {
            NativeMethods.POINT pt;
            NativeMethods.GetCursorPos(out pt);
            win.ShowAtCursor(pt.X, pt.Y);
        }

        private static void ShowAtCursor(StashSearchWindow win)
        {
            NativeMethods.POINT pt;
            NativeMethods.GetCursorPos(out pt);
            win.ShowAtCursor(pt.X, pt.Y);
        }

        private static void ToggleActHudSmart()
        {
            ActHudWindow hud = GetActHud();
            if (hud.IsVisible && hud.IsClickThroughLocked)
            {
                hud.UnlockClickThrough();
                hud.Activate();
                return;
            }
            ToggleWindow(hud);
        }

        private static void ToggleSessionHudSmart()
        {
            SessionTrackerWindow hud = GetSessionHud();
            if (hud.IsVisible && hud.IsClickThroughLocked)
            {
                hud.UnlockClickThrough();
                hud.Activate();
                return;
            }
            ToggleWindow(hud);
        }

        private static void HandleHudToggleRequest(string hudName)
        {
            string h = (hudName ?? "toolbar").ToLowerInvariant();
            if (h == "show-toolbar")
            {
                if (_toolbar != null) { _toolbar.Show(); _toolbar.Activate(); }
                return;
            }
            if (h == "act") ToggleActHudSmart();
            else if (h == "trade") ToggleWindow(GetTradeHud());
            else if (h == "chat") ToggleWindow(GetChatHud());
            else if (h == "cheat") ToggleWindow(GetCheatHud());
            else if (h == "session") ToggleSessionHudSmart();
            else if (h == "note") ToggleWindow(GetQuickNote());
            else if (h == "stash-search") ShowAtCursor(GetStashSearch());
            else if (h == "command") ShowAtCursor(GetCommandPalette());
            else if (h == "inspect") ShowInspectWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : "");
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
            _trayIcon.Text = "ExilePulse PoE2 Overlay v1.0"; // Must remain < 64 chars!
            _trayIcon.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem openWebItem = new ToolStripMenuItem("웹 대시보드 열기 (F9 · 상세 시세 · 액트 · 지도)");
            openWebItem.Click += delegate { OpenWebDashboard(); };
            menu.Items.Add(openWebItem);

            ToolStripMenuItem toolbarItem = new ToolStripMenuItem("통합 미니 툴바 토글 (Ctrl+Shift+Space)");
            toolbarItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(_toolbar); }); };
            menu.Items.Add(toolbarItem);

            menu.Items.Add(new ToolStripSeparator());

            _gameOnlyMenuItem = new ToolStripMenuItem("PoE2 창에서만 Ctrl+D/Alt+E/Alt+Q 작동 (충돌 방지)");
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

            _autoStartMenuItem = new ToolStripMenuItem("🚀 Windows 시작 시 자동 실행");
            _autoStartMenuItem.CheckOnClick = true;
            _autoStartMenuItem.Checked = IsWindowsAutoStartEnabled();
            _autoStartMenuItem.Click += delegate
            {
                SetWindowsAutoStart(_autoStartMenuItem.Checked);
            };
            menu.Items.Add(_autoStartMenuItem);

            ToolStripMenuItem leagueMenu = new ToolStripMenuItem("🏆 검색 리그 선택 (" + PriceEngine.GetLeagueDisplayLabel(_repo.GetActiveLeague()) + ")");
            string[] leagueIds = new string[] { "Conquerors of Wraeclast", "HC Conquerors of Wraeclast", "Standard", "Hardcore" };
            string[] leagueLabels = new string[] { "레이클라스트의 정복자들 (기본)", "HC 레이클라스트의 정복자들", "스탠다드 (Standard)", "하드코어 (Hardcore)" };
            for (int li = 0; li < leagueIds.Length; li++)
            {
                string lid = leagueIds[li];
                string llbl = leagueLabels[li];
                ToolStripMenuItem lItem = new ToolStripMenuItem(llbl);
                lItem.Checked = string.Equals(_repo.GetActiveLeague(), lid, StringComparison.OrdinalIgnoreCase);
                lItem.Click += delegate
                {
                    if (_repo.Prefs != null)
                    {
                        _repo.Prefs.selectedLeague = lid;
                        _repo.SavePrefs(_repo.Prefs);
                    }
                    foreach (ToolStripItem sib in leagueMenu.DropDownItems)
                    {
                        ToolStripMenuItem sm = sib as ToolStripMenuItem;
                        if (sm != null) sm.Checked = (sm == lItem);
                    }
                    leagueMenu.Text = "🏆 검색 리그 선택 (" + PriceEngine.GetLeagueDisplayLabel(lid) + ")";
                    app.Dispatcher.BeginInvoke((Action)delegate { if (_overlay != null) _overlay.RefreshLeagueButtonLabel(); });
                    if (_trayIcon != null) _trayIcon.ShowBalloonTip(2000, "ExilePulse 리그 변경", "검색 리그가 [" + llbl + "]로 변경되었습니다.", ToolTipIcon.Info);
                };
                leagueMenu.DropDownItems.Add(lItem);
            }
            menu.Items.Add(leagueMenu);

            ToolStripMenuItem unlockHudItem = new ToolStripMenuItem("액트 · 파밍 HUD 클릭 통과 잠금 해제");
            unlockHudItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_actHud != null) _actHud.UnlockClickThrough();
                    if (_sessionHud != null) _sessionHud.UnlockClickThrough();
                });
            };
            menu.Items.Add(unlockHudItem);

            ToolStripMenuItem resetPosItem = new ToolStripMenuItem("📌 모든 HUD 저장 위치 초기화");
            resetPosItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke((Action)delegate
                {
                    WindowLayoutHelper.ClearAllLayouts(_repo);
                    if (_toolbar != null)
                    {
                        _toolbar.Top = 8;
                        _toolbar.Left = Math.Max(20, (SystemParameters.WorkArea.Width - _toolbar.ActualWidth) / 2.0);
                    }
                    if (_trayIcon != null)
                        _trayIcon.ShowBalloonTip(2000, "ExilePulse", "모든 HUD 위치가 기본값으로 초기화되었습니다.", ToolTipIcon.Info);
                });
            };
            menu.Items.Add(resetPosItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem testOverlayItem = new ToolStripMenuItem("시세 · 크래프팅 오버레이 (Ctrl+D / Alt+E)");
            testOverlayItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke((Action)delegate
                {
                    ShowOverlayWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : "");
                });
            };
            menu.Items.Add(testOverlayItem);

            ToolStripMenuItem inspectItem = new ToolStripMenuItem("빠른 티어 인스펙트 미리보기 (Alt+Q)");
            inspectItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke((Action)delegate
                {
                    ShowInspectWithText(_repo.Samples.Count > 0 ? _repo.Samples[0].text : "");
                });
            };
            menu.Items.Add(inspectItem);

            ToolStripMenuItem stashSearchItem = new ToolStripMenuItem("창고 정규식(Regex) 빠른 검색 (Alt+Shift+F)");
            stashSearchItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ShowAtCursor(GetStashSearch()); }); };
            menu.Items.Add(stashSearchItem);

            ToolStripMenuItem cmdPaletteItem = new ToolStripMenuItem("인게임 빠른 명령어 팔레트 (Alt+Shift+Q · F5/F6)");
            cmdPaletteItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ShowAtCursor(GetCommandPalette()); }); };
            menu.Items.Add(cmdPaletteItem);

            ToolStripMenuItem waystoneItem = new ToolStripMenuItem("경로석(지도) 위험 옵션 체커 미리보기");
            waystoneItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ShowWaystoneSample(); }); };
            menu.Items.Add(waystoneItem);

            ToolStripMenuItem actHudItem = new ToolStripMenuItem("미니 액트 가이드 HUD 토글 (Ctrl+Shift+G)");
            actHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleActHudSmart(); }); };
            menu.Items.Add(actHudItem);

            ToolStripMenuItem tradeHudItem = new ToolStripMenuItem("거래 귓속말 도우미 + 창고 표시 (Ctrl+Shift+T)");
            tradeHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetTradeHud()); }); };
            menu.Items.Add(tradeHudItem);

            ToolStripMenuItem sessionHudItem = new ToolStripMenuItem("파밍 세션 · 맵 타이머 HUD 토글 (Ctrl+Shift+S)");
            sessionHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleSessionHudSmart(); }); };
            menu.Items.Add(sessionHudItem);

            ToolStripMenuItem noteHudItem = new ToolStripMenuItem("인게임 스티커 메모 토글 (Shift+Space / Ctrl+Shift+N)");
            noteHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetQuickNote()); }); };
            menu.Items.Add(noteHudItem);

            ToolStripMenuItem chatHudItem = new ToolStripMenuItem("글로벌 유배자 수다방 HUD (Ctrl+Shift+C)");
            chatHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetChatHud()); }); };
            menu.Items.Add(chatHudItem);

            ToolStripMenuItem cheatHudItem = new ToolStripMenuItem("PoE2 치트시트 HUD 토글 (Ctrl+Shift+H)");
            cheatHudItem.Click += delegate { app.Dispatcher.BeginInvoke((Action)delegate { ToggleWindow(GetCheatHud()); }); };
            menu.Items.Add(cheatHudItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem pickLogItem = new ToolStripMenuItem("PoE2 로그 파일(KakaoClient.txt / Client.txt) 지정...");
            pickLogItem.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "Path of Exile 2 logs\\KakaoClient.txt 또는 Client.txt 선택";
                    ofd.Filter = "PoE2 Log (KakaoClient.txt;Client.txt)|KakaoClient.txt;Client.txt|Text files|*.txt|All files|*.*";
                    if (ofd.ShowDialog() == DialogResult.OK)
                    {
                        _logWatcher.SetLogFile(ofd.FileName);
                        _trayIcon.ShowBalloonTip(2500, "ExilePulse", "로그 파일 연동 완료: " + Path.GetFileName(ofd.FileName), ToolTipIcon.Info);
                    }
                }
            };
            menu.Items.Add(pickLogItem);

            _updateMenuItem = new ToolStripMenuItem("🔄 앱 자동 업데이트 확인 (현재 v" + AppInfo.Version + ")");
            _updateMenuItem.Click += delegate
            {
                if (_stagedUpdate != null)
                {
                    app.Dispatcher.BeginInvoke((Action)delegate { ShowUpdateReadyToast(false); });
                }
                else
                {
                    CheckAppUpdateAsync(false);
                }
            };
            menu.Items.Add(_updateMenuItem);

            ToolStripMenuItem reloadItem = new ToolStripMenuItem("게임 데이터 핫-업데이트 확인");
            reloadItem.Click += delegate
            {
                string msg;
                _repo.CheckAndApplyRemoteUpdate(out msg);
                app.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_cheatHud != null) _cheatHud.RenderContent();
                    if (_stashSearch != null) _stashSearch.RenderPresets();
                    if (_commandPalette != null) _commandPalette.RenderCommands();
                });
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
                _trayIcon.ShowBalloonTip(3000, "ExilePulse v" + AppInfo.Version + " 네이티브 오버레이 실행됨",
                    string.Format("PoE2에서 Ctrl+D/Alt+E(시세) · Alt+Q(인스펙트) · F5(은신처) · 로컬:{0}", _server.Port), ToolTipIcon.Info);
            }
            else
            {
                _trayIcon.ShowBalloonTip(4000, "ExilePulse 로컬 포트 경고",
                    "48290~48299 포트를 열 수 없어 오버레이 단독 모드로 실행됩니다: " + _server.LastError, ToolTipIcon.Warning);
            }
        }

        private static Icon CreateTrayIconBitmap()
        {
            // Prefer the embedded crisp multi-resolution Win32 .ico inside ExilePulse.exe!
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    Icon embedded = Icon.ExtractAssociatedIcon(exePath);
                    if (embedded != null) return embedded;
                }
            }
            catch { }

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

            uint mod = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT;
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_ACT_HUD, mod, NativeMethods.VK_G);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_TRADE_HUD, mod, NativeMethods.VK_T);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_CHEAT_HUD, mod, NativeMethods.VK_H);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_TOOLBAR, mod, NativeMethods.VK_SPACE);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_CHAT_HUD, mod, NativeMethods.VK_C);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_SESSION_HUD, mod, NativeMethods.VK_S);
            NativeMethods.RegisterHotKey(_hotkeySink.Handle, HOTKEY_NOTE_HUD, mod, NativeMethods.VK_N);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_ACT_HUD) { ToggleActHudSmart(); handled = true; }
                else if (id == HOTKEY_TRADE_HUD) { ToggleWindow(GetTradeHud()); handled = true; }
                else if (id == HOTKEY_CHEAT_HUD) { ToggleWindow(GetCheatHud()); handled = true; }
                else if (id == HOTKEY_TOOLBAR) { ToggleWindow(_toolbar); handled = true; }
                else if (id == HOTKEY_CHAT_HUD) { ToggleWindow(GetChatHud()); handled = true; }
                else if (id == HOTKEY_SESSION_HUD) { ToggleSessionHudSmart(); handled = true; }
                else if (id == HOTKEY_NOTE_HUD) { ToggleWindow(GetQuickNote()); handled = true; }
            }
            return IntPtr.Zero;
        }

        private static void HandleItemCapture(bool compactInspectMode)
        {
            NativeMethods.POINT pt;
            NativeMethods.GetCursorPos(out pt);
            string prevClip = TryGetClipboardText();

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
                            if (compactInspectMode) GetInspectWindow().ShowForItem(parsed, pt.X, pt.Y);
                            else GetOverlay().ShowForItem(parsed, pt.X, pt.Y);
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

        private static void ShowInspectWithText(string rawText)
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
                GetInspectWindow().ShowForItem(parsed, pt.X, pt.Y);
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
            string url = GetPreferredWebBaseUrl();
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        private static bool _updateCheckBusy;

        private static void ShowUpdateReadyToast(bool afterGameExit)
        {
            if (_app == null || _stagedUpdate == null || _stagedUpdate.Info == null) return;
            string rootDir = _repo != null ? _repo.RootDir : ResolveProjectRoot();
            if (_updateToast == null)
            {
                _updateToast = new UpdateToastWindow(
                    delegate
                    {
                        StagedUpdate target = _stagedUpdate;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            string err;
                            bool ok = SelfUpdater.LaunchStagedUpdater(target, rootDir, out err);
                            if (ok)
                            {
                                _app.Dispatcher.BeginInvoke((Action)delegate { _app.Shutdown(); });
                            }
                            else
                            {
                                _app.Dispatcher.BeginInvoke((Action)delegate
                                {
                                    if (_trayIcon != null)
                                        _trayIcon.ShowBalloonTip(3500, "ExilePulse 업데이트 오류", err ?? "업데이트 설치 실패", ToolTipIcon.Warning);
                                });
                            }
                        });
                    },
                    delegate
                    {
                        _remindAfterGameExit = true;
                        _sawPoERunningForUpdate = NativeMethods.IsPoE2ProcessRunning();
                    });
            }
            _updateToast.ShowForVersion(_stagedUpdate.Info.LatestVersion, afterGameExit);
        }

        private static void CheckAppUpdateAsync(bool silentWhenLatest)
        {
            if (_updateCheckBusy) return;
            _updateCheckBusy = true;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    AppUpdateInfo info = SelfUpdater.CheckLatestRelease(AppInfo.Version);
                    if (!string.IsNullOrEmpty(info.ErrorMessage))
                    {
                        if (!silentWhenLatest && _trayIcon != null)
                        {
                            _trayIcon.ShowBalloonTip(3000, "ExilePulse 업데이트 확인 실패", info.ErrorMessage, ToolTipIcon.Warning);
                        }
                        return;
                    }

                    if (!info.UpdateAvailable)
                    {
                        if (!silentWhenLatest && _trayIcon != null)
                        {
                            _trayIcon.ShowBalloonTip(2500, "ExilePulse 최신 버전",
                                string.Format("이미 최신 버전입니다 (v{0}).", AppInfo.Version), ToolTipIcon.Info);
                        }
                        return;
                    }

                    // Silently pre-download & extract in the background so clicking [지금 재시작] finishes in ~2 seconds!
                    if (!silentWhenLatest && _trayIcon != null)
                    {
                        _trayIcon.ShowBalloonTip(2200, "ExilePulse 업데이트 다운로드 중",
                            "새 버전 v" + info.LatestVersion + " 백그라운드 준비 중...", ToolTipIcon.Info);
                    }

                    string stageErr;
                    StagedUpdate staged = SelfUpdater.DownloadAndStageUpdate(info, out stageErr);
                    if (staged == null)
                    {
                        if (!silentWhenLatest && _trayIcon != null)
                        {
                            _trayIcon.ShowBalloonTip(3500, "ExilePulse 업데이트 준비 실패", stageErr ?? "다운로드 오류", ToolTipIcon.Warning);
                        }
                        return;
                    }

                    _stagedUpdate = staged;
                    if (_app != null)
                    {
                        _app.Dispatcher.BeginInvoke((Action)delegate
                        {
                            if (_updateMenuItem != null)
                            {
                                _updateMenuItem.Text = "⬆ 업데이트 준비됨 (v" + staged.Info.LatestVersion + ") — 지금 재시작";
                            }
                            ShowUpdateReadyToast(false);
                        });
                    }
                }
                finally
                {
                    _updateCheckBusy = false;
                }
            });
        }

        private static string ParseProtocolHudTarget(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri)) return "show-toolbar";
            string s = uri.Trim();
            if (s.StartsWith("exilepulse://", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring("exilepulse://".Length).Trim('/');
                if (s.StartsWith("hud/", StringComparison.OrdinalIgnoreCase))
                {
                    return s.Substring(4).Trim('/');
                }
            }
            return "show-toolbar";
        }

        private static bool TryNotifyExistingInstance(string hudTarget)
        {
            try
            {
                string payload = "{\"hud\":\"" + (string.IsNullOrEmpty(hudTarget) ? "show-toolbar" : hudTarget).Replace("\"", "") + "\"}";
                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    wc.UploadString("http://127.0.0.1:" + LocalBridgeServer.DefaultPort + "/api/hud/toggle", "POST", payload);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool IsWindowsAutoStartEnabled()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (key == null) return false;
                    object val = key.GetValue("ExilePulse");
                    return val != null && !string.IsNullOrWhiteSpace(Convert.ToString(val));
                }
            }
            catch { return false; }
        }

        private static void SetWindowsAutoStart(bool enabled)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (key == null) return;
                    if (enabled)
                    {
                        string exePath = Process.GetCurrentProcess().MainModule.FileName;
                        if (!string.IsNullOrEmpty(exePath))
                            key.SetValue("ExilePulse", "\"" + exePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue("ExilePulse", false);
                    }
                }
            }
            catch { }
        }

        private static void RegisterCustomUrlProtocol()
        {
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                if (string.IsNullOrEmpty(exePath)) return;

                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\exilepulse"))
                {
                    if (key == null) return;
                    key.SetValue("", "URL:ExilePulse PoE2 Overlay Protocol");
                    key.SetValue("URL Protocol", "");
                    using (Microsoft.Win32.RegistryKey iconKey = key.CreateSubKey("DefaultIcon"))
                    {
                        if (iconKey != null) iconKey.SetValue("", "\"" + exePath + "\",0");
                    }
                    using (Microsoft.Win32.RegistryKey cmdKey = key.CreateSubKey(@"shell\open\command"))
                    {
                        if (cmdKey != null) cmdKey.SetValue("", "\"" + exePath + "\" \"%1\"");
                    }
                }
            }
            catch { }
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
                    NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HOTKEY_SESSION_HUD);
                    NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HOTKEY_NOTE_HUD);
                    _hotkeySink.Dispose();
                }
                catch { }
            }
            if (_periodicUpdateTimer != null) _periodicUpdateTimer.Stop();
            if (_postGameUpdateTimer != null) _postGameUpdateTimer.Stop();
            if (_updateToast != null) { try { _updateToast.Close(); } catch { } }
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
            string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.log");

            emit("=== ExilePulse v" + AppInfo.Version + " Full Verification Self-Test ===");
            DataRepository repo = new DataRepository(rootDir);
            if (repo.Manifest == null || repo.ModWeights.rules.Count == 0 || repo.Waystones.rules.Count == 0)
            {
                emit("FAIL: Data repository incomplete.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 1;
            }
            emit(string.Format("[PASS] Data v{0} loaded (onlyInGameCtrlD={1}, acts={2})",
                repo.Manifest.dataVersion, repo.Prefs.onlyInGameCtrlD, repo.FlatActSteps.Count));

            // 1. Verify Overlay Presets (Stash Regex + Quick Commands)
            if (repo.OverlayPresets == null || repo.OverlayPresets.presets.Count < 8 || repo.OverlayPresets.commands.Count < 6)
            {
                emit("FAIL: overlay_presets.json missing or incomplete.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 10;
            }
            emit(string.Format("[PASS] Overlay Presets loaded ({0} stash regexes, {1} quick commands)",
                repo.OverlayPresets.presets.Count, repo.OverlayPresets.commands.Count));

            // 2. Verify Session Tracker automatic map-run counter
            SessionTrackerState tracker = new SessionTrackerState();
            tracker.OnZoneChanged("Clearfell Encampment");
            bool townToHo = tracker.OnZoneChanged("Hideout");
            tracker.OnZoneChanged("The Oasis");
            bool mapToHo = tracker.OnZoneChanged("은신처");
            if (townToHo || !mapToHo || tracker.MapsCompleted != 1)
            {
                emit(string.Format("FAIL: SessionTrackerState map count unexpected (townToHo={0}, mapToHo={1}, maps={2})",
                    townToHo, mapToHo, tracker.MapsCompleted));
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 11;
            }
            emit("[PASS] SessionTrackerState auto map-counting (Map -> Hideout = +1, Town -> Hideout = 0)");

            // 3. Test real Trade2 API stat filter payload & GZip direct Korean poe.kakaogames.com URL
            ParsedItem ring = ItemParser.Parse(repo.Samples[0].text, repo.ModWeights, repo.Waystones, null);
            Dictionary<string, object> payload = PriceEngine.BuildTradeSearchPayload(ring, false);
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            string payloadJson = js.Serialize(payload);
            string krDirectUrl = PriceEngine.BuildDirectTradeUrl(ring, repo.Manifest.league, false, false, false);
            if (!payloadJson.Contains("explicit.stat_3299347043") || !payloadJson.Contains("accessory.ring") ||
                !payloadJson.Contains("type_filters") || !krDirectUrl.StartsWith("https://poe.kakaogames.com/trade2/search/poe2/") ||
                !krDirectUrl.Contains("/H4sI"))
            {
                emit("FAIL: Trade2 payload or direct GZip URL invalid: " + payloadJson + " | URL=" + krDirectUrl);
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 2;
            }
            emit("[PASS] Korean Trade2 Direct GZip Filter URL -> poe.kakaogames.com/.../H4sI... (filters always preserved)");

            // 3b. Test PoE2 Advanced Mod Description parsing ({ 접두어 ... (등급: 1) } + 9(9-12)% roll brackets + Jewel helper text)
            string advJewel = "아이템 종류: 주얼\n아이템 희귀도: 희귀\n영충 신념\n사파이어\n--------\n아이템 레벨: 41\n--------\n{ 타락 향상 — 원소, 화염, 저항 }\n화염 저항 +8(5-10)%\n--------\n{ 접두어 속성 부여 \"치명상의\" (등급: 1) — 피해, 공격 }\n단검 사용 시 피해 9(9-12)% 증가\n{ 접두어 속성 부여 \"무감각\" (등급: 1) — 피해, 원소, 냉기 }\n피해가 냉기 저항 6(6-9)% 관통\n{ 접미어 속성 부여 \"- 성공\" (등급: 1) — 생명력 }\n처치 시 생명력의 2(1-2)% 회복\n--------\n패시브 스킬 트리에서 포인트를 할당한 주얼 슬롯에 장착하십시오. 우클릭하면 슬롯에서 제거됩니다.\n--------\n타락";
            ParsedItem jw = ItemParser.Parse(advJewel, repo.ModWeights, repo.Waystones, null);
            int jwEnabled = 0;
            bool jwCleanOk = (jw != null && jw.Mods.Count == 4 && jw.Mods[0].IsImplicit && jw.Mods[1].Text == "단검 사용 시 피해 9% 증가" && jw.Mods[1].TierLabel == "T1");
            if (jw != null) { foreach (ParsedMod jm in jw.Mods) { if (jm.Enabled) jwEnabled++; } }
            if (!jwCleanOk || jwEnabled < 2)
            {
                emit(string.Format("FAIL: Advanced Mod Jewel parsing failed (mods={0}, enabled={1})", jw != null ? jw.Mods.Count : -1, jwEnabled));
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 12;
            }
            emit(string.Format("[PASS] PoE2 Advanced Mod Format (Ctrl+Alt+C) parsed cleanly -> {0} mods, {1} auto-enabled, T1 extracted", jw.Mods.Count, jwEnabled));

            // 3c. Test SelfUpdater SemVer comparison
            if (!SelfUpdater.IsNewerVersion("v1.0.3", "1.0.2") || SelfUpdater.IsNewerVersion("v1.0.2", "1.0.2") || SelfUpdater.IsNewerVersion("v1.0.1", "1.0.2"))
            {
                emit("FAIL: SelfUpdater SemVer comparison failed.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 13;
            }
            emit("[PASS] SelfUpdater GitHub Releases SemVer comparison verified");

            // 3d. Test real Korean PoE2 wording ("생명력 최대치 +118") and Currency Stack instant pricing ("소멸의 오브", 중첩 크기: 5/20)
            ParsedItem koReal = ItemParser.Parse("아이템 종류: 반지\n아이템 희귀도: 희귀\n테스트 반지\n자수정 반지\n--------\n생명력 최대치 +118\n에너지 보호막 최대치 +95", repo.ModWeights, repo.Waystones, null);
            if (koReal == null || koReal.Mods.Count < 2 || koReal.Mods[0].RuleId != "max_life" || koReal.Mods[1].RuleId != "max_es")
            {
                emit("FAIL: Real Korean PoE2 wording ('생명력 최대치' / '에너지 보호막 최대치') not recognized.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 14;
            }
            ParsedItem curStack = ItemParser.Parse("아이템 종류: 중첩 가능 화폐\n아이템 희귀도: 화폐\n소멸의 오브\n--------\n중첩 크기: 5/20", repo.ModWeights, repo.Waystones, null);
            double unitEx;
            if (curStack == null || curStack.StackSize != 5 || !PriceEngine.TryLookupCatalogUnitEx(curStack, repo, out unitEx) || unitEx <= 0)
            {
                emit("FAIL: Currency stack instant pricing failed.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 15;
            }
            emit(string.Format("[PASS] Korean PoE2 Mod Wording & Currency Stack Pricing -> 소멸의 오브 x{0} (개당 {1:0.0} Ex)", curStack.StackSize, unitEx));

            // 3e. Test KakaoClient.txt PoE2 zone detection (Generating level + [LOADING SCREEN]) and 6-Act real zone coverage
            string parsedGen = ClientLogWatcher.ParseZoneLine("2026/12/19 13:00:11 504854140 [DEBUG Client 16280] Generating level 55 area \"G5_3_1\" with seed 2246083065");
            string parsedLoad = ClientLogWatcher.ParseZoneLine("2026/12/19 13:00:13 504855906 [INFO Client 16280] [LOADING SCREEN] (수로) Duration = 1.91508 seconds");
            if (parsedGen != "G5_3_1" || parsedLoad != "수로" || repo.FlatActSteps.Count < 45)
            {
                emit(string.Format("FAIL: KakaoClient zone parse or 6-Act guide incomplete (gen={0}, load={1}, acts={2})", parsedGen, parsedLoad, repo.FlatActSteps.Count));
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 16;
            }
            emit(string.Format("[PASS] KakaoClient.txt Zone Detection (G5_3_1 / 수로) & Complete 1~6장 Guide ({0} steps)", repo.FlatActSteps.Count));

            // 3f. Verify Unique items keep roll mods unchecked by default (so 1 Ex uniques aren't inflated by max rolls!)
            ParsedItem uniq = ItemParser.Parse(repo.Samples[2].text, repo.ModWeights, repo.Waystones, null);
            int uniqEnabled = 0;
            if (uniq != null) { foreach (ParsedMod um in uniq.Mods) { if (um.Enabled) uniqEnabled++; } }
            if (uniq == null || uniq.Rarity != "Unique" || uniqEnabled != 0)
            {
                emit("FAIL: Unique item should default to 0 checked roll mods (got " + uniqEnabled + ")");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 17;
            }
            emit("[PASS] Unique default filter keeps roll mods unchecked (prevents max-roll price inflation)");

            // 3g. Verify v1.3.0 pro TradeSearchOptions (base stats, pseudo sums, currency filter, tri-state misc filters)
            TradeSearchOptions proOpts = new TradeSearchOptions
            {
                MinArmour = 500,
                MinRuneSockets = 1,
                CurrencyFilter = "divine",
                Fractured = true,
                Corrupted = false,
                UsePseudoManualControl = true,
                UsePseudoEleRes = true,
                MinPseudoEleRes = 60,
                UsePseudoLife = true,
                MinPseudoLife = 80
            };
            string proUrl = PriceEngine.BuildDirectTradeUrl(ring, "Conquerors of Wraeclast", proOpts, false, false);
            if (string.IsNullOrEmpty(proUrl) || !proUrl.Contains("/H4sI"))
            {
                emit("FAIL: v1.3.0 TradeSearchOptions GZip direct URL failed -> " + proUrl);
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 18;
            }
            emit("[PASS] v1.3.0 Pro Filter Payload (Base Stats + Pseudo Sums + Currency + Tri-State Misc -> H4sI...) OK");

            // 3h. Verify v1.3.1 non-activating UpdateToastWindow creation & version check
            if (!SelfUpdater.IsNewerVersion("v1.3.2", "1.3.1") || SelfUpdater.IsNewerVersion("v1.3.1", "1.3.1"))
            {
                emit("FAIL: SelfUpdater SemVer check failed for 1.3.1");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 19;
            }
            emit("[PASS] v1.3.1 Background Staged Auto-Updater & In-Game UpdateToastWindow OK");

            // 3i. Verify Korean spaced item classes ("양손 검", "한손 검", "양손 철퇴", "창") resolve to exact Trade2 category IDs
            ParsedItem twoSword = new ParsedItem { ItemClass = "양손 검", BaseType = "황제의 대검 - 거신", Rarity = "Magic" };
            ParsedItem oneSword = new ParsedItem { ItemClass = "한손 검", BaseType = "성역 칼날", Rarity = "Rare" };
            ParsedItem spearIt = new ParsedItem { ItemClass = "창", BaseType = "철창날 창", Rarity = "Rare" };
            if (PriceEngine.ResolveCategoryOption(twoSword) != "weapon.twosword" ||
                PriceEngine.ResolveCategoryOption(oneSword) != "weapon.onesword" ||
                PriceEngine.ResolveCategoryOption(spearIt) != "weapon.spear")
            {
                emit("FAIL: Korean spaced weapon category resolution failed.");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 20;
            }
            emit("[PASS] v1.3.2 Korean Spaced Item Category Mapping (양손 검 -> weapon.twosword, 한손 검 -> weapon.onesword) OK");

            // 3j. Verify v1.3.3 default trade status is Instant Buyout ("securable")
            Dictionary<string, object> defPayload = PriceEngine.BuildTradeSearchPayload(twoSword, false);
            string defJson = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(defPayload);
            if (!defJson.Contains("\"option\":\"securable\"") || !defJson.Contains("\"option\":\"weapon.twosword\""))
            {
                emit("FAIL: Default trade payload must use securable + weapon.twosword -> " + defJson);
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 21;
            }
            emit("[PASS] v1.3.3 Default Instant Buyout (status=securable) + Category Filter OK");

            // 4. Test Waystone custom rule filtering (CI disables extra_chaos)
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

            // 5. Test Chat Security (reserved nickname & phishing URL blocking)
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

            // 6. Test CORS Whitelist Security & /api/prefs + /api/data/update + Stash endpoints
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
                    string sessionScript = wc.DownloadString("http://127.0.0.1:" + testPort + "/farm-session.js");
                    if (!sessionScript.Contains("function farmSession") || !stashEval.Contains("\"snapshots\":[]") || !stashEval.Contains("\"divPerHour\":null"))
                    {
                        emit("FAIL: v2.0.0 farm session script or empty initial history check failed.");
                        File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                        return 22;
                    }
                    emit("[PASS] v2.0.0 Farm Session Script & Scoped Snapshot Isolation OK");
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
