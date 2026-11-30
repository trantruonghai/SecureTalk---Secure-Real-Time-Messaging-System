using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace SecureChat.Client.Gui.Ui
{
    /// <summary>
    /// 5 avatar hoạt hình tự vẽ bằng GDI+ (không dùng file ảnh): 1 Chó, 2 Mèo, 3 Thỏ, 4 Gấu trúc, 5 Cáo.
    /// Mỗi avatar vẽ trên khung 100x100 rồi co giãn theo kích thước cần hiển thị.
    /// </summary>
    internal static class AvatarArt
    {
        public static readonly string[] Names = { "Chữ cái", "Cún", "Mèo", "Thỏ", "Gấu trúc", "Cáo" };
        const int Count = 5;

        static readonly Color Ink = Color.FromArgb(0x2B, 0x21, 0x18);
        static readonly Color Pink = Color.FromArgb(0xF2, 0x8B, 0x9B);

        static Brush B(int rgb) { return new SolidBrush(Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255)); }
        static void El(Graphics g, int rgb, float x, float y, float w, float h) { using (var b = B(rgb)) g.FillEllipse(b, x, y, w, h); }
        static void Poly(Graphics g, int rgb, params float[] p)
        {
            var pts = new PointF[p.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(p[i * 2], p[i * 2 + 1]);
            using (var b = B(rgb)) g.FillPolygon(b, pts);
        }
        static void Line(Graphics g, Color c, float w, float x1, float y1, float x2, float y2)
        {
            using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, x1, y1, x2, y2);
        }
        static void Eyes(Graphics g, float lx, float rx, float y, float d)
        {
            El(g, 0x2B2118, lx, y, d, d * 1.15f); El(g, 0x2B2118, rx, y, d, d * 1.15f);
            El(g, 0xFFFFFF, lx + d * .25f, y + d * .15f, d * .38f, d * .38f); El(g, 0xFFFFFF, rx + d * .25f, y + d * .15f, d * .38f, d * .38f);
        }
        static void Smile(Graphics g, float cx, float y, float w)
        {
            using (var pen = new Pen(Ink, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(pen, cx - w, y, w, w * .8f, 10, 160);
                g.DrawArc(pen, cx, y, w, w * .8f, 10, 160);
            }
        }

        public static void Draw(Graphics g, Rectangle r, int idx)
        {
            if (idx < 1 || idx > Count) return;
            Theme.Smooth(g);
            var state = g.Save();
            try
            {
                using (var path = Theme.Round(r, Math.Max(3, r.Width / 6)))
                {
                    int[] bg = { 0, 0xF6E3B4, 0xCFE8DC, 0xF8D7E0, 0xD4E6F6, 0xE5DAF5 };
                    using (var b = B(bg[idx])) g.FillPath(b, path);
                    g.SetClip(path, CombineMode.Intersect);
                }
                g.TranslateTransform(r.X, r.Y);
                g.ScaleTransform(r.Width / 100f, r.Height / 100f);
                switch (idx)
                {
                    case 1: Dog(g); break;
                    case 2: Cat(g); break;
                    case 3: Rabbit(g); break;
                    case 4: Panda(g); break;
                    case 5: Fox(g); break;
                }
            }
            finally { g.Restore(state); }
        }

        static void Dog(Graphics g)
        {
            El(g, 0x8B5A2B, 6, 24, 28, 50); El(g, 0x8B5A2B, 66, 24, 28, 50);          // tai cụp
            El(g, 0xD9A066, 20, 20, 60, 64);                                         // đầu
            El(g, 0x8B5A2B, 50, 26, 26, 24);                                         // mảng nâu quanh mắt
            El(g, 0xF5E1C4, 32, 52, 36, 30);                                         // mõm
            Eyes(g, 33, 57, 38, 10);
            El(g, 0x2B2118, 43, 54, 14, 10);                                         // mũi
            Line(g, Ink, 2.2f, 50, 64, 50, 69);
            Smile(g, 50, 66, 9);
            El(g, 0xF28B9B, 45, 74, 10, 11);                                         // lưỡi
        }

        static void Cat(Graphics g)
        {
            Poly(g, 0xE8903A, 16, 44, 20, 8, 46, 30);                                // tai
            Poly(g, 0xE8903A, 84, 44, 80, 8, 54, 30);
            Poly(g, 0xF4B6B0, 24, 38, 25, 20, 38, 30);
            Poly(g, 0xF4B6B0, 76, 38, 75, 20, 62, 30);
            El(g, 0xE8903A, 14, 26, 72, 62);                                         // đầu
            Line(g, Color.FromArgb(0xB8, 0x61, 0x1D), 3f, 50, 30, 50, 40);           // vằn trán
            Line(g, Color.FromArgb(0xB8, 0x61, 0x1D), 3f, 40, 31, 42, 39);
            Line(g, Color.FromArgb(0xB8, 0x61, 0x1D), 3f, 60, 31, 58, 39);
            El(g, 0xFBE6CC, 34, 56, 32, 24);
            El(g, 0x2B2118, 29, 46, 13, 15); El(g, 0x2B2118, 58, 46, 13, 15);        // mắt to
            El(g, 0x8FD18E, 31, 48, 9, 11); El(g, 0x8FD18E, 60, 48, 9, 11);
            El(g, 0x2B2118, 34, 50, 4, 7); El(g, 0x2B2118, 63, 50, 4, 7);
            Poly(g, 0xF28B9B, 45, 57, 55, 57, 50, 63);                               // mũi
            Smile(g, 50, 62, 6);
            Line(g, Ink, 1.4f, 12, 62, 32, 65); Line(g, Ink, 1.4f, 12, 70, 32, 69);  // ria
            Line(g, Ink, 1.4f, 88, 62, 68, 65); Line(g, Ink, 1.4f, 88, 70, 68, 69);
        }

        static void Rabbit(Graphics g)
        {
            El(g, 0xF4F1EE, 27, 2, 18, 52); El(g, 0xF4F1EE, 55, 2, 18, 52);         // tai dài
            El(g, 0xF4A9B8, 32, 10, 8, 36); El(g, 0xF4A9B8, 60, 10, 8, 36);
            El(g, 0xF4F1EE, 18, 34, 64, 56);                                         // đầu
            El(g, 0xF9C6D0, 22, 62, 16, 12); El(g, 0xF9C6D0, 62, 62, 16, 12);        // má hồng
            Eyes(g, 33, 58, 52, 9);
            Poly(g, 0xF28B9B, 45, 62, 55, 62, 50, 68);
            Smile(g, 50, 67, 6);
            using (var b = B(0xFFFFFF)) g.FillRectangle(b, 46, 74, 8, 9);            // răng cửa
            Line(g, Color.FromArgb(0xC9, 0xC2, 0xBB), 1.2f, 50, 74, 50, 83);
        }

        static void Panda(Graphics g)
        {
            El(g, 0x2B2B2B, 14, 12, 28, 28); El(g, 0x2B2B2B, 58, 12, 28, 28);       // tai
            El(g, 0xFAFAFA, 12, 22, 76, 68);                                         // đầu
            using (var pen = new Pen(Color.FromArgb(0x9A, 0x9A, 0x9A), 1.5f)) g.DrawEllipse(pen, 12, 22, 76, 68);
            var st = g.Save();                                                       // quầng mắt nghiêng
            g.TranslateTransform(35, 52); g.RotateTransform(-22); El(g, 0x2B2B2B, -11, -14, 22, 28); g.Restore(st);
            st = g.Save();
            g.TranslateTransform(65, 52); g.RotateTransform(22); El(g, 0x2B2B2B, -11, -14, 22, 28); g.Restore(st);
            El(g, 0xFFFFFF, 31, 47, 9, 10); El(g, 0xFFFFFF, 60, 47, 9, 10);
            El(g, 0x2B2B2B, 33, 49, 5, 6); El(g, 0x2B2B2B, 62, 49, 5, 6);
            El(g, 0x2B2B2B, 43, 62, 14, 10);
            Smile(g, 50, 71, 7);
        }

        static void Fox(Graphics g)
        {
            Poly(g, 0xE2661E, 12, 42, 18, 4, 46, 28);                                // tai
            Poly(g, 0xE2661E, 88, 42, 82, 4, 54, 28);
            Poly(g, 0x4A2A1C, 20, 34, 21, 16, 34, 28);
            Poly(g, 0x4A2A1C, 80, 34, 79, 16, 66, 28);
            Poly(g, 0xE2661E, 12, 36, 50, 24, 88, 36, 80, 66, 50, 94, 20, 66);       // đầu
            Poly(g, 0xFFF3E6, 22, 56, 50, 48, 78, 56, 50, 94);                       // má / mõm trắng
            Poly(g, 0xFFF3E6, 12, 36, 28, 42, 20, 58);
            Poly(g, 0xFFF3E6, 88, 36, 72, 42, 80, 58);
            Eyes(g, 33, 58, 42, 9);
            El(g, 0x2B2118, 44, 80, 12, 9);                                          // mũi
            Smile(g, 50, 87, 5);
        }
    }
}
