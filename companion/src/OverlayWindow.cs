using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class OverlayWindow : Window
    {
        private static readonly object _snapshotLock = new object();
        private static Dictionary<string, object> _sharedSnapshot;

        public static Dictionary<string, object> GetCurrentOverlaySnapshot()
        {
            lock (_snapshotLock)
            {
                return _sharedSnapshot;
            }
        }

        private readonly DataRepository _repo;
        private readonly Func<string> _getWebBaseUrl;
        private ParsedItem _currentItem;
        private int _sampleIndex;
        private bool _isPinned;
        private bool _suppressSliderEvents;
        private DateTime _shownAtUtc = DateTime.MinValue;
        private int _liveLookupGen;
        private string _lastLiveTradeUrl = "";
        private Dictionary<string, object> _lastLiveResult;
        private System.Windows.Threading.DispatcherTimer _debounceTimer;
        private CheckBox _exactBaseCheck;
        private CheckBox _securableCheck;
        private Button _leagueButton;
        private TextBlock _priceModeLabel;

        private Border _rootBorder;
        private Border _topAccentBar;
        private TextBlock _rarityBadgeText;
        private Border _rarityBadgeBorder;
        private TextBlock _itemNameText;
        private TextBlock _itemBaseText;
        private WrapPanel _metaPanel;
        private Button _pinButton;

        private Border _statusBanner;
        private TextBlock _statusBannerTitle;
        private TextBlock _statusBannerDesc;

        private Border _priceBox;
        private TextBlock _priceHeroText;
        private TextBlock _priceSubText;
        private TextBlock _priceRangeText;
        private TextBlock _confidenceText;
        private Button _copyBpoButton;
        private string _lastBpoTag = "~b/o 1 exalted";

        private WrapPanel _presetPanel;
        private StackPanel _modsContainer;
        private TextBlock _listingsHeaderText;
        private Border _listingsBorder;
        private StackPanel _listingsContainer;
        private TextBlock _footerStatusText;

        private readonly Dictionary<string, TextBlock> _impactLabels = new Dictionary<string, TextBlock>();

        public OverlayWindow(DataRepository repo, Func<string> getWebBaseUrl)
        {
            _repo = repo;
            _getWebBaseUrl = getWebBaseUrl;

            Title = "ExilePulse Price & Waystone Overlay";
            Width = 475;
            MaxHeight = 720;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            BuildUi();

            _debounceTimer = new System.Windows.Threading.DispatcherTimer();
            _debounceTimer.Interval = TimeSpan.FromMilliseconds(520);
            _debounceTimer.Tick += delegate
            {
                _debounceTimer.Stop();
                if (IsVisible && _currentItem != null && !_currentItem.IsWaystone)
                {
                    RunOverlayLiveTradeLookup();
                }
            };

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
                if (!_isPinned && IsVisible && (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds > 500)
                {
                    Hide();
                }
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
            _rootBorder = new Border();
            _rootBorder.Background = BrushFromHex("#F5121620");
            _rootBorder.BorderBrush = BrushFromHex("#88DFB86B");
            _rootBorder.BorderThickness = new Thickness(1.5);
            _rootBorder.CornerRadius = new CornerRadius(10);
            _rootBorder.Margin = new Thickness(6);

            StackPanel mainStack = new StackPanel();
            _rootBorder.Child = mainStack;

            _topAccentBar = new Border();
            _topAccentBar.Height = 4;
            _topAccentBar.CornerRadius = new CornerRadius(10, 10, 0, 0);
            _topAccentBar.Background = BrushFromHex("#E9D07A");
            mainStack.Children.Add(_topAccentBar);

            // Header (draggable)
            Grid headerGrid = new Grid();
            headerGrid.Margin = new Thickness(12, 10, 12, 6);
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            StackPanel titleStack = new StackPanel();
            StackPanel topRow = new StackPanel { Orientation = Orientation.Horizontal };

            _rarityBadgeBorder = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Background = BrushFromHex("#33E9D07A"),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _rarityBadgeText = new TextBlock
            {
                Text = "희귀",
                Foreground = BrushFromHex("#E9D07A"),
                FontSize = 11,
                FontWeight = FontWeights.Bold
            };
            _rarityBadgeBorder.Child = _rarityBadgeText;
            topRow.Children.Add(_rarityBadgeBorder);

            _itemNameText = new TextBlock
            {
                Text = "ExilePulse 시세 · 지도 분석",
                Foreground = BrushFromHex("#F5F7FA"),
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            topRow.Children.Add(_itemNameText);
            titleStack.Children.Add(topRow);

            _itemBaseText = new TextBlock
            {
                Text = "아이템이나 경로석에 커서를 올리고 Ctrl+D 또는 Alt+E를 누르세요",
                Foreground = BrushFromHex("#96A0B5"),
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 0)
            };
            titleStack.Children.Add(_itemBaseText);

            _metaPanel = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            titleStack.Children.Add(_metaPanel);

            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            // Header action buttons
            StackPanel winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };

            Button sampleBtn = MakeMiniButton("샘플 전환", "#242C40", "#DFB86B");
            sampleBtn.ToolTip = "다른 샘플 아이템 / 위험 경로석 테스트";
            sampleBtn.Click += delegate { CycleSampleItem(); };
            winBtns.Children.Add(sampleBtn);

            _pinButton = MakeMiniButton("고정", "#242C40", "#96A0B5");
            _pinButton.Margin = new Thickness(4, 0, 0, 0);
            _pinButton.ToolTip = "창 고정 (바깥 클릭해도 안 닫힘)";
            _pinButton.Click += delegate
            {
                _isPinned = !_isPinned;
                _pinButton.Foreground = _isPinned ? BrushFromHex("#101218") : BrushFromHex("#96A0B5");
                _pinButton.Background = _isPinned ? BrushFromHex("#DFB86B") : BrushFromHex("#242C40");
            };
            winBtns.Children.Add(_pinButton);

            Button closeBtn = MakeMiniButton("×", "#2B1E24", "#F16A73");
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            closeBtn.Click += delegate { Hide(); };
            winBtns.Children.Add(closeBtn);

            Grid.SetColumn(winBtns, 1);
            headerGrid.Children.Add(winBtns);
            mainStack.Children.Add(headerGrid);

            // Crafting Slot / Waystone Danger Banner
            _statusBanner = new Border
            {
                Background = BrushFromHex("#1C2538"),
                BorderBrush = BrushFromHex("#3A4D70"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(12, 2, 12, 7),
                Padding = new Thickness(10, 6, 10, 6)
            };
            StackPanel bannerStack = new StackPanel();
            _statusBannerTitle = new TextBlock
            {
                Text = "접두 0/3 · 접미 0/3",
                Foreground = BrushFromHex("#7AE8A8"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold
            };
            _statusBannerDesc = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#C5D0E6"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            bannerStack.Children.Add(_statusBannerTitle);
            bannerStack.Children.Add(_statusBannerDesc);
            _statusBanner.Child = bannerStack;
            mainStack.Children.Add(_statusBanner);

            // Hero Price Card
            _priceBox = new Border
            {
                Background = BrushFromHex("#192030"),
                BorderBrush = BrushFromHex("#2E3A54"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(12, 0, 12, 8),
                Padding = new Thickness(12, 8, 12, 8)
            };
            Grid priceGrid = new Grid();
            priceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            priceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel priceLeft = new StackPanel();
            StackPanel heroRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            _priceHeroText = new TextBlock
            {
                Text = "-- Ex",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 23,
                FontWeight = FontWeights.ExtraBold
            };
            _priceSubText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#67D3F5"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(8, 0, 0, 3),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            heroRow.Children.Add(_priceHeroText);
            heroRow.Children.Add(_priceSubText);
            priceLeft.Children.Add(heroRow);

            _priceRangeText = new TextBlock
            {
                Text = "예상 범위: --",
                Foreground = BrushFromHex("#96A0B5"),
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 0)
            };
            priceLeft.Children.Add(_priceRangeText);
            Grid.SetColumn(priceLeft, 0);
            priceGrid.Children.Add(priceLeft);

            StackPanel confBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            _priceModeLabel = new TextBlock { Text = "조회 대기", Foreground = BrushFromHex("#67D3F5"), FontSize = 10.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
            confBox.Children.Add(_priceModeLabel);
            _confidenceText = new TextBlock { Text = "--", Foreground = BrushFromHex("#58D68D"), FontSize = 13.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            confBox.Children.Add(_confidenceText);
            _copyBpoButton = MakeMiniButton("~b/o 복사", "#242D42", "#F3CF82");
            _copyBpoButton.Margin = new Thickness(0, 4, 0, 0);
            _copyBpoButton.ToolTip = "판매 탭 등록용 ~b/o 가격 태그 복사";
            _copyBpoButton.Click += delegate
            {
                try { Clipboard.SetText(_lastBpoTag); } catch { }
                _footerStatusText.Text = "✓ 판매 가격 태그 복사됨 → " + _lastBpoTag;
                _footerStatusText.Foreground = BrushFromHex("#7AE8A8");
            };
            confBox.Children.Add(_copyBpoButton);
            Grid.SetColumn(confBox, 1);
            priceGrid.Children.Add(confBox);

            _priceBox.Child = priceGrid;
            mainStack.Children.Add(_priceBox);

            // Quick Roll Presets + Trade2 Filter Toggles
            _presetPanel = new WrapPanel { Margin = new Thickness(12, 0, 12, 7) };
            _presetPanel.Children.Add(MakePresetButton("자동 핵심", "smart"));
            _presetPanel.Children.Add(MakePresetButton("유사 -15%", "loose"));
            _presetPanel.Children.Add(MakePresetButton("현재 100%", "exact"));
            _presetPanel.Children.Add(MakePresetButton("상위 +10%", "high"));
            _presetPanel.Children.Add(MakePresetButton("전체 해제", "none"));

            _exactBaseCheck = new CheckBox
            {
                Content = "동일 베이스",
                IsChecked = false,
                Foreground = BrushFromHex("#B8C7E0"),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 2, 6, 2),
                ToolTip = "체크 시 정확히 같은 베이스 아이템만 검색, 해제 시 같은 부위(예: 반지 전체) 검색"
            };
            _exactBaseCheck.Checked += delegate { ScheduleLiveLookup(250); };
            _exactBaseCheck.Unchecked += delegate { ScheduleLiveLookup(250); };
            _presetPanel.Children.Add(_exactBaseCheck);

            _securableCheck = new CheckBox
            {
                Content = "즉시구매만",
                IsChecked = false,
                Foreground = BrushFromHex("#7AE8A8"),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 2, 0, 2),
                ToolTip = "체크 시 오프라인 즉시구매(인게임 거래소) 매물만 조회"
            };
            _securableCheck.Checked += delegate { ScheduleLiveLookup(250); };
            _securableCheck.Unchecked += delegate { ScheduleLiveLookup(250); };
            _presetPanel.Children.Add(_securableCheck);

            _leagueButton = MakeMiniButton("🏆 " + PriceEngine.GetLeagueDisplayLabel(_repo.GetActiveLeague()) + " ↻", "#262116", "#F3CF82");
            _leagueButton.Margin = new Thickness(6, 0, 0, 3);
            _leagueButton.ToolTip = "현재 검색 리그 (클릭 시 정복자들 / HC / 스탠다드 / 하드코어 순환 전환)";
            _leagueButton.Click += delegate { CycleActiveLeague(); };
            _presetPanel.Children.Add(_leagueButton);

            mainStack.Children.Add(_presetPanel);

            // Scrollable Mods List
            ScrollViewer modsScroll = new ScrollViewer
            {
                MaxHeight = 250,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(12, 0, 12, 8)
            };
            _modsContainer = new StackPanel();
            modsScroll.Content = _modsContainer;
            mainStack.Children.Add(modsScroll);

            // Listings
            _listingsHeaderText = new TextBlock
            {
                Text = "실시간 조건 일치 매물 (수치 변경 시 즉시 갱신)",
                Foreground = BrushFromHex("#96A0B5"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(14, 0, 14, 4)
            };
            mainStack.Children.Add(_listingsHeaderText);

            _listingsBorder = new Border
            {
                Background = BrushFromHex("#161B27"),
                BorderBrush = BrushFromHex("#273147"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(12, 0, 12, 9),
                Padding = new Thickness(8, 5, 8, 5)
            };
            _listingsContainer = new StackPanel();
            _listingsBorder.Child = _listingsContainer;
            mainStack.Children.Add(_listingsBorder);

            // Bottom Action Bar
            Grid footerGrid = new Grid { Margin = new Thickness(12, 0, 12, 9) };
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });

            Button btnLiveApi = new Button
            {
                Content = "실시간 재조회",
                Height = 30,
                Background = BrushFromHex("#1A2D3D"),
                Foreground = BrushFromHex("#67D3F5"),
                BorderBrush = BrushFromHex("#3A6382"),
                BorderThickness = new Thickness(1),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand
            };
            btnLiveApi.Click += delegate { RunOverlayLiveTradeLookup(); };
            Grid.SetColumn(btnLiveApi, 0);
            footerGrid.Children.Add(btnLiveApi);

            Button btnTrade = new Button
            {
                Content = "한국 거래소 ↗",
                Height = 30,
                Background = BrushFromHex("#222A3D"),
                Foreground = BrushFromHex("#EEF1F7"),
                BorderBrush = BrushFromHex("#3A4866"),
                BorderThickness = new Thickness(1),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
            btnTrade.Click += delegate
            {
                if (_currentItem == null) return;
                ParsedItem itemSnap = _currentItem;
                string lg = _repo.GetActiveLeague();
                bool exactB = _exactBaseCheck != null && _exactBaseCheck.IsChecked == true;
                bool secOnly = _securableCheck != null && _securableCheck.IsChecked == true;
                _footerStatusText.Text = "현재 체크된 옵션 조건으로 한국 거래소 여는 중...";
                _footerStatusText.Foreground = BrushFromHex("#67D3F5");

                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    string directUrl = PriceEngine.BuildDirectTradeUrl(itemSnap, lg, exactB, secOnly, true);
                    OpenUrl(directUrl);
                });
            };
            Grid.SetColumn(btnTrade, 2);
            footerGrid.Children.Add(btnTrade);

            Button btnWeb = new Button
            {
                Content = "웹 상세 분석 ↗",
                Height = 30,
                Background = BrushFromHex("#DFB86B"),
                Foreground = BrushFromHex("#101218"),
                BorderBrush = BrushFromHex("#F3CF82"),
                BorderThickness = new Thickness(1),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand
            };
            btnWeb.Click += delegate
            {
                CaptureOverlaySnapshot();
                string baseUrl = _getWebBaseUrl != null ? _getWebBaseUrl() : "http://127.0.0.1:48290";
                string target = baseUrl;
                if (_currentItem != null && !string.IsNullOrEmpty(_currentItem.RawText))
                {
                    // Pass short #from=overlay pointer so Windows ShellExecute never truncates long Korean item URLs!
                    target = baseUrl.TrimEnd('/') + "/#from=overlay&t=" + DateTime.UtcNow.Ticks;
                }
                OpenUrl(target);
            };
            Grid.SetColumn(btnWeb, 4);
            footerGrid.Children.Add(btnWeb);
            mainStack.Children.Add(footerGrid);

            _footerStatusText = new TextBlock
            {
                Text = "ESC 닫기 · 슬라이더 위 마우스 휠로 수치 미세조정 · Alt+Q 빠른 인스펙트",
                Foreground = BrushFromHex("#738099"),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
            mainStack.Children.Add(_footerStatusText);

            Content = _rootBorder;
        }

        private Button MakeMiniButton(string text, string bgHex, string fgHex)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(7, 2, 7, 2),
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderBrush = BrushFromHex("#3A4763"),
                BorderThickness = new Thickness(1),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
        }

        private Button MakePresetButton(string label, string presetKey)
        {
            Button btn = new Button
            {
                Content = label,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 5, 4),
                Background = BrushFromHex("#1C2333"),
                Foreground = BrushFromHex("#D6DDEA"),
                BorderBrush = BrushFromHex("#33405C"),
                BorderThickness = new Thickness(1),
                FontSize = 11,
                Cursor = Cursors.Hand
            };
            btn.Click += delegate { ApplyPreset(presetKey); };
            return btn;
        }

        public void ShowForItem(ParsedItem item, int screenX, int screenY)
        {
            _currentItem = item;
            _lastLiveTradeUrl = "";
            _lastLiveResult = null;
            _shownAtUtc = DateTime.UtcNow;
            RenderItemFull();
            CaptureOverlaySnapshot();

            if (!IsVisible) Show();
            UpdateLayout();

            if (item != null && !item.IsWaystone)
            {
                double catEx;
                if (!PriceEngine.TryLookupCatalogUnitEx(item, _repo, out catEx))
                {
                    ScheduleLiveLookup(120);
                }
            }

            double dpiX = 1.0, dpiY = 1.0;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                dpiX = src.CompositionTarget.TransformFromDevice.M11;
                dpiY = src.CompositionTarget.TransformFromDevice.M22;
            }

            // Use the actual monitor under the cursor (fixes dual/multi-monitor clamping!)
            System.Drawing.Rectangle scrWork = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(screenX, screenY)).WorkingArea;
            Rect workArea = new Rect(
                scrWork.Left * dpiX,
                scrWork.Top * dpiY,
                scrWork.Width * dpiX,
                scrWork.Height * dpiY);

            double dipX = screenX * dpiX + 18;
            double dipY = screenY * dpiY - 40;

            double winW = ActualWidth > 0 ? ActualWidth : Width;
            double winH = ActualHeight > 0 ? ActualHeight : 560;

            if (dipX + winW > workArea.Right) dipX = screenX * dpiX - winW - 18;
            if (dipX < workArea.Left) dipX = workArea.Left + 8;
            if (dipY + winH > workArea.Bottom) dipY = workArea.Bottom - winH - 8;
            if (dipY < workArea.Top) dipY = workArea.Top + 8;

            Left = dipX;
            Top = dipY;

            Activate();
            Focus();
        }

        private void CycleSampleItem()
        {
            if (_repo.Samples == null || _repo.Samples.Count == 0) return;
            SampleItemData s = _repo.Samples[_sampleIndex % _repo.Samples.Count];
            _sampleIndex++;
            ParsedItem parsed = ItemParser.Parse(s.text, _repo.ModWeights, _repo.Waystones, _repo.GetEnabledWaystoneRuleSet());
            if (parsed != null)
            {
                _currentItem = parsed;
                _lastLiveTradeUrl = "";
                RenderItemFull();
                if (!parsed.IsWaystone) ScheduleLiveLookup(120);
            }
        }

        public void RefreshLeagueButtonLabel()
        {
            if (_leagueButton != null)
            {
                _leagueButton.Content = "🏆 " + PriceEngine.GetLeagueDisplayLabel(_repo.GetActiveLeague()) + " ↻";
            }
        }

        private void CycleActiveLeague()
        {
            List<KeyValuePair<string, string>> leagues = PriceEngine.GetAvailableLeagues(true);
            if (leagues == null || leagues.Count == 0) return;
            string cur = _repo.GetActiveLeague();
            int idx = 0;
            for (int i = 0; i < leagues.Count; i++)
            {
                if (string.Equals(leagues[i].Key, cur, StringComparison.OrdinalIgnoreCase))
                {
                    idx = (i + 1) % leagues.Count;
                    break;
                }
            }
            string nextId = leagues[idx].Key;
            if (_repo.Prefs != null)
            {
                _repo.Prefs.selectedLeague = nextId;
                _repo.SavePrefs(_repo.Prefs);
            }
            RefreshLeagueButtonLabel();
            _footerStatusText.Text = "리그 전환됨 → " + leagues[idx].Value + " (" + nextId + ") · 재조회 중...";
            _footerStatusText.Foreground = BrushFromHex("#F3CF82");
            ScheduleLiveLookup(120);
        }

        private void CaptureOverlaySnapshot()
        {
            if (_currentItem == null) return;
            string lg = _repo.GetActiveLeague();
            bool exactB = _exactBaseCheck != null && _exactBaseCheck.IsChecked == true;
            bool secOnly = _securableCheck != null && _securableCheck.IsChecked == true;

            List<Dictionary<string, object>> modStates = new List<Dictionary<string, object>>();
            for (int i = 0; i < _currentItem.Mods.Count; i++)
            {
                ParsedMod m = _currentItem.Mods[i];
                Dictionary<string, object> ms = new Dictionary<string, object>();
                ms["index"] = i;
                ms["text"] = m.Text;
                ms["enabled"] = m.Enabled;
                ms["minValue"] = m.MinValue;
                modStates.Add(ms);
            }

            string url = !string.IsNullOrEmpty(_lastLiveTradeUrl)
                ? _lastLiveTradeUrl
                : PriceEngine.BuildDirectTradeUrl(_currentItem, lg, exactB, secOnly, false);

            Dictionary<string, object> snap = new Dictionary<string, object>();
            snap["ok"] = true;
            snap["league"] = lg;
            snap["rawText"] = _currentItem.RawText ?? "";
            snap["exactBase"] = exactB;
            snap["securableOnly"] = secOnly;
            snap["tradeUrl"] = url;
            snap["mods"] = modStates;
            snap["liveResult"] = _lastLiveResult;
            snap["updatedAtUtc"] = DateTime.UtcNow.ToString("o");

            lock (_snapshotLock)
            {
                _sharedSnapshot = snap;
            }
        }

        private void ScheduleLiveLookup(int delayMs)
        {
            _lastLiveTradeUrl = "";
            _lastLiveResult = null;
            CaptureOverlaySnapshot();
            if (_debounceTimer == null) return;
            _debounceTimer.Stop();
            _debounceTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(80, delayMs));
            _debounceTimer.Start();
        }

        private void RunOverlayLiveTradeLookup()
        {
            if (_currentItem == null || _currentItem.IsWaystone) return;
            ParsedItem snapshot = _currentItem;
            int myGen = ++_liveLookupGen;
            bool exactBase = _exactBaseCheck != null && _exactBaseCheck.IsChecked == true;
            bool securableOnly = _securableCheck != null && _securableCheck.IsChecked == true;
            bool isKr = PriceEngine.IsKoreanItem(snapshot);
            string league = _repo.GetActiveLeague();
            string leagueKo = PriceEngine.GetLeagueDisplayLabel(league);
            CurrenciesData curData = _repo.Currencies;

            RefreshLeagueButtonLabel();
            _priceModeLabel.Text = isKr ? (leagueKo + " 조회 중...") : "공식 거래소 조회 중...";
            _priceModeLabel.Foreground = BrushFromHex("#67D3F5");
            _footerStatusText.Text = string.Format("poe.kakaogames.com [{0}] 실시간 매물 조회 중...", leagueKo);
            _footerStatusText.Foreground = BrushFromHex("#67D3F5");

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> payload = PriceEngine.BuildTradeSearchPayload(snapshot, true, exactBase, securableOnly);
                Dictionary<string, object> res = PriceEngine.QueryOfficialTradeApi(league, payload, curData, isKr);

                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (myGen != _liveLookupGen) return; // Stale request ignored

                    if (res != null && res.ContainsKey("tradeUrl"))
                    {
                        _lastLiveTradeUrl = Convert.ToString(res["tradeUrl"]);
                    }
                    _lastLiveResult = res;
                    CaptureOverlaySnapshot();

                    bool ok = res != null && res.ContainsKey("ok") && Convert.ToBoolean(res["ok"]);
                    if (ok && res.ContainsKey("listings"))
                    {
                        List<Dictionary<string, object>> rows = res["listings"] as List<Dictionary<string, object>>;
                        int total = res.ContainsKey("total") ? Convert.ToInt32(res["total"]) : 0;
                        string originLbl = res.ContainsKey("originLabel") ? Convert.ToString(res["originLabel"]) : "공식 거래소";

                        _listingsContainer.Children.Clear();
                        if (rows != null && rows.Count > 0)
                        {
                            // Update Hero Price with REAL live market median!
                            if (res.ContainsKey("primaryText"))
                            {
                                string pMain = Convert.ToString(res["primaryText"]);
                                _priceHeroText.Text = pMain;
                                _priceSubText.Text = res.ContainsKey("secondaryText") ? Convert.ToString(res["secondaryText"]) : "";
                                _priceRangeText.Text = res.ContainsKey("rangeText") ? Convert.ToString(res["rangeText"]) : "";
                                _priceModeLabel.Text = "✓ " + originLbl;
                                _priceModeLabel.Foreground = BrushFromHex("#7AE8A8");
                                _confidenceText.Text = string.Format("총 {0:N0}건", total);
                                _confidenceText.Foreground = BrushFromHex("#7AE8A8");

                                if (pMain.EndsWith("Div"))
                                    _lastBpoTag = "~b/o " + pMain.Replace(" Div", "").Trim() + " divine";
                                else if (res.ContainsKey("medianEx"))
                                    _lastBpoTag = "~b/o " + Math.Max(1, Math.Round(Convert.ToDouble(res["medianEx"]))).ToString(CultureInfo.InvariantCulture) + " exalted";
                            }

                            int count = Math.Min(6, rows.Count);
                            for (int i = 0; i < count; i++)
                            {
                                Dictionary<string, object> r = rows[i];
                                Grid row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

                                TextBlock pTxt = new TextBlock { Text = Convert.ToString(r["priceText"]), Foreground = BrushFromHex("#7AE8A8"), FontWeight = FontWeights.Bold, FontSize = 11.5 };
                                TextBlock sTxt = new TextBlock { Text = Convert.ToString(r["summary"]), Foreground = BrushFromHex("#D6DDEA"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                                TextBlock tTxt = new TextBlock { Text = Convert.ToString(r["listedAt"]), Foreground = BrushFromHex("#8A95AC"), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
                                Grid.SetColumn(pTxt, 0); Grid.SetColumn(sTxt, 1); Grid.SetColumn(tTxt, 2);
                                row.Children.Add(pTxt); row.Children.Add(sTxt); row.Children.Add(tTxt);
                                _listingsContainer.Children.Add(row);
                            }
                            _listingsHeaderText.Text = string.Format("실시간 {0} 최저가 매물 (상위 {1}건 / 총 {2:N0}건)", originLbl, count, total);
                            _footerStatusText.Text = string.Format("✓ {0} 실시간 시세 반영 완료 — [한국 거래소 ↗] 클릭 시 동일 필터로 열림", originLbl);
                            _footerStatusText.Foreground = BrushFromHex("#7AE8A8");
                            return;
                        }
                        else
                        {
                            _priceModeLabel.Text = "매물 0건 (참고가)";
                            _priceModeLabel.Foreground = BrushFromHex("#DFB86B");
                            _confidenceText.Text = "0건";
                            _confidenceText.Foreground = BrushFromHex("#DFB86B");
                            _listingsContainer.Children.Add(new TextBlock
                            {
                                Text = "조건 일치 온라인 매물이 없습니다. 옵션 체크를 1~2개 해제하거나 [유사 -15%]를 눌러보세요.",
                                Foreground = BrushFromHex("#DFB86B"),
                                FontSize = 11,
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(2, 4, 2, 4)
                            });
                            _footerStatusText.Text = "일치 매물 0건 — 옵션 조건을 완화하면 바로 재조회됩니다";
                            _footerStatusText.Foreground = BrushFromHex("#DFB86B");
                            return;
                        }
                    }

                    string msg = (res != null && res.ContainsKey("message")) ? Convert.ToString(res["message"]) : "실시간 거래소 응답 지연 — 로컬 참고가 유지";
                    _priceModeLabel.Text = "로컬 참고가";
                    _priceModeLabel.Foreground = BrushFromHex("#DFB86B");
                    _footerStatusText.Text = msg;
                    _footerStatusText.Foreground = BrushFromHex("#DFB86B");
                });
            });
        }

        private void ApplyPreset(string preset)
        {
            if (_currentItem == null) return;
            foreach (ParsedMod m in _currentItem.Mods)
            {
                if (preset == "smart")
                {
                    m.Enabled = _currentItem.Rarity == "Unique" ? m.HasNumericValue : (m.Category != "low");
                    m.MinValue = m.OriginalValue;
                }
                else if (preset == "loose")
                {
                    m.MinValue = Math.Max(m.SliderMin, Math.Round(m.OriginalValue * 0.85 * 10.0) / 10.0);
                }
                else if (preset == "exact")
                {
                    m.MinValue = m.OriginalValue;
                }
                else if (preset == "high")
                {
                    m.MinValue = Math.Min(m.SliderMax, Math.Round(m.OriginalValue * 1.1 * 10.0) / 10.0);
                }
                else if (preset == "none")
                {
                    m.Enabled = false;
                }
            }
            RenderItemFull();
            if (!_currentItem.IsWaystone) ScheduleLiveLookup(260);
        }

        private void RenderItemFull()
        {
            if (_currentItem == null) return;

            string accentHex = "#E9D07A";
            string rarityLabel = "희귀";
            if (_currentItem.IsWaystone) { accentHex = _currentItem.FatalDangerCount > 0 ? "#F16A73" : "#58D68D"; rarityLabel = "경로석"; }
            else if (_currentItem.Rarity == "Unique") { accentHex = "#D97732"; rarityLabel = "고유"; }
            else if (_currentItem.Rarity == "Magic") { accentHex = "#7EA3FF"; rarityLabel = "마법"; }
            else if (_currentItem.Rarity == "Currency") { accentHex = "#AA9E82"; rarityLabel = "화폐"; }
            else if (_currentItem.Rarity == "Normal") { accentHex = "#C8CDD8"; rarityLabel = "일반"; }

            _topAccentBar.Background = BrushFromHex(accentHex);
            _rarityBadgeText.Text = rarityLabel;
            _rarityBadgeText.Foreground = BrushFromHex(accentHex);
            _itemNameText.Text = _currentItem.Name;
            _itemBaseText.Text = (_currentItem.BaseType != _currentItem.Name)
                ? _currentItem.BaseType
                : (_currentItem.ItemClass ?? "");

            _metaPanel.Children.Clear();
            if (_currentItem.WaystoneTier > 0) AddMetaPill("T" + _currentItem.WaystoneTier + " 지도");
            if (_currentItem.WaystoneDropPct > 0) AddMetaPill("드랍 +" + _currentItem.WaystoneDropPct + "%");
            if (_currentItem.ItemLevel > 0) AddMetaPill("ilvl " + _currentItem.ItemLevel);
            if (_currentItem.StackSize > 1) AddMetaPill("수량 ×" + _currentItem.StackSize);
            if (_currentItem.Quality > 0) AddMetaPill("퀄 +" + _currentItem.Quality + "%");
            if (_currentItem.Dps > 0) AddMetaPill("DPS " + _currentItem.Dps);
            if (_currentItem.EnergyShield > 0) AddMetaPill("ES " + _currentItem.EnergyShield);
            if (_currentItem.Armour > 0) AddMetaPill("방어 " + _currentItem.Armour);
            if (_currentItem.Evasion > 0) AddMetaPill("회피 " + _currentItem.Evasion);
            if (_currentItem.Corrupted) AddMetaPill("타락");

            // Status Banner (Waystone Safety vs Crafting Slots)
            if (_currentItem.IsWaystone)
            {
                _statusBanner.Visibility = Visibility.Visible;
                if (_currentItem.FatalDangerCount > 0)
                {
                    _statusBanner.Background = BrushFromHex("#3A151B");
                    _statusBanner.BorderBrush = BrushFromHex("#F16A73");
                    _statusBannerTitle.Foreground = BrushFromHex("#FF8E96");
                    _statusBannerTitle.Text = string.Format("⛔ 위험 경로석 — 치명 {0}개 · 주의 {1}개 감지!", _currentItem.FatalDangerCount, _currentItem.WarnDangerCount);
                    _statusBannerDesc.Text = "즉사/회복붕괴 옵션이 포함되어 있습니다. 빌드 내성이 없다면 리롤하거나 패스를 권장합니다.";
                }
                else if (_currentItem.WarnDangerCount > 0)
                {
                    _statusBanner.Background = BrushFromHex("#332814");
                    _statusBanner.BorderBrush = BrushFromHex("#DFB86B");
                    _statusBannerTitle.Foreground = BrushFromHex("#F3CF82");
                    _statusBannerTitle.Text = string.Format("⚠ 주의 경로석 — 주의 옵션 {0}개 감지", _currentItem.WarnDangerCount);
                    _statusBannerDesc.Text = "치명 옵션은 없으나 연소/카오스/속도 증가에 주의하세요.";
                }
                else
                {
                    _statusBanner.Background = BrushFromHex("#142C22");
                    _statusBanner.BorderBrush = BrushFromHex("#58D68D");
                    _statusBannerTitle.Foreground = BrushFromHex("#7AE8A8");
                    _statusBannerTitle.Text = "✓ 안전 경로석 — 위험 옵션 없음 (쾌적 파밍 가능)";
                    _statusBannerDesc.Text = "감지된 치명/주의 옵션이 없습니다.";
                }

                _priceBox.Visibility = Visibility.Collapsed;
                _presetPanel.Visibility = Visibility.Collapsed;
                _listingsHeaderText.Visibility = Visibility.Collapsed;
                _listingsBorder.Visibility = Visibility.Collapsed;

                _modsContainer.Children.Clear();
                foreach (ParsedMod mod in _currentItem.Mods)
                {
                    _modsContainer.Children.Add(BuildWaystoneModRow(mod));
                }
                return;
            }

            // Equipment Mode
            _priceBox.Visibility = Visibility.Visible;
            _presetPanel.Visibility = Visibility.Visible;
            _listingsHeaderText.Visibility = Visibility.Visible;
            _listingsBorder.Visibility = Visibility.Visible;

            if (_currentItem.Rarity == "Unique")
            {
                _statusBanner.Visibility = Visibility.Visible;
                _statusBanner.Background = BrushFromHex("#241B14");
                _statusBanner.BorderBrush = BrushFromHex("#AA884422");
                _statusBannerTitle.Foreground = BrushFromHex("#F3A96B");
                _statusBannerTitle.Text = "고유 아이템 기본 시세 모드 (옵션 체크 시 상옵/만옵 시세 조회)";
                _statusBannerDesc.Text = "기본값은 전체 고유 매물 기준입니다. 만옵/상옵 시세를 보려면 아래 원하는 옵션을 체크하세요!";
            }
            else if (!string.IsNullOrEmpty(_currentItem.CraftingHint))
            {
                _statusBanner.Visibility = Visibility.Visible;
                _statusBanner.Background = BrushFromHex("#182233");
                _statusBanner.BorderBrush = BrushFromHex("#384E73");
                int maxSide = _currentItem.Rarity == "Magic" ? 1 : 3;
                _statusBannerTitle.Foreground = BrushFromHex("#67D3F5");
                _statusBannerTitle.Text = (_currentItem.Rarity == "Unique")
                    ? "크래프팅 / 재굴림 정보"
                    : string.Format("크래프팅 슬롯 — 접두 {0}/{2} · 접미 {1}/{2}", _currentItem.PrefixCount, _currentItem.SuffixCount, maxSide);
                _statusBannerDesc.Text = _currentItem.CraftingHint;
            }
            else
            {
                _statusBanner.Visibility = Visibility.Collapsed;
            }

            _modsContainer.Children.Clear();
            _impactLabels.Clear();

            // Instant 0ms live poe.ninja pricing for Currencies, Socketables, Runes, Soul Cores, Omens & Fragments!
            double catUnitEx;
            if (PriceEngine.TryLookupCatalogUnitEx(_currentItem, _repo, out catUnitEx))
            {
                double divRate = (_repo.Currencies != null && _repo.Currencies.divineToExalted > 0) ? _repo.Currencies.divineToExalted : 200.0;
                int qty = Math.Max(1, _currentItem.StackSize);
                double totalEx = catUnitEx * qty;

                string pMain, pSub, uMain, uSub;
                PriceEngine.FormatCurrency(totalEx, divRate, out pMain, out pSub);
                PriceEngine.FormatCurrency(catUnitEx, divRate, out uMain, out uSub);

                _presetPanel.Visibility = Visibility.Collapsed;
                _priceHeroText.Text = pMain;
                _priceSubText.Text = pSub;
                _priceRangeText.Text = qty > 1
                    ? string.Format(CultureInfo.InvariantCulture, "개당 {0} × {1}개 = 총 {2:N1} Ex (1 Div = {3:0.#} Ex)", uMain, qty, totalEx, divRate)
                    : string.Format(CultureInfo.InvariantCulture, "개당 기준가 {0} (실시간 환율 1 Div = {1:0.#} Ex)", uMain, divRate);
                _priceModeLabel.Text = "✓ 실시간 환율 시세";
                _priceModeLabel.Foreground = BrushFromHex("#7AE8A8");
                _confidenceText.Text = qty > 1 ? ("×" + qty + " 합산") : "즉시 계산";
                _confidenceText.Foreground = BrushFromHex("#7AE8A8");

                _lastBpoTag = totalEx >= divRate * 0.85
                    ? ("~b/o " + Math.Round(totalEx / divRate, 2).ToString(CultureInfo.InvariantCulture) + " divine")
                    : ("~b/o " + Math.Max(1, Math.Round(totalEx)).ToString(CultureInfo.InvariantCulture) + " exalted");

                _listingsHeaderText.Text = "화폐 · 소모품 즉시 환산 정보";
                _listingsContainer.Children.Clear();
                _listingsContainer.Children.Add(new TextBlock
                {
                    Text = string.Format("• 6시간 주기 자동 갱신 시세 반영 완료 ({0})\n• 필요 시 하단 [실시간 재조회] 또는 [한국 거래소 ↗]로 개별 매물 확인 가능",
                        (_repo.Manifest != null && !string.IsNullOrEmpty(_repo.Manifest.updatedAt)) ? _repo.Manifest.updatedAt : "최신"),
                    Foreground = BrushFromHex("#C5D0E6"),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(2, 3, 2, 3)
                });
                _footerStatusText.Text = "✓ 화폐/소모품 실시간 환산 완료 — [~b/o 복사]로 바로 가격 등록 가능";
                _footerStatusText.Foreground = BrushFromHex("#7AE8A8");
                return;
            }

            PriceEvaluation eval = PriceEngine.Evaluate(_currentItem, _repo.Currencies);
            foreach (ParsedMod mod in _currentItem.Mods)
            {
                _modsContainer.Children.Add(BuildModRow(mod, eval));
            }
            UpdatePriceDisplay(eval);
        }

        private UIElement BuildWaystoneModRow(ParsedMod mod)
        {
            string bg = "#151B28";
            string border = "#273147";
            string badgeTxt = "안전";
            string badgeColor = "#7AE8A8";

            if (mod.DangerLevel == "fatal")
            {
                bg = "#35151C";
                border = "#F16A73";
                badgeTxt = "치명";
                badgeColor = "#FF8E96";
            }
            else if (mod.DangerLevel == "warn")
            {
                bg = "#2E2514";
                border = "#DFB86B";
                badgeTxt = "주의";
                badgeColor = "#F3CF82";
            }

            Border b = new Border
            {
                Background = BrushFromHex(bg),
                BorderBrush = BrushFromHex(border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };

            StackPanel st = new StackPanel();
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border tag = new Border
            {
                Background = BrushFromHex("#22000000"),
                BorderBrush = BrushFromHex(badgeColor),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            tag.Child = new TextBlock { Text = badgeTxt, Foreground = BrushFromHex(badgeColor), FontSize = 10.5, FontWeight = FontWeights.Bold };
            Grid.SetColumn(tag, 0);
            row.Children.Add(tag);

            TextBlock txt = new TextBlock { Text = mod.Text, Foreground = BrushFromHex("#F0F3F9"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(txt, 1);
            row.Children.Add(txt);
            st.Children.Add(row);

            if (!string.IsNullOrEmpty(mod.DangerReason))
            {
                st.Children.Add(new TextBlock
                {
                    Text = "↳ " + mod.DangerReason,
                    Foreground = BrushFromHex("#C8B9BC"),
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(38, 3, 0, 0)
                });
            }

            b.Child = st;
            return b;
        }

        private void AddMetaPill(string text)
        {
            Border b = new Border
            {
                Background = BrushFromHex("#222A3C"),
                BorderBrush = BrushFromHex("#35425E"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(0, 0, 5, 3)
            };
            b.Child = new TextBlock { Text = text, Foreground = BrushFromHex("#D6DDEA"), FontSize = 10.5 };
            _metaPanel.Children.Add(b);
        }

        private UIElement BuildModRow(ParsedMod mod, PriceEvaluation eval)
        {
            Border rowBorder = new Border
            {
                Background = mod.Enabled ? BrushFromHex("#1A2233") : BrushFromHex("#131824"),
                BorderBrush = mod.Enabled ? BrushFromHex("#66DFB86B") : BrushFromHex("#242D42"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6),
                Opacity = mod.Enabled ? 1.0 : 0.6
            };

            StackPanel rowStack = new StackPanel();
            Grid topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            CheckBox cb = new CheckBox
            {
                IsChecked = mod.Enabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };

            // Affix Type + Tier badge (e.g. 접두 T1, 접미 T2, 고정)
            string affixKo = mod.IsImplicit ? "고정" : (mod.AffixType == "prefix" ? "접두" : (mod.AffixType == "unique" ? "고유" : "접미"));
            string badgeLabel = string.IsNullOrEmpty(mod.TierLabel) ? affixKo : (affixKo + " " + mod.TierLabel);
            string badgeFg = "#96A0B5";
            if (mod.TierLabel == "T1") badgeFg = "#FFD479";
            else if (mod.TierLabel == "T2") badgeFg = "#7AE8A8";
            else if (mod.TierLabel == "T3") badgeFg = "#67D3F5";

            Border tierBadge = new Border
            {
                Background = BrushFromHex("#232C40"),
                BorderBrush = BrushFromHex("#3A4866"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            tierBadge.Child = new TextBlock { Text = badgeLabel, Foreground = BrushFromHex(badgeFg), FontSize = 10, FontWeight = FontWeights.Bold };

            TextBlock modText = new TextBlock
            {
                Text = mod.Text,
                Foreground = BrushFromHex("#EEF1F7"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };

            double contrib = eval.ModContributions.ContainsKey(mod.Uid) ? eval.ModContributions[mod.Uid] : 0;
            TextBlock impactLbl = new TextBlock
            {
                Text = !mod.Enabled ? "제외" : (contrib > 0 ? ("+" + Math.Round(contrib) + " Ex") : "포함"),
                Foreground = mod.Enabled ? (contrib > 0 ? BrushFromHex("#F3CF82") : BrushFromHex("#67D3F5")) : BrushFromHex("#738099"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _impactLabels[mod.Uid] = impactLbl;

            cb.Checked += delegate
            {
                mod.Enabled = true;
                rowBorder.Background = BrushFromHex("#1A2233");
                rowBorder.BorderBrush = BrushFromHex("#66DFB86B");
                rowBorder.Opacity = 1.0;
                RecalculateLive();
            };
            cb.Unchecked += delegate
            {
                mod.Enabled = false;
                rowBorder.Background = BrushFromHex("#131824");
                rowBorder.BorderBrush = BrushFromHex("#242D42");
                rowBorder.Opacity = 0.6;
                RecalculateLive();
            };

            Grid.SetColumn(cb, 0);
            Grid.SetColumn(tierBadge, 1);
            Grid.SetColumn(modText, 2);
            Grid.SetColumn(impactLbl, 3);
            topRow.Children.Add(cb);
            topRow.Children.Add(tierBadge);
            topRow.Children.Add(modText);
            topRow.Children.Add(impactLbl);
            rowStack.Children.Add(topRow);

            if (mod.HasNumericValue)
            {
                Grid sliderRow = new Grid { Margin = new Thickness(20, 5, 0, 0) };
                sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                double step = mod.OriginalValue < 10 ? 0.5 : 1.0;
                TextBlock valText = new TextBlock
                {
                    Text = string.Format(CultureInfo.InvariantCulture, "최소 {0} (원본 {1})", mod.MinValue, mod.OriginalValue),
                    Foreground = BrushFromHex("#67D3F5"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };

                Slider slider = new Slider
                {
                    Minimum = mod.SliderMin,
                    Maximum = mod.SliderMax,
                    Value = Math.Max(mod.SliderMin, Math.Min(mod.SliderMax, mod.MinValue)),
                    TickFrequency = step,
                    IsSnapToTickEnabled = true,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(5, 0, 5, 0)
                };

                Button minusBtn = MakeMiniButton("-", "#1F2638", "#EEF1F7");
                Button plusBtn = MakeMiniButton("+", "#1F2638", "#EEF1F7");

                Action<double> applyVal = delegate(double nv)
                {
                    nv = Math.Max(mod.SliderMin, Math.Min(mod.SliderMax, Math.Round(nv * 10.0) / 10.0));
                    mod.MinValue = nv;
                    valText.Text = string.Format(CultureInfo.InvariantCulture, "최소 {0} (원본 {1})", nv, mod.OriginalValue);
                    if (!mod.Enabled)
                    {
                        mod.Enabled = true;
                        cb.IsChecked = true;
                    }
                    RecalculateLive();
                };

                slider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> e)
                {
                    if (_suppressSliderEvents) return;
                    applyVal(e.NewValue);
                };

                minusBtn.Click += delegate
                {
                    _suppressSliderEvents = true;
                    double nv = Math.Max(mod.SliderMin, mod.MinValue - step);
                    slider.Value = nv;
                    _suppressSliderEvents = false;
                    applyVal(nv);
                };

                plusBtn.Click += delegate
                {
                    _suppressSliderEvents = true;
                    double nv = Math.Min(mod.SliderMax, mod.MinValue + step);
                    slider.Value = nv;
                    _suppressSliderEvents = false;
                    applyVal(nv);
                };

                // Mouse wheel over numeric slider row adjusts roll min value smoothly!
                sliderRow.MouseWheel += delegate(object s, MouseWheelEventArgs e)
                {
                    double deltaStep = e.Delta > 0 ? step : -step;
                    _suppressSliderEvents = true;
                    double nv = Math.Max(mod.SliderMin, Math.Min(mod.SliderMax, mod.MinValue + deltaStep));
                    slider.Value = nv;
                    _suppressSliderEvents = false;
                    applyVal(nv);
                    e.Handled = true;
                };

                Grid.SetColumn(minusBtn, 0);
                Grid.SetColumn(slider, 1);
                Grid.SetColumn(plusBtn, 2);
                Grid.SetColumn(valText, 3);
                sliderRow.Children.Add(minusBtn);
                sliderRow.Children.Add(slider);
                sliderRow.Children.Add(plusBtn);
                sliderRow.Children.Add(valText);
                rowStack.Children.Add(sliderRow);
            }

            rowBorder.Child = rowStack;
            return rowBorder;
        }

        private void RecalculateLive()
        {
            if (_currentItem == null) return;
            PriceEvaluation eval = PriceEngine.Evaluate(_currentItem, _repo.Currencies);
            foreach (ParsedMod m in _currentItem.Mods)
            {
                if (_impactLabels.ContainsKey(m.Uid))
                {
                    double c = eval.ModContributions.ContainsKey(m.Uid) ? eval.ModContributions[m.Uid] : 0;
                    _impactLabels[m.Uid].Text = !m.Enabled ? "제외" : (c > 0 ? ("+" + Math.Round(c) + " Ex") : "포함");
                    _impactLabels[m.Uid].Foreground = m.Enabled ? (c > 0 ? BrushFromHex("#F3CF82") : BrushFromHex("#67D3F5")) : BrushFromHex("#738099");
                }
            }
            UpdatePriceDisplay(eval);
            ScheduleLiveLookup(520);
        }

        private void UpdatePriceDisplay(PriceEvaluation eval)
        {
            _priceHeroText.Text = eval.PrimaryText;
            _priceSubText.Text = eval.SecondaryText;
            _priceRangeText.Text = eval.RangeText;
            if (_priceModeLabel != null)
            {
                _priceModeLabel.Text = "로컬 참고가";
                _priceModeLabel.Foreground = BrushFromHex("#96A0B5");
            }
            _confidenceText.Text = "조회 대기";
            _confidenceText.Foreground = BrushFromHex("#67D3F5");

            if (eval.PrimaryText != null && eval.PrimaryText.EndsWith("Div"))
            {
                _lastBpoTag = "~b/o " + eval.PrimaryText.Replace(" Div", "").Trim() + " divine";
            }
            else
            {
                _lastBpoTag = "~b/o " + Math.Max(1, Math.Round(eval.EstimatedEx)).ToString(CultureInfo.InvariantCulture) + " exalted";
            }

            _listingsContainer.Children.Clear();
            _listingsContainer.Children.Add(new TextBlock
            {
                Text = "한국 공식 거래소(poe.kakaogames.com) 실시간 매물을 불러오는 중입니다...",
                Foreground = BrushFromHex("#8A95AC"),
                FontSize = 11,
                Margin = new Thickness(2, 4, 2, 4)
            });
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
