using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class ActHudWindow : Window
    {
        private readonly DataRepository _repo;
        private int _currentIndex;
        private bool _compactOpacity;
        private bool _clickThroughLocked;

        private TextBlock _actHeaderText;
        private TextBlock _zoneText;
        private TextBlock _bonusText;
        private Border _bonusBadge;
        private TextBlock _objectiveText;
        private TextBlock _tipText;
        private TextBlock _liveMatchText;
        private Button _lockBtn;

        public ActHudWindow(DataRepository repo)
        {
            _repo = repo;

            Title = "ExilePulse Act Guide HUD";
            Width = 350;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            Left = Math.Max(20, SystemParameters.WorkArea.Right - 375);
            Top = 24;

            BuildUi();
            RenderStep(false);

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
                Background = BrushFromHex("#DD121620"),
                BorderBrush = BrushFromHex("#66DFB86B"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(11, 9, 11, 9)
            };

            root.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!_clickThroughLocked && e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            StackPanel stack = new StackPanel();
            root.Child = stack;

            // Top Row
            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _actHeaderText = new TextBlock
            {
                Text = "액트 1 가이드",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_actHeaderText, 0);
            top.Children.Add(_actHeaderText);

            StackPanel navBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button prevBtn = MakeBtn("◀");
            prevBtn.Click += delegate { MoveStep(-1); };
            Button nextBtn = MakeBtn("▶");
            nextBtn.Margin = new Thickness(4, 0, 0, 0);
            nextBtn.Click += delegate { MoveStep(1); };
            Button alphaBtn = MakeBtn("투명");
            alphaBtn.Margin = new Thickness(4, 0, 0, 0);
            alphaBtn.Click += delegate
            {
                _compactOpacity = !_compactOpacity;
                Opacity = _compactOpacity ? 0.58 : 0.96;
            };
            _lockBtn = MakeBtn("잠금");
            _lockBtn.Margin = new Thickness(4, 0, 0, 0);
            _lockBtn.ToolTip = "클릭 통과 잠금 (마우스가 게임을 클릭하게 통과 · 해제: Ctrl+Shift+G 또는 트레이)";
            _lockBtn.Click += delegate { ToggleClickThrough(); };
            Button hideBtn = MakeBtn("×");
            hideBtn.Margin = new Thickness(4, 0, 0, 0);
            hideBtn.Click += delegate { Hide(); };

            navBtns.Children.Add(prevBtn);
            navBtns.Children.Add(nextBtn);
            navBtns.Children.Add(alphaBtn);
            navBtns.Children.Add(_lockBtn);
            navBtns.Children.Add(hideBtn);
            Grid.SetColumn(navBtns, 1);
            top.Children.Add(navBtns);
            stack.Children.Add(top);

            // Zone + Bonus Row
            WrapPanel zoneRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
            _zoneText = new TextBlock
            {
                Text = "지역명",
                Foreground = BrushFromHex("#FFFFFF"),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 8, 0)
            };
            zoneRow.Children.Add(_zoneText);

            _bonusBadge = new Border
            {
                Background = BrushFromHex("#2E58D68D"),
                BorderBrush = BrushFromHex("#6658D68D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center
            };
            _bonusText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#7AE8A8"),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold
            };
            _bonusBadge.Child = _bonusText;
            zoneRow.Children.Add(_bonusBadge);
            stack.Children.Add(zoneRow);

            _objectiveText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#E6ECF7"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(_objectiveText);

            _tipText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#96A0B5"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            stack.Children.Add(_tipText);

            _liveMatchText = new TextBlock
            {
                Text = "Ctrl+Shift+G 토글 · Client.txt 지역 이동 자동 연동",
                Foreground = BrushFromHex("#67D3F5"),
                FontSize = 10,
                Margin = new Thickness(0, 6, 0, 0)
            };
            stack.Children.Add(_liveMatchText);

            Content = root;
        }

        private Button MakeBtn(string text)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(6, 1, 6, 1),
                Background = BrushFromHex("#222A3D"),
                Foreground = BrushFromHex("#D6DDEA"),
                BorderBrush = BrushFromHex("#3A4763"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                Cursor = Cursors.Hand
            };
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
            Opacity = _clickThroughLocked ? 0.62 : (_compactOpacity ? 0.58 : 0.96);
            if (_lockBtn != null)
            {
                _lockBtn.Content = _clickThroughLocked ? "잠김" : "잠금";
                _lockBtn.Foreground = _clickThroughLocked ? BrushFromHex("#F3CF82") : BrushFromHex("#D6DDEA");
            }
            if (_liveMatchText != null && _clickThroughLocked)
            {
                _liveMatchText.Text = "🔒 클릭 통과 잠금 ON (해제: Ctrl+Shift+G 또는 트레이 메뉴)";
            }
        }

        public void MoveStep(int delta)
        {
            if (_repo.FlatActSteps == null || _repo.FlatActSteps.Count == 0) return;
            _currentIndex = (_currentIndex + delta + _repo.FlatActSteps.Count) % _repo.FlatActSteps.Count;
            RenderStep(false);
        }

        public void OnZoneDetected(string zoneName)
        {
            if (string.IsNullOrEmpty(zoneName) || _repo.FlatActSteps == null) return;
            for (int i = 0; i < _repo.FlatActSteps.Count; i++)
            {
                ActStep step = _repo.FlatActSteps[i];
                if (step.logMatchers == null) continue;
                foreach (string m in step.logMatchers)
                {
                    if (zoneName.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _currentIndex = i;
                        RenderStep(true);
                        return;
                    }
                }
            }
            _liveMatchText.Text = "감지 지역: " + zoneName + " (가이드 외 지역)";
        }

        public void RenderStep(bool autoMatched)
        {
            if (_repo.FlatActSteps == null || _repo.FlatActSteps.Count == 0) return;
            ActStep s = _repo.FlatActSteps[_currentIndex];
            _actHeaderText.Text = string.Format("{0} ({1}/{2})", s.actTitle, _currentIndex + 1, _repo.FlatActSteps.Count);
            _zoneText.Text = s.zoneKo + " (" + s.zoneEn + ")";
            _objectiveText.Text = s.objective;
            _tipText.Text = "💡 " + s.tip;

            if (!string.IsNullOrEmpty(s.permanentBonus))
            {
                _bonusBadge.Visibility = Visibility.Visible;
                _bonusText.Text = s.permanentBonus;
            }
            else
            {
                _bonusBadge.Visibility = Visibility.Collapsed;
            }

            if (autoMatched)
            {
                _liveMatchText.Text = "✓ Client.txt 자동 감지됨: " + s.zoneKo;
            }
        }
    }
}
