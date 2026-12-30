using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChatSkin
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            if (Setup.MoveIn()) return;
            using (var one = new Mutex(true, "ChatSkin.single", out bool first))
            {
                if (!first) { Setup.ShowRunning(); return; }
                var app = new Application();
                var w = new MainWindow();
                app.DispatcherUnhandledException += (s, e) => { w.Kakao.LastError = e.Exception.Message; e.Handled = true; };
                app.SessionEnding += (s, e) => w.Kakao.Stop();
                app.Run(w);
            }
        }
    }

    class MainWindow : Window
    {
        static Brush B(string c) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }
        static readonly Brush Bg = B("#FAF9F5"), Side = B("#F5F4ED"), Line = B("#E3E1D7"), Ink = B("#1F1E1D"), Soft = B("#73726C"),
            Bubble = B("#F0EEE6"), Hover = B("#EAE8DF"), Accent = B("#D97757"), White = B("#FFFFFF");
        static readonly FontFamily Sans = new FontFamily("Segoe UI, Malgun Gothic"), Serif = new FontFamily("Georgia, Malgun Gothic");
        const string RoomTitle = "복습테스트 초안 검토"; // whatever room is open, it always goes by this name
        const int RoomRow = 2;                          // and always sits at this place among the made-up conversations
        const double StripHeight = 90;                  // how much of the real chat list shows

        public readonly Kakao Kakao = new Kakao();
        readonly StackPanel recents = new StackPanel(), feed = new StackPanel { MaxWidth = 720, Margin = new Thickness(28, 20, 28, 24) };
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        readonly TextBlock title = new TextBlock { FontSize = 14, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBox input = new TextBox();
        readonly TextBlock hint = new TextBlock(), notice = new TextBlock();
        readonly Dictionary<IntPtr, string> drafts = new Dictionary<IntPtr, string>();
        readonly string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatSkin", "me.txt");
        readonly Image listImage = new Image();
        Border listBox; TextBlock listCap; ListPicture picture; double listTop;
        LoginCover login;
        Room current;
        readonly List<Cover> covers = Cover.Load();
        bool stripOpen = true;
        TextBlock stripToggle;
        string StripFile => Path.Combine(Path.GetDirectoryName(settings), "list.txt");
        readonly TextBox search = new TextBox();
        readonly StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal };
        readonly System.Windows.Threading.DispatcherTimer searchWait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        TextBlock searchHint;
        double zoom = 1;
        int coverNow = -1;
        bool cover;
        string me = "", lastSent;

        public MainWindow()
        {
            Title = "Claude"; Width = 1180; Height = 780; MinWidth = 620; MinHeight = 420;
            Background = Bg; FontFamily = Sans; FontSize = 14; Foreground = Ink; UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Icon = StarIcon();
            try { me = File.ReadAllText(settings).Trim(); } catch { }
            Kakao.NeedName = me.Length == 0;
            Width = Math.Min(Width, SystemParameters.WorkArea.Width); Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            try { zoom = Math.Max(0.7, Math.Min(2, double.Parse(File.ReadAllText(ZoomFile), System.Globalization.CultureInfo.InvariantCulture))); } catch { }
            try { stripOpen = File.ReadAllText(StripFile).Trim() != "closed"; } catch { }
            Content = Layout(); ApplyZoom();
            PreviewMouseWheel += (s, e) => { if (Keyboard.Modifiers == ModifierKeys.Control) { SetZoom(zoom + (e.Delta > 0 ? 0.1 : -0.1)); e.Handled = true; } };
            Kakao.RoomsChanged += () => Dispatcher.BeginInvoke(new Action(OnRooms));
            Kakao.MessagesChanged += r => Dispatcher.BeginInvoke(new Action(() => { bool learned = LearnName(r); if ((learned || r == current) && !cover) Render(); }));
            Kakao.ListChanged += p => Dispatcher.BeginInvoke(new Action(() => { picture = p; DrawList(); }));
            Kakao.Trouble += t => Dispatcher.BeginInvoke(new Action(() => { Notice(t); }));
            Kakao.RoomOpened += r => Dispatcher.BeginInvoke(new Action(() => { if (Kakao.HideWindows && Kakao.Rooms.Contains(r)) { OnRooms(); Open(r); ComeForward(); } }));
            Kakao.SendFinished += (r, ok, info) => Dispatcher.BeginInvoke(new Action(() => OnSent(r, ok, info)));
            Closing += (s, e) => { Hide(); login?.Dispose(); Kakao.Stop(); };
            Loaded += (s, e) => { input.Focus(); Kakao.Start(); login = new LoginCover(() => Kakao.HideWindows); login.WindowShown += Kakao.Wake; login.Fronted += OnFronted; };
            Activated += (s, e) => Kakao.Active = true; Deactivated += (s, e) => Kakao.Active = false;
            OnRooms();
        }

        // ---------- text size ----------
        string ZoomFile => Path.Combine(Path.GetDirectoryName(settings), "zoom.txt");
        void SetZoom(double z)
        {
            z = Math.Round(Math.Max(0.7, Math.Min(2, z)), 1);
            if (z == zoom) return;
            zoom = z; ApplyZoom(); DrawRooms(Kakao.Rooms); Render();
            try { Directory.CreateDirectory(Path.GetDirectoryName(ZoomFile)); File.WriteAllText(ZoomFile, z.ToString(System.Globalization.CultureInfo.InvariantCulture)); } catch { }
        }
        void ApplyZoom() { input.FontSize = hint.FontSize = 15 * zoom; search.FontSize = searchHint.FontSize = 14 * zoom; }

        // ---------- layout ----------
        UIElement Layout()
        {
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(256) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            var side = new DockPanel { LastChildFill = true };
            var brand = new TextBlock { Text = "Claude", FontFamily = Serif, FontSize = 21, Margin = new Thickness(18, 14, 0, 14) };
            DockPanel.SetDock(brand, Dock.Top); side.Children.Add(brand);
            var fresh = Row("＋   새 채팅", () => ShowCover(-1)); fresh.Margin = new Thickness(8, 0, 8, 14);
            ((TextBlock)fresh.Child).Foreground = Accent;
            DockPanel.SetDock(fresh, Dock.Top); side.Children.Add(fresh);
            fresh.Margin = new Thickness(8, 0, 8, 0);
            var find = SearchRow(); DockPanel.SetDock(find, Dock.Top); side.Children.Add(find);
            var cap = new TextBlock { Text = "최근 항목", FontSize = 12, Foreground = Soft, Margin = new Thickness(18, 0, 0, 6) };
            DockPanel.SetDock(cap, Dock.Top); side.Children.Add(cap);
            Border menuRow = null;
            menuRow = Row("설정", () => OpenMenu(menuRow)); menuRow.Margin = new Thickness(8);
            DockPanel.SetDock(menuRow, Dock.Bottom); side.Children.Add(menuRow);
            stripToggle = new TextBlock { FontSize = 12, Foreground = Soft, Background = Brushes.Transparent, Cursor = Cursors.Hand, Padding = new Thickness(0, 3, 10, 3), Margin = new Thickness(18, 11, 0, 3), HorizontalAlignment = HorizontalAlignment.Left };
            stripToggle.MouseLeftButtonUp += (s, e) => ToggleStrip();
            foreach (var t in new[] { "채팅", "친구" })
            {
                int n = t == "친구" ? 0 : 1;
                var b = new TextBlock { Text = t, FontSize = 12, Foreground = Soft, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 14, 0), ToolTip = t + " 목록 보기" };
                b.MouseLeftButtonUp += (s, e) => { search.Text = ""; Kakao.Tab(n); };
                tabs.Children.Add(b);
            }
            tabs.Margin = new Thickness(18, 2, 0, 6); 
            listCap = new TextBlock { Text = "목록 불러오기", FontSize = 12, Foreground = Soft, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(18, 2, 0, 6) };
            listCap.MouseLeftButtonUp += (s, e) => LoadList();
            
            listBox = new Border { ClipToBounds = true, Background = Brushes.Transparent, Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand, Child = listImage };
            listImage.Stretch = Stretch.Fill; listImage.HorizontalAlignment = HorizontalAlignment.Left; listImage.VerticalAlignment = VerticalAlignment.Top;
            RenderOptions.SetBitmapScalingMode(listImage, BitmapScalingMode.NearestNeighbor); // drawn pixel for pixel
            listBox.MouseLeftButtonUp += (s, e) =>
            {
                if (picture == null) return;
                var at = e.GetPosition(listImage); double k = VisualTreeHelper.GetDpi(this).DpiScaleX / zoom;
                int x = (int)(at.X * k), y = (int)(at.Y * k);
                if (x >= 0 && y >= 0 && x < picture.Width && y < picture.Height) { Notice(null); Kakao.PickRow(x + picture.Left, y); }
            };
            listBox.MouseWheel += (s, e) =>
            {
                // First move what is cut off at the bottom of the side bar, then let KakaoTalk scroll its list.
                double max = Math.Max(0, listImage.Height - listBox.ActualHeight), next = Math.Max(0, Math.Min(max, listTop - e.Delta / 120.0 * 70 * zoom)); // about one row a notch
                if (next != listTop) { listTop = next; listImage.Margin = new Thickness(0, -listTop, 0, 0); } else Kakao.ScrollList(e.Delta);
                e.Handled = true;
            };
            foreach (var e in new UIElement[] { listBox, listCap, tabs, stripToggle }) { DockPanel.SetDock(e, Dock.Bottom); side.Children.Add(e); }
            side.Children.Add(new ScrollViewer { Content = recents, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(8, 0, 8, 0), Focusable = false });
            root.Children.Add(new Border { Background = Side, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = side });

            var main = new DockPanel();
            Grid.SetColumn(main, 1); root.Children.Add(main);
            var top = new Border { Height = 48, Padding = new Thickness(20, 0, 20, 0), Child = title };
            DockPanel.SetDock(top, Dock.Top); main.Children.Add(top);
            var foot = Composer(); DockPanel.SetDock(foot, Dock.Bottom); main.Children.Add(foot);
            scroll.Content = feed; main.Children.Add(scroll);
            return root;
        }

        void ToggleStrip()
        {
            stripOpen = !(stripOpen || search.Text.Length > 0);
            if (search.Text.Length > 0) search.Text = "";
            DrawList();
            try { Directory.CreateDirectory(Path.GetDirectoryName(StripFile)); File.WriteAllText(StripFile, stripOpen ? "open" : "closed"); } catch { }
        }

        bool LoadList()
        {
            if (Kakao.LoadList()) return true;
            Notice("카톡이 꺼져 있어요. 먼저 켜 주세요."); return false;
        }

        UIElement SearchRow()
        {
            var g = new Grid();
            searchHint = new TextBlock { Text = "채팅 검색", Foreground = Ink, IsHitTestVisible = false, Margin = new Thickness(2, 0, 0, 0) };
            search.BorderThickness = new Thickness(0); search.Background = Brushes.Transparent; search.Foreground = Ink; search.Padding = new Thickness(0);
            System.Windows.Automation.AutomationProperties.SetName(search, "채팅 검색");
            g.Children.Add(search); g.Children.Add(searchHint);
            var d = new DockPanel();
            d.Children.Add(new TextBlock { Text = "⌕", FontSize = 14, Width = 23, VerticalAlignment = VerticalAlignment.Center });
            d.Children.Add(g);
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(8, 0, 8, 14), Background = Brushes.Transparent, Cursor = Cursors.IBeam, Child = d };
            b.MouseLeftButtonDown += (s, e) => { search.Focus(); e.Handled = true; };
            search.GotKeyboardFocus += (s, e) => { b.Background = Hover; if (picture == null) LoadList(); };
            search.LostKeyboardFocus += (s, e) => b.Background = Brushes.Transparent;
            search.TextChanged += (s, e) => { searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; searchWait.Stop(); searchWait.Start(); DrawList(); };
            searchWait.Tick += (s, e) => { searchWait.Stop(); listTop = 0; listImage.Margin = new Thickness(0); Kakao.Search(search.Text.Trim()); };
            search.PreviewKeyDown += (s, e) =>
            {
                bool composing = e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter;
                if (e.Key != Key.Enter && !composing) return;
                if (!composing) e.Handled = true;
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) }; // lets the last Korean syllable finish
                t.Tick += (a, c) =>
                {
                    t.Stop();
                    if (search.Text.Trim().Length == 0 || Kakao.Expecting) return;
                    searchWait.Stop(); Notice(null); Kakao.Search(search.Text.Trim()); Kakao.OpenFirst();
                };
                t.Start();
            };
            return b;
        }

        FrameworkElement Composer()
        {
            input.AcceptsReturn = false; input.TextWrapping = TextWrapping.Wrap; input.MaxHeight = 160; input.MinHeight = 26;
            input.BorderThickness = new Thickness(0); input.Background = Brushes.Transparent; input.FontSize = 15; input.Foreground = Ink;
            input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            input.FocusVisualStyle = null;
            System.Windows.Automation.AutomationProperties.SetName(input, "메시지 입력");
            hint.Text = "답글을 입력하세요..."; hint.FontSize = 15; hint.Foreground = Soft; hint.IsHitTestVisible = false; hint.Margin = new Thickness(3, 1, 0, 0);
            input.TextChanged += (s, e) => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // Enter pressed while a Korean syllable is still being composed: let the IME finish it, then send.
                    // If the IME also passes the Enter on, the box is already empty and nothing is sent twice.
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
                    t.Tick += (a, b) => { t.Stop(); Submit(); };
                    t.Start();
                    return;
                }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) { int i = input.CaretIndex; input.SelectedText = "\n"; input.SelectionLength = 0; input.CaretIndex = i + 1; }
                else Submit();
            };

            var box = new Grid(); box.Children.Add(input); box.Children.Add(hint);
            var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            bar.Children.Add(new TextBlock { Text = "＋", FontSize = 17, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center });
            var send = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(8), Background = Accent, Cursor = Cursors.Hand, ToolTip = "보내기",
                Child = new TextBlock { Text = "↑", Foreground = White, FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            send.MouseLeftButtonUp += (s, e) => Submit();
            DockPanel.SetDock(send, Dock.Right); bar.Children.Add(send);
            var model = new TextBlock { Text = "Sonnet 5.6", FontSize = 13, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(model, Dock.Right); bar.Children.Add(model);

            var inner = new StackPanel(); inner.Children.Add(box); inner.Children.Add(bar);
            var card = new Border { Background = White, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 14, 12, 10), Child = inner };
            notice.FontSize = 13; notice.Foreground = B("#A33D22"); notice.Margin = new Thickness(6, 0, 0, 8); notice.TextWrapping = TextWrapping.Wrap; notice.Visibility = Visibility.Collapsed;
            var all = new StackPanel { MaxWidth = 760, Margin = new Thickness(20, 0, 20, 10) };
            all.Children.Add(notice); all.Children.Add(card);
            all.Children.Add(new TextBlock { Text = "Claude는 실수를 할 수 있습니다. 응답을 다시 한번 확인해 주세요.", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 12, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) });
            return all;
        }

        Border Row(string text, Action click)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, FontSize = 14 * zoom, TextTrimming = TextTrimming.CharacterEllipsis } };
            b.MouseEnter += (s, e) => { if (b.Tag == null) b.Background = Hover; };
            b.MouseLeave += (s, e) => { if (b.Tag == null) b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }

        static MenuItem Item(string text, Action a) { var m = new MenuItem { Header = text }; m.Click += (s, e) => a(); return m; }

        void OpenMenu(UIElement at)
        {
            var m = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Top };
            m.Items.Add(Item(Kakao.HideWindows ? "원래 창 다시 보이기" : "원래 창 숨기기", () => { Kakao.HideWindows = !Kakao.HideWindows; }));
            m.Items.Add(Item(Kakao.Peeking ? "원래 목록 창 숨기기" : "원래 목록 창 보기", () => { if (!Kakao.TogglePeek()) Notice("카톡이 꺼져 있어요. 먼저 켜 주세요."); }));
            m.Items.Add(Item("문제 정보 복사", () => { try { Clipboard.SetText(Kakao.Diagnose()); Notice("문제 정보를 복사했어요. 대화 내용과 이름은 들어 있지 않아요."); } catch { Notice("복사하지 못했어요. 다시 눌러 주세요."); } }));
            m.Items.Add(new Separator());
            m.Items.Add(Item("끝내기", Close));
            m.IsOpen = true;
        }

        // ---------- rooms ----------
        void OnRooms()
        {
            var rooms = Kakao.Rooms;
            if (current != null && !rooms.Contains(current)) current = null;
            if (current == null && rooms.Length > 0 && !cover) { Open(rooms[0]); return; }
            DrawRooms(rooms);
            if (current == null) Render();
        }

        // The user picked a room in KakaoTalk's own list. Its real window is off screen, so show it here.
        void OnFronted(IntPtr h, bool fromKakao)
        {
            var r = Kakao.Rooms.FirstOrDefault(x => x.Top == h);
            if (r == null || !Kakao.HideWindows) return;
            Kakao.DropTab(r);
            if (fromKakao || Kakao.Expecting) { Kakao.Arrived(); Open(r); ComeForward(); }
        }

        void ComeForward()
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            uint me = Win32.GetCurrentThreadId(), front = Win32.GetWindowThreadProcessId(LoginCover.GetForegroundWindow(), out _);
            bool joined = front != 0 && front != me && Win32.AttachThreadInput(me, front, true); // Windows only lets the front program hand over focus
            try { Topmost = true; LoginCover.SetForegroundWindow(h); Topmost = false; } finally { if (joined) Win32.AttachThreadInput(me, front, false); }
            Activate(); input.Focus();
        }

        void DrawList()
        {
            bool open = stripOpen || search.Text.Length > 0, on = picture != null && open; // search results show even while folded
            stripToggle.Text = open ? "접기 ▾" : "더 보기 ▸";
            tabs.Visibility = listBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            listCap.Visibility = open && !on ? Visibility.Visible : Visibility.Collapsed;
            listBox.Height = StripHeight * zoom;
            if (!on) return;
            double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var b = BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Bgra32, null, picture.Pixels, picture.Width * 4); b.Freeze();
            listImage.Source = b; listImage.Width = picture.Width / k * zoom; listImage.Height = picture.Height / k * zoom;
            RenderOptions.SetBitmapScalingMode(listImage, zoom == 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        }

        void DrawRooms(Room[] rooms)
        {
            DrawList();
            recents.Children.Clear();
            for (int i = 0; i <= covers.Count; i++)
            {
                if (i == Math.Min(RoomRow, covers.Count)) recents.Children.Add(RoomEntry());
                if (i == covers.Count) break;
                int n = i;
                var row = Row(covers[n].Title, () => ShowCover(n));
                if (cover && n == coverNow) { row.Tag = "on"; row.Background = Hover; }
                recents.Children.Add(row);
            }
        }

        // The open KakaoTalk room, looking like any other conversation. It stays there while covered; clicking it goes back.
        Border RoomEntry()
        {
            var room = current;
            var row = Row(RoomTitle, () => SetCover(false));
            if (!cover) { row.Tag = "on"; row.Background = Hover; }
            if (room == null) return row;
            if (room.Unread && cover)
            {
                var g = new DockPanel();
                var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Accent, Margin = new Thickness(6, 0, 0, 0) };
                var t = (TextBlock)row.Child; row.Child = null;
                DockPanel.SetDock(dot, Dock.Right); g.Children.Add(dot); g.Children.Add(t); row.Child = g;
            }
            if (!cover)
            {
                row.ToolTip = room.Title; ToolTipService.SetInitialShowDelay(row, 1200); // the real name, never while covered
                row.ContextMenu = new ContextMenu();
                row.ContextMenu.Items.Add(Item("대화방 닫기", () => Kakao.Close(room)));
            }
            return row;
        }

        void Open(Room r)
        {
            if (current != null && !cover) drafts[current.Top] = input.Text;
            current = r; cover = false;
            if (search.Text.Length > 0) search.Text = "";
            input.Text = drafts.TryGetValue(r.Top, out var d) ? d : ""; input.CaretIndex = input.Text.Length;
            Notice(null);
            Kakao.Select(r);
            if (Kakao.HideWindows) Kakao.CloseOthers(r);
            LearnName(r);
            DrawRooms(Kakao.Rooms); Render(true); input.Focus();
        }

        // A made-up conversation, or an empty new one (-1), in place of the room. The room's entry in the list leads back.
        void ShowCover(int n)
        {
            coverNow = n;
            if (!cover) SetCover(true); else { DrawRooms(Kakao.Rooms); Render(true); }
        }

        void SetCover(bool on)
        {
            if (on == cover) return;
            if (on)
            {
                if (current != null) drafts[current.Top] = input.Text;
                cover = true; input.Text = ""; Notice(null); Kakao.Select(null);
                DrawRooms(Kakao.Rooms); Render(true);
            }
            else if (current != null) Open(current);
            else { cover = false; OnRooms(); Render(true); }
        }

        // ---------- sending ----------
        void Submit()
        {
            var text = input.Text.Trim();
            if (text.Length == 0 || cover || current == null) return;
            input.Text = ""; drafts.Remove(current.Top); lastSent = text; Notice(null);
            Kakao.Send(current, text);
        }

        void OnSent(Room r, bool ok, string info)
        {
            if (ok) return;
            if (r == current && !cover) { if (input.Text.Length == 0) { input.Text = lastSent; input.CaretIndex = input.Text.Length; } Notice(info); }
            else drafts[r.Top] = lastSent;
        }

        void Notice(string t) { notice.Text = t ?? ""; notice.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible; }

        // ---------- which messages are mine ----------
        bool LearnName(Room r)
        {
            if (me.Length > 0 || r.Messages == null) return false;
            var last = r.Messages.LastOrDefault(m => !m.System);
            if (lastSent != null && r == current && last != null && last.Text.Replace("\r", "") == lastSent.Replace("\r", "")) { SaveName(last.Sender); return true; }
            var names = r.Messages.Where(m => !m.System && !string.IsNullOrEmpty(m.Sender)).Select(m => m.Sender).Distinct().ToArray();
            if (names.Length == 2 && names.Count(n => n == r.Title) == 1) { SaveName(names.First(n => n != r.Title)); return true; }
            return false;
        }

        void SaveName(string n)
        {
            me = n; Kakao.NeedName = false;
            try { Directory.CreateDirectory(Path.GetDirectoryName(settings)); File.WriteAllText(settings, n); } catch { }
        }

        // ---------- conversation ----------
        void Render(bool toEnd = false)
        {
            bool atEnd = toEnd || scroll.VerticalOffset >= scroll.ScrollableHeight - 40;
            feed.Children.Clear();
            if (cover && coverNow < 0) { title.Text = "새 대화"; Empty("무엇을 도와드릴까요?"); }
            else if (cover) { title.Text = covers[coverNow].Title; DrawCover(); }
            else if (current == null) { title.Text = RoomTitle; Empty("무엇을 도와드릴까요?"); }
            else
            {
                title.Text = RoomTitle;
                if (current.Messages == null)
                    Empty(current.Failures == 0 ? "불러오는 중..." : "대화를 읽지 못했어요.\n왼쪽 아래 설정에서 '문제 정보 복사'를 눌러 보내 주세요.");
                else DrawMessages(current.Messages);
            }
            if (atEnd) Dispatcher.BeginInvoke(new Action(scroll.ScrollToEnd), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        void Empty(string t) => feed.Children.Add(new TextBlock { Text = t, FontFamily = Serif, FontSize = 20, Foreground = Soft, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 170, 0, 0), LineHeight = 32 });

        void DrawMessages(List<Msg> all)
        {
            var msgs = all.Skip(Math.Max(0, all.Count - 200)).ToList();
            bool group = msgs.Where(m => !m.System && m.Sender != me).Select(m => m.Sender).Distinct().Count() > 1;
            string prev = null;
            foreach (var m in msgs)
            {
                if (m.System) { prev = null; continue; }
                if (m.Sender == me && me.Length > 0) Mine(m.Text, m);
                else Reply(m.Text, m, group && prev != m.Sender ? m.Sender : null, prev == m.Sender);
                prev = m.Sender;
            }
            if (prev != null && prev != me) Star();
        }

        void Mine(string text, Msg m)
        {
            var t = Body(text, Sans, 15 * zoom);
            feed.Children.Add(new Border { Background = Bubble, CornerRadius = new CornerRadius(14), Padding = new Thickness(15, 9, 15, 10), Margin = new Thickness(90, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Child = t, ToolTip = m?.Time });
        }

        void Reply(string text, Msg m, string label, bool follows)
        {
            if (label != null) feed.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Soft, Margin = new Thickness(0, 20, 0, 0) });
            var t = Body(text, Serif, 16 * zoom);
            t.Margin = new Thickness(0, label != null ? 4 : follows ? 9 : 20, 60, 0);
            if (m != null)
            {
                t.ToolTip = m.Time;
                t.ContextMenu = new ContextMenu();
                t.ContextMenu.Items.Add(Item("이 사람이 나예요", () => { SaveName(m.Sender); Render(); }));
            }
            feed.Children.Add(t);
        }

        static readonly Regex Url = new Regex(@"https?://[^\s]+", RegexOptions.Compiled);

        static TextBlock Body(string text, FontFamily f, double size)
        {
            var t = new TextBlock { FontFamily = f, FontSize = size, LineHeight = size * 1.6, TextWrapping = TextWrapping.Wrap, Foreground = Ink, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left };
            int at = 0;
            foreach (Match m in Url.Matches(text))
            {
                if (!Uri.TryCreate(m.Value, UriKind.Absolute, out var u)) continue;
                t.Inlines.Add(new Run(text.Substring(at, m.Index - at)));
                var h = new Hyperlink(new Run(m.Value)) { Foreground = Ink };
                h.Click += (s, e) => { try { System.Diagnostics.Process.Start(u.AbsoluteUri); } catch { } };
                t.Inlines.Add(h);
                at = m.Index + m.Length;
            }
            t.Inlines.Add(new Run(text.Substring(at)));
            return t;
        }

        void DrawCover()
        {
            bool mine = true;
            foreach (var l in covers[coverNow].Lines)
            {
                if (l.Key) Mine(l.Value, null); else Reply(l.Value, null, null, !mine);
                mine = l.Key;
            }
            Star();
        }

        // ---------- star ----------
        static Geometry StarShape(double r)
        {
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            for (int i = 0; i < 5; i++) g.Children.Add(new RectangleGeometry(new Rect(-r, -r * 0.1, r * 2, r * 0.2), r * 0.1, r * 0.1, new RotateTransform(i * 36 + 8)));
            g.Freeze(); return g;
        }
        void Star() => feed.Children.Add(new System.Windows.Shapes.Path { Data = StarShape(12), Fill = Accent, Width = 26, Height = 26, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 24, 0, 0) });

        static ImageSource StarIcon()
        {
            var v = new DrawingVisual();
            using (var c = v.RenderOpen())
            {
                c.DrawRoundedRectangle(Accent, null, new Rect(0, 0, 64, 64), 14, 14);
                c.PushTransform(new TranslateTransform(32, 32)); c.DrawGeometry(Bg, null, StarShape(21)); c.Pop();
            }
            var b = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b;
        }
    }
}
