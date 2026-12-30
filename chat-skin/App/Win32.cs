using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ChatSkin
{
    static class Win32
    {
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint f);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] public static extern IntPtr SendText(IntPtr h, uint m, IntPtr w, string l, uint f, uint ms, out IntPtr r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] public static extern IntPtr SendMsg(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint ms, out IntPtr r);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool on);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern bool GetKeyboardState(byte[] s);
        [DllImport("user32.dll")] public static extern bool SetKeyboardState(byte[] s);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint c, uint t);
        [DllImport("user32.dll")] public static extern bool PeekMessage(out MSG m, IntPtr h, uint a, uint b, uint r);

        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr h);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint f);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint f);
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint f, IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string s);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint f, UIntPtr n);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr h);

        public static string ClassOf(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
        public static string TitleOf(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }

        static bool Open()
        {
            for (int i = 0; i < 20; i++) { if (OpenClipboard(IntPtr.Zero)) return true; Thread.Sleep(15); }
            return false;
        }

        static byte[] Bytes(IntPtr h)
        {
            if (h == IntPtr.Zero) return null;
            long n = (long)GlobalSize(h);
            if (n <= 0 || n > 100_000_000) return null;
            var p = GlobalLock(h);
            if (p == IntPtr.Zero) return null;
            try { var b = new byte[n]; Marshal.Copy(p, b, 0, (int)n); return b; } finally { GlobalUnlock(h); }
        }

        /// Everything on the clipboard that is plain memory. null = could not be read, so leave the clipboard alone.
        public static List<KeyValuePair<uint, byte[]>> SaveClipboard()
        {
            if (!Open()) return null;
            try
            {
                var r = new List<KeyValuePair<uint, byte[]>>();
                uint f = 0;
                while ((f = EnumClipboardFormats(f)) != 0)
                {
                    // GDI handles, not memory. Windows recreates the bitmap from the DIB.
                    if (f == 2 || f == 3 || f == 9 || f == 14 || (f >= 0x80 && f <= 0x8E) || (f >= 0x200 && f <= 0x3FF)) continue;
                    var b = Bytes(GetClipboardData(f));
                    if (b != null) r.Add(new KeyValuePair<uint, byte[]>(f, b));
                }
                return r;
            }
            finally { CloseClipboard(); }
        }

        public static void RestoreClipboard(List<KeyValuePair<uint, byte[]>> saved)
        {
            if (!Open()) return;
            try
            {
                EmptyClipboard();
                foreach (var kv in saved) Put(kv.Key, kv.Value);
                if (saved.Count > 0) Put(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"), new byte[4]);
            }
            finally { CloseClipboard(); }
        }

        static void Put(uint f, byte[] b)
        {
            var h = GlobalAlloc(2, (UIntPtr)(uint)b.Length);
            if (h == IntPtr.Zero) return;
            var p = GlobalLock(h); Marshal.Copy(b, 0, p, b.Length); GlobalUnlock(h);
            SetClipboardData(f, h);
        }

        public static string ClipboardText()
        {
            if (!Open()) return null;
            try
            {
                var b = Bytes(GetClipboardData(13));
                if (b == null) return null;
                var s = Encoding.Unicode.GetString(b);
                int z = s.IndexOf('\0');
                return z >= 0 ? s.Substring(0, z) : s;
            }
            finally { CloseClipboard(); }
        }
    }

    [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList
    {
        void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h);
    }
    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] class TaskbarList { }
}
