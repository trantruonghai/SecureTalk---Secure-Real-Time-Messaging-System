using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SecureChat.Client.Gui
{
    /// <summary>Vài lời gọi Windows nhỏ: thanh tiêu đề tối, nhấp nháy taskbar khi có tin, lưu chọn giao diện.</summary>
    internal static class Native
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        public static void DarkTitleBar(Form f, bool dark)
        {
            try
            {
                int v = dark ? 1 : 0;
                // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+/Win11); 19 cho bản cũ hơn
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, sizeof(int)) != 0)
                    DwmSetWindowAttribute(f.Handle, 19, ref v, sizeof(int));
            }
            catch (Exception) { /* không hỗ trợ thì bỏ qua */ }
        }

        public static void Flash(Form f)
        {
            try
            {
                var fi = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO)), hwnd = f.Handle, dwFlags = 0x0000000C /* TRAY | TIMERNOFG */, uCount = 3, dwTimeout = 0 };
                FlashWindowEx(ref fi);
            }
            catch (Exception) { }
        }
    }

    internal static class Settings
    {
        static string PathFile
        {
            get
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SecureChat");
                Directory.CreateDirectory(dir);
                return System.IO.Path.Combine(dir, "gui.settings");
            }
        }

        static string Read(string key, string def)
        {
            try
            {
                if (!File.Exists(PathFile)) return def;
                foreach (var line in File.ReadAllLines(PathFile))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line.Substring(0, eq).Trim() == key) return line.Substring(eq + 1).Trim();
                }
            }
            catch (Exception) { }
            return def;
        }

        static void Write(bool dark, int scheme)
        {
            try { File.WriteAllText(PathFile, "theme=" + (dark ? "dark" : "light") + "\nscheme=" + scheme + "\n"); }
            catch (Exception) { }
        }

        public static bool LoadDark() { return Read("theme", "light") == "dark"; }
        public static int LoadScheme() { int v; return int.TryParse(Read("scheme", "0"), out v) && v >= 0 && v < 4 ? v : 0; }
        public static void SaveDark(bool dark) { Write(dark, LoadScheme()); }
        public static void SaveScheme(int scheme) { Write(LoadDark(), scheme); }
    }
}
