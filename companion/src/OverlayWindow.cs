using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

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

        // Theme palette (Matte obsidian dark, crisp hairline borders, restrained pro accents)
        private const string BgMain = "#12151C";
        private const string BgBar = "#0D1016";
        private const string BgCard = "#171B24";
        private const string BgInput = "#0B0E14";
        private const string BgHover = "#1C2230";
        private const string BorderHair = "#242B3A";
        private const string BorderFocus = "#38BDF8";
        private const string TextPrimary = "#F1F5F9";
        private const string TextSecondary = "#94A3B8";
        private const string TextMuted = "#64748B";
        private const string AccentCyan = "#38BDF8";
        private const string AccentGold = "#F5C451";
        private const string AccentGreen = "#4ADE80";
        private const string AccentPurple = "#A78BFA";
        private const string AccentRed = "#F87171";

        private readonly DataRepository _repo;
        private readonly Func<string> _getWebBaseUrl;
        private ParsedItem _currentItem;
        private bool _isPinned;
        private bool _suppressEvents;
        private DateTime _shownAtUtc = DateTime.MinValue;
        private int _liveLookupGen;
        private bool _filtersDirty;

        // Live query & pagination state
        private string _lastLiveTradeUrl = "";
        private Dictionary<string, object> _lastLiveResult;
        private List<string> _allResultIds = new List<string>();
        private List<Dictionary<string, object>> _loadedListings = new List<Dictionary<string, object>>();
        private List<double> _loadedExPrices = new List<double>();
        private string _activeQueryId = "";
        private string _activeOrigin = "";
        private int _totalMatches;
        private bool _loadingMore;

        // Search filter state
        private bool _exactBase;
        private bool _instantBuyoutOnly = true;
        private string _currencyFilter = ""; // "", "exalted", "chaos", "divine"
        private string _rarityMode = "nonunique"; // "nonunique", "any", "rare", "unique"
        private bool? _filterCorrupted;
        private bool? _filterFractured;
        private bool? _filterDesecrated;
        private bool? _filterMirrored;
        private int _minRuneSockets;

        // Base stat filter checkboxes & values
        private bool _useArmour;
        private int _minArmour;
        private bool _useEvasion;
        private int _minEvasion;
        private bool _useEnergyShield;
        private int _minEnergyShield;
        private bool _useDps;
        private int _minDps;

        // Pseudo (합산) filter state
        private bool _hasEleResPseudo;
        private bool _useEleResPseudo;
        private double _minEleResPseudo;
        private double _origEleResPseudo;
        private bool _hasLifePseudo;
        private bool _useLifePseudo;
        private double _minLifePseudo;
        private double _origLifePseudo;

        private System.Windows.Threading.DispatcherTimer _debounceTimer;

        // Header controls
        private Border _rootBorder;
        private Border _rarityDot;
        private TextBlock _itemNameText;
        private TextBlock _itemBaseText;
        private StackPanel _headerTagsPanel;
        private StackPanel _subMetaPanel;
        private Button _pinButton;
        private Button _copyBpoButton;
        private string _lastBpoTag = "~b/o 1 exalted";

        // Split layout containers
        private ColumnDefinition _rightColumnDef;
        private Border _verticalDivider;
        private Grid _rightColumnGrid;

        // Left column controls
        private TextBlock _priceSourceLabel;
        private TextBlock _priceHeroText;
        private TextBlock _priceSubText;
        private TextBlock _listingsTotalText;
        private Grid _histogramGrid;

        private Border _waystoneBanner;
        private TextBlock _waystoneBannerTitle;
        private TextBlock _waystoneBannerDesc;

        private Border _baseStatsSection;
        private StackPanel _baseStatsContainer;
        private TextBlock _modsCountText;
        private StackPanel _modsContainer;
        private ScrollViewer _filtersScroll;
        private ScrollViewer _listingsScroll;

        // Basic / state filter controls
        private Border _basicFilterPanel;
        private Button _btnBaseMode;
        private Button _btnRarityMode;
        private TextBox _ilvlMinBox;
        private TextBox _ilvlMaxBox;
        private TextBox _qualMinBox;
        private TextBlock _runeSocketText;
        private Button _btnCorrupted;
        private Button _btnFractured;
        private Button _btnDesecrated;
        private Button _btnMirrored;
        private Button _btnResearch;

        // Right column controls
        private Button _btnTradeMode;
        private Button _btnCurAll;
        private Button _btnCurEx;
        private Button _btnCurChaos;
        private Button _btnCurDiv;
        private TextBlock _rightListCountText;
        private StackPanel _listingsContainer;
        private Button _btnLoadMore;

        // Footer controls
        private Button _leagueButton;
        private Border _statusDot;
        private TextBlock _footerStatusText;

        public OverlayWindow(DataRepository repo, Func<string> getWebBaseUrl)
        {
            _repo = repo;
            _getWebBaseUrl = getWebBaseUrl;

            Title = "ExilePulse Price & Waystone Overlay";
            Width = 824;
            Height = 640;
            MaxHeight = 680;
            SizeToContent = SizeToContent.Manual;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            ApplyDarkControlTemplates();
            BuildUi();

            _debounceTimer = new System.Windows.Threading.DispatcherTimer();
            _debounceTimer.Interval = TimeSpan.FromMilliseconds(460);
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
                else if (e.Key == Key.Enter && _currentItem != null && !_currentItem.IsWaystone)
                {
                    RunOverlayLiveTradeLookup();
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
                NativeMethods.SetClickThrough(hwnd, false);
            };
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        private void ApplyDarkControlTemplates()
        {
            try
            {
                const string xaml =
@"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='CheckBox'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <Border x:Name='box' Width='15' Height='15' CornerRadius='3' Background='#0B0E14' BorderBrush='#38445C' BorderThickness='1'>
            <TextBlock x:Name='chk' Text='✓' Foreground='#0A1018' FontSize='10.5' FontWeight='ExtraBold' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='box' Property='Background' Value='#38BDF8'/>
              <Setter TargetName='box' Property='BorderBrush' Value='#38BDF8'/>
              <Setter TargetName='chk' Property='Visibility' Value='Visible'/>
            </Trigger>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='box' Property='BorderBrush' Value='#7DD3FC'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='Slider'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Slider'>
          <Grid VerticalAlignment='Center' Height='16'>
            <Border Height='3' CornerRadius='1.5' Background='#252E40' VerticalAlignment='Center'/>
            <Track x:Name='PART_Track'>
              <Track.DecreaseRepeatButton>
                <RepeatButton Command='Slider.DecreaseLarge' Opacity='1'>
                  <RepeatButton.Template>
                    <ControlTemplate TargetType='RepeatButton'>
                      <Border Height='3' CornerRadius='1.5' Background='#2E8BC0' VerticalAlignment='Center'/>
                    </ControlTemplate>
                  </RepeatButton.Template>
                </RepeatButton>
              </Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton>
                <RepeatButton Command='Slider.IncreaseLarge' Opacity='0'/>
              </Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width='11' Height='11'>
                  <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                      <Ellipse Fill='#38BDF8' Stroke='#0D1118' StrokeThickness='1.5'/>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='6'/>
    <Setter Property='MinWidth' Value='6'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Grid Background='Transparent'>
            <Track x:Name='PART_Track' IsDirectionReversed='True'>
              <Track.Thumb>
                <Thumb>
                  <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                      <Border Background='#2A3448' CornerRadius='3' Margin='1,0,0,0'/>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
                ResourceDictionary rd = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(xaml);
                Resources.MergedDictionaries.Add(rd);
            }
            catch { }
        }

        private void BuildUi()
        {
            _rootBorder = new Border
            {
                Background = BrushFromHex(BgMain),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(10),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 20,
                    ShadowDepth = 4,
                    Opacity = 0.65
                }
            };

            Grid outerGrid = new Grid();
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // ================= 1. HEADER BAR =================
            Border headerBorder = new Border
            {
                Background = BrushFromHex(BgBar),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Padding = new Thickness(14, 9, 12, 8),
                Cursor = Cursors.SizeAll
            };
            headerBorder.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            Grid headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel headerLeft = new StackPanel();
            StackPanel titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _rarityDot = new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(2),
                Background = BrushFromHex(AccentGold),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(_rarityDot);

            _itemNameText = new TextBlock
            {
                Text = "ExilePulse",
                Foreground = BrushFromHex(AccentGold),
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(_itemNameText);

            _itemBaseText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex(TextSecondary),
                FontSize = 11.5,
                Margin = new Thickness(6, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(_itemBaseText);

            _headerTagsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(_headerTagsPanel);
            headerLeft.Children.Add(titleRow);

            _subMetaPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 4, 0, 0) };
            headerLeft.Children.Add(_subMetaPanel);

            Grid.SetColumn(headerLeft, 0);
            headerGrid.Children.Add(headerLeft);

            StackPanel headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _copyBpoButton = MakeCompactBtn("~b/o 복사", "#171C28", TextSecondary, BorderHair);
            _copyBpoButton.Margin = new Thickness(0, 0, 6, 0);
            _copyBpoButton.ToolTip = "현재 중앙가 기준 거래소 판매 태그(~b/o) 클립보드 복사";
            _copyBpoButton.Click += delegate
            {
                try
                {
                    Clipboard.SetText(_lastBpoTag);
                    SetStatus(AccentGreen, "판매 태그 복사됨: " + _lastBpoTag);
                }
                catch { }
            };
            headerRight.Children.Add(_copyBpoButton);

            _pinButton = MakeIconBtn("📌", "창 고정 (다른 곳 클릭해도 닫히지 않음)");
            _pinButton.Margin = new Thickness(0, 0, 4, 0);
            _pinButton.Click += delegate
            {
                _isPinned = !_isPinned;
                _pinButton.Foreground = BrushFromHex(_isPinned ? AccentCyan : TextMuted);
                _pinButton.BorderBrush = BrushFromHex(_isPinned ? AccentCyan : BorderHair);
                _pinButton.Background = BrushFromHex(_isPinned ? "#132436" : "#151923");
            };
            headerRight.Children.Add(_pinButton);

            Button closeBtn = MakeIconBtn("✕", "닫기 (ESC)");
            closeBtn.Click += delegate { Hide(); };
            headerRight.Children.Add(closeBtn);

            Grid.SetColumn(headerRight, 1);
            headerGrid.Children.Add(headerRight);
            headerBorder.Child = headerGrid;
            Grid.SetRow(headerBorder, 0);
            outerGrid.Children.Add(headerBorder);

            // ================= 2. TWO-COLUMN BODY =================
            Grid bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(452) }); // Left
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });    // Divider
            _rightColumnDef = new ColumnDefinition { Width = new GridLength(350) };              // Right
            bodyGrid.ColumnDefinitions.Add(_rightColumnDef);

            // ---------- LEFT COLUMN (Grid so bottom filters & re-search button NEVER clip!) ----------
            Grid leftCol = new Grid { Margin = new Thickness(12, 10, 12, 10) };
            leftCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Hero + Histogram
            leftCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Waystone banner
            leftCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 2: Scrollable Base+Mods
            leftCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 3: Basic + State Filters
            leftCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4: Re-search Button

            // A. Price Hero + Live Mini Histogram
            Grid heroGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });

            StackPanel heroPriceLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            StackPanel heroTopLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            _priceSourceLabel = new TextBlock
            {
                Text = "거래소",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 11,
                Margin = new Thickness(0, 0, 6, 4)
            };
            heroTopLine.Children.Add(_priceSourceLabel);

            _priceHeroText = new TextBlock
            {
                Text = "조회 중...",
                Foreground = BrushFromHex(TextPrimary),
                FontSize = 23,
                FontWeight = FontWeights.ExtraBold
            };
            heroTopLine.Children.Add(_priceHeroText);
            heroPriceLeft.Children.Add(heroTopLine);

            StackPanel heroSubLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            _listingsTotalText = new TextBlock
            {
                Text = "매물 확인 중",
                Foreground = BrushFromHex(TextSecondary),
                FontSize = 11
            };
            heroSubLine.Children.Add(_listingsTotalText);

            _priceSubText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 10.5,
                Margin = new Thickness(8, 0, 0, 0)
            };
            heroSubLine.Children.Add(_priceSubText);
            heroPriceLeft.Children.Add(heroSubLine);

            Grid.SetColumn(heroPriceLeft, 0);
            heroGrid.Children.Add(heroPriceLeft);

            // 6-bucket mini distribution histogram
            _histogramGrid = new Grid { Height = 52, VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetColumn(_histogramGrid, 1);
            heroGrid.Children.Add(_histogramGrid);

            Grid.SetRow(heroGrid, 0);
            leftCol.Children.Add(heroGrid);

            // B. Waystone danger banner (visible only on Waystones)
            _waystoneBanner = new Border
            {
                Background = BrushFromHex("#241419"),
                BorderBrush = BrushFromHex("#6B2632"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            StackPanel wsStack = new StackPanel();
            _waystoneBannerTitle = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, Foreground = BrushFromHex(AccentRed) };
            _waystoneBannerDesc = new TextBlock { FontSize = 10.5, Foreground = BrushFromHex("#D6DEEB"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            wsStack.Children.Add(_waystoneBannerTitle);
            wsStack.Children.Add(_waystoneBannerDesc);
            _waystoneBanner.Child = wsStack;
            Grid.SetRow(_waystoneBanner, 1);
            leftCol.Children.Add(_waystoneBanner);

            // C. Scrollable Base Stats + Option Filters
            _filtersScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(0, 0, 4, 0)
            };
            StackPanel filtersBody = new StackPanel();

            // Base Stats block
            _baseStatsSection = new Border
            {
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 6, 0, 6),
                Visibility = Visibility.Collapsed
            };
            StackPanel baseOuter = new StackPanel();
            baseOuter.Children.Add(BuildSectionHeader("▾ 기본 스탯", null,
                delegate { ToggleAllBaseStats(true); },
                delegate { ToggleAllBaseStats(false); },
                delegate { ScaleAllBaseStats(0.90); }));
            _baseStatsContainer = new StackPanel { Margin = new Thickness(0, 3, 0, 0) };
            baseOuter.Children.Add(_baseStatsContainer);
            _baseStatsSection.Child = baseOuter;
            filtersBody.Children.Add(_baseStatsSection);

            // Option Conditions block
            Border modsSection = new Border
            {
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 6, 0, 4)
            };
            StackPanel modsOuter = new StackPanel();
            _modsCountText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 10.5,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            modsOuter.Children.Add(BuildSectionHeader("▾ 옵션 조건", _modsCountText,
                delegate { SelectAllMods(true); },
                delegate { SelectAllMods(false); },
                delegate { ScaleCheckedMods(0.90); }));
            _modsContainer = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            modsOuter.Children.Add(_modsContainer);
            modsSection.Child = modsOuter;
            filtersBody.Children.Add(modsSection);

            _filtersScroll.Content = filtersBody;
            Grid.SetRow(_filtersScroll, 2);
            leftCol.Children.Add(_filtersScroll);

            // D. Compact Basic Conditions + State Filters Panel
            _basicFilterPanel = new Border
            {
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 7, 0, 7)
            };
            StackPanel basicStack = new StackPanel();

            // Row 1: Base / Rarity / Rune Sockets
            Grid r1 = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });

            _btnBaseMode = MakeFilterBoxButton("모든 베이스");
            _btnBaseMode.ToolTip = "클릭 시 [모든 베이스(슬롯)] ↔ [정확한 베이스] 전환";
            _btnBaseMode.Click += delegate
            {
                _exactBase = !_exactBase;
                RefreshBasicFilterLabels();
                ScheduleLiveLookup(200);
            };
            Grid.SetColumn(_btnBaseMode, 0);
            r1.Children.Add(_btnBaseMode);

            _btnRarityMode = MakeFilterBoxButton("희귀도: 비고유");
            _btnRarityMode.ToolTip = "클릭 시 희귀도 필터 전환 (비고유 / 희귀 / 마법 / 고유 / 모두)";
            _btnRarityMode.Click += delegate
            {
                if (_rarityMode == "nonunique") _rarityMode = "rare";
                else if (_rarityMode == "rare") _rarityMode = "magic";
                else if (_rarityMode == "magic") _rarityMode = "unique";
                else if (_rarityMode == "unique") _rarityMode = "any";
                else _rarityMode = "nonunique";
                RefreshBasicFilterLabels();
                ScheduleLiveLookup(200);
            };
            Grid.SetColumn(_btnRarityMode, 2);
            r1.Children.Add(_btnRarityMode);

            // Rune sockets stepper cell
            Border runeBox = new Border
            {
                Background = BrushFromHex(BgInput),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 4, 2)
            };
            Grid runeG = new Grid();
            runeG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            runeG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            runeG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _runeSocketText = new TextBlock
            {
                Text = "룬 홈: 무관",
                Foreground = BrushFromHex(TextSecondary),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_runeSocketText, 0);
            runeG.Children.Add(_runeSocketText);

            Button runeMinus = MakeTinyStepBtn("−");
            runeMinus.Click += delegate
            {
                if (_minRuneSockets > 0) { _minRuneSockets--; RefreshBasicFilterLabels(); ScheduleLiveLookup(250); }
            };
            Grid.SetColumn(runeMinus, 1);
            runeG.Children.Add(runeMinus);

            Button runePlus = MakeTinyStepBtn("+");
            runePlus.Click += delegate
            {
                if (_minRuneSockets < 4) { _minRuneSockets++; RefreshBasicFilterLabels(); ScheduleLiveLookup(250); }
            };
            Grid.SetColumn(runePlus, 2);
            runeG.Children.Add(runePlus);
            runeBox.Child = runeG;
            Grid.SetColumn(runeBox, 4);
            r1.Children.Add(runeBox);
            basicStack.Children.Add(r1);

            // Row 2: Item Level [min] [MAX] + Quality [min]
            Grid r2 = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });

            Border ilvlWrap = new Border
            {
                Background = BrushFromHex(BgInput),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 5, 2)
            };
            Grid ilvlG = new Grid();
            ilvlG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ilvlG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ilvlG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ilvlG.Children.Add(new TextBlock { Text = "아이템 레벨", Foreground = BrushFromHex(TextMuted), FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center });

            _ilvlMinBox = MakeNumericBox("", 34, "최소 iLvl");
            _ilvlMinBox.Margin = new Thickness(4, 0, 3, 0);
            _ilvlMinBox.TextChanged += delegate { if (!_suppressEvents) ScheduleLiveLookup(500); };
            Grid.SetColumn(_ilvlMinBox, 1);
            ilvlG.Children.Add(_ilvlMinBox);

            _ilvlMaxBox = MakeNumericBox("", 34, "MAX");
            _ilvlMaxBox.TextChanged += delegate { if (!_suppressEvents) ScheduleLiveLookup(500); };
            Grid.SetColumn(_ilvlMaxBox, 2);
            ilvlG.Children.Add(_ilvlMaxBox);
            ilvlWrap.Child = ilvlG;
            Grid.SetColumn(ilvlWrap, 0);
            r2.Children.Add(ilvlWrap);

            Border qualWrap = new Border
            {
                Background = BrushFromHex(BgInput),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 5, 2)
            };
            Grid qualG = new Grid();
            qualG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            qualG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            qualG.Children.Add(new TextBlock { Text = "퀄리티 %", Foreground = BrushFromHex(TextMuted), FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center });
            _qualMinBox = MakeNumericBox("", 36, "최소");
            _qualMinBox.TextChanged += delegate { if (!_suppressEvents) ScheduleLiveLookup(500); };
            Grid.SetColumn(_qualMinBox, 1);
            qualG.Children.Add(_qualMinBox);
            qualWrap.Child = qualG;
            Grid.SetColumn(qualWrap, 2);
            r2.Children.Add(qualWrap);
            basicStack.Children.Add(r2);

            // Row 3: State filter pills (Corrupted / Fractured / Desecrated / Mirrored)
            Grid r3 = new Grid();
            for (int ci = 0; ci < 4; ci++)
            {
                if (ci > 0) r3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
                r3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            _btnCorrupted = MakeStatePill("타락 무관");
            _btnCorrupted.Click += delegate { _filterCorrupted = CycleTriState(_filterCorrupted); RefreshBasicFilterLabels(); ScheduleLiveLookup(200); };
            Grid.SetColumn(_btnCorrupted, 0);
            r3.Children.Add(_btnCorrupted);

            _btnFractured = MakeStatePill("분열 무관");
            _btnFractured.Click += delegate { _filterFractured = CycleTriState(_filterFractured); RefreshBasicFilterLabels(); ScheduleLiveLookup(200); };
            Grid.SetColumn(_btnFractured, 2);
            r3.Children.Add(_btnFractured);

            _btnDesecrated = MakeStatePill("훼손 무관");
            _btnDesecrated.Click += delegate { _filterDesecrated = CycleTriState(_filterDesecrated); RefreshBasicFilterLabels(); ScheduleLiveLookup(200); };
            Grid.SetColumn(_btnDesecrated, 4);
            r3.Children.Add(_btnDesecrated);

            _btnMirrored = MakeStatePill("복제 무관");
            _btnMirrored.Click += delegate { _filterMirrored = CycleTriState(_filterMirrored); RefreshBasicFilterLabels(); ScheduleLiveLookup(200); };
            Grid.SetColumn(_btnMirrored, 6);
            r3.Children.Add(_btnMirrored);

            basicStack.Children.Add(r3);
            _basicFilterPanel.Child = basicStack;
            Grid.SetRow(_basicFilterPanel, 3);
            leftCol.Children.Add(_basicFilterPanel);

            // E. Primary Cyan-accented Re-search Button
            _btnResearch = new Button
            {
                Content = "↻  다시 검색",
                Height = 31,
                Background = BrushFromHex("#102234"),
                Foreground = BrushFromHex("#7DD3FC"),
                BorderBrush = BrushFromHex("#256FA0"),
                BorderThickness = new Thickness(1),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
            _btnResearch.Click += delegate
            {
                if (_debounceTimer != null) _debounceTimer.Stop();
                RunOverlayLiveTradeLookup();
            };
            Grid.SetRow(_btnResearch, 4);
            leftCol.Children.Add(_btnResearch);

            Grid.SetColumn(leftCol, 0);
            bodyGrid.Children.Add(leftCol);

            // ---------- VERTICAL DIVIDER ----------
            _verticalDivider = new Border
            {
                Width = 1,
                Background = BrushFromHex(BorderHair)
            };
            Grid.SetColumn(_verticalDivider, 1);
            bodyGrid.Children.Add(_verticalDivider);

            // ---------- RIGHT COLUMN (LIVE LISTINGS) ----------
            _rightColumnGrid = new Grid { Margin = new Thickness(11, 10, 12, 10) };
            _rightColumnGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Filter pills
            _rightColumnGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            _rightColumnGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // List
            _rightColumnGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Load more

            // Top Filter Strip: [즉시+직거래 ▾]   [전체][엑잘만][카오스만][디바인만]
            Grid rightTop = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _btnTradeMode = MakeCompactBtn("즉시+직거래 ▾", BgInput, TextPrimary, BorderHair);
            _btnTradeMode.HorizontalAlignment = HorizontalAlignment.Left;
            _btnTradeMode.ToolTip = "클릭 시 [즉시 구입 + 직거래] ↔ [즉시 구입만(수수료)] 전환";
            _btnTradeMode.Click += delegate
            {
                _instantBuyoutOnly = !_instantBuyoutOnly;
                RefreshRightFilterButtons();
                ScheduleLiveLookup(180);
            };
            Grid.SetColumn(_btnTradeMode, 0);
            rightTop.Children.Add(_btnTradeMode);

            StackPanel curPills = new StackPanel { Orientation = Orientation.Horizontal };
            _btnCurAll = MakeCurrencyPill("전체", "");
            _btnCurEx = MakeCurrencyPill("엑잘만", "exalted");
            _btnCurChaos = MakeCurrencyPill("카오스만", "chaos");
            _btnCurDiv = MakeCurrencyPill("디바인만", "divine");
            curPills.Children.Add(_btnCurAll);
            curPills.Children.Add(_btnCurEx);
            curPills.Children.Add(_btnCurChaos);
            curPills.Children.Add(_btnCurDiv);
            Grid.SetColumn(curPills, 1);
            rightTop.Children.Add(curPills);
            Grid.SetRow(rightTop, 0);
            _rightColumnGrid.Children.Add(rightTop);

            // Section sub-header
            Grid listHdr = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            listHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            listHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            listHdr.Children.Add(new TextBlock
            {
                Text = "매물 목록",
                Foreground = BrushFromHex(TextSecondary),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            });
            _rightListCountText = new TextBlock
            {
                Text = "마우스 올리면 옵션 상세",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 10
            };
            Grid.SetColumn(_rightListCountText, 1);
            listHdr.Children.Add(_rightListCountText);
            Grid.SetRow(listHdr, 1);
            _rightColumnGrid.Children.Add(listHdr);

            // Scrollable Listings List
            _listingsScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(0, 0, 3, 0)
            };
            _listingsContainer = new StackPanel();
            _listingsScroll.Content = _listingsContainer;
            Grid.SetRow(_listingsScroll, 2);
            _rightColumnGrid.Children.Add(_listingsScroll);

            // Load More Button
            _btnLoadMore = new Button
            {
                Content = "+ 10개 더 보기",
                Height = 29,
                Margin = new Thickness(0, 8, 0, 0),
                Background = BrushFromHex(BgCard),
                Foreground = BrushFromHex(TextSecondary),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            _btnLoadMore.Click += delegate { LoadMoreListings(); };
            Grid.SetRow(_btnLoadMore, 3);
            _rightColumnGrid.Children.Add(_btnLoadMore);

            Grid.SetColumn(_rightColumnGrid, 2);
            bodyGrid.Children.Add(_rightColumnGrid);

            Grid.SetRow(bodyGrid, 1);
            outerGrid.Children.Add(bodyGrid);

            // ================= 3. BOTTOM FOOTER BAR =================
            Border footerBorder = new Border
            {
                Background = BrushFromHex(BgBar),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(0, 0, 10, 10),
                Padding = new Thickness(12, 7, 12, 7)
            };
            Grid footGrid = new Grid();
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel footLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Button btnTradeKr = MakeFooterLinkBtn("↗ 거래소에서 열기");
            btnTradeKr.Click += delegate
            {
                if (_currentItem == null) return;
                OpenTradeSite(false);
            };
            footLeft.Children.Add(btnTradeKr);

            Button btnTradeEn = MakeFooterLinkBtn("🌐 영문 거래소");
            btnTradeEn.Margin = new Thickness(10, 0, 0, 0);
            btnTradeEn.Click += delegate
            {
                if (_currentItem == null) return;
                OpenTradeSite(true);
            };
            footLeft.Children.Add(btnTradeEn);

            Button btnWeb = MakeFooterLinkBtn("📊 웹 상세 분석");
            btnWeb.Margin = new Thickness(10, 0, 0, 0);
            btnWeb.Click += delegate
            {
                CaptureOverlaySnapshot();
                string baseUrl = _getWebBaseUrl != null ? _getWebBaseUrl() : "http://127.0.0.1:48290";
                string target = baseUrl;
                if (_currentItem != null && !string.IsNullOrEmpty(_currentItem.RawText))
                {
                    target = baseUrl.TrimEnd('/') + "/#from=overlay&t=" + DateTime.UtcNow.Ticks;
                }
                OpenUrl(target);
            };
            footLeft.Children.Add(btnWeb);
            Grid.SetColumn(footLeft, 0);
            footGrid.Children.Add(footLeft);

            // Center/Right status
            StackPanel statusWrap = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0)
            };
            _statusDot = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = BrushFromHex(AccentGreen),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusWrap.Children.Add(_statusDot);
            _footerStatusText = new TextBlock
            {
                Text = "준비 완료",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 260,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusWrap.Children.Add(_footerStatusText);
            Grid.SetColumn(statusWrap, 1);
            footGrid.Children.Add(statusWrap);

            _leagueButton = MakeCompactBtn("🏆 " + PriceEngine.GetLeagueDisplayLabel(_repo.GetActiveLeague()) + " ↻", "#1B1810", AccentGold, "#453A20");
            _leagueButton.ToolTip = "현재 검색 리그 (클릭 시 정복자들 / HC / 스탠다드 / 하드코어 전환)";
            _leagueButton.Click += delegate { CycleActiveLeague(); };
            Grid.SetColumn(_leagueButton, 2);
            footGrid.Children.Add(_leagueButton);

            footerBorder.Child = footGrid;
            Grid.SetRow(footerBorder, 2);
            outerGrid.Children.Add(footerBorder);

            _rootBorder.Child = outerGrid;
            Content = _rootBorder;

            RefreshRightFilterButtons();
        }

        private Grid BuildSectionHeader(string title, TextBlock extraLeft, Action onAll, Action onNone, Action onMinus10)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = BrushFromHex(TextSecondary),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            });
            if (extraLeft != null) left.Children.Add(extraLeft);
            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button bAll = MakeGhostActionBtn("전체 선택");
            bAll.Click += delegate { if (onAll != null) onAll(); };
            Button bNone = MakeGhostActionBtn("전체 해제");
            bNone.Margin = new Thickness(7, 0, 0, 0);
            bNone.Click += delegate { if (onNone != null) onNone(); };
            Button bM10 = MakeGhostActionBtn("-10%");
            bM10.Margin = new Thickness(7, 0, 0, 0);
            bM10.Click += delegate { if (onMinus10 != null) onMinus10(); };
            right.Children.Add(bAll);
            right.Children.Add(bNone);
            right.Children.Add(bM10);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        private Button MakeGhostActionBtn(string text)
        {
            return new Button
            {
                Content = text,
                Background = Brushes.Transparent,
                Foreground = BrushFromHex(TextMuted),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 0, 2, 0),
                FontSize = 10,
                Cursor = Cursors.Hand
            };
        }

        private Button MakeFooterLinkBtn(string text)
        {
            return new Button
            {
                Content = text,
                Background = Brushes.Transparent,
                Foreground = BrushFromHex(TextSecondary),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 1, 2, 1),
                FontSize = 10.5,
                Cursor = Cursors.Hand
            };
        }

        private Button MakeIconBtn(string text, string tip)
        {
            return new Button
            {
                Content = text,
                Width = 24,
                Height = 24,
                Background = BrushFromHex("#151923"),
                Foreground = BrushFromHex(TextMuted),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                FontSize = 11,
                Cursor = Cursors.Hand,
                ToolTip = tip
            };
        }

        private Button MakeCompactBtn(string text, string bg, string fg, string border)
        {
            return new Button
            {
                Content = text,
                Background = BrushFromHex(bg),
                Foreground = BrushFromHex(fg),
                BorderBrush = BrushFromHex(border),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
        }

        private Button MakeCurrencyPill(string label, string curValue)
        {
            Button btn = new Button
            {
                Content = label,
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(3, 0, 0, 0),
                Background = BrushFromHex(BgInput),
                Foreground = BrushFromHex(TextMuted),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                FontSize = 10,
                Cursor = Cursors.Hand
            };
            btn.Click += delegate
            {
                _currencyFilter = curValue;
                RefreshRightFilterButtons();
                ScheduleLiveLookup(180);
            };
            return btn;
        }

        private Button MakeFilterBoxButton(string text)
        {
            return new Button
            {
                Content = text,
                Height = 25,
                Background = BrushFromHex(BgInput),
                Foreground = BrushFromHex(TextPrimary),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                Padding = new Thickness(6, 0, 6, 0),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Cursor = Cursors.Hand
            };
        }

        private Button MakeStatePill(string text)
        {
            return new Button
            {
                Content = text,
                Height = 24,
                Background = BrushFromHex(BgInput),
                Foreground = BrushFromHex(TextMuted),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                FontSize = 10,
                Cursor = Cursors.Hand
            };
        }

        private Button MakeTinyStepBtn(string text)
        {
            return new Button
            {
                Content = text,
                Width = 18,
                Height = 18,
                Margin = new Thickness(2, 0, 0, 0),
                Background = BrushFromHex("#161B26"),
                Foreground = BrushFromHex(TextSecondary),
                BorderBrush = BrushFromHex(BorderHair),
                BorderThickness = new Thickness(1),
                FontSize = 10,
                Padding = new Thickness(0),
                Cursor = Cursors.Hand
            };
        }

        private TextBox MakeNumericBox(string text, double width, string tip)
        {
            return new TextBox
            {
                Text = text,
                Width = width,
                Height = 20,
                Background = BrushFromHex(BgInput),
                Foreground = BrushFromHex(TextPrimary),
                CaretBrush = BrushFromHex(AccentCyan),
                BorderBrush = BrushFromHex("#2A3244"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                HorizontalContentAlignment = HorizontalAlignment.Right,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(3, 0, 4, 0),
                ToolTip = tip
            };
        }

        private static bool? CycleTriState(bool? cur)
        {
            if (!cur.HasValue) return true;
            if (cur.Value) return false;
            return null;
        }

        private void SetStatus(string dotHex, string msg)
        {
            if (_statusDot != null) _statusDot.Background = BrushFromHex(dotHex);
            if (_footerStatusText != null) _footerStatusText.Text = msg;
        }

        private void RefreshRightFilterButtons()
        {
            if (_btnTradeMode != null)
            {
                _btnTradeMode.Content = _instantBuyoutOnly ? "즉시 구입만 ▾" : "즉시+직거래 ▾";
                _btnTradeMode.Foreground = BrushFromHex(_instantBuyoutOnly ? AccentGreen : TextPrimary);
                _btnTradeMode.BorderBrush = BrushFromHex(_instantBuyoutOnly ? "#245C3A" : BorderHair);
            }
            StyleCurPill(_btnCurAll, _currencyFilter == "");
            StyleCurPill(_btnCurEx, _currencyFilter == "exalted");
            StyleCurPill(_btnCurChaos, _currencyFilter == "chaos");
            StyleCurPill(_btnCurDiv, _currencyFilter == "divine");
        }

        private void StyleCurPill(Button btn, bool active)
        {
            if (btn == null) return;
            btn.Background = BrushFromHex(active ? "#12263A" : BgInput);
            btn.Foreground = BrushFromHex(active ? AccentCyan : TextMuted);
            btn.BorderBrush = BrushFromHex(active ? "#2B6A96" : BorderHair);
        }

        private void RefreshBasicFilterLabels()
        {
            if (_btnBaseMode != null)
            {
                string catOpt = PriceEngine.ResolveCategoryOption(_currentItem);
                string catLbl = PriceEngine.GetCategoryDisplayLabel(catOpt);
                string baseLbl = _exactBase && _currentItem != null && !string.IsNullOrEmpty(_currentItem.BaseType)
                    ? ("베이스: " + _currentItem.BaseType)
                    : ("유형: " + catLbl);
                _btnBaseMode.Content = baseLbl;
                _btnBaseMode.Foreground = BrushFromHex(_exactBase ? AccentCyan : TextPrimary);
                _btnBaseMode.BorderBrush = BrushFromHex(_exactBase ? "#2B6A96" : BorderHair);
            }
            if (_btnRarityMode != null)
            {
                string rLbl = _rarityMode == "unique" ? "희귀도: 고유"
                    : (_rarityMode == "rare" ? "희귀도: 희귀"
                    : (_rarityMode == "magic" ? "희귀도: 마법"
                    : (_rarityMode == "any" ? "희귀도: 모두" : "희귀도: 비고유")));
                _btnRarityMode.Content = rLbl;
            }
            if (_runeSocketText != null)
            {
                _runeSocketText.Text = _minRuneSockets > 0 ? ("룬 홈 " + _minRuneSockets + "+") : "룬 홈: 무관";
                _runeSocketText.Foreground = BrushFromHex(_minRuneSockets > 0 ? AccentPurple : TextSecondary);
            }
            StyleStatePill(_btnCorrupted, _filterCorrupted, "타락 무관", "타락만", "타락 아님", AccentRed);
            StyleStatePill(_btnFractured, _filterFractured, "분열 무관", "분열만", "분열 아님", "#D4A359");
            StyleStatePill(_btnDesecrated, _filterDesecrated, "훼손 무관", "훼손됨", "훼손 아님", AccentPurple);
            StyleStatePill(_btnMirrored, _filterMirrored, "복제 무관", "복제만", "복제 아님", AccentCyan);
        }

        private void StyleStatePill(Button btn, bool? val, string lblAny, string lblTrue, string lblFalse, string activeColor)
        {
            if (btn == null) return;
            if (!val.HasValue)
            {
                btn.Content = lblAny;
                btn.Background = BrushFromHex(BgInput);
                btn.Foreground = BrushFromHex(TextMuted);
                btn.BorderBrush = BrushFromHex(BorderHair);
            }
            else if (val.Value)
            {
                btn.Content = "● " + lblTrue;
                btn.Background = BrushFromHex("#1D192B");
                btn.Foreground = BrushFromHex(activeColor);
                btn.BorderBrush = BrushFromHex(activeColor);
            }
            else
            {
                btn.Content = "○ " + lblFalse;
                btn.Background = BrushFromHex("#131A26");
                btn.Foreground = BrushFromHex(TextSecondary);
                btn.BorderBrush = BrushFromHex("#3A4760");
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
            List<KeyValuePair<string, string>> leagues = PriceEngine.GetAvailableLeagues(true, false);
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
            ScheduleLiveLookup(100);
            SetStatus(AccentGold, "리그 변경됨 (" + leagues[idx].Value + ") — [↻ 다시 검색] 클릭 시 조회");
        }

        private static int? ParseOptionalInt(TextBox tb)
        {
            if (tb == null || string.IsNullOrWhiteSpace(tb.Text)) return null;
            int v;
            if (int.TryParse(tb.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > 0)
                return v;
            return null;
        }

        private TradeSearchOptions BuildCurrentSearchOptions()
        {
            TradeSearchOptions opts = new TradeSearchOptions();
            opts.ExactBase = _exactBase;
            opts.InstantBuyoutOnly = _instantBuyoutOnly;
            opts.CurrencyFilter = _currencyFilter ?? "";
            opts.RarityOverride = _rarityMode;
            opts.MinIlvl = ParseOptionalInt(_ilvlMinBox);
            opts.MaxIlvl = ParseOptionalInt(_ilvlMaxBox);
            opts.MinQuality = ParseOptionalInt(_qualMinBox);
            opts.MinRuneSockets = _minRuneSockets > 0 ? (int?)_minRuneSockets : null;

            if (_useArmour && _minArmour > 0) opts.MinArmour = _minArmour;
            if (_useEvasion && _minEvasion > 0) opts.MinEvasion = _minEvasion;
            if (_useEnergyShield && _minEnergyShield > 0) opts.MinEnergyShield = _minEnergyShield;
            if (_useDps && _minDps > 0) opts.MinDps = _minDps;

            opts.Corrupted = _filterCorrupted;
            opts.Fractured = _filterFractured;
            opts.Desecrated = _filterDesecrated;
            opts.Mirrored = _filterMirrored;

            opts.UsePseudoManualControl = true;
            opts.UsePseudoEleRes = _hasEleResPseudo && _useEleResPseudo;
            opts.MinPseudoEleRes = _minEleResPseudo;
            opts.UsePseudoLife = _hasLifePseudo && _useLifePseudo;
            opts.MinPseudoLife = _minLifePseudo;
            return opts;
        }

        private void OpenTradeSite(bool forceEnglish)
        {
            if (_currentItem == null) return;
            ParsedItem itemSnap = _currentItem;
            TradeSearchOptions optsSnap = BuildCurrentSearchOptions();
            string lg = _repo.GetActiveLeague();
            SetStatus(AccentCyan, forceEnglish ? "영문 공식 거래소 여는 중..." : "현재 필터 조건으로 한국 거래소 여는 중...");

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string directUrl = PriceEngine.BuildDirectTradeUrl(itemSnap, lg, optsSnap, true, forceEnglish);
                OpenUrl(directUrl);
            });
        }

        public void ShowForItem(ParsedItem item, int screenX, int screenY)
        {
            if (item == null) return;
            _currentItem = item;
            _suppressEvents = true;

            // Reset per-item filters sensibly
            _exactBase = false;
            _filterCorrupted = null;
            _filterFractured = null;
            _filterDesecrated = null;
            _filterMirrored = null;
            _minRuneSockets = 0;
            _rarityMode = (item.Rarity == "Unique") ? "unique" : ((item.Rarity == "Currency" || item.Rarity == "Normal") ? "any" : "nonunique");
            if (_ilvlMinBox != null) _ilvlMinBox.Text = "";
            if (_ilvlMaxBox != null) _ilvlMaxBox.Text = "";
            if (_qualMinBox != null) _qualMinBox.Text = "";

            // Base stats init (auto-enable DPS on high-DPS rare weapons, keep Armour/ES/EV unchecked by default for broader matches)
            _minArmour = item.Armour;
            _minEvasion = item.Evasion;
            _minEnergyShield = item.EnergyShield;
            _minDps = item.Dps;
            _useArmour = false;
            _useEvasion = false;
            _useEnergyShield = false;
            _useDps = (item.Rarity != "Unique" && item.Dps >= 200);

            // Compute pseudo sums (Elemental Resistance total & Maximum Life total)
            InitPseudoSums(item);

            // Layout width: 2-column for normal items, single compact column for Waystones
            bool isWs = item.IsWaystone;
            Width = isWs ? 500 : 824;
            if (isWs)
            {
                SizeToContent = SizeToContent.Height;
                Height = double.NaN;
            }
            else
            {
                SizeToContent = SizeToContent.Manual;
                Height = 640;
            }
            _rightColumnDef.Width = isWs ? new GridLength(0) : new GridLength(350);
            _verticalDivider.Visibility = isWs ? Visibility.Collapsed : Visibility.Visible;
            _rightColumnGrid.Visibility = isWs ? Visibility.Collapsed : Visibility.Visible;
            _basicFilterPanel.Visibility = isWs ? Visibility.Collapsed : Visibility.Visible;
            _btnResearch.Visibility = isWs ? Visibility.Collapsed : Visibility.Visible;

            RenderHeader(item);
            RenderBaseStats();
            RenderModsList();
            if (_filtersScroll != null) _filtersScroll.ScrollToTop();
            if (_listingsScroll != null) _listingsScroll.ScrollToTop();
            RefreshBasicFilterLabels();
            RefreshRightFilterButtons();
            RefreshLeagueButtonLabel();
            SetResearchButtonState(false, false);

            _allResultIds = new List<string>();
            _loadedListings = new List<Dictionary<string, object>>();
            _loadedExPrices = new List<double>();
            _activeQueryId = "";
            _activeOrigin = "";
            _totalMatches = 0;
            _btnLoadMore.Visibility = Visibility.Collapsed;

            _suppressEvents = false;

            RecalculateLocalEstimate();

            // Position smartly near cursor inside current monitor work area
            UpdateLayout();
            double workLeft = SystemParameters.VirtualScreenLeft;
            double workTop = SystemParameters.VirtualScreenTop;
            double workRight = workLeft + SystemParameters.VirtualScreenWidth;
            double workBottom = workTop + SystemParameters.VirtualScreenHeight;
            double winW = Width;
            double winH = Math.Min(MaxHeight, ActualHeight > 120 ? ActualHeight : 580);

            double targetX = screenX + 20;
            double targetY = screenY - 70;
            if (targetX + winW > workRight - 12) targetX = screenX - winW - 20;
            if (targetX < workLeft + 12) targetX = workLeft + 12;
            if (targetY + winH > workBottom - 16) targetY = workBottom - winH - 16;
            if (targetY < workTop + 12) targetY = workTop + 12;

            Left = targetX;
            Top = targetY;

            _shownAtUtc = DateTime.UtcNow;
            if (!IsVisible) Show();
            Activate();

            if (!isWs)
            {
                _liveLookupGen++;
                double catalogUnitEx;
                if (PriceEngine.TryLookupCatalogUnitEx(item, _repo, out catalogUnitEx))
                {
                    double totalEx = catalogUnitEx * Math.Max(1, item.StackSize);
                    double divRate = (_repo.Currencies != null && _repo.Currencies.divineToExalted > 0) ? _repo.Currencies.divineToExalted : 200.0;
                    string pMain, pSub;
                    PriceEngine.FormatCurrency(totalEx, divRate, out pMain, out pSub);
                    _priceSourceLabel.Text = "시세표";
                    _priceHeroText.Text = pMain;
                    _priceSubText.Text = pSub;
                    _listingsTotalText.Text = item.StackSize > 1
                        ? string.Format("개당 {0:0.#} Ex × {1:N0}개", catalogUnitEx, item.StackSize)
                        : "poe.ninja 실시간 시세표";
                    _lastBpoTag = BuildBpoTag(totalEx, divRate);
                    _listingsContainer.Children.Clear();
                    _listingsContainer.Children.Add(new TextBlock
                    {
                        Text = "화폐·룬·조각은 poe.ninja 환율로 즉시 계산됩니다.\n거래소 실매물 확인은 하단 [↻ 다시 검색] 또는 [거래소에서 열기]를 이용하세요.",
                        Foreground = BrushFromHex(TextMuted),
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(4, 10, 4, 0)
                    });
                    RenderHistogram(new List<double>());
                    SetStatus(AccentGreen, "화폐/재료 실시간 시세 표시 완료");
                    CaptureOverlaySnapshot();
                }
                else
                {
                    RunOverlayLiveTradeLookup();
                }
            }
        }

        private void InitPseudoSums(ParsedItem item)
        {
            _hasEleResPseudo = false;
            _useEleResPseudo = false;
            _minEleResPseudo = 0;
            _origEleResPseudo = 0;

            _hasLifePseudo = false;
            _useLifePseudo = false;
            _minLifePseudo = 0;
            _origLifePseudo = 0;

            if (item == null || item.IsWaystone || item.Rarity == "Unique" || item.Rarity == "Currency" || item.Rarity == "Normal")
                return;

            double sumRes = 0;
            int resLines = 0;
            List<ParsedMod> resMods = new List<ParsedMod>();

            double sumLife = 0;
            List<ParsedMod> lifeMods = new List<ParsedMod>();

            foreach (ParsedMod m in item.Mods)
            {
                if (!m.HasNumericValue || m.OriginalValue <= 0) continue;
                string t = m.Text ?? "";
                if (m.RuleId == "all_res" || t.IndexOf("모든 원소 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("all Elemental Resistances", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sumRes += m.OriginalValue * 3.0;
                    resLines++;
                    resMods.Add(m);
                }
                else if (t.IndexOf("화염 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Fire Resistance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         t.IndexOf("냉기 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Cold Resistance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         t.IndexOf("번개 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Lightning Resistance", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sumRes += m.OriginalValue;
                    resLines++;
                    resMods.Add(m);
                }

                if (m.RuleId == "life" ||
                    t.IndexOf("생명력 최대치", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("최대 생명력", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("to maximum Life", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (t.IndexOf("%", StringComparison.Ordinal) < 0)
                    {
                        sumLife += m.OriginalValue;
                        lifeMods.Add(m);
                    }
                }
            }

            if (sumRes >= 15)
            {
                _hasEleResPseudo = true;
                _origEleResPseudo = sumRes;
                _minEleResPseudo = Math.Floor(sumRes * 0.9);
                // Auto-enable pseudo Ele Res & uncheck individual res lines when 2+ ele res mods exist
                if (resLines >= 2)
                {
                    _useEleResPseudo = true;
                    foreach (ParsedMod rm in resMods) rm.Enabled = false;
                }
            }

            if (sumLife >= 25)
            {
                _hasLifePseudo = true;
                _origLifePseudo = sumLife;
                _minLifePseudo = Math.Floor(sumLife * 0.9);
                // Auto-enable pseudo Life if any flat life mod was enabled, unchecking individual flat life mod to avoid duplicate filter
                bool anyLifeEnabled = false;
                foreach (ParsedMod lm in lifeMods) { if (lm.Enabled) anyLifeEnabled = true; }
                if (anyLifeEnabled)
                {
                    _useLifePseudo = true;
                    foreach (ParsedMod lm in lifeMods) lm.Enabled = false;
                }
            }
        }

        private void RenderHeader(ParsedItem item)
        {
            string rarityColor = AccentGold;
            if (item.Rarity == "Unique") rarityColor = "#EA863C";
            else if (item.Rarity == "Magic") rarityColor = "#7CA6FF";
            else if (item.Rarity == "Currency") rarityColor = "#D8B878";
            else if (item.Rarity == "Normal") rarityColor = "#CBD5E1";

            _rarityDot.Background = BrushFromHex(rarityColor);
            _itemNameText.Text = item.Name;
            _itemNameText.Foreground = BrushFromHex(rarityColor);
            _itemBaseText.Text = (!string.IsNullOrEmpty(item.BaseType) && !string.Equals(item.BaseType, item.Name, StringComparison.OrdinalIgnoreCase))
                ? ("·  " + item.BaseType)
                : "";

            _headerTagsPanel.Children.Clear();
            if (item.Fractured) _headerTagsPanel.Children.Add(MakeMiniTag("분열", "#2B2214", "#D4A359"));
            if (item.Desecrated) _headerTagsPanel.Children.Add(MakeMiniTag("훼손", "#231936", AccentPurple));
            if (item.Corrupted) _headerTagsPanel.Children.Add(MakeMiniTag("타락", "#2E151B", AccentRed));
            if (item.Mirrored) _headerTagsPanel.Children.Add(MakeMiniTag("복제", "#132638", AccentCyan));

            _subMetaPanel.Children.Clear();
            if (item.ItemLevel > 0) _subMetaPanel.Children.Add(MakeMetaText("iLvl ", item.ItemLevel.ToString(CultureInfo.InvariantCulture)));
            if (item.Quality > 0) _subMetaPanel.Children.Add(MakeMetaText("퀄리티 ", "+" + item.Quality + "%"));
            if (item.RuneSockets > 0) _subMetaPanel.Children.Add(MakeMetaText("룬 홈 ", item.RuneSockets.ToString(CultureInfo.InvariantCulture)));
            if (item.StackSize > 1) _subMetaPanel.Children.Add(MakeMetaText("수량 ", item.StackSize.ToString("N0", CultureInfo.InvariantCulture) + "개"));

            if (item.IsWaystone)
            {
                if (item.WaystoneTier > 0) _subMetaPanel.Children.Add(MakeMetaText("티어 ", "T" + item.WaystoneTier));
                if (item.WaystoneDropPct > 0) _subMetaPanel.Children.Add(MakeMetaText("드랍 ", "+" + item.WaystoneDropPct + "%"));
            }
            else if (item.Rarity == "Rare" || item.Rarity == "Magic")
            {
                int maxEach = item.Rarity == "Magic" ? 1 : 3;
                int openPre = Math.Max(0, maxEach - item.PrefixCount);
                int openSuf = Math.Max(0, maxEach - item.SuffixCount);
                string slotColor = (openPre > 0 || openSuf > 0) ? AccentGold : TextMuted;
                _subMetaPanel.Children.Add(MakeMiniTag(string.Format("빈 접두 {0} · 빈 접미 {1}", openPre, openSuf), "#191E2A", slotColor));
            }
        }

        private Border MakeMiniTag(string text, string bg, string fg)
        {
            Border b = new Border
            {
                Background = BrushFromHex(bg),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            b.Child = new TextBlock
            {
                Text = text,
                Foreground = BrushFromHex(fg),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold
            };
            return b;
        }

        private StackPanel MakeMetaText(string key, string val)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
            sp.Children.Add(new TextBlock { Text = key, Foreground = BrushFromHex(TextMuted), FontSize = 10.5 });
            sp.Children.Add(new TextBlock { Text = val, Foreground = BrushFromHex(TextPrimary), FontSize = 10.5, FontWeight = FontWeights.SemiBold });
            return sp;
        }

        private void RenderBaseStats()
        {
            _baseStatsContainer.Children.Clear();
            if (_currentItem == null || _currentItem.IsWaystone)
            {
                _baseStatsSection.Visibility = Visibility.Collapsed;
                return;
            }

            int count = 0;
            if (_currentItem.Armour > 0)
            {
                _baseStatsContainer.Children.Add(BuildBaseStatRow("방어도 " + _currentItem.Armour, _useArmour, _minArmour,
                    delegate(bool chk) { _useArmour = chk; ScheduleLiveLookup(260); },
                    delegate(int v) { _minArmour = v; if (_useArmour) ScheduleLiveLookup(420); }));
                count++;
            }
            if (_currentItem.Evasion > 0)
            {
                _baseStatsContainer.Children.Add(BuildBaseStatRow("회피 " + _currentItem.Evasion, _useEvasion, _minEvasion,
                    delegate(bool chk) { _useEvasion = chk; ScheduleLiveLookup(260); },
                    delegate(int v) { _minEvasion = v; if (_useEvasion) ScheduleLiveLookup(420); }));
                count++;
            }
            if (_currentItem.EnergyShield > 0)
            {
                _baseStatsContainer.Children.Add(BuildBaseStatRow("에너지 보호막 " + _currentItem.EnergyShield, _useEnergyShield, _minEnergyShield,
                    delegate(bool chk) { _useEnergyShield = chk; ScheduleLiveLookup(260); },
                    delegate(int v) { _minEnergyShield = v; if (_useEnergyShield) ScheduleLiveLookup(420); }));
                count++;
            }
            if (_currentItem.Dps > 0)
            {
                _baseStatsContainer.Children.Add(BuildBaseStatRow("무기 DPS " + _currentItem.Dps, _useDps, _minDps,
                    delegate(bool chk) { _useDps = chk; ScheduleLiveLookup(260); },
                    delegate(int v) { _minDps = v; if (_useDps) ScheduleLiveLookup(420); }));
                count++;
            }

            _baseStatsSection.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private Border BuildBaseStatRow(string label, bool isChecked, int val, Action<bool> onCheck, Action<int> onVal)
        {
            Border row = new Border
            {
                Background = BrushFromHex(isChecked ? "#171D2A" : "Transparent"),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 3, 4, 3),
                Margin = new Thickness(0, 1, 0, 1)
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            CheckBox cb = new CheckBox
            {
                IsChecked = isChecked,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            TextBlock lbl = new TextBlock
            {
                Text = label,
                Foreground = BrushFromHex(isChecked ? TextPrimary : TextSecondary),
                FontSize = 11.5,
                FontWeight = isChecked ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBox minBox = MakeNumericBox(val.ToString(CultureInfo.InvariantCulture), 48, "최소 스탯");
            TextBlock maxLbl = new TextBlock
            {
                Text = "MAX",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 10,
                Width = 34,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };

            cb.Checked += delegate
            {
                row.Background = BrushFromHex("#171D2A");
                lbl.Foreground = BrushFromHex(TextPrimary);
                lbl.FontWeight = FontWeights.SemiBold;
                if (!_suppressEvents) onCheck(true);
            };
            cb.Unchecked += delegate
            {
                row.Background = Brushes.Transparent;
                lbl.Foreground = BrushFromHex(TextSecondary);
                lbl.FontWeight = FontWeights.Normal;
                if (!_suppressEvents) onCheck(false);
            };
            minBox.TextChanged += delegate
            {
                if (_suppressEvents) return;
                int parsed;
                if (int.TryParse(minBox.Text.Trim(), out parsed) && parsed >= 0) onVal(parsed);
            };

            Grid.SetColumn(cb, 0);
            Grid.SetColumn(lbl, 1);
            Grid.SetColumn(minBox, 2);
            Grid.SetColumn(maxLbl, 3);
            g.Children.Add(cb);
            g.Children.Add(lbl);
            g.Children.Add(minBox);
            g.Children.Add(maxLbl);
            row.Child = g;
            return row;
        }

        private void ToggleAllBaseStats(bool enable)
        {
            if (_currentItem == null) return;
            _useArmour = enable && _currentItem.Armour > 0;
            _useEvasion = enable && _currentItem.Evasion > 0;
            _useEnergyShield = enable && _currentItem.EnergyShield > 0;
            _useDps = enable && _currentItem.Dps > 0;
            RenderBaseStats();
            ScheduleLiveLookup(220);
        }

        private void ScaleAllBaseStats(double factor)
        {
            if (_currentItem == null) return;
            if (_currentItem.Armour > 0) _minArmour = (int)Math.Floor(_currentItem.Armour * factor);
            if (_currentItem.Evasion > 0) _minEvasion = (int)Math.Floor(_currentItem.Evasion * factor);
            if (_currentItem.EnergyShield > 0) _minEnergyShield = (int)Math.Floor(_currentItem.EnergyShield * factor);
            if (_currentItem.Dps > 0) _minDps = (int)Math.Floor(_currentItem.Dps * factor);
            RenderBaseStats();
            ScheduleLiveLookup(220);
        }

        private void RenderModsList()
        {
            _modsContainer.Children.Clear();
            if (_currentItem == null) return;

            // 1) Pseudo (합산) rows first — crisp cyan badge just like modern pro trade UI
            if (!_currentItem.IsWaystone)
            {
                if (_hasEleResPseudo)
                {
                    _modsContainer.Children.Add(BuildPseudoModRow(
                        "원소 저항력 총 +" + Math.Round(_origEleResPseudo) + "%",
                        _useEleResPseudo,
                        _minEleResPseudo,
                        delegate(bool chk)
                        {
                            _useEleResPseudo = chk;
                            if (chk)
                            {
                                foreach (ParsedMod m in _currentItem.Mods)
                                {
                                    string t = m.Text ?? "";
                                    if (m.RuleId == "all_res" || t.Contains("화염 저항") || t.Contains("냉기 저항") || t.Contains("번개 저항") || t.Contains("모든 원소 저항") ||
                                        t.IndexOf("Elemental Resistances", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        t.IndexOf("Fire Resistance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        t.IndexOf("Cold Resistance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        t.IndexOf("Lightning Resistance", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        m.Enabled = false;
                                    }
                                }
                                RenderModsList();
                            }
                            UpdateModsCountLabel();
                            ScheduleLiveLookup(240);
                        },
                        delegate(double v)
                        {
                            _minEleResPseudo = v;
                            if (_useEleResPseudo) ScheduleLiveLookup(420);
                        }));
                }

                if (_hasLifePseudo)
                {
                    _modsContainer.Children.Add(BuildPseudoModRow(
                        "생명력 최대치 총 +" + Math.Round(_origLifePseudo),
                        _useLifePseudo,
                        _minLifePseudo,
                        delegate(bool chk)
                        {
                            _useLifePseudo = chk;
                            if (chk)
                            {
                                foreach (ParsedMod m in _currentItem.Mods)
                                {
                                    string t = m.Text ?? "";
                                    if ((m.RuleId == "life" || t.Contains("생명력 최대치") || t.Contains("최대 생명력") || t.IndexOf("to maximum Life", StringComparison.OrdinalIgnoreCase) >= 0) && !t.Contains("%"))
                                    {
                                        m.Enabled = false;
                                    }
                                }
                                RenderModsList();
                            }
                            UpdateModsCountLabel();
                            ScheduleLiveLookup(240);
                        },
                        delegate(double v)
                        {
                            _minLifePseudo = v;
                            if (_useLifePseudo) ScheduleLiveLookup(420);
                        }));
                }
            }

            if (_currentItem.Mods.Count == 0)
            {
                _modsContainer.Children.Add(new TextBlock
                {
                    Text = "표시할 속성 옵션이 없습니다 (화폐 / 일반 베이스).",
                    Foreground = BrushFromHex(TextMuted),
                    FontSize = 11,
                    Margin = new Thickness(4, 6, 4, 6)
                });
                UpdateModsCountLabel();
                return;
            }

            foreach (ParsedMod mod in _currentItem.Mods)
            {
                _modsContainer.Children.Add(BuildModRow(mod));
            }

            UpdateModsCountLabel();
        }

        private Border BuildPseudoModRow(string label, bool isChecked, double minVal, Action<bool> onCheck, Action<double> onMinChanged)
        {
            Border row = new Border
            {
                Background = BrushFromHex(isChecked ? "#142030" : "Transparent"),
                BorderBrush = BrushFromHex(isChecked ? "#1F3B57" : "Transparent"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 4, 5, 4),
                Margin = new Thickness(0, 1, 0, 2)
            };

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            CheckBox cb = new CheckBox { IsChecked = isChecked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            Border badge = new Border
            {
                Background = BrushFromHex("#14334D"),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.Child = new TextBlock { Text = "합산", Foreground = BrushFromHex(AccentCyan), FontSize = 9.5, FontWeight = FontWeights.Bold };

            TextBlock txt = new TextBlock
            {
                Text = label,
                Foreground = BrushFromHex(isChecked ? "#E0F2FE" : TextSecondary),
                FontSize = 11.5,
                FontWeight = isChecked ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            TextBox minBox = MakeNumericBox(Math.Round(minVal).ToString(CultureInfo.InvariantCulture), 44, "최소 합산 수치");
            TextBlock maxLbl = new TextBlock
            {
                Text = "MAX",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 10,
                Width = 36,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };

            cb.Checked += delegate { if (!_suppressEvents) onCheck(true); };
            cb.Unchecked += delegate { if (!_suppressEvents) onCheck(false); };
            minBox.TextChanged += delegate
            {
                if (_suppressEvents) return;
                double v;
                if (double.TryParse(minBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 0)
                    onMinChanged(v);
            };

            Grid.SetColumn(cb, 0);
            Grid.SetColumn(badge, 1);
            Grid.SetColumn(txt, 2);
            Grid.SetColumn(minBox, 3);
            Grid.SetColumn(maxLbl, 4);
            g.Children.Add(cb);
            g.Children.Add(badge);
            g.Children.Add(txt);
            g.Children.Add(minBox);
            g.Children.Add(maxLbl);
            row.Child = g;
            return row;
        }

        private Border BuildModRow(ParsedMod mod)
        {
            bool isWaystone = _currentItem != null && _currentItem.IsWaystone;
            bool active = mod.Enabled;

            string rowBg = "Transparent";
            string rowBorder = "Transparent";
            if (isWaystone && mod.DangerLevel == "fatal") { rowBg = "#27141A"; rowBorder = "#6E2331"; }
            else if (isWaystone && mod.DangerLevel == "warn") { rowBg = "#261E13"; rowBorder = "#614A20"; }
            else if (active) { rowBg = "#161C28"; rowBorder = "#232D42"; }

            Border row = new Border
            {
                Background = BrushFromHex(rowBg),
                BorderBrush = BrushFromHex(rowBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 4, 5, 4),
                Margin = new Thickness(0, 1, 0, 2)
            };

            StackPanel outer = new StackPanel();

            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // checkbox
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // tag pill
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // text
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // tier badge
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // min box
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // max box

            CheckBox cb = new CheckBox
            {
                IsChecked = mod.Enabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Visibility = isWaystone ? Visibility.Collapsed : Visibility.Visible
            };
            Grid.SetColumn(cb, 0);
            top.Children.Add(cb);

            // Optional source pill (분열 / 훼손 / 고정 / 룬)
            Border pill = BuildModSourcePill(mod);
            if (pill != null)
            {
                Grid.SetColumn(pill, 1);
                top.Children.Add(pill);
            }

            string textColor = active ? TextPrimary : TextSecondary;
            if (mod.IsFractured) textColor = "#E5C07B";
            else if (mod.IsDesecrated) textColor = "#C4B5FD";
            else if (isWaystone && mod.DangerLevel == "fatal") textColor = AccentRed;
            else if (isWaystone && mod.DangerLevel == "warn") textColor = AccentGold;

            TextBlock modText = new TextBlock
            {
                Text = mod.Text,
                Foreground = BrushFromHex(textColor),
                FontSize = 11.2,
                FontWeight = active ? FontWeights.Medium : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(modText, 2);
            top.Children.Add(modText);

            // Tier badge (T1 ★ gold, T2 cyan, etc.)
            if (!isWaystone && !string.IsNullOrEmpty(mod.TierLabel) && mod.TierLabel != "고정" && mod.TierLabel != "유니크" && mod.TierLabel != "-")
            {
                bool isT1 = mod.TierLabel == "T1";
                bool isT2 = mod.TierLabel == "T2";
                Border tb = new Border
                {
                    Background = BrushFromHex(isT1 ? "#2B2412" : (isT2 ? "#132638" : "#181E2B")),
                    BorderBrush = BrushFromHex(isT1 ? "#705922" : "Transparent"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 1, 4, 1),
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                tb.Child = new TextBlock
                {
                    Text = isT1 ? "T1 ★" : mod.TierLabel,
                    Foreground = BrushFromHex(isT1 ? AccentGold : (isT2 ? AccentCyan : TextMuted)),
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold
                };
                Grid.SetColumn(tb, 3);
                top.Children.Add(tb);
            }
            else if (isWaystone && !string.IsNullOrEmpty(mod.DangerLevel) && mod.DangerLevel != "safe")
            {
                Border db = new Border
                {
                    Background = BrushFromHex(mod.DangerLevel == "fatal" ? "#4A1822" : "#3E2F14"),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(5, 1, 5, 1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                db.Child = new TextBlock
                {
                    Text = mod.DangerLevel == "fatal" ? "치명" : "주의",
                    Foreground = BrushFromHex(mod.DangerLevel == "fatal" ? AccentRed : AccentGold),
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold
                };
                Grid.SetColumn(db, 3);
                top.Children.Add(db);
            }

            TextBox minBox = null;
            TextBox maxBox = null;
            Slider miniSlider = null;

            if (!isWaystone && mod.HasNumericValue)
            {
                minBox = MakeNumericBox(FormatNum(mod.MinValue), 44, "최소 수치 (비우면 조건 없음)");
                Grid.SetColumn(minBox, 4);
                top.Children.Add(minBox);

                maxBox = MakeNumericBox(mod.MaxValue.HasValue ? FormatNum(mod.MaxValue.Value) : "MAX", 40, "최대 수치 (비우면 MAX 무제한)");
                maxBox.Margin = new Thickness(3, 0, 0, 0);
                if (!mod.MaxValue.HasValue)
                {
                    maxBox.Foreground = BrushFromHex(TextMuted);
                    maxBox.HorizontalContentAlignment = HorizontalAlignment.Center;
                }
                maxBox.GotFocus += delegate
                {
                    if (string.Equals(maxBox.Text.Trim(), "MAX", StringComparison.OrdinalIgnoreCase))
                    {
                        _suppressEvents = true;
                        maxBox.Text = "";
                        maxBox.Foreground = BrushFromHex(TextPrimary);
                        maxBox.HorizontalContentAlignment = HorizontalAlignment.Right;
                        _suppressEvents = false;
                    }
                };
                maxBox.LostFocus += delegate
                {
                    if (string.IsNullOrWhiteSpace(maxBox.Text))
                    {
                        _suppressEvents = true;
                        maxBox.Text = "MAX";
                        maxBox.Foreground = BrushFromHex(TextMuted);
                        maxBox.HorizontalContentAlignment = HorizontalAlignment.Center;
                        _suppressEvents = false;
                    }
                };
                Grid.SetColumn(maxBox, 5);
                top.Children.Add(maxBox);
            }

            outer.Children.Add(top);

            // Slim roll range bar underneath checked numeric mods (just like screenshot's `80 ──●── 99`!)
            Grid rangeRow = null;
            if (!isWaystone && mod.HasNumericValue)
            {
                double rMin = mod.RollMin > 0 && mod.RollMax > mod.RollMin ? mod.RollMin : mod.SliderMin;
                double rMax = mod.RollMax > rMin ? mod.RollMax : mod.SliderMax;
                if (rMax <= rMin) rMax = rMin + 10;

                rangeRow = new Grid
                {
                    Margin = new Thickness(22, 3, 2, 0),
                    Visibility = mod.Enabled ? Visibility.Visible : Visibility.Collapsed
                };
                rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rangeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                rangeRow.Children.Add(new TextBlock
                {
                    Text = FormatNum(rMin),
                    Foreground = BrushFromHex(TextMuted),
                    FontSize = 9.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });

                miniSlider = new Slider
                {
                    Minimum = rMin,
                    Maximum = Math.Max(rMax, mod.MinValue),
                    Value = Math.Max(rMin, Math.Min(Math.Max(rMax, mod.MinValue), mod.MinValue)),
                    IsSnapToTickEnabled = true,
                    TickFrequency = (rMax - rMin) <= 20 ? 0.5 : 1,
                    VerticalAlignment = VerticalAlignment.Center,
                    Height = 16
                };
                Grid.SetColumn(miniSlider, 1);
                rangeRow.Children.Add(miniSlider);

                TextBlock maxRollLbl = new TextBlock
                {
                    Text = FormatNum(rMax),
                    Foreground = BrushFromHex(TextMuted),
                    FontSize = 9.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                Grid.SetColumn(maxRollLbl, 2);
                rangeRow.Children.Add(maxRollLbl);
                outer.Children.Add(rangeRow);

                miniSlider.ValueChanged += delegate
                {
                    if (_suppressEvents) return;
                    mod.MinValue = Math.Round(miniSlider.Value * 10.0) / 10.0;
                    _suppressEvents = true;
                    if (minBox != null) minBox.Text = FormatNum(mod.MinValue);
                    _suppressEvents = false;
                    RecalculateLocalEstimate();
                    if (mod.Enabled) ScheduleLiveLookup(420);
                };
            }

            if (minBox != null)
            {
                minBox.TextChanged += delegate
                {
                    if (_suppressEvents) return;
                    double v;
                    if (double.TryParse(minBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 0)
                    {
                        mod.MinValue = v;
                        if (miniSlider != null)
                        {
                            _suppressEvents = true;
                            if (v > miniSlider.Maximum) miniSlider.Maximum = v;
                            if (v < miniSlider.Minimum) miniSlider.Minimum = v;
                            miniSlider.Value = v;
                            _suppressEvents = false;
                        }
                        RecalculateLocalEstimate();
                        if (mod.Enabled) ScheduleLiveLookup(460);
                    }
                };
            }

            if (maxBox != null)
            {
                maxBox.TextChanged += delegate
                {
                    if (_suppressEvents) return;
                    string s = maxBox.Text.Trim();
                    if (string.IsNullOrEmpty(s) || string.Equals(s, "MAX", StringComparison.OrdinalIgnoreCase))
                    {
                        mod.MaxValue = null;
                        maxBox.Foreground = BrushFromHex(TextMuted);
                    }
                    else
                    {
                        double v;
                        if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v > 0)
                        {
                            mod.MaxValue = v;
                            maxBox.Foreground = BrushFromHex(TextPrimary);
                        }
                    }
                    if (mod.Enabled) ScheduleLiveLookup(460);
                };
            }

            cb.Checked += delegate
            {
                mod.Enabled = true;
                row.Background = BrushFromHex("#161C28");
                row.BorderBrush = BrushFromHex("#232D42");
                if (!mod.IsFractured && !mod.IsDesecrated) modText.Foreground = BrushFromHex(TextPrimary);
                modText.FontWeight = FontWeights.Medium;
                if (rangeRow != null) rangeRow.Visibility = Visibility.Visible;
                UpdateModsCountLabel();
                RecalculateLocalEstimate();
                if (!_suppressEvents) ScheduleLiveLookup(280);
            };
            cb.Unchecked += delegate
            {
                mod.Enabled = false;
                row.Background = Brushes.Transparent;
                row.BorderBrush = Brushes.Transparent;
                if (!mod.IsFractured && !mod.IsDesecrated) modText.Foreground = BrushFromHex(TextSecondary);
                modText.FontWeight = FontWeights.Normal;
                if (rangeRow != null) rangeRow.Visibility = Visibility.Collapsed;
                UpdateModsCountLabel();
                RecalculateLocalEstimate();
                if (!_suppressEvents) ScheduleLiveLookup(280);
            };

            row.Child = outer;
            return row;
        }

        private Border BuildModSourcePill(ParsedMod mod)
        {
            string tag = null;
            string bg = "#1A2232";
            string fg = TextSecondary;
            if (mod.IsFractured) { tag = "분열"; bg = "#2B2214"; fg = "#D4A359"; }
            else if (mod.IsDesecrated) { tag = "훼손"; bg = "#231936"; fg = AccentPurple; }
            else if (mod.IsRuneMod) { tag = "룬"; bg = "#152238"; fg = "#60A5FA"; }
            else if (mod.IsImplicit) { tag = "고정"; bg = "#132436"; fg = AccentCyan; }
            if (tag == null) return null;

            Border b = new Border
            {
                Background = BrushFromHex(bg),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            b.Child = new TextBlock { Text = tag, Foreground = BrushFromHex(fg), FontSize = 9, FontWeight = FontWeights.Bold };
            return b;
        }

        private void UpdateModsCountLabel()
        {
            if (_modsCountText == null || _currentItem == null) return;
            int total = _currentItem.Mods.Count;
            int checkedCnt = 0;
            foreach (ParsedMod m in _currentItem.Mods) { if (m.Enabled) checkedCnt++; }
            if (_hasEleResPseudo && _useEleResPseudo) checkedCnt++;
            if (_hasLifePseudo && _useLifePseudo) checkedCnt++;
            _modsCountText.Text = string.Format("{0}개 중 {1}개 선택", total, checkedCnt);
        }

        private void SelectAllMods(bool enable)
        {
            if (_currentItem == null) return;
            _suppressEvents = true;
            if (!enable)
            {
                _useEleResPseudo = false;
                _useLifePseudo = false;
            }
            foreach (ParsedMod m in _currentItem.Mods)
            {
                m.Enabled = enable;
            }
            RenderModsList();
            _suppressEvents = false;
            RecalculateLocalEstimate();
            ScheduleLiveLookup(260);
        }

        private void ScaleCheckedMods(double factor)
        {
            if (_currentItem == null) return;
            _suppressEvents = true;
            if (_hasEleResPseudo && _useEleResPseudo) _minEleResPseudo = Math.Max(1, Math.Floor(_origEleResPseudo * factor));
            if (_hasLifePseudo && _useLifePseudo) _minLifePseudo = Math.Max(1, Math.Floor(_origLifePseudo * factor));
            foreach (ParsedMod m in _currentItem.Mods)
            {
                if (m.HasNumericValue && m.OriginalValue > 0)
                {
                    m.MinValue = Math.Max(1, Math.Floor(m.OriginalValue * factor));
                }
            }
            RenderModsList();
            _suppressEvents = false;
            RecalculateLocalEstimate();
            ScheduleLiveLookup(260);
        }

        private static string FormatNum(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 0.05) return Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
            return v.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string BuildBpoTag(double exVal, double divRate)
        {
            if (exVal >= divRate * 0.85)
            {
                double d = Math.Round((exVal / divRate) * 10.0) / 10.0;
                return "~b/o " + d.ToString("0.#", CultureInfo.InvariantCulture) + " divine";
            }
            double e = Math.Max(1, Math.Round(exVal));
            return "~b/o " + e.ToString("0", CultureInfo.InvariantCulture) + " exalted";
        }

        private void RecalculateLocalEstimate()
        {
            if (_currentItem == null) return;

            if (_currentItem.IsWaystone)
            {
                _waystoneBanner.Visibility = Visibility.Visible;
                _priceSourceLabel.Text = "경로석";
                if (_currentItem.FatalDangerCount > 0)
                {
                    _waystoneBanner.Background = BrushFromHex("#27141A");
                    _waystoneBanner.BorderBrush = BrushFromHex("#7B2434");
                    _waystoneBannerTitle.Foreground = BrushFromHex(AccentRed);
                    _waystoneBannerTitle.Text = string.Format("⛔ 치명 위험 옵션 {0}개 · 주의 {1}개 감지", _currentItem.FatalDangerCount, _currentItem.WarnDangerCount);
                    _waystoneBannerDesc.Text = "빌드 상성상 매우 위험합니다. 리롤하거나 판매를 권장합니다.";
                    _priceHeroText.Text = "위험";
                    _priceHeroText.Foreground = BrushFromHex(AccentRed);
                }
                else if (_currentItem.WarnDangerCount > 0)
                {
                    _waystoneBanner.Background = BrushFromHex("#241E12");
                    _waystoneBanner.BorderBrush = BrushFromHex("#6B5121");
                    _waystoneBannerTitle.Foreground = BrushFromHex(AccentGold);
                    _waystoneBannerTitle.Text = string.Format("⚠ 주의 옵션 {0}개 감지 — 방어 기제 확인", _currentItem.WarnDangerCount);
                    _waystoneBannerDesc.Text = "치명 옵션은 없지만 피해 증폭 옵션에 주의하세요.";
                    _priceHeroText.Text = "주의";
                    _priceHeroText.Foreground = BrushFromHex(AccentGold);
                }
                else
                {
                    _waystoneBanner.Background = BrushFromHex("#12241C");
                    _waystoneBanner.BorderBrush = BrushFromHex("#235D40");
                    _waystoneBannerTitle.Foreground = BrushFromHex(AccentGreen);
                    _waystoneBannerTitle.Text = "✅ 안전 주행 가능 — 위험 옵션 없음";
                    _waystoneBannerDesc.Text = "바로 투입해도 안전한 경로석입니다.";
                    _priceHeroText.Text = "안전";
                    _priceHeroText.Foreground = BrushFromHex(AccentGreen);
                }
                _listingsTotalText.Text = string.Format("T{0} · 드랍 +{1}%", _currentItem.WaystoneTier, _currentItem.WaystoneDropPct);
                _priceSubText.Text = "";
                RenderHistogram(new List<double>());
                return;
            }

            _waystoneBanner.Visibility = Visibility.Collapsed;
            _priceHeroText.Foreground = BrushFromHex(TextPrimary);

            PriceEvaluation eval = PriceEngine.Evaluate(_currentItem, _repo.Currencies);
            double divRate = (_repo.Currencies != null && _repo.Currencies.divineToExalted > 0) ? _repo.Currencies.divineToExalted : 200.0;
            _priceSourceLabel.Text = "참고가";
            _priceHeroText.Text = eval.PrimaryText;
            _priceSubText.Text = eval.SecondaryText;
            _listingsTotalText.Text = "실거래소 조회 대기";
            _lastBpoTag = BuildBpoTag(eval.EstimatedEx, divRate);
        }

        private void CaptureOverlaySnapshot()
        {
            if (_currentItem == null) return;
            string lg = _repo.GetActiveLeague();
            TradeSearchOptions opts = BuildCurrentSearchOptions();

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
                : PriceEngine.BuildDirectTradeUrl(_currentItem, lg, opts, false, false);

            Dictionary<string, object> snap = new Dictionary<string, object>();
            snap["ok"] = true;
            snap["league"] = lg;
            snap["rawText"] = _currentItem.RawText ?? "";
            snap["exactBase"] = _exactBase;
            snap["securableOnly"] = _instantBuyoutOnly;
            snap["tradeUrl"] = url;
            snap["mods"] = modStates;
            snap["liveResult"] = _lastLiveResult;
            snap["updatedAtUtc"] = DateTime.UtcNow.ToString("o");

            lock (_snapshotLock)
            {
                _sharedSnapshot = snap;
            }
        }

        private void SetResearchButtonState(bool dirty, bool busy)
        {
            _filtersDirty = dirty;
            if (_btnResearch == null) return;
            if (busy)
            {
                _btnResearch.IsEnabled = false;
                _btnResearch.Content = "⏳  실시간 거래소 조회 중...";
                _btnResearch.Background = BrushFromHex("#131D2B");
                _btnResearch.BorderBrush = BrushFromHex("#243A54");
                _btnResearch.Foreground = BrushFromHex(TextSecondary);
            }
            else if (dirty)
            {
                _btnResearch.IsEnabled = true;
                _btnResearch.Content = "↻  다시 검색  (조건 변경됨 · Enter)";
                _btnResearch.Background = BrushFromHex("#133854");
                _btnResearch.BorderBrush = BrushFromHex(AccentCyan);
                _btnResearch.Foreground = BrushFromHex("#E0F2FE");
            }
            else
            {
                _btnResearch.IsEnabled = true;
                _btnResearch.Content = "↻  다시 검색";
                _btnResearch.Background = BrushFromHex("#102234");
                _btnResearch.BorderBrush = BrushFromHex("#256FA0");
                _btnResearch.Foreground = BrushFromHex("#7DD3FC");
            }
        }

        private void ScheduleLiveLookup(int delayMs)
        {
            // Manual search mode: never fire automatic Trade API calls on every checkbox/slider tweak (prevents HTTP 429 rate limits!)
            _lastLiveTradeUrl = "";
            _lastLiveResult = null;
            if (_debounceTimer != null) _debounceTimer.Stop();
            CaptureOverlaySnapshot();
            SetResearchButtonState(true, false);
            SetStatus(AccentGold, "조건 변경됨 — [↻ 다시 검색] 또는 Enter 를 눌러 조회");
        }

        private void RunOverlayLiveTradeLookup()
        {
            if (_currentItem == null || _currentItem.IsWaystone) return;
            ParsedItem snapshot = _currentItem;
            TradeSearchOptions optsSnap = BuildCurrentSearchOptions();
            int myGen = ++_liveLookupGen;
            bool isKr = PriceEngine.IsKoreanItem(snapshot);
            string league = _repo.GetActiveLeague();
            string leagueKo = PriceEngine.GetLeagueDisplayLabel(league);
            CurrenciesData curData = _repo.Currencies;

            RefreshLeagueButtonLabel();
            SetResearchButtonState(false, true);
            _priceSourceLabel.Text = "조회 중";
            SetStatus(AccentCyan, string.Format("[{0}] 실시간 거래소 매물 조회 중...", leagueKo));
            _btnLoadMore.Visibility = Visibility.Collapsed;
            _listingsContainer.Children.Clear();
            _listingsContainer.Children.Add(new TextBlock
            {
                Text = "공식 거래소(poe.kakaogames.com) 실시간 매물 불러오는 중...",
                Foreground = BrushFromHex(TextMuted),
                FontSize = 11,
                Margin = new Thickness(4, 14, 4, 0)
            });

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> payload = PriceEngine.BuildTradeSearchPayload(snapshot, true, optsSnap);
                Dictionary<string, object> res = PriceEngine.QueryOfficialTradeApi(league, payload, curData, isKr);

                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (myGen != _liveLookupGen) return;
                    SetResearchButtonState(false, false);

                    if (res != null && res.ContainsKey("tradeUrl"))
                        _lastLiveTradeUrl = Convert.ToString(res["tradeUrl"]);
                    _lastLiveResult = res;
                    CaptureOverlaySnapshot();

                    bool ok = res != null && res.ContainsKey("ok") && Convert.ToBoolean(res["ok"]);
                    if (ok && res.ContainsKey("listings"))
                    {
                        List<Dictionary<string, object>> rows = res["listings"] as List<Dictionary<string, object>>;
                        _totalMatches = res.ContainsKey("total") ? Convert.ToInt32(res["total"]) : 0;
                        _allResultIds = res.ContainsKey("allIds") ? (res["allIds"] as List<string> ?? new List<string>()) : new List<string>();
                        _activeQueryId = res.ContainsKey("queryId") ? Convert.ToString(res["queryId"]) : "";
                        _activeOrigin = res.ContainsKey("origin") ? Convert.ToString(res["origin"]) : PriceEngine.GetTradeOrigin(isKr);
                        _loadedListings = rows != null ? new List<Dictionary<string, object>>(rows) : new List<Dictionary<string, object>>();
                        _loadedExPrices = res.ContainsKey("exPrices") && res["exPrices"] is List<double>
                            ? new List<double>((List<double>)res["exPrices"])
                            : new List<double>();

                        bool autoRelaxed = res.ContainsKey("autoRelaxed") && Convert.ToBoolean(res["autoRelaxed"]);

                        if (_loadedListings.Count > 0)
                        {
                            UpdatePriceHeroFromLoaded(autoRelaxed);
                            RenderLoadedListings();
                            string hint = snapshot.Rarity == "Unique"
                                ? string.Format("[{0}] 고유 기본 시세 · 옵션 체크 시 만옵 조회", leagueKo)
                                : string.Format("[{0}] 실시간 {1:N0}건 완료", leagueKo, _totalMatches);
                            SetStatus(AccentGreen, hint);
                        }
                        else
                        {
                            _priceSourceLabel.Text = "거래소";
                            _priceHeroText.Text = "매물 0개";
                            _priceSubText.Text = "";
                            _listingsTotalText.Text = "일치 매물 없음";
                            RenderHistogram(new List<double>());
                            _listingsContainer.Children.Clear();
                            _listingsContainer.Children.Add(new TextBlock
                            {
                                Text = _instantBuyoutOnly
                                    ? "즉시 구입 매물이 0건입니다.\n상단 [즉시 구입만 ▾]을 눌러 직거래 포함으로 전환하거나 왼쪽 옵션을 완화해 보세요."
                                    : "일치하는 매물이 0건입니다.\n왼쪽 옵션 체크를 1~2개 해제하거나 [-10%]를 눌러 조건을 완화해 보세요.",
                                Foreground = BrushFromHex(AccentGold),
                                FontSize = 11,
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(4, 14, 4, 0)
                            });
                            _btnLoadMore.Visibility = Visibility.Collapsed;
                            SetStatus(AccentGold, "일치 매물 0건 — 조건 완화 권장");
                        }
                    }
                    else
                    {
                        string errMsg = (res != null && res.ContainsKey("message")) ? Convert.ToString(res["message"]) : "공식 거래소 응답 없음";
                        _priceSourceLabel.Text = "참고가";
                        _listingsTotalText.Text = "오프라인 참고가";
                        RenderHistogram(new List<double>());
                        _listingsContainer.Children.Clear();
                        _listingsContainer.Children.Add(new TextBlock
                        {
                            Text = errMsg,
                            Foreground = BrushFromHex(AccentRed),
                            FontSize = 11,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(4, 14, 4, 0)
                        });
                        _btnLoadMore.Visibility = Visibility.Collapsed;
                        SetStatus(AccentRed, errMsg);
                    }
                });
            });
        }

        private void LoadMoreListings()
        {
            if (_loadingMore || _allResultIds == null || _loadedListings.Count >= _allResultIds.Count) return;
            int myGen = _liveLookupGen;
            int startIdx = _loadedListings.Count;
            List<string> nextIds = new List<string>();
            for (int i = startIdx; i < _allResultIds.Count && nextIds.Count < 10; i++)
            {
                nextIds.Add(_allResultIds[i]);
            }
            if (nextIds.Count == 0) return;

            _loadingMore = true;
            _btnLoadMore.Content = "추가 매물 불러오는 중...";
            _btnLoadMore.IsEnabled = false;
            CurrenciesData curData = _repo.Currencies;
            string origin = _activeOrigin;
            string qid = _activeQueryId;
            bool isKr = _currentItem == null || PriceEngine.IsKoreanItem(_currentItem);

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<Dictionary<string, object>> more = null;
                try
                {
                    more = PriceEngine.FetchListingBatch(origin, qid, nextIds, curData, isKr);
                }
                catch { }

                Dispatcher.BeginInvoke((Action)delegate
                {
                    _loadingMore = false;
                    _btnLoadMore.IsEnabled = true;
                    if (myGen != _liveLookupGen) return;

                    if (more != null && more.Count > 0)
                    {
                        foreach (Dictionary<string, object> r in more)
                        {
                            _loadedListings.Add(r);
                            if (r.ContainsKey("priceEx"))
                            {
                                double ex = Convert.ToDouble(r["priceEx"], CultureInfo.InvariantCulture);
                                if (ex > 0) _loadedExPrices.Add(ex);
                            }
                        }
                        UpdatePriceHeroFromLoaded(false);
                        RenderLoadedListings();
                        SetStatus(AccentGreen, string.Format("매물 {0}건 표시 중 (총 {1:N0}건)", _loadedListings.Count, _totalMatches));
                    }
                    else
                    {
                        _btnLoadMore.Content = "추가 로딩 실패 — 다시 시도";
                    }
                });
            });
        }

        private void UpdatePriceHeroFromLoaded(bool autoRelaxed)
        {
            double divRate = (_repo.Currencies != null && _repo.Currencies.divineToExalted > 0) ? _repo.Currencies.divineToExalted : 200.0;
            _priceSourceLabel.Text = autoRelaxed ? "유사(-15%)" : "거래소";
            _listingsTotalText.Text = string.Format("매물 {0:N0}개", _totalMatches);

            if (_loadedExPrices.Count > 0)
            {
                List<double> sorted = new List<double>(_loadedExPrices);
                sorted.Sort();
                double rawMed = sorted[sorted.Count / 2];
                if (sorted.Count >= 4 && sorted[0] < rawMed * 0.45) sorted.RemoveAt(0);
                double medianEx = sorted[sorted.Count / 2];

                string pMain, pSub;
                PriceEngine.FormatCurrency(medianEx, divRate, out pMain, out pSub);
                _priceHeroText.Text = pMain;
                _priceSubText.Text = pSub;
                _lastBpoTag = BuildBpoTag(medianEx, divRate);
            }

            RenderHistogram(_loadedExPrices);
        }

        private void RenderHistogram(List<double> pricesEx)
        {
            _histogramGrid.Children.Clear();
            _histogramGrid.ColumnDefinitions.Clear();
            if (pricesEx == null || pricesEx.Count < 2) return;

            double divRate = (_repo.Currencies != null && _repo.Currencies.divineToExalted > 0) ? _repo.Currencies.divineToExalted : 200.0;
            List<double> vals = new List<double>();
            foreach (double p in pricesEx) { if (p > 0) vals.Add(p); }
            if (vals.Count < 2) return;
            vals.Sort();

            bool useDiv = vals[vals.Count / 2] >= divRate * 0.85;
            List<double> displayVals = new List<double>();
            foreach (double v in vals) displayVals.Add(useDiv ? (v / divRate) : v);

            double minV = displayVals[0];
            double maxV = displayVals[displayVals.Count - 1];
            int bucketCount = 6;
            int[] counts = new int[bucketCount];
            double[] bucketLabels = new double[bucketCount];

            if (Math.Abs(maxV - minV) < 0.01)
            {
                counts[2] = displayVals.Count;
                for (int i = 0; i < bucketCount; i++) bucketLabels[i] = minV;
            }
            else
            {
                double step = (maxV - minV) / bucketCount;
                for (int i = 0; i < bucketCount; i++) bucketLabels[i] = minV + step * i;
                foreach (double dv in displayVals)
                {
                    int b = (int)Math.Floor((dv - minV) / step);
                    if (b >= bucketCount) b = bucketCount - 1;
                    if (b < 0) b = 0;
                    counts[b]++;
                }
            }

            int maxCount = 1;
            int peakIdx = 0;
            for (int i = 0; i < bucketCount; i++)
            {
                if (counts[i] > maxCount) { maxCount = counts[i]; peakIdx = i; }
            }

            for (int i = 0; i < bucketCount; i++)
            {
                _histogramGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Grid col = new Grid { Margin = new Thickness(2, 0, 2, 0) };
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(13) });
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });

                TextBlock cntTxt = new TextBlock
                {
                    Text = counts[i] > 0 ? counts[i].ToString(CultureInfo.InvariantCulture) : "",
                    Foreground = BrushFromHex(i == peakIdx ? AccentCyan : TextMuted),
                    FontSize = 9.5,
                    FontWeight = i == peakIdx ? FontWeights.Bold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Grid.SetRow(cntTxt, 0);
                col.Children.Add(cntTxt);

                double barH = counts[i] > 0 ? Math.Max(4, (counts[i] / (double)maxCount) * 22.0) : 2;
                Border bar = new Border
                {
                    Height = barH,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    CornerRadius = new CornerRadius(2, 2, 0, 0),
                    Background = BrushFromHex(i == peakIdx ? AccentCyan : (counts[i] > 0 ? "#2E3B52" : "#1A202D"))
                };
                Grid.SetRow(bar, 1);
                col.Children.Add(bar);

                string lbl = counts[i] > 0
                    ? (bucketLabels[i] >= 100 ? Math.Round(bucketLabels[i]).ToString("0", CultureInfo.InvariantCulture) : bucketLabels[i].ToString("0.#", CultureInfo.InvariantCulture))
                    : "";
                TextBlock botTxt = new TextBlock
                {
                    Text = lbl,
                    Foreground = BrushFromHex(i == peakIdx ? TextPrimary : TextMuted),
                    FontSize = 9,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 1, 0, 0)
                };
                Grid.SetRow(botTxt, 2);
                col.Children.Add(botTxt);

                Grid.SetColumn(col, i);
                _histogramGrid.Children.Add(col);
            }
        }

        private void RenderLoadedListings()
        {
            _listingsContainer.Children.Clear();
            _rightListCountText.Text = string.Format("{0} / {1:N0}건 · 호버 시 상세", _loadedListings.Count, _totalMatches);

            for (int i = 0; i < _loadedListings.Count; i++)
            {
                Dictionary<string, object> row = _loadedListings[i];
                _listingsContainer.Children.Add(BuildListingRow(row, i));
            }

            int remaining = Math.Max(0, _allResultIds.Count - _loadedListings.Count);
            if (remaining > 0)
            {
                int nextChunk = Math.Min(10, remaining);
                int totalRem = Math.Max(remaining, _totalMatches - _loadedListings.Count);
                _btnLoadMore.Content = string.Format("+ {0}개 더 보기 (남은 {1:N0}개)", nextChunk, totalRem);
                _btnLoadMore.Visibility = Visibility.Visible;
            }
            else
            {
                _btnLoadMore.Visibility = Visibility.Collapsed;
            }
        }

        private Border BuildListingRow(Dictionary<string, object> row, int index)
        {
            string priceText = row.ContainsKey("priceText") ? Convert.ToString(row["priceText"]) : "-";
            string curId = row.ContainsKey("currencyId") ? Convert.ToString(row["currencyId"]).ToLowerInvariant() : "";
            bool isInstant = row.ContainsKey("isInstant") && Convert.ToBoolean(row["isInstant"]);
            string listedAt = row.ContainsKey("listedAt") ? Convert.ToString(row["listedAt"]) : "";
            string seller = row.ContainsKey("seller") ? Convert.ToString(row["seller"]) : "";
            int runeSockets = row.ContainsKey("runeSockets") ? Convert.ToInt32(row["runeSockets"]) : 0;
            int ilvl = row.ContainsKey("ilvl") ? Convert.ToInt32(row["ilvl"]) : 0;
            string whisper = row.ContainsKey("whisper") ? Convert.ToString(row["whisper"]) : "";

            string priceColor = TextPrimary;
            if (curId == "divine") priceColor = AccentGold;
            else if (curId == "chaos") priceColor = "#C4B5FD";
            else if (curId == "annul") priceColor = AccentCyan;
            else if (curId == "mirror") priceColor = "#F472B6";

            string baseBg = (index % 2 == 1) ? "#151922" : "Transparent";
            Border b = new Border
            {
                Background = BrushFromHex(baseBg),
                BorderBrush = BrushFromHex("#1A202E"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 5, 7, 5),
                Cursor = Cursors.Hand
            };

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // price
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // rune/ilvl tag
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // spacer
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // time
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // instant/direct
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) }); // seller

            TextBlock pTxt = new TextBlock
            {
                Text = priceText,
                Foreground = BrushFromHex(priceColor),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                MinWidth = 68,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(pTxt, 0);
            g.Children.Add(pTxt);

            if (runeSockets > 0)
            {
                Border rTag = MakeMiniTag("룬" + runeSockets, "#221C35", AccentPurple);
                Grid.SetColumn(rTag, 1);
                g.Children.Add(rTag);
            }
            else if (ilvl > 0)
            {
                Border iTag = MakeMiniTag("i" + ilvl, "#181E2B", TextMuted);
                Grid.SetColumn(iTag, 1);
                g.Children.Add(iTag);
            }

            TextBlock tTxt = new TextBlock
            {
                Text = listedAt,
                Foreground = BrushFromHex(TextMuted),
                FontSize = 10,
                Margin = new Thickness(4, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(tTxt, 3);
            g.Children.Add(tTxt);

            TextBlock mTxt = new TextBlock
            {
                Text = isInstant ? "즉시" : "직거래",
                Foreground = BrushFromHex(isInstant ? AccentGreen : TextMuted),
                FontSize = 10,
                FontWeight = isInstant ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(mTxt, 4);
            g.Children.Add(mTxt);

            TextBlock sTxt = new TextBlock
            {
                Text = seller,
                Foreground = BrushFromHex(TextSecondary),
                FontSize = 10,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(sTxt, 5);
            g.Children.Add(sTxt);

            b.Child = g;

            // Attach full PoE2-styled dark item inspection tooltip on hover!
            ToolTip tt = new ToolTip
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Placement = PlacementMode.Left,
                HorizontalOffset = -8,
                Content = BuildListingTooltipCard(row)
            };
            ToolTipService.SetInitialShowDelay(b, 120);
            ToolTipService.SetShowDuration(b, 30000);
            b.ToolTip = tt;

            b.MouseEnter += delegate { b.Background = BrushFromHex(BgHover); };
            b.MouseLeave += delegate { b.Background = BrushFromHex(baseBg); };
            b.MouseLeftButtonUp += delegate
            {
                try
                {
                    string copyTxt = !string.IsNullOrEmpty(whisper) ? whisper : (seller + " (" + priceText + ")");
                    Clipboard.SetText(copyTxt);
                    SetStatus(AccentCyan, !string.IsNullOrEmpty(whisper) ? "거래 귓속말 복사됨 (" + seller + ")" : "판매자 복사됨: " + seller);
                }
                catch { }
            };

            return b;
        }

        private Border BuildListingTooltipCard(Dictionary<string, object> row)
        {
            string rarity = row.ContainsKey("rarity") ? Convert.ToString(row["rarity"]) : "Rare";
            string itemName = row.ContainsKey("itemName") ? Convert.ToString(row["itemName"]) : "";
            string itemType = row.ContainsKey("itemType") ? Convert.ToString(row["itemType"]) : "";
            int ilvl = row.ContainsKey("ilvl") ? Convert.ToInt32(row["ilvl"]) : 0;
            int runeSockets = row.ContainsKey("runeSockets") ? Convert.ToInt32(row["runeSockets"]) : 0;
            bool corrupted = row.ContainsKey("corrupted") && Convert.ToBoolean(row["corrupted"]);
            bool fractured = row.ContainsKey("fractured") && Convert.ToBoolean(row["fractured"]);
            string note = row.ContainsKey("note") ? Convert.ToString(row["note"]) : "";
            string priceText = row.ContainsKey("priceText") ? Convert.ToString(row["priceText"]) : "";

            string headerColor = AccentGold;
            if (rarity == "Unique") headerColor = "#EA863C";
            else if (rarity == "Magic") headerColor = "#7CA6FF";
            else if (rarity == "Currency") headerColor = "#D8B878";
            else if (rarity == "Normal") headerColor = TextPrimary;

            Border card = new Border
            {
                Background = BrushFromHex("#0D1017"),
                BorderBrush = BrushFromHex("#333D52"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(11, 9, 11, 9),
                Width = 285,
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3, Opacity = 0.75 }
            };

            StackPanel sp = new StackPanel();

            // Name + Type
            if (!string.IsNullOrEmpty(itemName))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = itemName,
                    Foreground = BrushFromHex(headerColor),
                    FontSize = 12.5,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            if (!string.IsNullOrEmpty(itemType))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = itemType,
                    Foreground = BrushFromHex(string.IsNullOrEmpty(itemName) ? headerColor : TextSecondary),
                    FontSize = 11.5,
                    FontWeight = string.IsNullOrEmpty(itemName) ? FontWeights.Bold : FontWeights.Normal,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            // Meta line
            List<string> metaBits = new List<string>();
            if (ilvl > 0) metaBits.Add("아이템 레벨 " + ilvl);
            if (fractured) metaBits.Add("분열");
            if (runeSockets > 0) metaBits.Add("룬 " + runeSockets + "개");
            if (metaBits.Count > 0)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", metaBits.ToArray()),
                    Foreground = BrushFromHex(TextMuted),
                    FontSize = 10,
                    Margin = new Thickness(0, 3, 0, 0)
                });
            }

            List<string> reqs = row.ContainsKey("requirements") ? row["requirements"] as List<string> : null;
            if (reqs != null && reqs.Count > 0)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", reqs.ToArray()),
                    Foreground = BrushFromHex(TextMuted),
                    FontSize = 10,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }

            // Properties
            List<string> props = row.ContainsKey("properties") ? row["properties"] as List<string> : null;
            if (props != null && props.Count > 0)
            {
                sp.Children.Add(MakeTooltipDivider());
                foreach (string pr in props)
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = pr,
                        Foreground = BrushFromHex("#CBD5E1"),
                        FontSize = 10.5,
                        TextWrapping = TextWrapping.Wrap
                    });
                }
            }

            // Enchant / Rune / Implicit / Fractured / Desecrated / Explicit mods
            List<string> ench = row.ContainsKey("enchantMods") ? row["enchantMods"] as List<string> : null;
            List<string> runeM = row.ContainsKey("runeMods") ? row["runeMods"] as List<string> : null;
            List<string> imp = row.ContainsKey("implicitMods") ? row["implicitMods"] as List<string> : null;
            List<string> frac = row.ContainsKey("fracturedMods") ? row["fracturedMods"] as List<string> : null;
            List<string> desc = row.ContainsKey("desecratedMods") ? row["desecratedMods"] as List<string> : null;
            List<string> expl = row.ContainsKey("explicitMods") ? row["explicitMods"] as List<string> : null;

            bool hasAnyMod = (ench != null && ench.Count > 0) || (runeM != null && runeM.Count > 0) ||
                             (imp != null && imp.Count > 0) || (frac != null && frac.Count > 0) ||
                             (desc != null && desc.Count > 0) || (expl != null && expl.Count > 0);

            if (hasAnyMod)
            {
                sp.Children.Add(MakeTooltipDivider());
                AppendTooltipModLines(sp, ench, "#7DD3FC");
                AppendTooltipModLines(sp, runeM, "#C4B5FD");
                AppendTooltipModLines(sp, imp, "#93C5FD");
                AppendTooltipModLines(sp, frac, "#E5C07B");
                AppendTooltipModLines(sp, desc, "#C084FC");
                AppendTooltipModLines(sp, expl, "#A5C8FF");
            }

            if (corrupted)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = "타락",
                    Foreground = BrushFromHex(AccentRed),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 4, 0, 0)
                });
            }

            sp.Children.Add(MakeTooltipDivider());
            sp.Children.Add(new TextBlock
            {
                Text = !string.IsNullOrEmpty(note) ? ("메모 " + note) : ("가격 " + priceText),
                Foreground = BrushFromHex(AccentGold),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            });

            card.Child = sp;
            return card;
        }

        private static Border MakeTooltipDivider()
        {
            return new Border
            {
                Height = 1,
                Background = BrushFromHex("#222A3A"),
                Margin = new Thickness(0, 5, 0, 5)
            };
        }

        private static void AppendTooltipModLines(StackPanel sp, List<string> lines, string colorHex)
        {
            if (lines == null) return;
            foreach (string l in lines)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = l,
                    Foreground = BrushFromHex(colorHex),
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0.5, 0, 0.5)
                });
            }
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }
    }
}
