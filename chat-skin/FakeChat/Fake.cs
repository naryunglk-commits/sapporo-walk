// Test double: a window shaped like a KakaoTalk chat room (same class names, Ctrl+A / Ctrl+C on the list, Enter sends).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

static class Fake
{
    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WC { public uint style; public Proc proc; public int a, b; public IntPtr inst, icon, cur, bg; public string menu, name; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct PS { public IntPtr dc; public int e; public RECT r; public int a, b; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] x; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WC c);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string c, string t, uint s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr d);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32")] static extern short GetKeyState(int k);
    [DllImport("user32")] static extern IntPtr BeginPaint(IntPtr h, out PS p);
    [DllImport("user32")] static extern bool EndPaint(IntPtr h, ref PS p);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int DrawText(IntPtr dc, string s, int n, ref RECT r, uint f);
    [DllImport("user32")] static extern bool InvalidateRect(IntPtr h, IntPtr r, bool e);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SetWindowText(IntPtr h, string s);
    [DllImport("user32")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr p);
    [DllImport("user32")] static extern bool KillTimer(IntPtr h, IntPtr id);
    [DllImport("user32")] static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32")] static extern bool CloseClipboard();
    [DllImport("user32")] static extern bool EmptyClipboard();
    [DllImport("user32")] static extern IntPtr SetClipboardData(uint f, IntPtr h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string s);

    class Win { public IntPtr Top, List, Edit; public string Title; public bool All; public List<string> Lines; }
    static readonly List<Win> wins = new List<Win>();
    static readonly Proc proc = Handle;
    static string log;
    static IntPtr login, pass, list, rows, bubble, find;
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("gdi32")] static extern IntPtr CreateSolidBrush(uint c);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);

    static void Main(string[] a)
    {
        if (a.Length == 0) { ShowWindow(FindWindow("EVA_Window_Dblclk", "카카오톡"), 5); return; } // starting it again brings the list back from the tray
        log = a[0];
        LoadLibrary("Msftedit.dll");
        foreach (var n in new[] { "EVA_Window_Dblclk", "EVA_VH_ListControl_Dblclk" })
        { var c = new WC { name = n, proc = proc, bg = (IntPtr)6 }; RegisterClass(ref c); }
        if (a.Length > 1)
        {
            var yc = new WC { name = "EVA_Window", proc = proc, bg = CreateSolidBrush(0x00E5FA) }; RegisterClass(ref yc); // KakaoTalk yellow
            login = CreateWindowEx(0, "EVA_Window", "카카오톡", 0x90000000, 300, 60, 360, 580, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            CreateWindowEx(0, "Edit", "me@example.com", 0x50000080, 70, 250, 220, 24, login, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            pass = CreateWindowEx(0, "Edit", "", 0x500000A0, 70, 290, 220, 24, login, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
        else {
        Make("지민", 60, new List<string> { "2026년 12월 30일 수요일", "[지민] [오후 12:58] 오늘 점심 뭐 먹었어?", "[나령] [오후 12:59] 김치찌개!", "[지민] [오후 1:00] 부럽다", "[지민] [오후 1:01] 저녁에 시간 돼?\n7시쯤 강남에서 볼까" });
        Make("동기 모임 (4)", 480, new List<string> { "[수아] [오후 1:02] 주말에 모이는 거 맞지?", "[도윤] [오후 1:03] 응 토요일" });
        list = CreateWindowEx(8, "EVA_Window_Dblclk", "카카오톡", 0x90000000, 660, 200, 340, 500, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        rows = CreateWindowEx(0, "EVA_VH_ListControl_Dblclk", "", 0x50000000, 60, 80, 280, 340, list, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        find = CreateWindowEx(0, "Edit", "", 0x40000080, 60, 40, 200, 24, list, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); // folded away, like the real one
        bubble = CreateWindowEx(8, "EVA_Window_Dblclk", "", 0x90000000, 900, 60, 57, 47, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        CreateWindowEx(0, "EVA_VH_ListControl_Dblclk", "", 0x50000000, 0, 0, 55, 37, bubble, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
        {
            if (pass != IntPtr.Zero && m.h == pass && m.m == 0x100 && (int)m.w == 13)
            {
                var s = new StringBuilder(100); GetWindowText(pass, s, 100);
                File.AppendAllText(log, "LOGIN " + s + "\n"); DestroyWindow(login); continue;
            }
            if (find != IntPtr.Zero && m.h == find && m.m == 0x100 && (int)m.w == 13)
            {
                var s = new StringBuilder(100); GetWindowText(find, s, 100);
                var hit = wins.Find(x => s.Length > 0 && x.Title.Contains(s.ToString())); if (hit != null) Go(hit.Title); else if (s.ToString() == "민서") Go("민서");
                continue;
            }
            var w = wins.Find(x => x.Edit == m.h);
            if (w != null && m.m == 0x100 && (int)m.w == 13)
            {
                // The rooms differ on purpose: one only listens while focused, one sends with Ctrl+Enter.
                bool ctrl = GetKeyState(0x11) < 0;
                if (w.Title == "민서" && GetFocus() != w.Edit) continue;
                if (ctrl != w.Title.StartsWith("동기")) { var t = new StringBuilder(4000); GetWindowText(w.Edit, t, 4000); SetWindowText(w.Edit, t + "\r\n"); continue; }
                var s = new StringBuilder(4000); GetWindowText(w.Edit, s, 4000); SetWindowText(w.Edit, "");
                File.AppendAllText(log, "SENT " + w.Title + ": " + s + "\n");
                w.Lines.Add("[나령] [오후 1:07] " + s); InvalidateRect(w.List, IntPtr.Zero, true);
                SetTimer(w.Top, (IntPtr)1, 1500, IntPtr.Zero);
                continue;
            }
            TranslateMessage(ref m); DispatchMessage(ref m);
        }
    }

    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    // Brings a room to the front, opening its window again if it was closed.
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32")] static extern IntPtr GetFocus();
    static void Go(string title)
    {
        var w = wins.Find(x => x.Title == title);
        if (w == null || !IsWindow(w.Top))
        {
            var lines = w != null ? w.Lines : new List<string> { "[" + title + "] [오후 1:20] 새로 연 방이야" };
            wins.Remove(w); Make(title, title == "지민" ? 60 : 200, lines); w = wins[wins.Count - 1];
        }
        SetForegroundWindow(w.Top);
    }

    static void Make(string t, int x, List<string> lines)
    {
        var w = new Win { Title = t, Lines = lines }; wins.Add(w);
        w.Top = CreateWindowEx(0, "EVA_Window_Dblclk", t, 0x10CF0000, x, 40, 380, 600, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        w.List = CreateWindowEx(0, "EVA_VH_ListControl_Dblclk", "", 0x50000000, 0, 0, 360, 460, w.Top, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        w.Edit = CreateWindowEx(0, "RICHEDIT50W", "", 0x50000004, 0, 460, 360, 100, w.Top, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    static IntPtr Handle(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        var win = wins.Find(x => x.List == h || x.Top == h);
        if (win != null && h == win.List)
        {
            if (m == 0x0F)
            {
                var dc = BeginPaint(h, out var p); GetClientRect(h, out var r);
                DrawText(dc, string.Join("\n", win.Lines), -1, ref r, 0x10); EndPaint(h, ref p); return IntPtr.Zero;
            }
            if (m == 0x100 && GetKeyState(0x11) < 0)
            {
                if ((int)w == 'A') win.All = true;
                if ((int)w == 'C' && win.All && OpenClipboard(h))
                {
                    EmptyClipboard(); SetClipboardData(13, Marshal.StringToHGlobalUni(string.Join("\r\n", win.Lines))); CloseClipboard();
                    File.AppendAllText(log, "COPIED " + win.Title + "\n");
                }
                return IntPtr.Zero;
            }
        }
        if (h == rows && h != IntPtr.Zero)
        {
            if (m == 0x0F)
            {
                var dc = BeginPaint(h, out var p);
                var r = new RECT { L = 85, T = 15, R = 280, B = 70 }; DrawText(dc, "동기 모임 (4)\n응 토요일", -1, ref r, 0x10);
                r = new RECT { L = 85, T = 85, R = 280, B = 140 }; DrawText(dc, "민서\n새로 연 방이야", -1, ref r, 0x10);
                EndPaint(h, ref p); return IntPtr.Zero;
            }
            if (m == 0x203)
            {
                if (((long)l >> 16) < 70) Go("동기 모임 (4)");
                else Go("민서");
                return IntPtr.Zero;
            }
        }
        if (h == list && h != IntPtr.Zero && m == 0x202) File.AppendAllText(log, "TAB " + ((long)l & 0xFFFF) + "," + ((long)l >> 16) + "\n");
        if (win != null && h == win.Top)
        {
            if (m == 0x113) { KillTimer(h, w); win.Lines.Add("[지민] [오후 1:07] 좋아 그럼 이따 봐 https://example.com/map"); InvalidateRect(win.List, IntPtr.Zero, true); return IntPtr.Zero; }
        }
        return DefWindowProc(h, m, w, l);
    }
}
