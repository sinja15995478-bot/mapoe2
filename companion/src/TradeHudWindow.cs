using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class TradeHudWindow : Window
    {
        private readonly DataRepository _repo;
        private readonly ClientLogWatcher _logWatcher;
        private readonly Action _onListChanged;
        private readonly Action<TradeWhisperEvent> _onLocateStash;
        private StackPanel _listPanel;
        private TextBlock _toastText;
        private CheckBox _autoSendCheck;

        public TradeHudWindow(DataRepository repo, ClientLogWatcher logWatcher, Action onListChanged, Action<TradeWhisperEvent> onLocateStash)
        {
            _repo = repo;
            _logWatcher = logWatcher;
            _onListChanged = onListChanged;
            _onLocateStash = onLocateStash;

            Title = "ExilePulse Trade Helper";
            Width = 370;
            MaxHeight = 480;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            Left = Math.Max(20, SystemParameters.WorkArea.Right - 390);
            Top = Math.Max(80, SystemParameters.WorkArea.Bottom - 360);

            BuildUi();
            RefreshList();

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
                Background = BrushFromHex("#EB121620"),
                BorderBrush = BrushFromHex("#8867D3F5"),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8)
            };

            StackPanel main = new StackPanel();
            root.Child = main;

            // Header (draggable)
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            TextBlock title = new TextBlock
            {
                Text = "💬 거래 귓속말 도우미 (Ctrl+Shift+T)",
                Foreground = BrushFromHex("#67D3F5"),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 0);
            head.Children.Add(title);

            StackPanel headBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button simBtn = MakeMiniBtn("테스트", "#1D283A", "#F3CF82");
            simBtn.Click += delegate { _logWatcher.SimulateWhisper(null); };
            Button closeBtn = MakeMiniBtn("×", "#2B1E24", "#F16A73");
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            closeBtn.Click += delegate { Hide(); };
            headBtns.Children.Add(simBtn);
            headBtns.Children.Add(closeBtn);
            Grid.SetColumn(headBtns, 1);
            head.Children.Add(headBtns);
            main.Children.Add(head);

            _autoSendCheck = new CheckBox
            {
                Content = "1클릭 PoE2 자동 전송 (Enter→붙여넣기→전송)",
                IsChecked = _repo != null && _repo.Prefs != null && _repo.Prefs.autoSendTradeWhisper,
                Foreground = BrushFromHex("#B8C7E0"),
                FontSize = 10.5,
                Margin = new Thickness(0, 5, 0, 2)
            };
            _autoSendCheck.Checked += delegate
            {
                if (_repo != null && _repo.Prefs != null) { _repo.Prefs.autoSendTradeWhisper = true; _repo.SavePrefs(_repo.Prefs); }
            };
            _autoSendCheck.Unchecked += delegate
            {
                if (_repo != null && _repo.Prefs != null) { _repo.Prefs.autoSendTradeWhisper = false; _repo.SavePrefs(_repo.Prefs); }
            };
            main.Children.Add(_autoSendCheck);

            ScrollViewer sc = new ScrollViewer
            {
                MaxHeight = 340,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 7, 0, 5)
            };
            _listPanel = new StackPanel();
            sc.Content = _listPanel;
            main.Children.Add(sc);

            _toastText = new TextBlock
            {
                Text = "버튼 클릭 시 채팅 명령어가 클립보드에 복사됩니다 (Enter → Ctrl+V)",
                Foreground = BrushFromHex("#8F9CB5"),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap
            };
            main.Children.Add(_toastText);

            Content = root;
        }

        private Button MakeMiniBtn(string text, string bgHex, string fgHex)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(6, 2, 6, 2),
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderBrush = BrushFromHex("#3A4866"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
        }

        public void OnWhisperAdded(TradeWhisperEvent ev)
        {
            RefreshList();
            if (!IsVisible) Show();
        }

        public void RefreshList()
        {
            _listPanel.Children.Clear();
            List<TradeWhisperEvent> all = _logWatcher.GetWhispers();
            int shown = 0;

            foreach (TradeWhisperEvent w in all)
            {
                if (w.dismissed) continue;
                shown++;
                _listPanel.Children.Add(BuildWhisperCard(w));
            }

            if (shown == 0)
            {
                _listPanel.Children.Add(new TextBlock
                {
                    Text = "대기 중인 거래 귓속말이 없습니다.\nClient.txt에서 구매 요청이 오면 자동으로 표시됩니다.",
                    Foreground = BrushFromHex("#96A0B5"),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(2, 8, 2, 8)
                });
            }
        }

        private UIElement BuildWhisperCard(TradeWhisperEvent w)
        {
            Border card = new Border
            {
                Background = BrushFromHex("#182030"),
                BorderBrush = BrushFromHex("#314261"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 6)
            };

            StackPanel st = new StackPanel();
            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock buyerTxt = new TextBlock
            {
                Text = w.buyer + "  (" + w.receivedAt + ")",
                Foreground = BrushFromHex("#FFFFFF"),
                FontSize = 12,
                FontWeight = FontWeights.Bold
            };
            TextBlock priceTxt = new TextBlock
            {
                Text = w.price,
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 12.5,
                FontWeight = FontWeights.ExtraBold
            };
            Grid.SetColumn(buyerTxt, 0);
            Grid.SetColumn(priceTxt, 1);
            top.Children.Add(buyerTxt);
            top.Children.Add(priceTxt);
            st.Children.Add(top);

            st.Children.Add(new TextBlock
            {
                Text = w.itemName,
                Foreground = BrushFromHex("#D6DDEA"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2)
            });

            string stashInfo = string.Format("보관함 탭: \"{0}\" (왼쪽 {1}, 위쪽 {2})", w.stashTab, w.posLeft, w.posTop);
            st.Children.Add(new TextBlock
            {
                Text = stashInfo,
                Foreground = BrushFromHex("#7AE8A8"),
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 0, 6)
            });

            WrapPanel actions = new WrapPanel();
            actions.Children.Add(MakeCmdBtn("파티 초대", "/invite " + w.buyer, "#1E3A2F", "#7AE8A8", null));
            actions.Children.Add(MakeCmdBtn("거래 요청", "/tradewith " + w.buyer, "#1E2D47", "#67D3F5", null));

            if (w.posLeft > 0 && w.posTop > 0 && _onLocateStash != null)
            {
                TradeWhisperEvent capturedW = w;
                Button locBtn = MakeMiniBtn("📍 위치 표시", "#2A1F33", "#E2B8FF");
                locBtn.Margin = new Thickness(0, 0, 4, 4);
                locBtn.Padding = new Thickness(7, 3, 7, 3);
                locBtn.ToolTip = "보관함 격자 위에 아이템 좌표를 빨간 박스로 표시합니다";
                locBtn.Click += delegate { _onLocateStash(capturedW); };
                actions.Children.Add(locBtn);
            }

            actions.Children.Add(MakeCmdBtn("1분 대기", "@" + w.buyer + " 1분만 기다려주세요! (맵 진행 중)", "#2A2618", "#F3CF82", null));
            actions.Children.Add(MakeCmdBtn("감사·완료", "@" + w.buyer + " 감사합니다! 즐겜하세요 :)", "#252B3D", "#EEF1F7", w.id));
            actions.Children.Add(MakeCmdBtn("품절", "@" + w.buyer + " 죄송합니다, 방금 판매되었습니다.", "#331B20", "#FF8E96", w.id));
            st.Children.Add(actions);

            card.Child = st;
            return card;
        }

        private Button MakeCmdBtn(string label, string commandText, string bgHex, string fgHex, string dismissId)
        {
            Button btn = new Button
            {
                Content = label,
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 4, 4),
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderBrush = BrushFromHex("#3A4866"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
            btn.Click += delegate
            {
                try { Clipboard.SetText(commandText); } catch { }
                bool autoSend = _autoSendCheck != null && _autoSendCheck.IsChecked == true;
                if (autoSend)
                {
                    _toastText.Text = "PoE2 창에 전송 중...";
                    _toastText.Foreground = BrushFromHex("#67D3F5");
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        bool sent = NativeMethods.SendClipboardAsPoEChat();
                        Dispatcher.BeginInvoke((Action)delegate
                        {
                            _toastText.Text = sent
                                ? ("✓ PoE2에 즉시 전송됨 → " + commandText)
                                : ("PoE2 창 미감지 — 클립보드 복사됨 → " + commandText);
                            _toastText.Foreground = BrushFromHex("#7AE8A8");
                        });
                    });
                }
                else
                {
                    _toastText.Text = "복사됨 → " + commandText;
                    _toastText.Foreground = BrushFromHex("#7AE8A8");
                }
                if (!string.IsNullOrEmpty(dismissId))
                {
                    _logWatcher.DismissWhisper(dismissId);
                    RefreshList();
                    if (_onListChanged != null) _onListChanged();
                }
            };
            return btn;
        }
    }
}
