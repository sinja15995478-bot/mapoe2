using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ExilePulse
{
    /// <summary>
    /// Tracks farming session time, auto-counted maps via Client.txt zone changes, and Div/h net worth.
    /// </summary>
    public class SessionTrackerState
    {
        public int MapsCompleted { get; private set; }
        public string LastZone { get; private set; }
        public bool WasInMapZone { get; private set; }
        public double ElapsedSeconds { get; set; }
        public bool IsPaused { get; set; }

        public SessionTrackerState()
        {
            LastZone = "";
        }

        public static bool IsHideoutOrTown(string zone)
        {
            if (string.IsNullOrWhiteSpace(zone)) return true;
            string z = zone.Trim();
            string[] safeZones = new string[]
            {
                "Hideout", "은신처",
                "Clearfell Encampment", "클리어펠 야영지",
                "Ardura Caravan", "아르두라 대상단",
                "Ziggurat Encampment", "지구라트 야영지",
                "Kingsmarch", "킹스마치",
                "The Rogue Harbour", "도둑 항구"
            };
            foreach (string s in safeZones)
            {
                if (z.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        public bool OnZoneChanged(string zone)
        {
            if (string.IsNullOrWhiteSpace(zone)) return false;
            string clean = zone.Trim();
            bool nowSafe = IsHideoutOrTown(clean);
            bool counted = false;

            if (nowSafe && WasInMapZone)
            {
                MapsCompleted++;
                WasInMapZone = false;
                counted = true;
            }
            else if (!nowSafe)
            {
                WasInMapZone = true;
            }

            LastZone = clean;
            return counted;
        }

        public void IncrementMapManual()
        {
            MapsCompleted++;
        }

        public void Reset()
        {
            MapsCompleted = 0;
            ElapsedSeconds = 0;
            WasInMapZone = false;
            IsPaused = false;
        }
    }

    public class SessionTrackerWindow : Window
    {
        private readonly DataRepository _repo;
        private readonly StashOAuthService _stash;
        private readonly SessionTrackerState _state = new SessionTrackerState();
        private readonly DispatcherTimer _timer;
        private bool _clickThroughLocked;

        private TextBlock _timerText;
        private TextBlock _mapsText;
        private TextBlock _avgMapText;
        private TextBlock _netWorthText;
        private TextBlock _divPerHourText;
        private TextBlock _zoneStatusText;
        private Button _pauseBtn;
        private Button _lockBtn;

        public SessionTrackerWindow(DataRepository repo, StashOAuthService stash)
        {
            _repo = repo;
            _stash = stash;

            Title = "ExilePulse Farming Session HUD";
            Width = 305;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            Left = 24;
            Top = 64;

            BuildUi();
            RefreshStashMetricsAsync(false);

            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += delegate
            {
                if (!_state.IsPaused && IsVisible)
                {
                    _state.ElapsedSeconds += 1.0;
                    UpdateTimerUi();
                }
            };
            _timer.Start();

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                NativeMethods.SetClickThrough(hwnd, _clickThroughLocked);
            };
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        private void BuildUi()
        {
            Border root = new Border
            {
                Background = BrushFromHex("#E2121620"),
                BorderBrush = BrushFromHex("#7758D68D"),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8)
            };
            root.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!_clickThroughLocked && e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            StackPanel main = new StackPanel();
            root.Child = main;

            // Header
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            head.Children.Add(new TextBlock
            {
                Text = "⏱ 파밍 세션 HUD (Ctrl+Shift+S)",
                Foreground = BrushFromHex("#7AE8A8"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });

            StackPanel headBtns = new StackPanel { Orientation = Orientation.Horizontal };
            _lockBtn = MakeMiniBtn("잠금", "#222A3D", "#D6DDEA");
            _lockBtn.ToolTip = "클릭 통과 잠금 (해제: Ctrl+Shift+S 또는 트레이 메뉴)";
            _lockBtn.Click += delegate { ToggleClickThrough(); };
            Button closeBtn = MakeMiniBtn("×", "#2B1E24", "#F16A73");
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            closeBtn.Click += delegate { Hide(); };
            headBtns.Children.Add(_lockBtn);
            headBtns.Children.Add(closeBtn);
            Grid.SetColumn(headBtns, 1);
            head.Children.Add(headBtns);
            main.Children.Add(head);

            // Metrics 2x2 Grid
            Grid stats = new Grid { Margin = new Thickness(0, 7, 0, 7) };
            stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stats.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            stats.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            stats.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _timerText = new TextBlock { Text = "00:00:00", Foreground = BrushFromHex("#FFFFFF"), FontSize = 15, FontWeight = FontWeights.ExtraBold };
            _mapsText = new TextBlock { Text = "0 맵", Foreground = BrushFromHex("#67D3F5"), FontSize = 15, FontWeight = FontWeights.ExtraBold };
            _avgMapText = new TextBlock { Text = "평균 --:--", Foreground = BrushFromHex("#8A95AC"), FontSize = 10 };
            _netWorthText = new TextBlock { Text = "-- Div", Foreground = BrushFromHex("#F3CF82"), FontSize = 14, FontWeight = FontWeights.Bold };
            _divPerHourText = new TextBlock { Text = "-- Div/h", Foreground = BrushFromHex("#7AE8A8"), FontSize = 14, FontWeight = FontWeights.Bold };

            Border c1 = MakeMetricCard("세션 시간", _timerText, null);
            Border c2 = MakeMetricCard("완료 맵", _mapsText, _avgMapText);
            Border c3 = MakeMetricCard("창고 총 자산", _netWorthText, null);
            Border c4 = MakeMetricCard("시간당 수익", _divPerHourText, null);

            Grid.SetRow(c1, 0); Grid.SetColumn(c1, 0);
            Grid.SetRow(c2, 0); Grid.SetColumn(c2, 2);
            Grid.SetRow(c3, 2); Grid.SetColumn(c3, 0);
            Grid.SetRow(c4, 2); Grid.SetColumn(c4, 2);
            stats.Children.Add(c1);
            stats.Children.Add(c2);
            stats.Children.Add(c3);
            stats.Children.Add(c4);
            main.Children.Add(stats);

            // Action Buttons
            WrapPanel actions = new WrapPanel();
            _pauseBtn = MakeMiniBtn("⏸ 일시정지", "#1E2638", "#D6DDEA");
            _pauseBtn.Margin = new Thickness(0, 0, 4, 4);
            _pauseBtn.Click += delegate
            {
                _state.IsPaused = !_state.IsPaused;
                _pauseBtn.Content = _state.IsPaused ? "▶ 재개" : "⏸ 일시정지";
            };
            Button addMapBtn = MakeMiniBtn("맵 +1", "#182D26", "#7AE8A8");
            addMapBtn.Margin = new Thickness(0, 0, 4, 4);
            addMapBtn.Click += delegate
            {
                _state.IncrementMapManual();
                UpdateTimerUi();
            };
            Button snapBtn = MakeMiniBtn("📸 스냅샷", "#292316", "#F3CF82");
            snapBtn.Margin = new Thickness(0, 0, 4, 4);
            snapBtn.Click += delegate { RefreshStashMetricsAsync(true); };

            Button resetBtn = MakeMiniBtn("리셋", "#2D1C22", "#FF8E96");
            resetBtn.Margin = new Thickness(0, 0, 0, 4);
            resetBtn.Click += delegate
            {
                _state.Reset();
                _pauseBtn.Content = "⏸ 일시정지";
                UpdateTimerUi();
            };

            actions.Children.Add(_pauseBtn);
            actions.Children.Add(addMapBtn);
            actions.Children.Add(snapBtn);
            actions.Children.Add(resetBtn);
            main.Children.Add(actions);

            _zoneStatusText = new TextBlock
            {
                Text = "Client.txt 은신처 복귀 시 맵 자동 카운트",
                Foreground = BrushFromHex("#8A95AC"),
                FontSize = 10,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            main.Children.Add(_zoneStatusText);

            Content = root;
        }

        private static Border MakeMetricCard(string label, TextBlock valueBlock, TextBlock subBlock)
        {
            Border b = new Border
            {
                Background = BrushFromHex("#182030"),
                BorderBrush = BrushFromHex("#2C3954"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 5, 7, 5)
            };
            StackPanel sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, Foreground = BrushFromHex("#8A95AC"), FontSize = 10 });
            sp.Children.Add(valueBlock);
            if (subBlock != null) sp.Children.Add(subBlock);
            b.Child = sp;
            return b;
        }

        private static Button MakeMiniBtn(string text, string bgHex, string fgHex)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(6, 2, 6, 2),
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderBrush = BrushFromHex("#3A4866"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
        }

        public void OnZoneChanged(string zone)
        {
            bool counted = _state.OnZoneChanged(zone);
            UpdateTimerUi();
            _zoneStatusText.Text = counted
                ? ("✓ 맵 완료 카운트! (" + zone + ")")
                : ("현재 지역: " + zone);
        }

        public bool IsClickThroughLocked { get { return _clickThroughLocked; } }

        public void ToggleClickThrough()
        {
            _clickThroughLocked = !_clickThroughLocked;
            ApplyClickThroughState();
        }

        public void UnlockClickThrough()
        {
            if (!_clickThroughLocked) return;
            _clickThroughLocked = false;
            ApplyClickThroughState();
        }

        private void ApplyClickThroughState()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) NativeMethods.SetClickThrough(hwnd, _clickThroughLocked);
            Opacity = _clickThroughLocked ? 0.65 : 0.96;
            _lockBtn.Content = _clickThroughLocked ? "잠김" : "잠금";
            _lockBtn.Foreground = _clickThroughLocked ? BrushFromHex("#F3CF82") : BrushFromHex("#D6DDEA");
        }

        private void UpdateTimerUi()
        {
            TimeSpan ts = TimeSpan.FromSeconds(_state.ElapsedSeconds);
            _timerText.Text = string.Format("{0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            _mapsText.Text = _state.MapsCompleted + " 맵";
            if (_state.MapsCompleted > 0)
            {
                double avgSec = _state.ElapsedSeconds / _state.MapsCompleted;
                TimeSpan avg = TimeSpan.FromSeconds(avgSec);
                _avgMapText.Text = string.Format("평균 {0:00}:{1:00}/맵", (int)avg.TotalMinutes, avg.Seconds);
            }
            else
            {
                _avgMapText.Text = "평균 --:--";
            }
        }

        private void RefreshStashMetricsAsync(bool takeSnapshot)
        {
            if (_stash == null) return;
            string league = (_repo != null && _repo.Manifest != null) ? _repo.Manifest.league : "Standard";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Dictionary<string, object> eval = takeSnapshot
                        ? _stash.TakeSnapshot(league, null, 0, "HUD 스냅샷")
                        : _stash.EvaluateStash(league, null, 0, null);
                    if (eval == null) return;
                    double div = eval.ContainsKey("totalDiv") ? Convert.ToDouble(eval["totalDiv"]) : 0;
                    double dph = eval.ContainsKey("divPerHour") ? Convert.ToDouble(eval["divPerHour"]) : 0;
                    Dispatcher.BeginInvoke((Action)delegate
                    {
                        _netWorthText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.00} Div", div);
                        _divPerHourText.Text = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;0.00} Div/h", dph);
                        if (takeSnapshot) _zoneStatusText.Text = "✓ 창고 스냅샷 갱신됨 (" + DateTime.Now.ToString("HH:mm:ss") + ")";
                    });
                }
                catch { }
            });
        }
    }
}
