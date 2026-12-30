using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace ChatSkin
{
    /// Lays a plain "locked memo" sheet over KakaoTalk's yellow login and lock screens.
    /// The sheet has holes exactly where the real input boxes are, so the password is typed straight
    /// into KakaoTalk. This program never sees it: it reads no text and no keys here.
    class LoginCover : IDisposable
    {
        delegate void WinEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEvent p, uint pid, uint tid, uint f);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint c);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

        public event Action WindowShown;               // KakaoTalk opened some window
        public event Action<IntPtr, bool> Fronted;     // a window came to the front; true = straight from another visible KakaoTalk window
        IntPtr lastFront;

        readonly Forms.Timer timer = new Forms.Timer { Interval = 100 };
        readonly WinEvent onEvent;
        readonly IntPtr hookShow, hookFront;
        readonly Dictionary<IntPtr, Sheet> sheets = new Dictionary<IntPtr, Sheet>();
        readonly HashSet<IntPtr> lifted = new HashSet<IntPtr>();
        readonly Func<bool> enabled;
        HashSet<uint> pids = new HashSet<uint>();
        DateTime pidsAt = DateTime.MinValue;
        ITaskbarList taskbar;

        public LoginCover(Func<bool> enabled)
        {
            this.enabled = enabled;
            try { taskbar = (ITaskbarList)new TaskbarList(); taskbar.HrInit(); } catch { taskbar = null; }
            onEvent = (k, ev, h, obj, c, t, tm) =>
            {
                if (obj != 0 || h == IntPtr.Zero) return;
                if (ev == 0x8002)
                {
                    if (!Win32.ClassOf(h).StartsWith("EVA_")) return;
                    Win32.GetWindowThreadProcessId(h, out var pid);
                    if (!pids.Contains(pid)) pidsAt = DateTime.MinValue;
                    WindowShown?.Invoke();
                }
                else
                {
                    var before = lastFront; lastFront = h;
                    Win32.GetWindowThreadProcessId(h, out var now); Win32.GetWindowThreadProcessId(before, out var was);
                    // If the earlier window has just been closed, Windows chose this one, not the user.
                    if (pids.Contains(now)) Fronted?.Invoke(h, before != h && was == now && Win32.IsWindowVisible(before) && !Win32.IsIconic(before));
                    if (sheets.Count == 0) return;
                }
                Tick();
            };
            hookShow = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, onEvent, 0, 0, 2);
            hookFront = SetWinEventHook(3, 3, IntPtr.Zero, onEvent, 0, 0, 0);
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        public void Dispose()
        {
            timer.Stop(); UnhookWinEvent(hookShow); UnhookWinEvent(hookFront);
            foreach (var h in sheets.Keys.ToList()) Remove(h);
        }

        void Remove(IntPtr h)
        {
            sheets[h].Dispose(); sheets.Remove(h);
            if (Win32.IsWindow(h)) try { taskbar?.AddTab(h); } catch { }
        }

        void Tick()
        {
            if ((DateTime.UtcNow - pidsAt).TotalSeconds > 1)
            {
                pids = new HashSet<uint>(); pidsAt = DateTime.UtcNow;
                foreach (var p in Process.GetProcessesByName("KakaoTalk")) { pids.Add((uint)p.Id); p.Dispose(); }
            }
            var found = new Dictionary<IntPtr, List<Rectangle>>();
            if (enabled() && pids.Count > 0)
                Win32.EnumWindows((h, _) =>
                {
                    Win32.GetWindowThreadProcessId(h, out var pid);
                    if (pids.Contains(pid) && Win32.IsWindowVisible(h) && !Win32.IsIconic(h))
                    { var boxes = InputBoxes(h); if (boxes != null) found[h] = boxes; }
                    return true;
                }, IntPtr.Zero);

            lifted.RemoveWhere(h => !found.ContainsKey(h));
            foreach (var h in sheets.Keys.Where(k => !found.ContainsKey(k) || lifted.Contains(k)).ToList()) Remove(h);
            foreach (var kv in found)
            {
                if (lifted.Contains(kv.Key)) continue;
                if (!sheets.TryGetValue(kv.Key, out var s))
                {
                    var target = kv.Key;
                    s = new Sheet(() => { lifted.Add(target); Tick(); SetForegroundWindow(target); }, () => SetForegroundWindow(target));
                    sheets[target] = s;
                    try { taskbar?.DeleteTab(target); } catch { }
                }
                Place(kv.Key, s, kv.Value);
            }
        }

        /// null = not a login or lock screen. Otherwise the input boxes, in screen pixels (may be empty).
        static List<Rectangle> InputBoxes(IntPtr top)
        {
            bool locked = false, password = false, online = false, list = false;
            var boxes = new List<Rectangle>();
            Win32.EnumChildWindows(top, (c, _) =>
            {
                if (!Win32.IsWindowVisible(c)) return true;
                var cls = Win32.ClassOf(c);
                if (cls.StartsWith("RICHEDIT", StringComparison.OrdinalIgnoreCase) || cls.StartsWith("EVA_VH_ListControl")) { list = true; return true; }
                if (cls.Equals("Edit", StringComparison.OrdinalIgnoreCase))
                {
                    if ((GetWindowLong(c, -16) & 0x20) != 0) password = true;
                    if (Win32.GetWindowRect(c, out var r) && r.R - r.L > 20 && r.B - r.T > 8) boxes.Add(Rectangle.FromLTRB(r.L, r.T, r.R, r.B));
                    return true;
                }
                if (!cls.StartsWith("EVA_")) return true;
                var name = Win32.TitleOf(c); // KakaoTalk's own names for its panes, not chat content
                if (name.StartsWith("LockModeView")) locked = true;
                if (name.StartsWith("OnlineMainView")) online = true;
                return true;
            }, IntPtr.Zero);
            if (!locked && !password)
            {
                var t = Win32.TitleOf(top);
                if (online || list || boxes.Count == 0 || (t != "카카오톡" && t != "KakaoTalk")) return null;
            }
            return boxes;
        }

        void Place(IntPtr target, Sheet s, List<Rectangle> boxes)
        {
            Win32.GetWindowRect(target, out var r);
            var rc = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            float scale = 1; try { scale = GetDpiForWindow(target) / 96f; } catch (EntryPointNotFoundException) { }
            s.Fit(rc, boxes, scale);
            var front = GetForegroundWindow();
            // On top of everything only while the login window is in use. Otherwise exactly one step above it.
            IntPtr after = front == target || front == s.Handle ? (IntPtr)(-1) : (IntPtr)(-2);
            uint f = 0x0010 | 0x0040;
            if (after == (IntPtr)(-2))
            {
                if (GetWindow(target, 3) == s.Handle && !s.Pinned) { Win32.SetWindowPos(s.Handle, IntPtr.Zero, rc.X, rc.Y, rc.Width, rc.Height, f | 0x0004); return; }
                if (s.Pinned) Win32.SetWindowPos(s.Handle, (IntPtr)(-2), 0, 0, 0, 0, 0x0013);
                var above = GetWindow(target, 3);
                if (above != IntPtr.Zero && above != s.Handle) after = above;
            }
            s.Pinned = after == (IntPtr)(-1);
            Win32.SetWindowPos(s.Handle, after, rc.X, rc.Y, rc.Width, rc.Height, f);
        }

        class Sheet : Forms.Form
        {
            static readonly Color Paper = Color.FromArgb(247, 249, 250), Ink = Color.FromArgb(44, 58, 66), Soft = Color.FromArgb(98, 114, 123), Edge = Color.FromArgb(196, 206, 212), Teal = Color.FromArgb(47, 111, 115);
            readonly Action lift, focus;
            List<Rectangle> holes = new List<Rectangle>();
            float k = 1;
            Rectangle link;
            string last;
            public bool Pinned;

            public Sheet(Action lift, Action focus)
            {
                this.lift = lift; this.focus = focus;
                FormBorderStyle = Forms.FormBorderStyle.None; ShowInTaskbar = false; AutoScaleMode = Forms.AutoScaleMode.None;
                StartPosition = Forms.FormStartPosition.Manual; Text = "메모"; BackColor = Paper; DoubleBuffered = true;
            }
            protected override bool ShowWithoutActivation => true;
            protected override Forms.CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; } }

            public void Fit(Rectangle rc, List<Rectangle> boxes, float scale)
            {
                var key = rc + "|" + scale + "|" + string.Join(",", boxes);
                if (key == last) return;
                last = key; k = scale;
                Bounds = rc;
                holes = boxes.Select(b => { b.Offset(-rc.X, -rc.Y); return b; }).ToList();
                var reg = new Region(new Rectangle(0, 0, rc.Width, rc.Height));
                foreach (var h in holes) reg.Exclude(h);
                Region = reg;
                Invalidate();
            }

            int Px(float v) => (int)Math.Round(v * k);

            protected override void OnPaint(Forms.PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                int w = ClientSize.Width, h = ClientSize.Height;
                using (var bar = new SolidBrush(Teal)) g.FillRectangle(bar, 0, 0, w, Px(4));
                using (var edge = new Pen(Edge)) g.DrawRectangle(edge, 0, 0, w - 1, h - 1);
                int first = holes.Count > 0 ? holes.Min(b => b.Top) : h / 2 + Px(60);
                int y = Math.Max(Px(14), first - Px(150));
                using (var center = new StringFormat { Alignment = StringAlignment.Center })
                using (var big = new Font("Malgun Gothic", Px(20), FontStyle.Bold, GraphicsUnit.Pixel))
                using (var small = new Font("Malgun Gothic", Px(13), GraphicsUnit.Pixel))
                using (var ink = new SolidBrush(Ink)) using (var soft = new SolidBrush(Soft)) using (var teal = new SolidBrush(Teal))
                {
                    if (first >= Px(150))
                    {
                        int cx = w / 2;
                        using (var p = new Pen(Teal, Px(3))) { g.DrawArc(p, cx - Px(8), y, Px(16), Px(18), 180, 180); }
                        g.FillRectangle(teal, cx - Px(13), y + Px(10), Px(26), Px(19));
                        y += Px(44);
                    }
                    g.DrawString("잠긴 메모", big, ink, new RectangleF(0, y, w, Px(30)), center);
                    g.DrawString("암호를 입력하고 Enter를 누르세요", small, soft, new RectangleF(0, y + Px(36), w, Px(22)), center);
                    using (var p = new Pen(Edge, 1))
                        foreach (var b in holes) { g.FillRectangle(Brushes.White, Rectangle.Inflate(b, Px(8), Px(6))); g.DrawRectangle(p, Rectangle.Inflate(b, Px(8), Px(6))); }
                    link = new Rectangle(w / 2 - Px(70), h - Px(40), Px(140), Px(28));
                    g.DrawString("원래 화면 보기", small, soft, new RectangleF(link.X, link.Y + Px(4), link.Width, link.Height), center);
                }
            }

            protected override void OnMouseMove(Forms.MouseEventArgs e) => Cursor = link.Contains(e.Location) ? Forms.Cursors.Hand : Forms.Cursors.Default;
            protected override void OnMouseUp(Forms.MouseEventArgs e) { if (link.Contains(e.Location)) lift(); else focus(); }
        }
    }
}
