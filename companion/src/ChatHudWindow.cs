using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class ChatHudWindow : Window
    {
        private readonly ChatRoomService _chat;
        private readonly string _clientId;
        private string _channel = "general";

        private StackPanel _messagesPanel;
        private ScrollViewer _scrollViewer;
        private TextBox _nickBox;
        private TextBox _inputBox;
        private TextBlock _statusText;
        private Button _tabGeneral;
        private Button _tabPrice;
        private Button _tabBuild;

        public ChatHudWindow(ChatRoomService chat)
        {
            _chat = chat;
            _clientId = "hud_" + Guid.NewGuid().ToString("N").Substring(0, 6);

            Title = "ExilePulse 유배자 수다방";
            Width = 400;
            Height = 250;
            MinWidth = 310;
            MinHeight = 175;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            Left = 24;
            Top = Math.Max(80, SystemParameters.WorkArea.Bottom - 290);

            BuildUi();
            RefreshMessages();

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
                Background = BrushFromHex("#EC121620"),
                BorderBrush = BrushFromHex("#88DFB86B"),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8)
            };

            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Disclaimer
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Messages
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Input
            root.Child = layout;

            // Header (draggable)
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            StackPanel leftHead = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            leftHead.Children.Add(new TextBlock
            {
                Text = "수다방",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            _tabGeneral = MakeTabBtn("#자유", "general");
            _tabPrice = MakeTabBtn("#시세", "price");
            _tabBuild = MakeTabBtn("#빌드", "build");
            leftHead.Children.Add(_tabGeneral);
            leftHead.Children.Add(_tabPrice);
            leftHead.Children.Add(_tabBuild);
            Grid.SetColumn(leftHead, 0);
            head.Children.Add(leftHead);

            StackPanel rightHead = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _statusText = new TextBlock
            {
                Text = "우하단 드래그 크기조절",
                Foreground = BrushFromHex("#7AE8A8"),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Button closeBtn = new Button
            {
                Content = "×",
                Padding = new Thickness(6, 1, 6, 1),
                Background = BrushFromHex("#2B1E24"),
                Foreground = BrushFromHex("#F16A73"),
                BorderBrush = BrushFromHex("#4B2830"),
                BorderThickness = new Thickness(1),
                FontSize = 11,
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate { Hide(); };
            rightHead.Children.Add(_statusText);
            rightHead.Children.Add(closeBtn);
            Grid.SetColumn(rightHead, 1);
            head.Children.Add(rightHead);

            Grid.SetRow(head, 0);
            layout.Children.Add(head);

            // Disclaimer strip
            Border notice = new Border
            {
                Background = BrushFromHex("#2D2212"),
                BorderBrush = BrushFromHex("#66DFB86B"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 5, 0, 5)
            };
            notice.Child = new TextBlock
            {
                Text = "⚠ 자유 수다방 — 버스·대리·거래 사기 피해에 대해 보장하지 않습니다.",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(notice, 1);
            layout.Children.Add(notice);

            // Messages area
            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = BrushFromHex("#0D1119"),
                Padding = new Thickness(6, 4, 6, 4)
            };
            _messagesPanel = new StackPanel();
            _scrollViewer.Content = _messagesPanel;
            Grid.SetRow(_scrollViewer, 2);
            layout.Children.Add(_scrollViewer);

            // Input bar
            Grid inputGrid = new Grid { Margin = new Thickness(0, 6, 12, 0) };
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _nickBox = new TextBox
            {
                Text = "유배자_" + _clientId.Substring(4),
                Background = BrushFromHex("#182030"),
                Foreground = BrushFromHex("#67D3F5"),
                BorderBrush = BrushFromHex("#33425E"),
                Padding = new Thickness(5, 4, 5, 4),
                FontSize = 11
            };
            Grid.SetColumn(_nickBox, 0);
            inputGrid.Children.Add(_nickBox);

            _inputBox = new TextBox
            {
                Background = BrushFromHex("#182030"),
                Foreground = BrushFromHex("#EEF1F7"),
                BorderBrush = BrushFromHex("#33425E"),
                Padding = new Thickness(6, 4, 6, 4),
                FontSize = 11.5
            };
            _inputBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    SendCurrentInput();
                    e.Handled = true;
                }
            };
            Grid.SetColumn(_inputBox, 2);
            inputGrid.Children.Add(_inputBox);

            Button sendBtn = new Button
            {
                Content = "전송",
                Padding = new Thickness(10, 4, 10, 4),
                Background = BrushFromHex("#DFB86B"),
                Foreground = BrushFromHex("#101218"),
                BorderThickness = new Thickness(0),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand
            };
            sendBtn.Click += delegate { SendCurrentInput(); };
            Grid.SetColumn(sendBtn, 4);
            inputGrid.Children.Add(sendBtn);

            Grid.SetRow(inputGrid, 3);
            layout.Children.Add(inputGrid);

            Content = root;
            UpdateTabHighlight();
        }

        private Button MakeTabBtn(string label, string ch)
        {
            Button b = new Button
            {
                Content = label,
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 4, 0),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            b.Click += delegate
            {
                _channel = ch;
                UpdateTabHighlight();
                RefreshMessages();
            };
            return b;
        }

        private void UpdateTabHighlight()
        {
            StyleTab(_tabGeneral, _channel == "general");
            StyleTab(_tabPrice, _channel == "price");
            StyleTab(_tabBuild, _channel == "build");
        }

        private static void StyleTab(Button b, bool active)
        {
            b.Background = active ? BrushFromHex("#33DFB86B") : BrushFromHex("#1A2030");
            b.Foreground = active ? BrushFromHex("#F3CF82") : BrushFromHex("#96A0B5");
            b.BorderBrush = active ? BrushFromHex("#DFB86B") : BrushFromHex("#2E3A54");
        }

        private void SendCurrentInput()
        {
            string err;
            ChatMessage posted = _chat.PostMessage(_channel, _clientId, _nickBox.Text, "HUD", _inputBox.Text, "", "", "", out err);
            if (posted != null)
            {
                _inputBox.Text = "";
                RefreshMessages();
            }
            else if (!string.IsNullOrEmpty(err))
            {
                _statusText.Text = err;
            }
        }

        public void OnMessageAdded(ChatMessage msg)
        {
            if (msg != null && msg.channel == _channel)
            {
                RefreshMessages();
            }
        }

        public void RefreshMessages()
        {
            _messagesPanel.Children.Clear();
            List<ChatMessage> msgs = _chat.GetMessages(_channel);
            foreach (ChatMessage m in msgs)
            {
                StackPanel line = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
                TextBlock tb = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };

                tb.Inlines.Add(new System.Windows.Documents.Run("[" + m.sentAt + "] ") { Foreground = BrushFromHex("#6B7790") });
                tb.Inlines.Add(new System.Windows.Documents.Run(m.nickname + ": ")
                {
                    Foreground = m.isSystem ? BrushFromHex("#F3CF82") : BrushFromHex("#67D3F5"),
                    FontWeight = FontWeights.Bold
                });
                tb.Inlines.Add(new System.Windows.Documents.Run(m.text)
                {
                    Foreground = m.isSystem ? BrushFromHex("#D6DDEA") : BrushFromHex("#EEF1F7")
                });
                if (!string.IsNullOrEmpty(m.sharedItemName))
                {
                    tb.Inlines.Add(new System.Windows.Documents.Run(string.Format(" [{0} · {1}]", m.sharedItemName, m.sharedItemPrice))
                    {
                        Foreground = BrushFromHex("#F3CF82"),
                        FontWeight = FontWeights.Bold
                    });
                }
                if (m.scamWarning)
                {
                    tb.Inlines.Add(new System.Windows.Documents.Run(" [⚠ 버스/거래 사기 미보장]")
                    {
                        Foreground = BrushFromHex("#FF8E96"),
                        FontWeight = FontWeights.Bold
                    });
                }
                line.Children.Add(tb);
                _messagesPanel.Children.Add(line);
            }
            _scrollViewer.ScrollToEnd();
        }
    }
}
