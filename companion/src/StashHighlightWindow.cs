using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    /// <summary>
    /// Visual Stash Grid Highlighter for incoming Trade Whispers (12x12 Normal / 24x24 Quad).
    /// Highlights the exact (left, top) cell over the PoE2 stash area!
    /// </summary>
    public class StashHighlightWindow : Window
    {
        private bool _isQuad;
        private int _targetLeft = 1;
        private int _targetTop = 1;
        private string _labelInfo = "";

        private Canvas _gridCanvas;
        private TextBlock _infoText;
        private Button _quadBtn;

        public StashHighlightWindow()
        {
            Title = "ExilePulse Stash Highlighter";
            Width = 560;
            Height = 600;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            // Default PoE2 left-side stash position on 1080p/1440p monitors (draggable & resizable to calibrate!)
            Left = 16;
            Top = 126;

            BuildUi();

            SizeChanged += delegate { DrawGrid(); };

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
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Border topBar = new Border
            {
                Background = BrushFromHex("#DD141926"),
                BorderBrush = BrushFromHex("#AAFF8E96"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7, 7, 0, 0),
                Padding = new Thickness(8, 5, 8, 5)
            };
            topBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            Grid topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _infoText = new TextBlock
            {
                Text = "보관함 위치 하이라이트 (드래그/우하단 크기로 창고 격자에 맞추세요)",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_infoText, 0);
            topGrid.Children.Add(_infoText);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal };
            _quadBtn = new Button
            {
                Content = "일반 12×12",
                Padding = new Thickness(7, 2, 7, 2),
                Background = BrushFromHex("#222B3E"),
                Foreground = BrushFromHex("#67D3F5"),
                BorderBrush = BrushFromHex("#3A4D70"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                Cursor = Cursors.Hand
            };
            _quadBtn.Click += delegate
            {
                _isQuad = !_isQuad;
                _quadBtn.Content = _isQuad ? "쿼드 24×24" : "일반 12×12";
                DrawGrid();
            };

            Button closeBtn = new Button
            {
                Content = "닫기 ×",
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(5, 0, 0, 0),
                Background = BrushFromHex("#331B20"),
                Foreground = BrushFromHex("#FF8E96"),
                BorderBrush = BrushFromHex("#6E2E39"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate { Hide(); };

            btns.Children.Add(_quadBtn);
            btns.Children.Add(closeBtn);
            Grid.SetColumn(btns, 1);
            topGrid.Children.Add(btns);
            topBar.Child = topGrid;

            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            Border gridFrame = new Border
            {
                Background = BrushFromHex("#18000000"),
                BorderBrush = BrushFromHex("#88DFB86B"),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(0, 0, 7, 7)
            };
            _gridCanvas = new Canvas { ClipToBounds = true };
            gridFrame.Child = _gridCanvas;
            Grid.SetRow(gridFrame, 1);
            root.Children.Add(gridFrame);

            Content = root;
        }

        public void ShowTarget(string tabName, string itemName, int posLeft, int posTop)
        {
            _targetLeft = Math.Max(1, posLeft);
            _targetTop = Math.Max(1, posTop);
            if (_targetLeft > 12 || _targetTop > 12)
            {
                _isQuad = true;
                _quadBtn.Content = "쿼드 24×24";
            }
            _labelInfo = string.Format("📦 \"{0}\" ({1}, {2}) — {3}", tabName, _targetLeft, _targetTop, itemName);
            _infoText.Text = _labelInfo;

            if (!IsVisible) Show();
            UpdateLayout();
            DrawGrid();
        }

        private void DrawGrid()
        {
            if (_gridCanvas == null) return;
            _gridCanvas.Children.Clear();
            double w = _gridCanvas.ActualWidth;
            double h = _gridCanvas.ActualHeight;
            if (w <= 10 || h <= 10) return;

            int dim = _isQuad ? 24 : 12;
            double cellW = w / dim;
            double cellH = h / dim;

            int col = Math.Min(dim, Math.Max(1, _targetLeft)) - 1;
            int row = Math.Min(dim, Math.Max(1, _targetTop)) - 1;

            // Crosshair guides
            Border rowGuide = new Border
            {
                Width = w,
                Height = cellH,
                Background = BrushFromHex("#22F3CF82")
            };
            Canvas.SetLeft(rowGuide, 0);
            Canvas.SetTop(rowGuide, row * cellH);
            _gridCanvas.Children.Add(rowGuide);

            Border colGuide = new Border
            {
                Width = cellW,
                Height = h,
                Background = BrushFromHex("#22F3CF82")
            };
            Canvas.SetLeft(colGuide, col * cellW);
            Canvas.SetTop(colGuide, 0);
            _gridCanvas.Children.Add(colGuide);

            // Bright target box
            Border target = new Border
            {
                Width = cellW,
                Height = cellH,
                Background = BrushFromHex("#66FF4D5E"),
                BorderBrush = BrushFromHex("#FFFFD479"),
                BorderThickness = new Thickness(2.5),
                CornerRadius = new CornerRadius(3)
            };
            Canvas.SetLeft(target, col * cellW);
            Canvas.SetTop(target, row * cellH);
            _gridCanvas.Children.Add(target);
        }
    }
}
