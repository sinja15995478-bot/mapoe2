using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class CommandPaletteWindow : Window
    {
        private readonly DataRepository _repo;
        private DateTime _shownAtUtc = DateTime.MinValue;
        private StackPanel _listPanel;
        private TextBlock _statusText;

        public CommandPaletteWindow(DataRepository repo)
        {
            _repo = repo;

            Title = "ExilePulse Command Palette";
            Width = 310;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            BuildUi();

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };

            Deactivated += delegate
            {
                if (IsVisible && (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds > 400)
                    Hide();
            };

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                NativeMethods.SetClickThrough(hwnd, false);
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
                Background = BrushFromHex("#F2121620"),
                BorderBrush = BrushFromHex("#88DFB86B"),
                BorderThickness = new Thickness(1.3),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 9, 11, 9)
            };

            StackPanel main = new StackPanel();
            root.Child = main;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            head.Children.Add(new TextBlock
            {
                Text = "⚡ 인게임 빠른 명령어 (Alt+Shift+Q)",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });

            Button closeBtn = new Button
            {
                Content = "×",
                Padding = new Thickness(6, 1, 6, 1),
                Background = BrushFromHex("#2B1E24"),
                Foreground = BrushFromHex("#F16A73"),
                BorderThickness = new Thickness(1),
                BorderBrush = BrushFromHex("#4B2830"),
                FontSize = 11,
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate { Hide(); };
            Grid.SetColumn(closeBtn, 1);
            head.Children.Add(closeBtn);
            main.Children.Add(head);

            _listPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 6) };
            main.Children.Add(_listPanel);

            _statusText = new TextBlock
            {
                Text = "F5 은신처 · F6 남은 몬스터 · 클릭 시 PoE2 즉시 실행",
                Foreground = BrushFromHex("#8A95AC"),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap
            };
            main.Children.Add(_statusText);

            Content = root;
            RenderCommands();
        }

        public void RenderCommands()
        {
            _listPanel.Children.Clear();
            if (_repo.OverlayPresets == null || _repo.OverlayPresets.commands == null) return;

            foreach (QuickCommandPreset cmd in _repo.OverlayPresets.commands)
            {
                QuickCommandPreset captured = cmd;
                Button btn = new Button
                {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(9, 6, 9, 6),
                    Margin = new Thickness(0, 0, 0, 5),
                    Background = BrushFromHex("#1A2233"),
                    BorderBrush = BrushFromHex("#303F5E"),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock lbl = new TextBlock
                {
                    Text = captured.label,
                    Foreground = BrushFromHex(string.IsNullOrEmpty(captured.color) ? "#EEF1F7" : captured.color),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold
                };
                string rightStr = string.IsNullOrEmpty(captured.hotkey)
                    ? captured.command
                    : (captured.command + "  [" + captured.hotkey + "]");
                TextBlock rTxt = new TextBlock
                {
                    Text = rightStr,
                    Foreground = BrushFromHex("#8A95AC"),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(lbl, 0);
                Grid.SetColumn(rTxt, 1);
                g.Children.Add(lbl);
                g.Children.Add(rTxt);
                btn.Content = g;

                btn.Click += delegate
                {
                    ExecuteGameCommand(captured.command);
                    Hide();
                };
                _listPanel.Children.Add(btn);
            }
        }

        public void ShowAtCursor(int screenX, int screenY)
        {
            _shownAtUtc = DateTime.UtcNow;
            RenderCommands();
            if (!IsVisible) Show();
            UpdateLayout();

            double dpiX = 1.0, dpiY = 1.0;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                dpiX = src.CompositionTarget.TransformFromDevice.M11;
                dpiY = src.CompositionTarget.TransformFromDevice.M22;
            }
            System.Drawing.Rectangle scr = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(screenX, screenY)).WorkingArea;
            double x = screenX * dpiX - (ActualWidth / 2.0);
            double y = screenY * dpiY - 30;
            if (x + ActualWidth > scr.Right * dpiX) x = scr.Right * dpiX - ActualWidth - 8;
            if (x < scr.Left * dpiX) x = scr.Left * dpiX + 8;
            if (y + ActualHeight > scr.Bottom * dpiY) y = scr.Bottom * dpiY - ActualHeight - 8;
            if (y < scr.Top * dpiY) y = scr.Top * dpiY + 8;
            Left = x;
            Top = y;
            Activate();
        }

        public static void ExecuteGameCommand(string commandText)
        {
            if (string.IsNullOrWhiteSpace(commandText)) return;
            try { Clipboard.SetText(commandText); } catch { }
            ThreadPool.QueueUserWorkItem(delegate
            {
                NativeMethods.SendClipboardAsPoEChat();
            });
        }
    }
}
