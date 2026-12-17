using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExilePulse
{
    public class UserNotesData
    {
        public string gear { get; set; }
        public string craft { get; set; }
        public string free { get; set; }

        public UserNotesData()
        {
            gear = "예) 번개 저항 75% 맞추기 / 이동속도 30%+ 장화 구매";
            craft = "예) ilvl 82 자수정 반지 — 빈 접미에 카오스 저항 노리기";
            free = "";
        }
    }

    /// <summary>
    /// Translucent, resizable in-game sticky note overlay (Shift+Space) auto-saved to data/user_notes.json.
    /// </summary>
    public class QuickNoteWindow : Window
    {
        private readonly DataRepository _repo;
        private UserNotesData _notes;
        private string _activeTab = "gear";
        private bool _compactOpacity;
        private bool _loadingText;

        private Button _tabGear;
        private Button _tabCraft;
        private Button _tabFree;
        private TextBox _editorBox;
        private TextBlock _statusText;

        private string NotesPath { get { return Path.Combine(_repo.DataDir, "user_notes.json"); } }

        public QuickNoteWindow(DataRepository repo)
        {
            _repo = repo;
            LoadNotes();

            Title = "ExilePulse 빠른 메모 (Shift+Space)";
            Width = 340;
            Height = 250;
            MinWidth = 260;
            MinHeight = 180;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            Left = Math.Max(20, SystemParameters.WorkArea.Right - 365);
            Top = 260;

            BuildUi();
            SwitchTab("gear");

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    SaveNotes();
                    Hide();
                    e.Handled = true;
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
                Background = BrushFromHex("#EC141925"),
                BorderBrush = BrushFromHex("#88DFB86B"),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8)
            };

            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Child = layout;

            // Header
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            head.Children.Add(new TextBlock
            {
                Text = "📝 빠른 메모장 (Shift+Space)",
                Foreground = BrushFromHex("#F3CF82"),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });

            StackPanel headBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button alphaBtn = MakeMiniBtn("투명", "#222A3D", "#D6DDEA");
            alphaBtn.Click += delegate
            {
                _compactOpacity = !_compactOpacity;
                Opacity = _compactOpacity ? 0.62 : 0.96;
            };
            Button copyBtn = MakeMiniBtn("복사", "#1D283A", "#67D3F5");
            copyBtn.Margin = new Thickness(4, 0, 0, 0);
            copyBtn.Click += delegate
            {
                try { Clipboard.SetText(_editorBox.Text ?? ""); } catch { }
                _statusText.Text = "✓ 현재 탭 메모를 클립보드에 복사했습니다";
            };
            Button closeBtn = MakeMiniBtn("×", "#2B1E24", "#F16A73");
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            closeBtn.Click += delegate { SaveNotes(); Hide(); };

            headBtns.Children.Add(alphaBtn);
            headBtns.Children.Add(copyBtn);
            headBtns.Children.Add(closeBtn);
            Grid.SetColumn(headBtns, 1);
            head.Children.Add(headBtns);
            Grid.SetRow(head, 0);
            layout.Children.Add(head);

            // Tabs
            StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            _tabGear = MakeTabBtn("목표 장비", "gear");
            _tabCraft = MakeTabBtn("크래프팅", "craft");
            _tabFree = MakeTabBtn("자유 메모", "free");
            tabs.Children.Add(_tabGear);
            tabs.Children.Add(_tabCraft);
            tabs.Children.Add(_tabFree);
            Grid.SetRow(tabs, 1);
            layout.Children.Add(tabs);

            // Text editor
            _editorBox = new TextBox
            {
                AcceptsReturn = true,
                AcceptsTab = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = BrushFromHex("#0E121B"),
                Foreground = BrushFromHex("#EEF1F7"),
                CaretBrush = BrushFromHex("#F3CF82"),
                BorderBrush = BrushFromHex("#2E3B56"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 6, 7, 6),
                FontSize = 12
            };
            _editorBox.TextChanged += delegate
            {
                if (_loadingText) return;
                StoreActiveText();
                SaveNotes();
            };
            Grid.SetRow(_editorBox, 2);
            layout.Children.Add(_editorBox);

            // Footer
            _statusText = new TextBlock
            {
                Text = "자동 저장됨 (data/user_notes.json) · ESC 닫기",
                Foreground = BrushFromHex("#8A95AC"),
                FontSize = 10,
                Margin = new Thickness(0, 5, 14, 0)
            };
            Grid.SetRow(_statusText, 3);
            layout.Children.Add(_statusText);

            Content = root;
        }

        private Button MakeMiniBtn(string text, string bgHex, string fgHex)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(6, 1, 6, 1),
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderBrush = BrushFromHex("#3A4763"),
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
                Cursor = Cursors.Hand
            };
        }

        private Button MakeTabBtn(string label, string key)
        {
            Button b = new Button
            {
                Content = label,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 5, 0),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            b.Click += delegate { SwitchTab(key); };
            return b;
        }

        private void SwitchTab(string key)
        {
            StoreActiveText();
            _activeTab = key;
            StyleTab(_tabGear, _activeTab == "gear");
            StyleTab(_tabCraft, _activeTab == "craft");
            StyleTab(_tabFree, _activeTab == "free");

            _loadingText = true;
            if (_activeTab == "gear") _editorBox.Text = _notes.gear ?? "";
            else if (_activeTab == "craft") _editorBox.Text = _notes.craft ?? "";
            else _editorBox.Text = _notes.free ?? "";
            _loadingText = false;
        }

        private static void StyleTab(Button b, bool active)
        {
            b.Background = active ? BrushFromHex("#33DFB86B") : BrushFromHex("#1A2030");
            b.Foreground = active ? BrushFromHex("#F3CF82") : BrushFromHex("#96A0B5");
            b.BorderBrush = active ? BrushFromHex("#DFB86B") : BrushFromHex("#2E3A54");
        }

        private void StoreActiveText()
        {
            if (_notes == null || _editorBox == null) return;
            if (_activeTab == "gear") _notes.gear = _editorBox.Text;
            else if (_activeTab == "craft") _notes.craft = _editorBox.Text;
            else _notes.free = _editorBox.Text;
        }

        private void LoadNotes()
        {
            try
            {
                if (File.Exists(NotesPath))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    UserNotesData loaded = js.Deserialize<UserNotesData>(File.ReadAllText(NotesPath, Encoding.UTF8));
                    if (loaded != null) { _notes = loaded; return; }
                }
            }
            catch { }
            _notes = new UserNotesData();
        }

        private void SaveNotes()
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(NotesPath, js.Serialize(_notes), Encoding.UTF8);
                if (_statusText != null) _statusText.Text = "✓ 자동 저장됨 (" + DateTime.Now.ToString("HH:mm:ss") + ")";
            }
            catch { }
        }
    }
}
