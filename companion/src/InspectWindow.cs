using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    /// <summary>
    /// Ultra-fast compact item inspector (Alt+Q) showing Affix Tiers, Prefix/Suffix open slots,
    /// DPS/Defenses, Crafting Hint, and Waystone danger flags without full market clutter.
    /// </summary>
    public class InspectWindow : Window
    {
        private readonly Action<ParsedItem, int, int> _onOpenPriceCheck;
        private ParsedItem _currentItem;
        private int _lastX;
        private int _lastY;
        private bool _isPinned;
        private DateTime _shownAtUtc = DateTime.MinValue;

        private Border _topAccentBar;
        private TextBlock _rarityBadgeText;
        private TextBlock _itemNameText;
        private TextBlock _itemBaseText;
        private WrapPanel _metaPanel;
        private Border _slotBanner;
        private StackPanel _slotMeterPanel;
        private TextBlock _slotTitleText;
        private TextBlock _slotDescText;
        private StackPanel _modsPanel;
        private Button _pinBtn;

        public InspectWindow(Action<ParsedItem, int, int> onOpenPriceCheck)
        {
            _onOpenPriceCheck = onOpenPriceCheck;

            Title = "ExilePulse Quick Inspect (Alt+Q)";
            Width = 395;
            MaxHeight = 590;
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
                if (e.Key == Key.Escape)
                {
                    Hide();
                    e.Handled = true;
                }
            };

            Deactivated += delegate
            {
                if (!_isPinned && IsVisible && (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds > 450)
                {
                    Hide();
                }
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
                Background = BrushFromHex("#F4121620"),
                BorderBrush = BrushFromHex("#9967D3F5"),
                BorderThickness = new Thickness(1.4),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(4)
            };

            StackPanel main = new StackPanel();
            root.Child = main;

            _topAccentBar = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Background = BrushFromHex("#67D3F5")
            };
            main.Children.Add(_topAccentBar);

            // Draggable Header
            Grid head = new Grid { Margin = new Thickness(11, 9, 11, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            StackPanel titleStack = new StackPanel();
            StackPanel topRow = new StackPanel { Orientation = Orientation.Horizontal };

            Border badge = new Border
            {
                Background = BrushFromHex("#242D42"),
                BorderBrush = BrushFromHex("#3D4E70"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _rarityBadgeText = new TextBlock
            {
                Text = "인스펙트",
                Foreground = BrushFromHex("#67D3F5"),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold
            };
            badge.Child = _rarityBadgeText;
            topRow.Children.Add(badge);

            _itemNameText = new TextBlock
            {
                Text = "빠른 아이템 인스펙트 (Alt+Q)",
                Foreground = BrushFromHex("#F5F7FA"),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            topRow.Children.Add(_itemNameText);
            titleStack.Children.Add(topRow);

            _itemBaseText = new TextBlock
            {
                Text = "아이템 위에서 Alt+Q를 누르면 접두/접미 티어를 즉시 분석합니다",
                Foreground = BrushFromHex("#96A0B5"),
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0)
            };
            titleStack.Children.Add(_itemBaseText);

            _metaPanel = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            titleStack.Children.Add(_metaPanel);

            Grid.SetColumn(titleStack, 0);
            head.Children.Add(titleStack);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            _pinBtn = MakeMiniBtn("고정", "#222A3D", "#96A0B5");
            _pinBtn.Click += delegate
            {
                _isPinned = !_isPinned;
                _pinBtn.Background = _isPinned ? BrushFromHex("#67D3F5") : BrushFromHex("#222A3D");
                _pinBtn.Foreground = _isPinned ? BrushFromHex("#101218") : BrushFromHex("#96A0B5");
            };
            Button closeBtn = MakeMiniBtn("×", "#2B1E24", "#F16A73");
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            closeBtn.Click += delegate { Hide(); };
            btns.Children.Add(_pinBtn);
            btns.Children.Add(closeBtn);
            Grid.SetColumn(btns, 1);
            head.Children.Add(btns);
            main.Children.Add(head);

            // Slot / Waystone Banner
            _slotBanner = new Border
            {
                Background = BrushFromHex("#182233"),
                BorderBrush = BrushFromHex("#364C70"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(11, 0, 11, 7),
                Padding = new Thickness(9, 6, 9, 6)
            };
            StackPanel slotStack = new StackPanel();
            Grid slotTop = new Grid();
            slotTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            slotTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _slotTitleText = new TextBlock
            {
                Text = "접두 0/3 · 접미 0/3",
                Foreground = BrushFromHex("#67D3F5"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_slotTitleText, 0);
            slotTop.Children.Add(_slotTitleText);

            _slotMeterPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_slotMeterPanel, 1);
            slotTop.Children.Add(_slotMeterPanel);
            slotStack.Children.Add(slotTop);

            _slotDescText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#C5D0E6"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            };
            slotStack.Children.Add(_slotDescText);
            _slotBanner.Child = slotStack;
            main.Children.Add(_slotBanner);

            // Mod list
            ScrollViewer sc = new ScrollViewer
            {
                MaxHeight = 310,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(11, 0, 11, 8)
            };
            _modsPanel = new StackPanel();
            sc.Content = _modsPanel;
            main.Children.Add(sc);

            // Bottom action bar
            Grid footer = new Grid { Margin = new Thickness(11, 0, 11, 9) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button priceBtn = new Button
            {
                Content = "💰 시세 검색으로 전환 (Ctrl+D / Alt+E)",
                Height = 28,
                Background = BrushFromHex("#DFB86B"),
                Foreground = BrushFromHex("#101218"),
                BorderThickness = new Thickness(0),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand
            };
            priceBtn.Click += delegate
            {
                ParsedItem item = _currentItem;
                int x = _lastX;
                int y = _lastY;
                Hide();
                if (item != null && _onOpenPriceCheck != null)
                {
                    _onOpenPriceCheck(item, x, y);
                }
            };
            Grid.SetColumn(priceBtn, 0);
            footer.Children.Add(priceBtn);

            Button escBtn = MakeMiniBtn("ESC 닫기", "#1E2536", "#96A0B5");
            escBtn.Height = 28;
            escBtn.Click += delegate { Hide(); };
            Grid.SetColumn(escBtn, 2);
            footer.Children.Add(escBtn);

            main.Children.Add(footer);
            Content = root;
        }

        private static Button MakeMiniBtn(string text, string bgHex, string fgHex)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(7, 2, 7, 2),
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderBrush = BrushFromHex("#3A4763"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
        }

        public void ShowForItem(ParsedItem item, int screenX, int screenY)
        {
            if (item == null) return;
            _currentItem = item;
            _lastX = screenX;
            _lastY = screenY;
            _shownAtUtc = DateTime.UtcNow;

            RenderItem();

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
            double x = screenX * dpiX + 16;
            double y = screenY * dpiY - 30;
            double winW = ActualWidth > 0 ? ActualWidth : Width;
            double winH = ActualHeight > 0 ? ActualHeight : 380;
            if (x + winW > scr.Right * dpiX) x = screenX * dpiX - winW - 16;
            if (x < scr.Left * dpiX) x = scr.Left * dpiX + 8;
            if (y + winH > scr.Bottom * dpiY) y = scr.Bottom * dpiY - winH - 8;
            if (y < scr.Top * dpiY) y = scr.Top * dpiY + 8;

            Left = x;
            Top = y;
            Activate();
            Focus();
        }

        private void RenderItem()
        {
            string accent = "#E9D07A";
            string rarityKo = "희귀";
            if (_currentItem.IsWaystone)
            {
                accent = _currentItem.FatalDangerCount > 0 ? "#F16A73" : (_currentItem.WarnDangerCount > 0 ? "#DFB86B" : "#58D68D");
                rarityKo = "경로석";
            }
            else if (_currentItem.Rarity == "Unique") { accent = "#D97732"; rarityKo = "고유"; }
            else if (_currentItem.Rarity == "Magic") { accent = "#7EA3FF"; rarityKo = "마법"; }
            else if (_currentItem.Rarity == "Currency") { accent = "#AA9E82"; rarityKo = "화폐"; }
            else if (_currentItem.Rarity == "Normal") { accent = "#C8CDD8"; rarityKo = "일반"; }

            _topAccentBar.Background = BrushFromHex(accent);
            _rarityBadgeText.Text = rarityKo;
            _rarityBadgeText.Foreground = BrushFromHex(accent);
            _itemNameText.Text = _currentItem.Name;
            _itemBaseText.Text = (_currentItem.BaseType != _currentItem.Name)
                ? _currentItem.BaseType
                : (_currentItem.ItemClass ?? "");

            _metaPanel.Children.Clear();
            if (_currentItem.WaystoneTier > 0) AddPill("T" + _currentItem.WaystoneTier);
            if (_currentItem.WaystoneDropPct > 0) AddPill("드랍 +" + _currentItem.WaystoneDropPct + "%");
            if (_currentItem.ItemLevel > 0) AddPill("ilvl " + _currentItem.ItemLevel);
            if (_currentItem.Quality > 0) AddPill("퀄 +" + _currentItem.Quality + "%");
            if (_currentItem.Dps > 0) AddPill("총 DPS " + _currentItem.Dps);
            if (_currentItem.PhysDps > 0) AddPill("물리 " + _currentItem.PhysDps);
            if (_currentItem.Aps > 0) AddPill("공속 " + _currentItem.Aps.ToString("0.00"));
            if (_currentItem.EnergyShield > 0) AddPill("ES " + _currentItem.EnergyShield);
            if (_currentItem.Armour > 0) AddPill("방어 " + _currentItem.Armour);
            if (_currentItem.Evasion > 0) AddPill("회피 " + _currentItem.Evasion);
            if (_currentItem.Corrupted) AddPill("타락");

            _slotMeterPanel.Children.Clear();
            if (_currentItem.IsWaystone)
            {
                _slotBanner.Background = _currentItem.FatalDangerCount > 0 ? BrushFromHex("#3A151B") : (_currentItem.WarnDangerCount > 0 ? BrushFromHex("#332814") : BrushFromHex("#142C22"));
                _slotBanner.BorderBrush = BrushFromHex(accent);
                _slotTitleText.Foreground = BrushFromHex(accent);
                _slotTitleText.Text = _currentItem.FatalDangerCount > 0
                    ? string.Format("⛔ 위험 경로석 (치명 {0} · 주의 {1})", _currentItem.FatalDangerCount, _currentItem.WarnDangerCount)
                    : (_currentItem.WarnDangerCount > 0
                        ? string.Format("⚠ 주의 경로석 (주의 {0}개)", _currentItem.WarnDangerCount)
                        : "✓ 안전 경로석 (위험 옵션 없음)");
                _slotDescText.Text = _currentItem.FatalDangerCount > 0
                    ? "치명 옵션 감지 — 리롤 또는 패스를 권장합니다."
                    : "즉사급 치명 옵션이 감지되지 않았습니다.";
            }
            else
            {
                int maxSide = _currentItem.Rarity == "Magic" ? 1 : 3;
                _slotBanner.Background = BrushFromHex("#182233");
                _slotBanner.BorderBrush = BrushFromHex("#364C70");
                _slotTitleText.Foreground = BrushFromHex("#67D3F5");
                _slotTitleText.Text = _currentItem.Rarity == "Unique"
                    ? "고유 아이템 분석"
                    : string.Format("접두 {0}/{2}  ·  접미 {1}/{2}", _currentItem.PrefixCount, _currentItem.SuffixCount, maxSide);
                _slotDescText.Text = string.IsNullOrEmpty(_currentItem.CraftingHint) ? "옵션 구성 및 티어 요약" : _currentItem.CraftingHint;

                if (_currentItem.Rarity == "Rare" || _currentItem.Rarity == "Magic")
                {
                    AddSlotDots("P", _currentItem.PrefixCount, maxSide, "#F3CF82");
                    AddSlotDots("S", _currentItem.SuffixCount, maxSide, "#67D3F5");
                }
            }

            _modsPanel.Children.Clear();
            foreach (ParsedMod mod in _currentItem.Mods)
            {
                _modsPanel.Children.Add(BuildModLine(mod));
            }
        }

        private void AddSlotDots(string prefixLabel, int filled, int max, string colorHex)
        {
            TextBlock lbl = new TextBlock
            {
                Text = prefixLabel + ":",
                Foreground = BrushFromHex("#8A95AC"),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(6, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _slotMeterPanel.Children.Add(lbl);
            for (int i = 0; i < max; i++)
            {
                Border dot = new Border
                {
                    Width = 9,
                    Height = 9,
                    CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(0, 0, 3, 0),
                    Background = i < filled ? BrushFromHex(colorHex) : BrushFromHex("#1F283B"),
                    BorderBrush = BrushFromHex(colorHex),
                    BorderThickness = new Thickness(1)
                };
                _slotMeterPanel.Children.Add(dot);
            }
        }

        private void AddPill(string text)
        {
            Border b = new Border
            {
                Background = BrushFromHex("#222A3C"),
                BorderBrush = BrushFromHex("#35425E"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 4, 3)
            };
            b.Child = new TextBlock { Text = text, Foreground = BrushFromHex("#D6DDEA"), FontSize = 10.5 };
            _metaPanel.Children.Add(b);
        }

        private UIElement BuildModLine(ParsedMod mod)
        {
            string bg = "#151C2B";
            string border = "#27324A";
            string tagText;
            string tagFg = "#96A0B5";

            if (_currentItem.IsWaystone)
            {
                if (mod.DangerLevel == "fatal") { bg = "#35151C"; border = "#F16A73"; tagText = "치명"; tagFg = "#FF8E96"; }
                else if (mod.DangerLevel == "warn") { bg = "#2E2514"; border = "#DFB86B"; tagText = "주의"; tagFg = "#F3CF82"; }
                else { tagText = "안전"; tagFg = "#7AE8A8"; }
            }
            else
            {
                string affixKo = mod.IsImplicit ? "고정" : (mod.AffixType == "prefix" ? "접두" : (mod.AffixType == "unique" ? "고유" : "접미"));
                tagText = string.IsNullOrEmpty(mod.TierLabel) ? affixKo : (affixKo + " " + mod.TierLabel);
                if (mod.TierLabel == "T1") { tagFg = "#FFD479"; border = "#66DFB86B"; }
                else if (mod.TierLabel == "T2") { tagFg = "#7AE8A8"; border = "#4458D68D"; }
                else if (mod.TierLabel == "T3") { tagFg = "#67D3F5"; }
            }

            Border row = new Border
            {
                Background = BrushFromHex(bg),
                BorderBrush = BrushFromHex(border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 5, 7, 5),
                Margin = new Thickness(0, 0, 0, 4)
            };

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border tag = new Border
            {
                Background = BrushFromHex("#222B3F"),
                BorderBrush = BrushFromHex(tagFg),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            tag.Child = new TextBlock { Text = tagText, Foreground = BrushFromHex(tagFg), FontSize = 10, FontWeight = FontWeights.Bold };
            Grid.SetColumn(tag, 0);
            g.Children.Add(tag);

            TextBlock txt = new TextBlock
            {
                Text = mod.Text,
                Foreground = BrushFromHex("#EEF1F7"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(txt, 1);
            g.Children.Add(txt);

            row.Child = g;
            return row;
        }
    }
}
