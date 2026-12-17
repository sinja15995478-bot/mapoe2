using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ExilePulse
{
    public class ChatHudWindow : Window
    {
        private readonly ChatRoomService _chat;
        private readonly DataRepository _repo;
        private readonly string _clientId;
        private string _channel = "general";
        private readonly Dictionary<string, long> _clearedBeforeId = new Dictionary<string, long>();
        private List<ChatMessage> _remoteMessages;
        private int _remoteOnline = 1;
        private bool _usingRemote;
        private bool _pollBusy;
        private DispatcherTimer _pollTimer;

        private StackPanel _messagesPanel;
        private ScrollViewer _scrollViewer;
        private TextBox _nickBox;
        private TextBox _inputBox;
        private TextBlock _statusText;
        private Button _tabGeneral;
        private Button _tabPrice;
        private Button _tabBuild;

        public ChatHudWindow(ChatRoomService chat, DataRepository repo)
        {
            _chat = chat;
            _repo = repo;
            _clientId = "hud_" + Guid.NewGuid().ToString("N").Substring(0, 6);

            Title = "ExilePulse 유배자 수다방";
            Width = 415;
            Height = 265;
            MinWidth = 310;
            MinHeight = 180;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            Left = 24;
            Top = Math.Max(80, SystemParameters.WorkArea.Bottom - 305);

            BuildUi();
            RefreshMessages();

            _pollTimer = new DispatcherTimer();
            _pollTimer.Interval = TimeSpan.FromSeconds(3.5);
            _pollTimer.Tick += delegate
            {
                if (IsVisible && !string.IsNullOrEmpty(GetRemoteChatUrl()))
                {
                    PollRemoteAsync();
                }
            };
            _pollTimer.Start();

            IsVisibleChanged += delegate
            {
                if (IsVisible && !string.IsNullOrEmpty(GetRemoteChatUrl()))
                {
                    PollRemoteAsync();
                }
            };

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                NativeMethods.SetClickThrough(hwnd, false);
            };
        }

        private string GetRemoteChatUrl()
        {
            if (_repo != null && _repo.Manifest != null && !string.IsNullOrWhiteSpace(_repo.Manifest.chatServerUrl))
            {
                return _repo.Manifest.chatServerUrl.Trim().TrimEnd('/');
            }
            return "";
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
                Text = "연결 준비중",
                Foreground = BrushFromHex("#7AE8A8"),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Button clearBtn = new Button
            {
                Content = "지우기",
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 4, 0),
                Background = BrushFromHex("#1D2536"),
                Foreground = BrushFromHex("#96A0B5"),
                BorderBrush = BrushFromHex("#33415E"),
                BorderThickness = new Thickness(1),
                FontSize = 10,
                Cursor = Cursors.Hand
            };
            clearBtn.Click += delegate
            {
                List<ChatMessage> cur = GetActiveMessages();
                long maxId = 0;
                foreach (ChatMessage m in cur) { if (m.id > maxId) maxId = m.id; }
                _clearedBeforeId[_channel] = maxId;
                RefreshMessages();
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
            rightHead.Children.Add(clearBtn);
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
                if (!string.IsNullOrEmpty(GetRemoteChatUrl())) PollRemoteAsync();
                else RefreshMessages();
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

        private void PollRemoteAsync()
        {
            string baseUrl = GetRemoteChatUrl();
            if (string.IsNullOrEmpty(baseUrl) || _pollBusy) return;
            _pollBusy = true;
            string ch = _channel;
            string cid = _clientId;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                    using (WebClient wc = new WebClient())
                    {
                        wc.Encoding = Encoding.UTF8;
                        wc.Headers.Add("User-Agent", AppInfo.UserAgent);
                        string url = string.Format("{0}/api/chat/messages?channel={1}&clientId={2}",
                            baseUrl, Uri.EscapeDataString(ch), Uri.EscapeDataString(cid));
                        string raw = wc.DownloadString(url);
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(raw);
                        if (root != null && root.ContainsKey("ok") && Convert.ToBoolean(root["ok"]))
                        {
                            int online = root.ContainsKey("onlineCount") ? Convert.ToInt32(root["onlineCount"]) : 1;
                            List<ChatMessage> parsed = ParseRemoteMessages(root.ContainsKey("messages") ? root["messages"] : null);
                            Dispatcher.BeginInvoke((Action)delegate
                            {
                                if (_channel == ch)
                                {
                                    _usingRemote = true;
                                    _remoteOnline = online;
                                    _remoteMessages = parsed;
                                    _statusText.Text = string.Format("🌐 실시간 ({0}명)", online);
                                    _statusText.Foreground = BrushFromHex("#7AE8A8");
                                    RefreshMessages();
                                }
                            });
                        }
                    }
                }
                catch
                {
                    Dispatcher.BeginInvoke((Action)delegate
                    {
                        _usingRemote = false;
                        _statusText.Text = "로컬 수다방";
                        _statusText.Foreground = BrushFromHex("#96A0B5");
                    });
                }
                finally
                {
                    _pollBusy = false;
                }
            });
        }

        private static List<ChatMessage> ParseRemoteMessages(object rawObj)
        {
            List<ChatMessage> list = new List<ChatMessage>();
            IEnumerable seq = rawObj as IEnumerable;
            if (seq == null || rawObj is string) return list;

            foreach (object item in seq)
            {
                Dictionary<string, object> d = item as Dictionary<string, object>;
                if (d == null) continue;
                ChatMessage m = new ChatMessage();
                m.id = d.ContainsKey("id") && d["id"] != null ? Convert.ToInt64(d["id"]) : 0;
                m.channel = d.ContainsKey("channel") ? Convert.ToString(d["channel"]) : "general";
                m.nickname = d.ContainsKey("nickname") ? Convert.ToString(d["nickname"]) : "유배자";
                m.classTag = d.ContainsKey("classTag") ? Convert.ToString(d["classTag"]) : "";
                m.text = d.ContainsKey("text") ? Convert.ToString(d["text"]) : "";
                m.sentAt = d.ContainsKey("sentAt") ? Convert.ToString(d["sentAt"]) : "";
                m.sharedItemName = d.ContainsKey("sharedItemName") ? Convert.ToString(d["sharedItemName"]) : "";
                m.sharedItemPrice = d.ContainsKey("sharedItemPrice") ? Convert.ToString(d["sharedItemPrice"]) : "";
                m.scamWarning = d.ContainsKey("scamWarning") && d["scamWarning"] != null && Convert.ToBoolean(d["scamWarning"]);
                m.isSystem = d.ContainsKey("isSystem") && d["isSystem"] != null && Convert.ToBoolean(d["isSystem"]);
                list.Add(m);
            }
            return list;
        }

        private void SendCurrentInput()
        {
            string text = (_inputBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;
            string nick = string.IsNullOrWhiteSpace(_nickBox.Text) ? ("유배자_" + _clientId.Substring(4)) : _nickBox.Text.Trim();

            string remoteUrl = GetRemoteChatUrl();
            if (!string.IsNullOrEmpty(remoteUrl))
            {
                string ch = _channel;
                string cid = _clientId;
                _inputBox.Text = "";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["channel"] = ch;
                        payload["clientId"] = cid;
                        payload["nickname"] = nick;
                        payload["classTag"] = "인게임";
                        payload["text"] = text;
                        payload["sharedItemName"] = "";
                        payload["sharedItemPrice"] = "";
                        payload["sharedItemRaw"] = "";

                        using (WebClient wc = new WebClient())
                        {
                            wc.Encoding = Encoding.UTF8;
                            wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                            wc.Headers.Add("User-Agent", AppInfo.UserAgent);
                            string resp = wc.UploadString(remoteUrl + "/api/chat/send", "POST", js.Serialize(payload));
                            Dictionary<string, object> res = js.Deserialize<Dictionary<string, object>>(resp);
                            if (res != null && res.ContainsKey("ok") && Convert.ToBoolean(res["ok"]))
                            {
                                Dispatcher.BeginInvoke((Action)delegate { PollRemoteAsync(); });
                            }
                            else if (res != null && res.ContainsKey("error"))
                            {
                                string errMsg = Convert.ToString(res["error"]);
                                Dispatcher.BeginInvoke((Action)delegate
                                {
                                    _statusText.Text = errMsg;
                                    _statusText.Foreground = BrushFromHex("#FF8E96");
                                });
                            }
                        }
                    }
                    catch
                    {
                        Dispatcher.BeginInvoke((Action)delegate
                        {
                            string err;
                            _chat.PostMessage(ch, cid, nick, "HUD", text, "", "", "", out err);
                            _usingRemote = false;
                            RefreshMessages();
                        });
                    }
                });
                return;
            }

            string localErr;
            ChatMessage posted = _chat.PostMessage(_channel, _clientId, nick, "HUD", text, "", "", "", out localErr);
            if (posted != null)
            {
                _inputBox.Text = "";
                RefreshMessages();
            }
            else if (!string.IsNullOrEmpty(localErr))
            {
                _statusText.Text = localErr;
                _statusText.Foreground = BrushFromHex("#FF8E96");
            }
        }

        public void OnMessageAdded(ChatMessage msg)
        {
            if (!_usingRemote && msg != null && msg.channel == _channel)
            {
                RefreshMessages();
            }
        }

        private List<ChatMessage> GetActiveMessages()
        {
            if (_usingRemote && _remoteMessages != null) return _remoteMessages;
            return _chat.GetMessages(_channel);
        }

        public void RefreshMessages()
        {
            _messagesPanel.Children.Clear();
            List<ChatMessage> msgs = GetActiveMessages();
            long minId = _clearedBeforeId.ContainsKey(_channel) ? _clearedBeforeId[_channel] : 0;

            int rendered = 0;
            foreach (ChatMessage m in msgs)
            {
                if (m.id > 0 && m.id <= minId) continue;
                rendered++;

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

            if (rendered == 0)
            {
                _messagesPanel.Children.Add(new TextBlock
                {
                    Text = "표시할 대화가 없습니다. 새 메시지를 입력해 보세요.",
                    Foreground = BrushFromHex("#6B7790"),
                    FontSize = 11,
                    Margin = new Thickness(2, 6, 2, 6)
                });
            }
            _scrollViewer.ScrollToEnd();
        }
    }
}
