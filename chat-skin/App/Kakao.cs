using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ChatSkin
{
    class Msg { public string Sender, Time, Text; public bool System; }

    class Room
    {
        public IntPtr Top, List, Edit;
        public string Title;
        public bool Unread, Hidden;
        public Win32.RECT Home;
        public ulong Hash; public bool HasHash;
        public string LastText;
        public List<Msg> Messages;
        public DateTime LastCopy = DateTime.MinValue;
        public int Idle, Failures;
    }

    /// Talks to the KakaoTalk chat windows that are open on this PC. All work happens on one background thread.
    class Kakao
    {
        public event Action RoomsChanged;
        public event Action<Room> MessagesChanged, RoomOpened;
        public event Action<Room, bool, string> SendFinished;

        readonly ConcurrentQueue<Action> jobs = new ConcurrentQueue<Action>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent done = new ManualResetEvent(false);
        readonly List<Room> rooms = new List<Room>();
        volatile bool stop;
        volatile Room selected;
        public volatile bool HideWindows = true;
        public volatile bool NeedName; // still unknown which sender is the user: read every open room once to find out
        public string LastError = "";
        public volatile bool Active; // our window is in front, so keep the open conversation fresh
        bool scanned;
        ITaskbarList taskbar;

        // ---------- KakaoTalk's own chat list, shown inside our side bar ----------
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
        public event Action<ListPicture> ListChanged; // null = no list to show
        public event Action<string> Trouble;
        Room main;                 // the main KakaoTalk window (Edit is unused)
        readonly List<Room> minis = new List<Room>(); // small floating chat bubbles
        readonly Dictionary<IntPtr, int> miniSeen = new Dictionary<IntPtr, int>();
        volatile bool peek;        // the user asked to see the real main window
        ulong listHash; bool listShown; int blank; bool listBroken;
        int clickX, clickY, clickTry; DateTime clickAt;
        volatile bool clicking;

        public bool Expecting => clicking;
        public void Arrived() => clicking = false;

        static Room ProbeMain(IntPtr h)
        {
            var t = Win32.TitleOf(h);
            if ((t != "카카오톡" && t != "KakaoTalk") || !Win32.GetWindowRect(h, out var top) || top.R - top.L < 200) return null;
            IntPtr best = IntPtr.Zero; long area = 0;
            foreach (var c in Children(h))
            {
                var cls = Win32.ClassOf(c);
                if (cls.StartsWith("RICHEDIT", StringComparison.OrdinalIgnoreCase)) return null;
                if (!Win32.IsWindowVisible(c)) continue;
                if (Win32.TitleOf(c).StartsWith("LockModeView")) return null;
                if (!cls.StartsWith("EVA_VH_ListControl") || !Win32.GetWindowRect(c, out var r)) continue;
                long a = (long)(r.R - r.L) * (r.B - r.T);
                bool results = Win32.TitleOf(c).StartsWith("Search"); // search results lie on top of the normal list
                if (r.R - r.L > 150 && (a > area || (results && a > area / 2))) { area = results ? long.MaxValue : a; best = c; }
            }
            return best == IntPtr.Zero ? null : new Room { Top = h, List = best, Title = t };
        }

        static bool IsMini(IntPtr h)
        {
            if (Win32.ClassOf(h) != "EVA_Window_Dblclk" || !Win32.GetWindowRect(h, out var r) || r.R - r.L > 130 || r.B - r.T > 130) return false;
            return Children(h).Any(c => Win32.ClassOf(c).StartsWith("EVA_VH_ListControl"));
        }

        void ScanMain(List<IntPtr> tops)
        {
            Room found = null;
            foreach (var h in tops) { if (Rooms.Any(r => r.Top == h)) continue; found = ProbeMain(h); if (found != null) break; }
            if (main != null && (found == null || found.Top != main.Top)) { if (tops.Contains(main.Top)) Unhide(main); main = null; }
            if (found != null) { if (main == null) main = found; else main.List = found.List; }
            if (main != null) { if (HideWindows && !peek && !listBroken) Hide(main); else Unhide(main); }

            minis.RemoveAll(m => !tops.Contains(m.Top));
            foreach (var h in miniSeen.Keys.Where(k => !tops.Contains(k)).ToList()) miniSeen.Remove(h);
            foreach (var h in tops)
            {
                if (minis.Any(m => m.Top == h) || !IsMini(h)) continue;
                miniSeen.TryGetValue(h, out var n); miniSeen[h] = n + 1;
                if (n >= 2) minis.Add(new Room { Top = h }); // it stayed, so it is not a menu
            }
            foreach (var m in minis) if (HideWindows) Hide(m); else Unhide(m);
        }

        void PollList()
        {
            if (main == null || !main.Hidden) { if (listShown) { listShown = false; listHash = 0; ListChanged?.Invoke(null); } return; }
            var p = ListPicture.Take(main.Top, main.List);
            if (p == null || p.Blank)
            {
                if (++blank < 6) return;
                // Never leave the user without any list: give the real window back.
                listBroken = true; LastError = "list picture is blank"; Unhide(main); Trouble?.Invoke("채팅 목록을 가져오지 못해서 원래 창을 다시 띄웠어요."); return;
            }
            blank = 0;
            if (listShown && p.Hash == listHash) return;
            listHash = p.Hash; listShown = true; ListChanged?.Invoke(p);
        }

        /// Double-clicks a row of KakaoTalk's list. x, y are pixels inside the list.
        public void PickRow(int x, int y)
        {
            jobs.Enqueue(() => { if (main == null) return; clickX = x; clickY = y; clickTry = 0; clicking = true; Click(); });
            wake.Set();
        }

        void Click()
        {
            clickAt = DateTime.UtcNow; clickTry++;
            Win32.GetWindowThreadProcessId(main.Top, out var pid); AllowSetForegroundWindow(pid);
            var at = (IntPtr)((clickY << 16) | (clickX & 0xFFFF));
            Win32.PostMessage(main.List, 0x200, IntPtr.Zero, at);
            Win32.PostMessage(main.List, 0x201, (IntPtr)1, at); Win32.PostMessage(main.List, 0x202, IntPtr.Zero, at);
            if (clickTry == 1) { Win32.PostMessage(main.List, 0x203, (IntPtr)1, at); Win32.PostMessage(main.List, 0x202, IntPtr.Zero, at); }
            else { Win32.PostMessage(main.List, 0x100, (IntPtr)13, (IntPtr)0x001C0001); Win32.PostMessage(main.List, 0x101, (IntPtr)13, (IntPtr)unchecked((int)0xC01C0001)); }
        }

        void CheckClick()
        {
            if (!clicking) return;
            if (main == null) { clicking = false; return; }
            if ((DateTime.UtcNow - clickAt).TotalSeconds < 1.6) return;
            if (clickTry < 2) { Click(); return; }
            clicking = false; LastError = "row click opened nothing";
            Trouble?.Invoke("방이 열리지 않았어요. 설정에서 '원래 목록 창 보기'를 눌러 열어 주세요.");
        }

        public void ScrollList(int delta)
        {
            jobs.Enqueue(() =>
            {
                if (main == null || !Win32.GetWindowRect(main.List, out var r)) return;
                int x = (r.L + r.R) / 2, y = (r.T + r.B) / 2;
                Win32.PostMessage(main.List, 0x20A, (IntPtr)(delta << 16), (IntPtr)((y << 16) | (x & 0xFFFF)));
                Thread.Sleep(60);
            });
            wake.Set();
        }

        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

        /// KakaoTalk's search box for the list that is showing. It sits next to the list, zero-sized while folded away.
        /// Only that one will do: the lock screen has input boxes in the same window.
        IntPtr SearchBox()
        {
            if (main == null) return IntPtr.Zero;
            var pane = GetParent(main.List);
            return Children(main.Top).FirstOrDefault(c => GetParent(c) == pane && Win32.ClassOf(c).Equals("Edit", StringComparison.OrdinalIgnoreCase));
        }

        string waitText; bool waitEnter; DateTime waitUntil; // typed while the list was still being fetched from the tray

        public void Search(string text) { jobs.Enqueue(() => DoSearch(text)); wake.Set(); }

        void DoSearch(string text)
        {
            if (main == null) { waitText = text; waitUntil = DateTime.UtcNow.AddSeconds(8); return; }
            waitText = null;
            var box = SearchBox();
            if (box == IntPtr.Zero)
            {
                if (text.Length > 0) { LastError = "no search box"; Trouble?.Invoke("검색 칸을 찾지 못했어요. 설정에서 '원래 목록 창 보기'를 눌러 찾아 주세요."); }
                return;
            }
            Win32.SendText(box, 0x0C, IntPtr.Zero, text, 2, 1000, out _);
            var before = main.List;
            Thread.Sleep(300);
            var now = ProbeMain(main.Top);
            if (now != null) main.List = now.List;
            if (text.Length == 0 || main.List != before || searchOpened == main.Top) return;
            // No separate result list appeared: open the search field the way a person would, with Ctrl+F.
            searchOpened = main.Top;
            WithCtrl(GetParent(before), () => { Key(GetParent(before), 'F'); Thread.Sleep(80); });
            Thread.Sleep(150);
            Win32.SendText(box, 0x0C, IntPtr.Zero, text, 2, 1000, out _);
            Thread.Sleep(200);
        }
        IntPtr searchOpened;

        void WithCtrl(IntPtr target, Action act)
        {
            uint me = Win32.GetCurrentThreadId(), them = Win32.GetWindowThreadProcessId(target, out _);
            if (!Win32.AttachThreadInput(me, them, true)) return;
            var old = new byte[256];
            try
            {
                Win32.GetKeyboardState(old);
                var ks = new byte[256]; ks[0x11] = 0x80; ks[0xA2] = 0x80; Win32.SetKeyboardState(ks);
                act();
            }
            finally { Release(old); Win32.AttachThreadInput(me, them, false); }
        }

        /// Enter in the search box: KakaoTalk opens the first match.
        public void OpenFirst() { jobs.Enqueue(DoOpenFirst); wake.Set(); }

        void DoOpenFirst()
        {
            if (main == null) { waitEnter = waitText != null; return; }
            waitEnter = false;
            var box = SearchBox(); if (box == IntPtr.Zero) return;
            Thread.Sleep(350); // let the results arrive
            Win32.GetWindowThreadProcessId(main.Top, out var pid); AllowSetForegroundWindow(pid);
            clicking = true; clickTry = 2; clickAt = DateTime.UtcNow;
            Win32.PostMessage(box, 0x100, (IntPtr)13, (IntPtr)0x001C0001); Win32.PostMessage(box, 0x101, (IntPtr)13, (IntPtr)unchecked((int)0xC01C0001));
        }

        void ResumeSearch()
        {
            if (waitText == null) return;
            if (main != null) { bool enter = waitEnter; DoSearch(waitText); if (enter) DoOpenFirst(); }
            else if (DateTime.UtcNow > waitUntil) { waitText = null; waitEnter = false; LastError = "main window did not come"; Trouble?.Invoke("카톡 목록을 불러오지 못했어요. 카톡을 한 번 열어 주세요."); }
        }

        /// Presses the friends (0) or chats (1) button on the left edge of KakaoTalk's main window.
        public void Tab(int n)
        {
            jobs.Enqueue(() =>
            {
                if (main == null || !Win32.GetWindowRect(main.Top, out var t)) return;
                double k = 1; try { k = GetDpiForWindow(main.Top) / 96.0; } catch (EntryPointNotFoundException) { }
                int x = t.L + (int)(31 * k), y = t.T + (int)((n == 0 ? 56 : 117) * k);
                IntPtr to = main.Top; Win32.RECT at = t; long area = long.MaxValue;
                foreach (var c in Children(main.Top))
                {
                    if (!Win32.IsWindowVisible(c) || !Win32.GetWindowRect(c, out var r) || x < r.L || x >= r.R || y < r.T || y >= r.B) continue;
                    long a = (long)(r.R - r.L) * (r.B - r.T);
                    if (a <= area) { area = a; to = c; at = r; }
                }
                var p = (IntPtr)(((y - at.T) << 16) | ((x - at.L) & 0xFFFF));
                Win32.PostMessage(to, 0x200, IntPtr.Zero, p); Win32.PostMessage(to, 0x201, (IntPtr)1, p); Win32.PostMessage(to, 0x202, IntPtr.Zero, p);
                Thread.Sleep(150);
            });
            wake.Set();
        }

        /// Fetches the list when KakaoTalk is closed to the tray. false = KakaoTalk is not running.
        public bool LoadList()
        {
            if (main != null && main.Hidden) return true;
            peek = false; listBroken = false; blank = 0;
            return main != null || ShowList();
        }
        public bool Peeking => peek;

        /// Shows the real main window, or tucks it away again.
        public bool TogglePeek()
        {
            if (main != null && main.Hidden) { peek = true; jobs.Enqueue(() => { if (main != null) { Unhide(main); LoginCover.SetForegroundWindow(main.Top); } }); wake.Set(); return true; }
            if (main != null && !listBroken && HideWindows) { peek = false; wake.Set(); return true; }
            peek = false; listBroken = false; blank = 0;
            return ShowList();
        }

        public void Wake() => wake.Set();
        public void DropTab(Room r) { jobs.Enqueue(() => { if (r.Hidden) try { taskbar?.DeleteTab(r.Top); } catch { } }); wake.Set(); }

        /// Brings up KakaoTalk's own chat list. Starting KakaoTalk again is how it reopens from the tray.
        public bool ShowList()
        {
            var ps = Process.GetProcessesByName("KakaoTalk");
            if (ps.Length == 0) return false;
            var rooms = Rooms; IntPtr list = IntPtr.Zero;
            var pids = KakaoPids();
            Win32.EnumWindows((h, _) =>
            {
                Win32.GetWindowThreadProcessId(h, out var pid);
                if (!pids.Contains(pid) || !Win32.IsWindowVisible(h) || rooms.Any(r => r.Top == h)) return true;
                var t = Win32.TitleOf(h);
                if (t != "카카오톡" && t != "KakaoTalk") return true;
                list = h; return false;
            }, IntPtr.Zero);
            if (list != IntPtr.Zero) { if (Win32.IsIconic(list)) Win32.ShowWindow(list, 9); LoginCover.SetForegroundWindow(list); return true; }
            try { Process.Start(ps[0].MainModule.FileName); } catch (Exception e) { LastError = e.Message; return false; }
            return true;
        }

        public Room[] Rooms { get { lock (rooms) return rooms.ToArray(); } }

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public void Select(Room r) { selected = r; if (r != null) r.Unread = false; wake.Set(); }

        public void Send(Room r, string text)
        {
            jobs.Enqueue(() => { string err = DoSend(r, text); SendFinished?.Invoke(r, err == null, err ?? text); });
            wake.Set();
        }

        /// Only one room is kept open at a time.
        public void CloseOthers(Room keep) { jobs.Enqueue(() => { foreach (var r in Rooms) if (r != keep) CloseNow(r); }); wake.Set(); }
        public void Close(Room r) { jobs.Enqueue(() => CloseNow(r)); wake.Set(); }

        void CloseNow(Room r)
        {
            // Invisible first, then back to its own place, so KakaoTalk remembers a normal position and nothing flashes by.
            if (r.Hidden) { Win32.ShowWindow(r.Top, 0); Unhide(r); }
            Win32.PostMessage(r.Top, 0x10, IntPtr.Zero, IntPtr.Zero);
        }

        /// Puts every KakaoTalk window back where it was.
        public void Stop() { stop = true; wake.Set(); done.WaitOne(4000); }

        void Loop()
        {
            Win32.PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // gives this thread an input queue
            try { taskbar = (ITaskbarList)new TaskbarList(); taskbar.HrInit(); } catch { taskbar = null; }
            while (!stop)
            {
                try
                {
                    while (jobs.TryDequeue(out var j)) j();
                    Scan();
                    ResumeSearch();
                    CheckClick();
                    PollList();
                    foreach (var r in Rooms) Poll(r);
                }
                catch (Exception e) { LastError = e.GetType().Name + ": " + e.Message; }
                wake.WaitOne(700);
            }
            foreach (var r in Rooms.Concat(minis).Concat(main == null ? new Room[0] : new[] { main })) try { Unhide(r); } catch { }
            try { RescueTray(); } catch { }
            done.Set();
        }

        public static HashSet<uint> KakaoPids()
        {
            var s = new HashSet<uint>();
            foreach (var p in Process.GetProcesses())
                using (p) if (p.ProcessName.StartsWith("KakaoTalk", StringComparison.OrdinalIgnoreCase)) s.Add((uint)p.Id); // main program and any helper processes
            return s;
        }

        static List<IntPtr> Children(IntPtr h)
        {
            var l = new List<IntPtr>();
            Win32.EnumChildWindows(h, (c, _) => { l.Add(c); return true; }, IntPtr.Zero);
            return l;
        }

        static Room Probe(IntPtr h)
        {
            IntPtr edit = IntPtr.Zero, list = IntPtr.Zero;
            foreach (var c in Children(h))
            {
                var cls = Win32.ClassOf(c);
                if (edit == IntPtr.Zero && cls.StartsWith("RICHEDIT", StringComparison.OrdinalIgnoreCase)) edit = c;
                if (list == IntPtr.Zero && cls.StartsWith("EVA_VH_ListControl", StringComparison.OrdinalIgnoreCase)) list = c;
            }
            // Only a chat room has both a message list and a rich text input.
            return edit == IntPtr.Zero || list == IntPtr.Zero ? null : new Room { Top = h, List = list, Edit = edit, Title = Win32.TitleOf(h) };
        }

        void Scan()
        {
            var pids = KakaoPids();
            var tops = new List<IntPtr>();
            if (pids.Count > 0)
                Win32.EnumWindows((h, _) =>
                {
                    Win32.GetWindowThreadProcessId(h, out var pid);
                    if (pids.Contains(pid) && Win32.IsWindowVisible(h)) tops.Add(h);
                    return true;
                }, IntPtr.Zero);

            bool changed = false;
            Room opened = null;
            lock (rooms) changed = rooms.RemoveAll(r => !tops.Contains(r.Top) || !Win32.IsWindow(r.Edit) || !Win32.IsWindow(r.List)) > 0;
            ScanMain(tops);
            foreach (var h in tops)
            {
                var known = Rooms.FirstOrDefault(r => r.Top == h);
                if (known != null)
                {
                    var t = Win32.TitleOf(h);
                    if (t != known.Title) { known.Title = t; changed = true; }
                    continue;
                }
                var n = Probe(h);
                if (n == null) continue;
                lock (rooms) rooms.Add(n);
                changed = true;
                if (scanned) opened = n;
            }
            scanned = true;
            foreach (var r in Rooms)
            {
                if (HideWindows) Hide(r); else Unhide(r);
            }
            if (changed) RoomsChanged?.Invoke();
            if (opened != null) { clicking = false; peek = false; }
            if (opened != null) RoomOpened?.Invoke(opened);
        }

        static bool OnScreen(Win32.RECT r)
        {
            int x = Win32.GetSystemMetrics(76), y = Win32.GetSystemMetrics(77), w = Win32.GetSystemMetrics(78), h = Win32.GetSystemMetrics(79);
            return r.L < x + w - 10 && r.R > x + 10 && r.T < y + h - 10 && r.B > y + 10;
        }

        readonly Dictionary<IntPtr, Win32.RECT> homes = new Dictionary<IntPtr, Win32.RECT>(); // where each window belongs

        // Windows that KakaoTalk closed to the tray while they were off screen must not reappear there later.
        void RescueTray()
        {
            foreach (var kv in homes)
                if (Win32.IsWindow(kv.Key) && Win32.GetWindowRect(kv.Key, out var rc) && !OnScreen(rc))
                    Win32.SetWindowPos(kv.Key, IntPtr.Zero, kv.Value.L, kv.Value.T, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        void Hide(Room r)
        {
            if (Win32.IsIconic(r.Top)) Win32.ShowWindow(r.Top, 4); // a minimized window can't be read
            if (!Win32.GetWindowRect(r.Top, out var rc)) return;
            if (OnScreen(rc))
            {
                if (!r.Hidden) homes[r.Top] = r.Home = rc; // already hidden = a monitor was added, keep the real place
                int x = Win32.GetSystemMetrics(76) + Win32.GetSystemMetrics(78) + 200;
                Win32.SetWindowPos(r.Top, IntPtr.Zero, x, rc.T, 0, 0, 0x0001 | 0x0004 | 0x0010);
                r.Hidden = false;
            }
            else if (!r.Hidden && r.Home.R == 0) homes[r.Top] = r.Home = homes.TryGetValue(r.Top, out var h) ? h : new Win32.RECT { L = 120, T = 80 }; // back from the tray, or left over from a crash
            if (!r.Hidden) { try { taskbar?.DeleteTab(r.Top); } catch { } r.Hidden = true; }
        }

        void Unhide(Room r)
        {
            if (!r.Hidden) return;
            r.Hidden = false;
            Win32.SetWindowPos(r.Top, IntPtr.Zero, r.Home.L, r.Home.T, 0, 0, 0x0001 | 0x0004 | 0x0010);
            try { taskbar?.AddTab(r.Top); } catch { }
        }

        void Poll(Room r)
        {
            bool ok = TryHash(r.List, out var h);
            bool changed = !r.HasHash || (ok && h != r.Hash);
            if (r != selected)
            {
                if (NeedName && r.Messages == null && r.Failures < 2) { Refresh(r); return; }
                if (ok && r.HasHash && changed) { if (!r.Unread) { r.Unread = true; RoomsChanged?.Invoke(); } }
                if (ok) { r.Hash = h; r.HasHash = true; }
                return;
            }
            var since = DateTime.UtcNow - r.LastCopy;
            // Moving emoticons repaint forever, so slow down when a repaint brings no new text.
            double gap = r.Failures > 2 ? 15 : r.Idle >= 3 ? 4 : 0.6;
            if (r.Messages != null && !(changed && since.TotalSeconds > gap) && since.TotalSeconds < (Active && r.Failures == 0 ? 5 : 30)) return;
            if (r.Messages == null && since.TotalSeconds < 2) return;
            Refresh(r, changed);
        }

        void Refresh(Room r, bool repainted = false)
        {
            r.LastCopy = DateTime.UtcNow;
            var text = CopyAll(r.List);
            if (TryHash(r.List, out var h)) { r.Hash = h; r.HasHash = true; }
            if (text == null) { r.Failures++; if (r.Messages == null) MessagesChanged?.Invoke(r); return; }
            r.Failures = 0;
            if (text == r.LastText) { if (repainted) r.Idle++; return; }
            r.Idle = 0;
            r.LastText = text;
            r.Messages = Parse(text);
            MessagesChanged?.Invoke(r);
        }

        static bool TryHash(IntPtr h, out ulong hash)
        {
            hash = 14695981039346656037;
            if (!Win32.GetWindowRect(h, out var rc)) return false;
            int w = rc.R - rc.L, hh = rc.B - rc.T;
            if (w < 5 || hh < 5 || w > 6000 || hh > 6000) return false;
            using (var bmp = new Bitmap(w, hh, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    var dc = g.GetHdc();
                    bool ok = Win32.PrintWindow(h, dc, 2);
                    g.ReleaseHdc(dc);
                    if (!ok) return false;
                }
                var d = bmp.LockBits(new Rectangle(0, 0, w, hh), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                var row = new int[w];
                for (int y = 0; y < hh; y += 2)
                {
                    Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, w);
                    for (int x = 0; x < w; x += 2) hash = (hash ^ (uint)(row[x] & 0xFFFFFF)) * 1099511628211;
                }
                bmp.UnlockBits(d);
            }
            return true;
        }

        /// Ctrl+A, Ctrl+C on the message list, then puts the user's own clipboard back.
        string CopyAll(IntPtr list)
        {
            var saved = Win32.SaveClipboard();
            if (saved == null) return null;
            uint seq = Win32.GetClipboardSequenceNumber();
            uint me = Win32.GetCurrentThreadId(), them = Win32.GetWindowThreadProcessId(list, out _);
            if (!Win32.AttachThreadInput(me, them, true)) { LastError = "attach failed"; return null; }
            var old = new byte[256];
            bool copied = false;
            try
            {
                Win32.GetKeyboardState(old);
                var ks = new byte[256];
                ks[0x11] = 0x80; ks[0xA2] = 0x80;
                Win32.SetKeyboardState(ks);
                Key(list, 'A'); Thread.Sleep(60);
                Win32.SetKeyboardState(ks);
                Key(list, 'C');
                for (int i = 0; i < 40 && !copied; i++) { Thread.Sleep(15); copied = Win32.GetClipboardSequenceNumber() != seq; }
            }
            finally { Release(old); Win32.AttachThreadInput(me, them, false); }
            if (!copied) { LastError = "copy did not reach the clipboard"; return null; }
            Thread.Sleep(30);
            var text = Win32.ClipboardText();
            Win32.RestoreClipboard(saved);
            return text;
        }

        static void Key(IntPtr h, char c)
        {
            uint sc = Win32.MapVirtualKey(c, 0);
            Win32.PostMessage(h, 0x100, (IntPtr)c, (IntPtr)(1 | (sc << 16)));
            Win32.PostMessage(h, 0x101, (IntPtr)c, (IntPtr)unchecked((int)(1 | (sc << 16) | 0xC0000000)));
        }

        string DoSend(Room r, string text)
        {
            if (!Win32.IsWindow(r.Edit)) return "대화방이 닫혔어요. 카톡에서 다시 열어 주세요.";
            // 0: plain Enter. 1: the same with the input box focused. 2: Ctrl+Enter, for people whose Enter makes a new line.
            string trail = "";
            int full = 0, left = -1;
            foreach (int way in new[] { 0, 1, 2 })
            {
                // Put the text in only at first, or again when Enter just added a new line. If KakaoTalk was merely slow,
                // the box empties by itself and another Enter on an empty box does nothing, so nothing is sent twice.
                if (way == 0 || left > full)
                {
                    if (Win32.SendText(r.Edit, 0x0C, IntPtr.Zero, text, 2, 2000, out _) == IntPtr.Zero) return "카톡이 응답하지 않아요.";
                    Thread.Sleep(60);
                    full = Length(r.Edit);
                }
                left = Press(r.Edit, way, full);
                if (left == 0)
                {
                    if (way > 0) LastError = "sent with way " + way + trail;
                    Thread.Sleep(150); if (r == selected) Refresh(r); return null;
                }
                trail += " [" + way + ": " + full + " to " + left + "]";
            }
            LastError = "send failed" + trail;
            Win32.SendText(r.Edit, 0x0C, IntPtr.Zero, "", 2, 2000, out _); // don't leave the text sitting in KakaoTalk
            return "전송되지 않았어요. 한 번 더 눌러 보고, 계속 안 되면 설정에서 '문제 정보 복사'를 눌러 보내 주세요.";
        }

        [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);

        /// Leaves no Ctrl, Shift or Alt behind that the user is not really holding. A stuck one turns Enter into something else.
        static void Release(byte[] keys)
        {
            foreach (int k in new[] { 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5 }) if (GetAsyncKeyState(k) >= 0) keys[k] = 0;
            Win32.SetKeyboardState(keys);
        }

        static int Length(IntPtr edit) => Win32.SendMsg(edit, 0x0E, IntPtr.Zero, IntPtr.Zero, 2, 500, out var n) == IntPtr.Zero ? -1 : (int)n;

        /// Presses Enter in the input box and waits for it to empty. Returns how much text is left.
        static int Press(IntPtr edit, int way, int full)
        {
            uint me = Win32.GetCurrentThreadId(), them = Win32.GetWindowThreadProcessId(edit, out _);
            bool joined = Win32.AttachThreadInput(me, them, true);
            var old = new byte[256];
            int left = full;
            try
            {
                if (joined)
                {
                    Win32.GetKeyboardState(old);
                    var ks = new byte[256];
                    if (way == 2) { ks[0x11] = 0x80; ks[0xA2] = 0x80; }
                    if (way > 0) SetFocus(edit);
                    Win32.SetKeyboardState(ks);
                }
                Win32.PostMessage(edit, 0x100, (IntPtr)0x0D, (IntPtr)0x001C0001);
                Win32.PostMessage(edit, 0x101, (IntPtr)0x0D, (IntPtr)unchecked((int)0xC01C0001));
                for (int i = 0; i < 24; i++)
                {
                    Thread.Sleep(50);
                    left = Length(edit);
                    if (left == 0 || left > full) break; // sent, or a new line was added instead
                }
            }
            finally { if (joined) { Release(old); Win32.AttachThreadInput(me, them, false); } }
            return left;
        }

        static readonly Regex Head = new Regex(@"^\[(.+?)\] \[((?:(?:오전|오후|AM|PM) ?)?\d{1,2}:\d{2}(?: ?(?:AM|PM))?)\] ?(.*)$", RegexOptions.Compiled);
        static readonly Regex Day = new Regex(@"^(-{3,} ?)?(\d{4}년 \d{1,2}월 \d{1,2}일 .요일|\w+, \w+ \d{1,2}, \d{4})( ?-{3,})?$", RegexOptions.Compiled);
        static readonly Regex Notice = new Regex(@"님이 (들어왔습니다|나갔습니다|.+님을 초대했습니다)\.?$|^채팅방 관리자가 메시지를 가렸습니다", RegexOptions.Compiled);

        public static List<Msg> Parse(string text)
        {
            var l = new List<Msg>();
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            {
                var m = Head.Match(line);
                if (m.Success) l.Add(new Msg { Sender = m.Groups[1].Value, Time = m.Groups[2].Value, Text = m.Groups[3].Value });
                else if (Day.IsMatch(line) || Notice.IsMatch(line)) l.Add(new Msg { System = true, Text = line.Trim('-', ' ') });
                else if (l.Count > 0 && !l[l.Count - 1].System) l[l.Count - 1].Text += "\n" + line;
                else if (line.Trim().Length > 0) l.Add(new Msg { Sender = "", Time = "", Text = line });
            }
            foreach (var m in l) m.Text = m.Text.TrimEnd();
            return l;
        }

        static string Box(Win32.RECT r) => (r.R - r.L) + "x" + (r.B - r.T) + " @" + r.L + "," + r.T;

        /// Window structure only: no room names, no messages.
        public string Diagnose()
        {
            var sb = new StringBuilder("ChatSkin 1.6.1 / " + Environment.OSVersion.Version + "\n");
            var pids = KakaoPids();
            sb.AppendLine("kakao processes: " + pids.Count + ", rooms: " + Rooms.Length + ", main: " + (main == null ? "no" : main.Hidden ? "hidden" : "shown") + ", list: " + (listBroken ? "blank" : listShown ? "ok" : "none") + ", hide: " + HideWindows + ", last error: " + LastError);
            sb.AppendLine("screen " + Win32.GetSystemMetrics(78) + "x" + Win32.GetSystemMetrics(79));
            var names = new Dictionary<uint, string>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    names[(uint)p.Id] = p.ProcessName;
                    if (pids.Contains((uint)p.Id)) try { sb.AppendLine(p.ProcessName + " " + p.MainModule.FileVersionInfo.FileVersion); } catch { sb.AppendLine(p.ProcessName + " version unknown"); }
                }
            int count = 0;
            Win32.EnumWindows((h, _) =>
            {
                Win32.GetWindowThreadProcessId(h, out var pid);
                var cls = Win32.ClassOf(h); var title = Win32.TitleOf(h);
                bool kakao = pids.Contains(pid), named = title == "카카오톡" || title == "KakaoTalk";
                if (!kakao && !named && !cls.StartsWith("EVA_")) return true;
                Win32.GetWindowRect(h, out var r);
                bool vis = Win32.IsWindowVisible(h);
                if (!vis && r.R - r.L < 100) return true; // helper windows
                if (++count > 40) return false;
                sb.AppendLine((vis ? "" : "hidden ") + (Win32.IsIconic(h) ? "minimized " : "") + cls + " " + Box(r) + (named ? " [main title]" : title.Length > 0 ? " [other title]" : "") + (kakao ? "" : " process=" + (names.TryGetValue(pid, out var n) ? n : "?")));
                if (!vis) return true;
                int kids = 0;
                foreach (var c in Children(h))
                {
                    if (++kids > 40) break;
                    Win32.GetWindowRect(c, out r);
                    // KakaoTalk's own pane names look like OnlineMainView_0x1234. Any other title is left out.
                    var pane = Regex.Match(Win32.TitleOf(c), @"^([A-Za-z]+View)_0x");
                    sb.AppendLine("  " + (Win32.IsWindowVisible(c) ? "" : "hidden ") + Win32.ClassOf(c) + " " + Box(r) + (pane.Success ? " " + pane.Groups[1].Value : ""));
                }
                return true;
            }, IntPtr.Zero);
            foreach (var r in Rooms) sb.AppendLine("room: messages=" + (r.Messages?.Count.ToString() ?? "none") + " failures=" + r.Failures);
            return sb.ToString();
        }
    }
}
