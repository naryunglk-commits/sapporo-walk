using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace ChatSkin
{
    /// Gives the program a permanent home, so a taskbar pin or shortcut keeps working after the zip folder is gone.
    static class Setup
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ChatSkin", "ChatSkin.exe");

        /// true = the installed copy was started and this one should exit.
        public static bool MoveIn()
        {
            var self = Process.GetCurrentProcess().MainModule.FileName;
            if (string.Equals(self, Home, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                foreach (var p in Others()) { p.CloseMainWindow(); p.WaitForExit(6000); }
                Directory.CreateDirectory(Path.GetDirectoryName(Home));
                File.WriteAllBytes(Home, File.ReadAllBytes(self));
                try
                {
                    Shortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                    Shortcut(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
                }
                catch { } // the program works without shortcuts
                Process.Start(new ProcessStartInfo(Home) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Home) });
                return true;
            }
            catch { return false; } // not allowed to write there: just run from where it is
        }

        static Process[] Others()
        {
            int me = Process.GetCurrentProcess().Id;
            return Process.GetProcessesByName("ChatSkin").Where(p => p.Id != me).ToArray();
        }

        public static void ShowRunning()
        {
            foreach (var p in Others())
                if (p.MainWindowHandle != IntPtr.Zero)
                {
                    if (Win32.IsIconic(p.MainWindowHandle)) Win32.ShowWindow(p.MainWindowHandle, 9);
                    SetForegroundWindow(p.MainWindowHandle);
                }
        }

        static void Shortcut(string folder)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            foreach (var name in new[] { "Claude.lnk", "Claude 메모.lnk" })
            {
                var path = Path.Combine(folder, name);
                bool exists = File.Exists(path);
                dynamic s = shell.CreateShortcut(path);
                // Never replace someone else's shortcut, such as the real Claude app's.
                if (exists && !string.Equals((string)s.TargetPath, Home, StringComparison.OrdinalIgnoreCase)) continue;
                s.TargetPath = Home; s.WorkingDirectory = Path.GetDirectoryName(Home); s.Save();
                return;
            }
        }
    }
}
