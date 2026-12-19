using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class StashSearchWindow : Window
    {
        private readonly DataRepository _repo;
        private DateTime _shownAtUtc = DateTime.MinValue;
        private string _activeCategory = "전체";
        private WrapPanel _catPanel;
        private StackPanel _listPanel;
        private TextBox _customRegexBox;
        private TextBlock _statusText;

        public StashSearchWindow(DataRepository repo)
        {
            _repo = repo;

            Title = "ExilePulse Stash Search Regex";
            Width = 370;
            MaxHeight = 520;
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
                if (IsVisible && (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds > 450)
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
                BorderBrush = BrushFromHex("#8867D3F5"),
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
                Text = "🔍 창고 정규식(Regex) 빠른 검색 (Alt+Shift+F)",
                Foreground = BrushFromHex("#67D3F5"),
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

            _catPanel = new WrapPanel { Margin = new Thickness(0, 7, 0, 6) };
            main.Children.Add(_catPanel);

            ScrollViewer sc = new ScrollViewer { MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _listPanel = new StackPanel();
            sc.Content = _listPanel;
            main.Children.Add(sc);

            // Custom regex input row
            Grid customRow = new Grid { Margin = new Thickness(0, 7, 0, 5) };
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _customRegexBox = new TextBox
            {
                Text = "",
                Background = BrushFromHex("#0D1119"),
                Foreground = BrushFromHex("#EEF1F7"),
                BorderBrush = BrushFromHex("#303F5E"),
                Padding = new Thickness(6, 4, 6, 4),
                FontSize = 11.5
            };
            _customRegexBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(_customRegexBox.Text))
                {
                    string rx = _customRegexBox.Text.Trim();
                    Hide();
                    ApplyRegexToStash(rx);
                }
            };
            Grid.SetColumn(_customRegexBox, 0);
            customRow.Children.Add(_customRegexBox);

            Button applyBtn = new Button
            {
                Content = "창고에 입력",
                Padding = new Thickness(9, 4, 9, 4),
                Background = BrushFromHex("#DFB86B"),
                Foreground = BrushFromHex("#101218"),
                BorderThickness = new Thickness(0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand
            };
            applyBtn.Click += delegate
            {
                if (!string.IsNullOrWhiteSpace(_customRegexBox.Text))
                {
                    string rx = _customRegexBox.Text.Trim();
                    Hide();
                    ApplyRegexToStash(rx);
                }
            };
            Grid.SetColumn(applyBtn, 2);
            customRow.Children.Add(applyBtn);
            main.Children.Add(customRow);

            _statusText = new TextBlock
            {
                Text = "프리셋 클릭 시 PoE2 창고 검색창(Ctrl+F)에 정규식이 자동 입력됩니다",
                Foreground = BrushFromHex("#8A95AC"),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap
            };
            main.Children.Add(_statusText);

            Content = root;
            RenderPresets();
        }

        public void RenderPresets()
        {
            _catPanel.Children.Clear();
            string[] cats = new string[] { "전체", "지도", "장비", "정리" };
            foreach (string c in cats)
            {
                string cat = c;
                bool active = (_activeCategory == cat);
                Button b = new Button
                {
                    Content = cat,
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 0, 5, 3),
                    Background = active ? BrushFromHex("#3367D3F5") : BrushFromHex("#1A2130"),
                    Foreground = active ? BrushFromHex("#67D3F5") : BrushFromHex("#96A0B5"),
                    BorderBrush = active ? BrushFromHex("#67D3F5") : BrushFromHex("#2E3A54"),
                    BorderThickness = new Thickness(1),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Cursor = Cursors.Hand
                };
                b.Click += delegate { _activeCategory = cat; RenderPresets(); };
                _catPanel.Children.Add(b);
            }

            _listPanel.Children.Clear();
            if (_repo.OverlayPresets == null || _repo.OverlayPresets.presets == null) return;

            foreach (StashSearchPreset p in _repo.OverlayPresets.presets)
            {
                if (_activeCategory != "전체" && p.category != _activeCategory) continue;
                StashSearchPreset captured = p;

                Button btn = new Button
                {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(9, 6, 9, 6),
                    Margin = new Thickness(0, 0, 0, 5),
                    Background = BrushFromHex("#182030"),
                    BorderBrush = BrushFromHex("#2E3C59"),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };

                StackPanel st = new StackPanel();
                st.Children.Add(new TextBlock
                {
                    Text = "[" + captured.category + "] " + captured.label,
                    Foreground = BrushFromHex("#EEF1F7"),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold
                });
                st.Children.Add(new TextBlock
                {
                    Text = captured.regex,
                    Foreground = BrushFromHex("#F3CF82"),
                    FontSize = 10.5,
                    FontFamily = new FontFamily("Consolas"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                btn.Content = st;

                btn.Click += delegate
                {
                    Hide();
                    ApplyRegexToStash(captured.regex);
                };
                _listPanel.Children.Add(btn);
            }
        }

        public void ShowAtCursor(int screenX, int screenY)
        {
            _shownAtUtc = DateTime.UtcNow;
            RenderPresets();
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
            double x = screenX * dpiX + 12;
            double y = screenY * dpiY - 40;
            if (x + ActualWidth > scr.Right * dpiX) x = scr.Right * dpiX - ActualWidth - 8;
            if (x < scr.Left * dpiX) x = scr.Left * dpiX + 8;
            if (y + ActualHeight > scr.Bottom * dpiY) y = scr.Bottom * dpiY - ActualHeight - 8;
            if (y < scr.Top * dpiY) y = scr.Top * dpiY + 8;
            Left = x;
            Top = y;
            Activate();
        }

        private static void ApplyRegexToStash(string regex)
        {
            try { Clipboard.SetText(regex); } catch { }
            ThreadPool.QueueUserWorkItem(delegate
            {
                NativeMethods.SendStashSearchRegexToPoE();
            });
        }
    }
}
