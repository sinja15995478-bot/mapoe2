using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class ToolbarWindow : Window
    {
        private readonly Action _onPrice;
        private readonly Action _onInspect;
        private readonly Action _onStashSearch;
        private readonly Action _onCommand;
        private readonly Action _onAct;
        private readonly Action _onTrade;
        private readonly Action _onSession;
        private readonly Action _onNote;
        private readonly Action _onChat;
        private readonly Action _onCheat;
        private readonly Action _onWeb;

        private Button _tradeBtn;
        private StackPanel _buttonsHost;
        private Button _collapseBtn;
        private bool _collapsed;

        public ToolbarWindow(
            Action onPrice,
            Action onInspect,
            Action onStashSearch,
            Action onCommand,
            Action onAct,
            Action onTrade,
            Action onSession,
            Action onNote,
            Action onChat,
            Action onCheat,
            Action onWeb)
        {
            _onPrice = onPrice;
            _onInspect = onInspect;
            _onStashSearch = onStashSearch;
            _onCommand = onCommand;
            _onAct = onAct;
            _onTrade = onTrade;
            _onSession = onSession;
            _onNote = onNote;
            _onChat = onChat;
            _onCheat = onCheat;
            _onWeb = onWeb;

            Title = "ExilePulse In-Game Dock";
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Opacity = 0.93;

            Top = 8;
            Left = Math.Max(20, (SystemParameters.WorkArea.Width - 760) / 2.0);

            BuildUi();

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                NativeMethods.SetClickThrough(hwnd, false);
                NativeMethods.EnsureTopmostNoActivate(hwnd);
            };

            // Keep dock cleanly above PoE2 borderless fullscreen without ever stealing game focus
            System.Windows.Threading.DispatcherTimer zKeeper = new System.Windows.Threading.DispatcherTimer();
            zKeeper.Interval = TimeSpan.FromMilliseconds(2200);
            zKeeper.Tick += delegate
            {
                if (!IsVisible) return;
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero) NativeMethods.EnsureTopmostNoActivate(hwnd);
            };
            zKeeper.Start();
            Closed += delegate { zKeeper.Stop(); };
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        private void BuildUi()
        {
            Border root = new Border
            {
                Background = BrushFromHex("#EB121620"),
                BorderBrush = BrushFromHex("#88DFB86B"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(7, 4, 7, 4)
            };

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Drag handle badge
            Border handle = new Border
            {
                Background = BrushFromHex("#DFB86B"),
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 5, 0),
                Cursor = Cursors.SizeAll,
                ToolTip = "드래그하여 툴바 위치 이동 (Ctrl+Shift+Space 숨김/표시)"
            };
            handle.Child = new TextBlock
            {
                Text = "EP",
                Foreground = BrushFromHex("#101218"),
                FontSize = 11,
                FontWeight = FontWeights.ExtraBold
            };
            handle.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            row.Children.Add(handle);

            _buttonsHost = new StackPanel { Orientation = Orientation.Horizontal };
            _buttonsHost.Children.Add(MakeDockBtn("시세", "#1E2536", "#F3CF82", "시세 · 지도 체크 오버레이 (Ctrl+D / Alt+E)", _onPrice));
            _buttonsHost.Children.Add(MakeDockBtn("인스펙트", "#18293A", "#67D3F5", "빠른 티어 · 빈 슬롯 인스펙트 (Alt+Q)", _onInspect));
            _buttonsHost.Children.Add(MakeDockBtn("창고검색", "#192638", "#8AD8FF", "창고 정규식 빠른 입력 (Alt+Shift+F)", _onStashSearch));
            _buttonsHost.Children.Add(MakeDockBtn("명령어", "#272318", "#F3CF82", "은신처(F5) · 남은몬스터(F6) 명령어 팔레트 (Alt+Shift+Q)", _onCommand));
            _buttonsHost.Children.Add(MakeDockBtn("액트", "#182824", "#7AE8A8", "액트 1~6 가이드 HUD (Ctrl+Shift+G)", _onAct));

            _tradeBtn = MakeDockBtn("거래", "#172538", "#67D3F5", "거래 귓속말 도우미 + 창고 위치 표시 (Ctrl+Shift+T)", _onTrade);
            _buttonsHost.Children.Add(_tradeBtn);

            _buttonsHost.Children.Add(MakeDockBtn("파밍", "#172B23", "#7AE8A8", "파밍 세션 · 맵 타이머 HUD (Ctrl+Shift+S)", _onSession));
            _buttonsHost.Children.Add(MakeDockBtn("메모", "#262318", "#E9D07A", "인게임 스티커 메모 (Shift+Space / Ctrl+Shift+N)", _onNote));
            _buttonsHost.Children.Add(MakeDockBtn("수다", "#2B2216", "#F3CF82", "글로벌 유배자 수다방 (Ctrl+Shift+C)", _onChat));
            _buttonsHost.Children.Add(MakeDockBtn("치트", "#242136", "#D2B8FF", "전직·룬·영구보너스 치트시트 (Ctrl+Shift+H)", _onCheat));
            _buttonsHost.Children.Add(MakeDockBtn("웹 ↗", "#2C2416", "#DFB86B", "상세 웹 대시보드 열기 (F9)", _onWeb));
            row.Children.Add(_buttonsHost);

            _collapseBtn = new Button
            {
                Content = "◀",
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(3, 0, 0, 0),
                Background = BrushFromHex("#1A2030"),
                Foreground = BrushFromHex("#96A0B5"),
                BorderBrush = BrushFromHex("#313D57"),
                BorderThickness = new Thickness(1),
                FontSize = 10,
                Cursor = Cursors.Hand,
                ToolTip = "툴바 접기/펼치기"
            };
            _collapseBtn.Click += delegate
            {
                _collapsed = !_collapsed;
                _buttonsHost.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
                _collapseBtn.Content = _collapsed ? "▶" : "◀";
            };
            row.Children.Add(_collapseBtn);

            root.Child = row;
            Content = root;
        }

        private Button MakeDockBtn(string text, string bgHex, string fgHex, string tip, Action onClick)
        {
            Button b = new Button
            {
                Content = text,
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 3, 0),
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderBrush = BrushFromHex("#33405C"),
                BorderThickness = new Thickness(1),
                FontSize = 10.8,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                ToolTip = tip
            };
            b.Click += delegate
            {
                if (onClick != null) onClick();
            };
            return b;
        }

        public void UpdateWhisperBadge(int count)
        {
            _tradeBtn.Content = count > 0 ? string.Format("거래({0})", count) : "거래";
            _tradeBtn.BorderBrush = count > 0 ? BrushFromHex("#F3CF82") : BrushFromHex("#33405C");
        }
    }
}
