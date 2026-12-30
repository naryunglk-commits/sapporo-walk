using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ChatSkin
{
    /// The visible rows of KakaoTalk's chat list without the profile photos, recolored to match the side bar.
    class ListPicture
    {
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

        public int Width, Height, Left; // Left = pixels cut off on the left (the photos)
        public int[] Pixels;
        public ulong Hash;
        public bool Blank;

        static bool Red(int c) => ((c >> 16) & 255) > 190 && ((c >> 8) & 255) < 110 && (c & 255) < 110;

        public static ListPicture Take(IntPtr top, IntPtr list)
        {
            if (!Win32.GetWindowRect(top, out var t) || !Win32.GetWindowRect(list, out var l)) return null;
            int tw = t.R - t.L, th = t.B - t.T, w = l.R - l.L, h = l.B - l.T;
            if (tw < 100 || th < 100 || tw > 6000 || th > 6000) return null;
            double scale = 1; try { scale = GetDpiForWindow(top) / 96.0; } catch (EntryPointNotFoundException) { }
            int left = Math.Min((int)(78 * scale), w / 2);
            var from = Rectangle.Intersect(new Rectangle(l.L - t.L + left, l.T - t.T, w - left, h), new Rectangle(0, 0, tw, th));
            if (from.Width < 20 || from.Height < 20) return null;
            using (var bmp = new Bitmap(tw, th, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    var dc = g.GetHdc(); bool ok = Win32.PrintWindow(top, dc, 2); g.ReleaseHdc(dc);
                    if (!ok) return null;
                }
                var d = bmp.LockBits(from, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                var px = new int[from.Width * from.Height];
                for (int y = 0; y < from.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * from.Width, from.Width);
                bmp.UnlockBits(d);
                var p = new ListPicture { Width = from.Width, Height = from.Height, Left = left, Pixels = px, Blank = true };
                ulong hash = 14695981039346656037;
                int first = px[0] & 0xFFFFFF;
                for (int i = 0; i < px.Length; i++)
                {
                    int c = px[i] & 0xFFFFFF;
                    if (c != first) p.Blank = false;
                    hash = (hash ^ (uint)c) * 1099511628211;
                    int r = c >> 16, gr = (c >> 8) & 255, b = c & 255;
                    // Unread badges are solid red. Colored fringes of smoothed text are only a pixel wide, so they turn grey.
                    if (Red(c) && (i + 2 >= px.Length || Red(px[i + 2]))) { r = 217; gr = 119; b = 87; }
                    else { int v = (r * 3 + gr * 6 + b) / 10; r = v * 245 / 255; gr = v * 244 / 255; b = v * 237 / 255; }
                    px[i] = unchecked((int)0xFF000000) | (r << 16) | (gr << 8) | b;
                }
                p.Hash = hash;
                return p;
            }
        }
    }
}
