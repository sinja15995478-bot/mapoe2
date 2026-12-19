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
        private bool _permanentOnly;

        private WrapPanel _actTabsPanel;
        private TextBlock _actHeaderText;
        private TextBlock _zoneText;
        private TextBlock _bonusText;
        private Border _bonusBadge;
        private TextBlock _objectiveText;
        private TextBlock _tipText;
        private TextBlock _nextStepText;
        private TextBlock _liveMatchText;
        private Button _lockBtn;
        private Button _permBtn;

        public ActHudWindow(DataRepository repo)
        {
            _repo = repo;

            Title = "ExilePulse Act Guide HUD";
            Width = 378;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            Left = Math.Max(20, SystemParameters.WorkArea.Right - 400);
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
                Background = BrushFromHex("#E2121620"),
                BorderBrush = BrushFromHex("#77DFB86B"),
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
                Text = "1장 가이드",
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
            nextBtn.Margin = new Thickness(3, 0, 0, 0);
            nextBtn.Click += delegate { MoveStep(1); };
            _permBtn = MakeBtn("영구만");
            _permBtn.Margin = new Thickness(3, 0, 0, 0);
            _permBtn.ToolTip = "영구 보너스(패시브·정신력·저항) 구역만 건너뛰기";
            _permBtn.Click += delegate
            {
                _permanentOnly = !_permanentOnly;
                _permBtn.Background = _permanentOnly ? BrushFromHex("#2E58D68D") : BrushFromHex("#222A3D");
                _permBtn.Foreground = _permanentOnly ? BrushFromHex("#7AE8A8") : BrushFromHex("#D6DDEA");
                if (_permanentOnly && _repo.FlatActSteps.Count > 0 && !_repo.FlatActSteps[_currentIndex].isPermanent)
                {
                    MoveStep(1);
                }
            };
            Button alphaBtn = MakeBtn("투명");
            alphaBtn.Margin = new Thickness(3, 0, 0, 0);
            alphaBtn.Click += delegate
            {
                _compactOpacity = !_compactOpacity;
                Opacity = _compactOpacity ? 0.58 : 0.96;
            };
            _lockBtn = MakeBtn("잠금");
            _lockBtn.Margin = new Thickness(3, 0, 0, 0);
            _lockBtn.ToolTip = "클릭 통과 잠금 (마우스가 게임을 클릭하게 통과 · 해제: Ctrl+Shift+G 또는 트레이)";
            _lockBtn.Click += delegate { ToggleClickThrough(); };
            Button hideBtn = MakeBtn("×");
            hideBtn.Margin = new Thickness(3, 0, 0, 0);
            hideBtn.Click += delegate { Hide(); };

            navBtns.Children.Add(prevBtn);
            navBtns.Children.Add(nextBtn);
            navBtns.Children.Add(_permBtn);
            navBtns.Children.Add(alphaBtn);
            navBtns.Children.Add(_lockBtn);
            navBtns.Children.Add(hideBtn);
            Grid.SetColumn(navBtns, 1);
            top.Children.Add(navBtns);
            stack.Children.Add(top);

            // Act 1~6 Quick Jump Bar
            _actTabsPanel = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
            stack.Children.Add(_actTabsPanel);

            // Zone + Bonus Row
            WrapPanel zoneRow = new WrapPanel { Margin = new Thickness(0, 5, 0, 4) };
            _zoneText = new TextBlock
            {
                Text = "지역명",
                Foreground = BrushFromHex("#FFFFFF"),
                FontSize = 13.5,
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

            _nextStepText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#B8C7E0"),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 5, 0, 0)
            };
            stack.Children.Add(_nextStepText);

            _liveMatchText = new TextBlock
            {
                Text = "Ctrl+Shift+G 토글 · KakaoClient.txt/Client.txt 지역 자동 감지",
                Foreground = BrushFromHex("#67D3F5"),
                FontSize = 10,
                Margin = new Thickness(0, 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(_liveMatchText);

            Content = root;
        }

        private Button MakeBtn(string text)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(5, 1, 5, 1),
                Background = BrushFromHex("#222A3D"),
                Foreground = BrushFromHex("#D6DDEA"),
                BorderBrush = BrushFromHex("#3A4763"),
                BorderThickness = new Thickness(1),
                FontSize = 10,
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
            int total = _repo.FlatActSteps.Count;
            for (int tries = 0; tries < total; tries++)
            {
                _currentIndex = (_currentIndex + delta + total) % total;
                if (!_permanentOnly || _repo.FlatActSteps[_currentIndex].isPermanent) break;
            }
            RenderStep(false);
        }

        public void JumpToAct(int actNumber)
        {
            if (_repo.FlatActSteps == null) return;
            for (int i = 0; i < _repo.FlatActSteps.Count; i++)
            {
                if (_repo.FlatActSteps[i].actNumber == actNumber && (!_permanentOnly || _repo.FlatActSteps[i].isPermanent))
                {
                    _currentIndex = i;
                    RenderStep(false);
                    return;
                }
            }
            for (int i = 0; i < _repo.FlatActSteps.Count; i++)
            {
                if (_repo.FlatActSteps[i].actNumber == actNumber)
                {
                    _currentIndex = i;
                    RenderStep(false);
                    return;
                }
            }
        }

        public void OnZoneDetected(string zoneName)
        {
            if (string.IsNullOrEmpty(zoneName) || _repo.FlatActSteps == null) return;

            // 1. Exact Area-ID token match first (e.g. "[G5_3_1]" -> "G5_3_1"), prevents false partial matches
            string areaToken = null;
            int lb = zoneName.LastIndexOf('[');
            int rb = zoneName.LastIndexOf(']');
            if (lb >= 0 && rb > lb + 1)
            {
                areaToken = zoneName.Substring(lb + 1, rb - lb - 1).Trim();
            }

            if (!string.IsNullOrEmpty(areaToken))
            {
                for (int i = 0; i < _repo.FlatActSteps.Count; i++)
                {
                    ActStep step = _repo.FlatActSteps[i];
                    if (step.logMatchers == null) continue;
                    foreach (string m in step.logMatchers)
                    {
                        if (string.Equals(areaToken, m, StringComparison.OrdinalIgnoreCase))
                        {
                            _currentIndex = i;
                            RenderStep(true, zoneName);
                            return;
                        }
                    }
                }
            }

            // 2. Substring match on Korean / English zone name
            for (int i = 0; i < _repo.FlatActSteps.Count; i++)
            {
                ActStep step = _repo.FlatActSteps[i];
                if (step.logMatchers == null) continue;
                foreach (string m in step.logMatchers)
                {
                    if (m.Length >= 2 && zoneName.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _currentIndex = i;
                        RenderStep(true, zoneName);
                        return;
                    }
                }
            }

            _liveMatchText.Text = "📍 현재 위치 감지: " + zoneName + " (캠페인 외 구역)";
        }

        private void RenderActTabs(int activeAct)
        {
            if (_actTabsPanel == null) return;
            _actTabsPanel.Children.Clear();
            for (int a = 1; a <= 6; a++)
            {
                int actNum = a;
                bool active = (actNum == activeAct);
                Button b = new Button
                {
                    Content = actNum + "장",
                    Padding = new Thickness(7, 1, 7, 1),
                    Margin = new Thickness(0, 0, 4, 2),
                    Background = active ? BrushFromHex("#33DFB86B") : BrushFromHex("#1A2030"),
                    Foreground = active ? BrushFromHex("#F3CF82") : BrushFromHex("#96A0B5"),
                    BorderBrush = active ? BrushFromHex("#DFB86B") : BrushFromHex("#2E3A54"),
                    BorderThickness = new Thickness(1),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Cursor = Cursors.Hand
                };
                b.Click += delegate { JumpToAct(actNum); };
                _actTabsPanel.Children.Add(b);
            }
        }

        public void RenderStep(bool autoMatched)
        {
            RenderStep(autoMatched, null);
        }

        public void RenderStep(bool autoMatched, string rawDetectedZone)
        {
            if (_repo.FlatActSteps == null || _repo.FlatActSteps.Count == 0) return;
            ActStep s = _repo.FlatActSteps[_currentIndex];
            RenderActTabs(s.actNumber);

            _actHeaderText.Text = string.Format("{0} ({1}/{2})", s.actTitle, _currentIndex + 1, _repo.FlatActSteps.Count);
            _zoneText.Text = s.zoneKo;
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

            if (_currentIndex + 1 < _repo.FlatActSteps.Count)
            {
                ActStep nxt = _repo.FlatActSteps[_currentIndex + 1];
                string nxtBonus = !string.IsNullOrEmpty(nxt.permanentBonus) ? (" [" + nxt.permanentBonus + "]") : "";
                _nextStepText.Text = "다음 → " + nxt.zoneKo + nxtBonus;
            }
            else
            {
                _nextStepText.Text = "다음 → 아틀라스 엔드게임 진입 완료!";
            }

            if (autoMatched)
            {
                _liveMatchText.Text = "✓ 실시간 위치 자동 감지: " + (string.IsNullOrEmpty(rawDetectedZone) ? s.zoneKo : rawDetectedZone);
            }
        }
    }
}
