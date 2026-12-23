using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ExilePulse
{
    /// <summary>
    /// Sleek non-activating in-game dark toast notification displayed once a new release
    /// is pre-downloaded and ready to install in seconds without closing Path of Exile 2.
    /// </summary>
    public class UpdateToastWindow : Window
    {
        private readonly Action _onRestartNow;
        private readonly Action _onLater;

        private TextBlock _versionPillText;
        private TextBlock _headlineText;
        private TextBlock _bodyText;
        private Button _btnRestart;
        private Button _btnLater;

        public UpdateToastWindow(Action onRestartNow, Action onLater)
        {
            _onRestartNow = onRestartNow;
            _onLater = onLater;

            Title = "ExilePulse Update Ready";
            Width = 452;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false; // Never steal keyboard/mouse focus during PoE2 combat!
            ResizeMode = ResizeMode.NoResize;

            BuildUi();

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                NativeMethods.SetClickThrough(hwnd, false);
                NativeMethods.EnsureTopmostNoActivate(hwnd);
            };
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        private void BuildUi()
        {
            Border card = new Border
            {
                Background = BrushFromHex("#F511161F"),
                BorderBrush = BrushFromHex("#283447"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 13, 16, 14),
                Margin = new Thickness(10),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 22,
                    ShadowDepth = 4,
                    Opacity = 0.75
                }
            };
            card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            StackPanel root = new StackPanel();

            // Row 1: Cyan refresh icon + "업데이트 준비됨" + [v1.3.1] pill + Close X
            Grid header = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock iconTxt = new TextBlock
            {
                Text = "↻",
                Foreground = BrushFromHex("#38BDF8"),
                FontSize = 18,
                FontWeight = FontWeights.ExtraBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -2, 8, 0)
            };
            Grid.SetColumn(iconTxt, 0);
            header.Children.Add(iconTxt);

            TextBlock titleTxt = new TextBlock
            {
                Text = "업데이트 준비됨",
                Foreground = BrushFromHex("#F8FAFC"),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(titleTxt, 1);
            header.Children.Add(titleTxt);

            Border verPill = new Border
            {
                Background = BrushFromHex("#1B2332"),
                BorderBrush = BrushFromHex("#2C384D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            _versionPillText = new TextBlock
            {
                Text = "v1.3.1",
                Foreground = BrushFromHex("#94A3B8"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            };
            verPill.Child = _versionPillText;
            Grid.SetColumn(verPill, 2);
            header.Children.Add(verPill);

            Button btnClose = new Button
            {
                Content = "✕",
                Background = Brushes.Transparent,
                Foreground = BrushFromHex("#64748B"),
                BorderThickness = new Thickness(0),
                FontSize = 13,
                Padding = new Thickness(4, 0, 2, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "닫기 (게임 종료 후 다시 알림)"
            };
            btnClose.Click += delegate
            {
                Hide();
                if (_onLater != null) _onLater();
            };
            Grid.SetColumn(btnClose, 3);
            header.Children.Add(btnClose);

            root.Children.Add(header);

            // Row 2: Bold sub-headline
            _headlineText = new TextBlock
            {
                Text = "새 버전을 설치할 준비가 됐습니다",
                Foreground = BrushFromHex("#E2E8F0"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(24, 0, 0, 8),
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(_headlineText);

            // Row 3: Concise explanation
            _bodyText = new TextBlock
            {
                Text = "게임 중 설치하면 잠시 화면이 깜빡일 수 있습니다(게임은 끄지 않아도 됩니다).\n[지금 재시작]을 누르면 오버레이만 재시작해 몇 초 안에 설치되며, [나중에]를 누르면 게임 종료 후 다시 물어봅니다.",
                Foreground = BrushFromHex("#94A3B8"),
                FontSize = 11,
                LineHeight = 16.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(_bodyText);

            // Row 4: Right-aligned Action Buttons ([지금 재시작] [나중에])
            StackPanel btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            _btnRestart = MakeRoundedBtn("지금 재시작", "#10293D", "#7DD3FC", "#2A7EB0", FontWeights.Bold, 16);
            _btnRestart.Margin = new Thickness(0, 0, 8, 0);
            _btnRestart.Click += delegate
            {
                _btnRestart.IsEnabled = false;
                _btnLater.IsEnabled = false;
                _btnRestart.Content = "설치·재시작 중...";
                if (_onRestartNow != null) _onRestartNow();
            };
            btnRow.Children.Add(_btnRestart);

            _btnLater = MakeRoundedBtn("나중에", "#181E2B", "#CBD5E1", "#2B3548", FontWeights.SemiBold, 15);
            _btnLater.Click += delegate
            {
                Hide();
                if (_onLater != null) _onLater();
            };
            btnRow.Children.Add(_btnLater);

            root.Children.Add(btnRow);
            card.Child = root;
            Content = card;
        }

        private static Button MakeRoundedBtn(string text, string bg, string fg, string border, FontWeight weight, double padX)
        {
            Button btn = new Button
            {
                Content = text,
                Background = BrushFromHex(bg),
                Foreground = BrushFromHex(fg),
                BorderBrush = BrushFromHex(border),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(padX, 6, padX, 6),
                FontSize = 11.5,
                FontWeight = weight,
                Cursor = Cursors.Hand
            };
            try
            {
                const string tpl =
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
  <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'>
      <Setter TargetName='bd' Property='Opacity' Value='0.9'/>
    </Trigger>
    <Trigger Property='IsEnabled' Value='False'>
      <Setter TargetName='bd' Property='Opacity' Value='0.55'/>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";
                btn.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(tpl);
            }
            catch { }
            return btn;
        }

        public void ShowForVersion(string latestVersion, bool afterGameExit)
        {
            string ver = SelfUpdater.NormalizeVersion(latestVersion);
            _versionPillText.Text = "v" + ver;
            _headlineText.Text = string.Format("새 버전 {0}을 설치할 준비가 됐습니다", ver);
            _bodyText.Text = afterGameExit
                ? "PoE2 게임이 종료되어 업데이트를 안전하게 설치할 수 있습니다.\n[지금 재시작]을 누르면 몇 초 안에 최신 버전으로 교체·재실행됩니다."
                : "게임 중 설치하면 잠시 화면이 깜빡일 수 있습니다(게임은 끄지 않아도 됩니다).\n[지금 재시작]을 누르면 오버레이만 재시작해 몇 초 안에 설치되며, [나중에]를 누르면 게임 종료 후 다시 물어봅니다.";

            _btnRestart.IsEnabled = true;
            _btnLater.IsEnabled = true;
            _btnRestart.Content = "지금 재시작";

            UpdateLayout();
            double h = ActualHeight > 80 ? ActualHeight : 178;
            Rect wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 14;
            Top = wa.Bottom - h - 14;

            if (!IsVisible) Show();
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) NativeMethods.EnsureTopmostNoActivate(hwnd);
        }
    }
}
