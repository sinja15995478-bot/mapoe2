using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class CheatSheetWindow : Window
    {
        private readonly DataRepository _repo;
        private int _selectedIdx;
        private WrapPanel _tabsPanel;
        private StackPanel _itemsPanel;

        public CheatSheetWindow(DataRepository repo)
        {
            _repo = repo;

            Title = "ExilePulse PoE2 Cheat Sheet";
            Width = 440;
            MaxHeight = 520;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            Left = Math.Max(40, (SystemParameters.WorkArea.Width - 440) / 2.0);
            Top = 74;

            BuildUi();
            RenderContent();

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) Hide();
            };

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_TOOLWINDOW);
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
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10)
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

            TextBlock title = new TextBlock
            {
                Text = "📖 PoE2 퀵 치트시트 (Ctrl+Shift+H)",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 0);
            head.Children.Add(title);

            Button closeBtn = new Button
            {
                Content = "×",
                Padding = new Thickness(7, 1, 7, 1),
                Background = BrushFromHex("#2B1E24"),
                Foreground = BrushFromHex("#F16A73"),
                BorderBrush = BrushFromHex("#4B2830"),
                BorderThickness = new Thickness(1),
                FontSize = 11,
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate { Hide(); };
            Grid.SetColumn(closeBtn, 1);
            head.Children.Add(closeBtn);
            main.Children.Add(head);

            _tabsPanel = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
            main.Children.Add(_tabsPanel);

            ScrollViewer sc = new ScrollViewer
            {
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            _itemsPanel = new StackPanel();
            sc.Content = _itemsPanel;
            main.Children.Add(sc);

            Content = root;
        }

        public void RenderContent()
        {
            _tabsPanel.Children.Clear();
            _itemsPanel.Children.Clear();

            if (_repo.CheatSheet == null || _repo.CheatSheet.sections == null || _repo.CheatSheet.sections.Count == 0)
                return;

            for (int i = 0; i < _repo.CheatSheet.sections.Count; i++)
            {
                int idx = i;
                CheatSection sec = _repo.CheatSheet.sections[i];
                bool active = (idx == _selectedIdx);
                Button tabBtn = new Button
                {
                    Content = sec.title.Split('(')[0].Trim(),
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(0, 0, 5, 4),
                    Background = active ? BrushFromHex("#33DFB86B") : BrushFromHex("#1A2130"),
                    Foreground = active ? BrushFromHex("#F3CF82") : BrushFromHex("#A5B1C7"),
                    BorderBrush = active ? BrushFromHex("#DFB86B") : BrushFromHex("#2E3A54"),
                    BorderThickness = new Thickness(1),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Cursor = Cursors.Hand
                };
                tabBtn.Click += delegate
                {
                    _selectedIdx = idx;
                    RenderContent();
                };
                _tabsPanel.Children.Add(tabBtn);
            }

            CheatSection cur = _repo.CheatSheet.sections[_selectedIdx % _repo.CheatSheet.sections.Count];
            foreach (CheatItem item in cur.items)
            {
                string fg = "#67D3F5";
                string bg = "#162030";
                string br = "#2C3F5E";
                if (item.level == "good") { fg = "#7AE8A8"; bg = "#142720"; br = "#2E604A"; }
                else if (item.level == "danger") { fg = "#FF8E96"; bg = "#2E151B"; br = "#6E2E39"; }

                Border card = new Border
                {
                    Background = BrushFromHex(bg),
                    BorderBrush = BrushFromHex(br),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(9, 7, 9, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                StackPanel st = new StackPanel();
                st.Children.Add(new TextBlock
                {
                    Text = item.tag,
                    Foreground = BrushFromHex(fg),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold
                });
                st.Children.Add(new TextBlock
                {
                    Text = item.text,
                    Foreground = BrushFromHex("#E8EDF7"),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                card.Child = st;
                _itemsPanel.Children.Add(card);
            }
        }
    }
}
