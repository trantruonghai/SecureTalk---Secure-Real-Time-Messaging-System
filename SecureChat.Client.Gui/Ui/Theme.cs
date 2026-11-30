using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SecureChat.Client.Gui.Ui
{
    /// <summary>Bảng màu. Hai bộ: "giấy" (sáng) và "mực" (tối) - cùng một màu nhấn đỏ son.</summary>
    public sealed class Palette
    {
        public Color Bg, Sidebar, Panel, Input, Line, Text, Muted, Accent, OnAccent;
        public Color Mine, OnMine, Other, OnOther, Hover, Selected, Online, Danger, Ok;
    }

    public static class Theme
    {
        public static bool Dark { get; private set; }
        public static Palette P { get; private set; } = null!;
        public static event Action? Changed;

        public static float Scale = 1f;
        public static int S(int px) { return (int)Math.Round(px * Scale); }
        public static float S(float px) { return px * Scale; }

        public static readonly string[] SchemeNames = { "Son đỏ", "Biển xanh", "Rừng xanh", "Tím mộng mơ" };

        // Bg, Sidebar, Panel, Line, Text, Muted, Accent, Mine, OnMine, Hover
        static readonly int[][] LightSchemes = {
            new[] { 0xF3EFE6, 0xEBE5D7, 0xFBF9F4, 0xD8D0BF, 0x1F1C17, 0x7C7567, 0xC8431B, 0x26231D, 0xF3EFE6, 0xE2DBCA },
            new[] { 0xEAF1F6, 0xDFE9F0, 0xF7FAFC, 0xC9D8E3, 0x14202B, 0x64778A, 0x1F6FB5, 0x16324A, 0xEAF1F6, 0xD3E1EB },
            new[] { 0xEEF2E9, 0xE2E9DA, 0xF8FAF5, 0xCBD6BE, 0x1A2116, 0x6B7861, 0x2E7D4F, 0x1F3324, 0xEEF2E9, 0xD8E2CC },
            new[] { 0xF1EEF6, 0xE7E2EF, 0xFAF8FD, 0xD5CDE2, 0x1D1827, 0x756C86, 0x7A45C9, 0x2A2038, 0xF1EEF6, 0xDDD5EA },
        };
        // Bg, Sidebar, Panel, Input, Line, Text, Muted, Accent, OnAccent, Other, Hover, Selected
        static readonly int[][] DarkSchemes = {
            new[] { 0x14120F, 0x1A1814, 0x1E1B17, 0x262219, 0x34302A, 0xECE5D6, 0x8F8777, 0xF0693A, 0x1B0D06, 0x2A2620, 0x26231D, 0x2E2A23 },
            new[] { 0x0E141A, 0x131B22, 0x17212A, 0x1D2933, 0x2A3A47, 0xDCE8F2, 0x7F93A5, 0x4DA3E8, 0x06131F, 0x22303B, 0x1D2933, 0x263643 },
            new[] { 0x11160F, 0x161C13, 0x1A2117, 0x212A1D, 0x2E3A29, 0xE1EBD8, 0x8A9880, 0x6CC37E, 0x07140B, 0x252E20, 0x212A1D, 0x2B3626 },
            new[] { 0x131019, 0x19151F, 0x1D1924, 0x251F2E, 0x352D42, 0xE9E2F3, 0x8F85A1, 0xB58CF2, 0x150A24, 0x2A2335, 0x251F2E, 0x30283D },
        };

        /// <summary>Màu đại diện của từng bộ màu (hiện ở nút chọn màu).</summary>
        public static Color SchemeAccent(int i) { return C(Dark ? DarkSchemes[i][7] : LightSchemes[i][6]); }

        static Palette Build(bool dark)
        {
            if (!dark)
            {
                var s = LightSchemes[Scheme];
                return new Palette {
                    Bg = C(s[0]), Sidebar = C(s[1]), Panel = C(s[2]), Input = C(0xFFFFFF), Line = C(s[3]),
                    Text = C(s[4]), Muted = C(s[5]), Accent = C(s[6]), OnAccent = C(0xFFFFFF),
                    Mine = C(s[7]), OnMine = C(s[8]), Other = C(0xFFFFFF), OnOther = C(s[4]),
                    Hover = C(s[9]), Selected = C(s[2]), Online = C(0x2E9B5B), Danger = C(0xB3261E), Ok = C(0x2E7D4F) };
            }
            var d = DarkSchemes[Scheme];
            return new Palette {
                Bg = C(d[0]), Sidebar = C(d[1]), Panel = C(d[2]), Input = C(d[3]), Line = C(d[4]),
                Text = C(d[5]), Muted = C(d[6]), Accent = C(d[7]), OnAccent = C(d[8]),
                Mine = C(d[7]), OnMine = C(d[8]), Other = C(d[9]), OnOther = C(d[5]),
                Hover = C(d[10]), Selected = C(d[11]), Online = C(0x4FC283), Danger = C(0xFF7B72), Ok = C(0x58C48A) };
        }

        public static int Scheme { get; private set; }

        /// <summary>Đổi bộ màu (0..3), giữ nguyên sáng/tối.</summary>
        public static void SetScheme(int scheme)
        {
            Scheme = Math.Max(0, Math.Min(3, scheme));
            P = Build(Dark);
            if (Changed != null) Changed();
        }

        // ---- avatar: tên người dùng -> số avatar (0 = chữ cái đầu, 1..5 = thú cưng) ----
        static readonly Dictionary<string, int> Avatars = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public static void SetAvatar(string user, int avatar) { Avatars[user] = avatar; }
        public static int AvatarOf(string user) { int a; return Avatars.TryGetValue(user ?? "", out a) ? a : 0; }

        public static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        public static Font Body = null!, BodyBold = null!, Small = null!, SmallBold = null!, Mono = null!, MonoSmall = null!, Title = null!, Display = null!, Big = null!;

        static Theme() { BuildFonts(); Scheme = Settings.LoadScheme(); P = Build(false); }

        public static void Set(bool dark)
        {
            Dark = dark;
            P = Build(dark);
            if (Changed != null) Changed();
        }

        static string Pick(params string[] names)
        {
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in FontFamily.Families) have.Add(f.Name);
            foreach (var n in names) if (have.Contains(n)) return n;
            return SystemFonts.DefaultFont.FontFamily.Name;
        }

        static void BuildFonts()
        {
            string ui = Pick("Segoe UI", "Segoe UI Variable Text", "Tahoma");
            string head = Pick("Bahnschrift", "Segoe UI Semibold", "Segoe UI");
            string mono = Pick("Cascadia Mono", "Consolas", "Lucida Console");
            Body = new Font(ui, 10f);
            BodyBold = new Font(ui, 10f, FontStyle.Bold);
            Small = new Font(ui, 8.5f);
            SmallBold = new Font(ui, 8.5f, FontStyle.Bold);
            Mono = new Font(mono, 9f);
            MonoSmall = new Font(mono, 8f);
            Title = new Font(head, 13f, FontStyle.Bold);
            Big = new Font(head, 17f, FontStyle.Bold);
            Display = new Font(head, 26f, FontStyle.Bold);
        }

        // ---------- tiện ích vẽ ----------

        public static GraphicsPath Round(Rectangle r, int tl, int tr, int br, int bl)
        {
            var p = new GraphicsPath();
            int x = r.X, y = r.Y, w = r.Width, h = r.Height;
            if (tl > 0) p.AddArc(x, y, tl * 2, tl * 2, 180, 90); else p.AddLine(x, y, x, y);
            p.AddLine(x + tl, y, x + w - tr, y);
            if (tr > 0) p.AddArc(x + w - tr * 2, y, tr * 2, tr * 2, 270, 90);
            p.AddLine(x + w, y + tr, x + w, y + h - br);
            if (br > 0) p.AddArc(x + w - br * 2, y + h - br * 2, br * 2, br * 2, 0, 90);
            p.AddLine(x + w - br, y + h, x + bl, y + h);
            if (bl > 0) p.AddArc(x, y + h - bl * 2, bl * 2, bl * 2, 90, 90);
            p.AddLine(x, y + h - bl, x, y + tl);
            p.CloseFigure();
            return p;
        }

        public static GraphicsPath Round(Rectangle r, int radius) { return Round(r, radius, radius, radius, radius); }

        public static void Smooth(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; }

        // Màu avatar: các tông đất, đủ khác nhau nhưng không chói.
        static readonly int[] AvatarColors = { 0xB4532A, 0x3F7D6B, 0x8A5A9E, 0x4A6FA5, 0xA07C1B, 0x9C3F5B, 0x5E7A2E, 0x2F7F8F };
        public static Color AvatarColor(string name)
        {
            int h = 17;
            foreach (char c in name.ToLowerInvariant()) h = h * 31 + c;
            return C(AvatarColors[(h & 0x7fffffff) % AvatarColors.Length]);
        }

        /// <summary>Tên hiển thị: "hai_tran" -> "Hai Tran" (tên đăng nhập thật vẫn giữ nguyên để gửi lên server).</summary>
        public static string Pretty(string name)
        {
            if (string.IsNullOrEmpty(name) || name[0] == '#') return name;
            var parts = name.Split(new[] { '_', '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
                parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
            return parts.Length == 0 ? name : string.Join(" ", parts);
        }

        public static string Initials(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            return name.Substring(0, 1).ToUpperInvariant();
        }

        public static void Avatar(Graphics g, Rectangle r, string name, bool room = false)
        {
            Smooth(g);
            int pic;
            if (!room && (pic = AvatarOf(name)) > 0) { AvatarArt.Draw(g, r, pic); return; }
            using (var path = Round(r, Math.Max(3, r.Width / 6)))
            using (var br = new SolidBrush(room ? P.Text : AvatarColor(name)))
                g.FillPath(br, path);
            string t = room ? "#" : Initials(name);
            using (var f = new Font(Title.FontFamily, r.Width * 0.36f, FontStyle.Bold, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, t, f, r, room ? P.Bg : Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        public static void Text(Graphics g, string s, Font f, Rectangle r, Color c, bool right = false, bool center = false, bool ellipsis = true)
        {
            var fl = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            if (ellipsis) fl |= TextFormatFlags.EndEllipsis;
            if (right) fl |= TextFormatFlags.Right; else if (center) fl |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g, s, f, r, c, fl);
        }

        public static string FormatBytes(long b)
        {
            string[] u = { "B", "KB", "MB", "GB" };
            double v = b; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return i == 0 ? b + " B" : v.ToString(v >= 100 ? "0" : "0.#") + " " + u[i];
        }
    }
}
