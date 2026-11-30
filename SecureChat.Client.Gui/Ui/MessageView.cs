using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SecureChat.Client.Gui.Ui
{
    /// <summary>
    /// Khung hiển thị hội thoại tự vẽ: bóng tin nhắn (một góc vuông làm "dấu"), vạch ngày, ghi chú hệ thống
    /// và thẻ gửi/nhận file có thanh tiến độ + nút bấm.
    /// </summary>
    public sealed class MessageView : ScrollCanvas
    {
        List<ChatEntry> _entries = new List<ChatEntry>();
        bool _group;
        int _laidW = -1, _contentH;
        bool _dirty = true;
        Rectangle _lastHitRect;
        readonly ContextMenuStrip _menu = new ContextMenuStrip();
        TextEntry? _menuTarget;

        public string EmptyText { get; set; } = "";
        public event Action<FileEntry, string>? CardAction;

        const TextFormatFlags WrapFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top;

        public MessageView()
        {
            var copy = new ToolStripMenuItem("Sao chép tin nhắn");
            copy.Click += delegate { if (_menuTarget != null) try { Clipboard.SetText(_menuTarget.Text); } catch (Exception) { } };
            _menu.Items.Add(copy);
            Theme.Changed += delegate { _dirty = true; };
        }

        public void Bind(List<ChatEntry> entries, bool group)
        {
            _entries = entries; _group = group; _dirty = true;
            ScrollToBottom();
            Invalidate();
        }

        /// <summary>Gọi sau khi thêm/sửa mục trong danh sách. Tự cuộn xuống đáy nếu đang ở đáy (hoặc stick = true).</summary>
        public void Changed(bool stick = false)
        {
            bool was = AtBottom;
            _dirty = true;
            EnsureLayout();
            if (stick || was) ScrollToBottom(); else ClampScroll();
            Invalidate();
        }

        protected override int ContentHeight { get { EnsureLayout(); return _contentH; } }

        int MaxBubble
        {
            get { return Math.Max(Theme.S(200), Math.Min(Theme.S(620), (int)((Width - Theme.S(48)) * 0.72))); }
        }

        void EnsureLayout()
        {
            if (!_dirty && _laidW == Width) return;
            _laidW = Width; _dirty = false;
            int margin = Theme.S(24);
            int y = Theme.S(16);
            DateTime lastDay = DateTime.MinValue;
            ChatEntry? prev = null;

            foreach (var e in _entries)
            {
                DateTime t = DateTime.MinValue;
                var te = e as TextEntry; var fe = e as FileEntry;
                if (te != null) t = te.Time; else if (fe != null) t = fe.Time;

                e.DayLabel = null;
                int dayH = 0;
                if (t != DateTime.MinValue && t.Date != lastDay) { e.DayLabel = DayText(t.Date); dayH = Theme.S(40); lastDay = t.Date; }

                e.Grouped = false;
                int gap = prev == null ? 0 : Theme.S(12);
                if (te != null && prev is TextEntry && dayH == 0)
                {
                    var p = (TextEntry)prev;
                    if (p.Mine == te.Mine && p.Sender == te.Sender && (te.Time - p.Time).TotalMinutes < 3) { e.Grouped = true; gap = Theme.S(3); }
                }
                if (prev is NoteEntry || e is NoteEntry) gap = Math.Max(gap, Theme.S(10));

                e.Top = y;
                e.ContentY = y + gap + dayH;
                e.ContentH = MeasureContent(e, margin);
                e.Height = gap + dayH + e.ContentH;
                y += e.Height;
                prev = e;
            }
            _contentH = y + Theme.S(14);
        }

        static string DayText(DateTime d)
        {
            if (d == DateTime.Today) return "HÔM NAY";
            if (d == DateTime.Today.AddDays(-1)) return "HÔM QUA";
            return d.ToString("dd/MM/yyyy");
        }

        int MeasureContent(ChatEntry e, int margin)
        {
            var te = e as TextEntry;
            if (te != null)
            {
                int padX = Theme.S(12), padY = Theme.S(8);
                int maxText = MaxBubble - padX * 2;
                if (te.CachedWidth != maxText)
                {
                    var sz = TextRenderer.MeasureText(te.Text.Length == 0 ? " " : te.Text, Theme.Body, new Size(maxText, int.MaxValue), WrapFlags);
                    te.TextW = sz.Width; te.TextH = sz.Height; te.CachedWidth = maxText;
                }
                te.ShowSender = !te.Mine && !te.Grouped;
                int nameW = 0, nameH = 0;
                if (te.ShowSender)
                {
                    nameW = TextRenderer.MeasureText(Theme.Pretty(te.Sender), Theme.SmallBold, new Size(1000, 100), TextFormatFlags.NoPadding).Width;
                    nameH = Theme.Small.Height + Theme.S(2);
                }
                int timeW = TextRenderer.MeasureText("00:00", Theme.MonoSmall, new Size(1000, 100), TextFormatFlags.NoPadding).Width;
                if (te.Mine) timeW += Theme.S(22);   // chỗ cho dấu ✓ / ✓✓
                te.BubbleW = Math.Max(Math.Max(te.TextW + Theme.S(3), nameW), timeW) + padX * 2;
                return padY + nameH + te.TextH + Theme.S(3) + Theme.MonoSmall.Height + padY;
            }
            var ne = e as NoteEntry;
            if (ne != null)
            {
                int w = Math.Max(50, Width - margin * 4);
                return TextRenderer.MeasureText(ne.Text, Theme.Small, new Size(w, int.MaxValue), WrapFlags).Height + Theme.S(6);
            }
            var fe = e as FileEntry;
            if (fe != null)
            {
                int pad = Theme.S(14);
                int h = pad + Theme.S(50) + pad;
                if (fe.Progress >= 0) h += Theme.S(14);
                if (fe.Buttons.Count > 0) h += Theme.S(38);
                return h;
            }
            return 0;
        }

        // ---------------------------------------------------------------- vẽ

        protected override void PaintContent(Graphics g, int scroll)
        {
            EnsureLayout();
            var P = Theme.P;
            if (_entries.Count == 0 && EmptyText.Length > 0)
            {
                TextRenderer.DrawText(g, EmptyText, Theme.Body, new Rectangle(Theme.S(40), 0, Width - Theme.S(80), Height), P.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                return;
            }
            foreach (var e in _entries)
            {
                int top = e.Top - scroll;
                if (top > Height || top + e.Height < 0) continue;
                int cy = e.ContentY - scroll;
                if (e.DayLabel != null) PaintDay(g, e.DayLabel, cy - Theme.S(30));
                var te = e as TextEntry; var ne = e as NoteEntry; var fe = e as FileEntry;
                if (te != null) PaintText(g, te, cy);
                else if (ne != null) PaintNote(g, ne, cy);
                else if (fe != null) PaintCard(g, fe, cy);
            }
        }

        void PaintDay(Graphics g, string text, int y)
        {
            var P = Theme.P;
            int w = TextRenderer.MeasureText(text, Theme.MonoSmall).Width;
            int cx = Width / 2, m = Theme.S(24), mid = y + Theme.S(10);
            using (var pen = new Pen(P.Line))
            {
                g.DrawLine(pen, m, mid, cx - w / 2 - Theme.S(12), mid);
                g.DrawLine(pen, cx + w / 2 + Theme.S(12), mid, Width - m, mid);
            }
            Theme.Text(g, text, Theme.MonoSmall, new Rectangle(cx - w / 2 - 4, y, w + 8, Theme.S(20)), P.Muted, center: true);
        }

        void PaintNote(Graphics g, NoteEntry n, int y)
        {
            var P = Theme.P;
            TextRenderer.DrawText(g, n.Text, Theme.Small, new Rectangle(Theme.S(48), y, Width - Theme.S(96), n.ContentH), n.Error ? P.Danger : P.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        Rectangle BubbleRect(TextEntry te, int y)
        {
            int margin = Theme.S(24);
            int x = te.Mine ? Width - margin - te.BubbleW - Theme.S(8) : margin;
            return new Rectangle(x, y, te.BubbleW, te.ContentH);
        }

        void PaintText(Graphics g, TextEntry te, int y)
        {
            var P = Theme.P;
            var r = BubbleRect(te, y);
            int rad = Theme.S(7);
            Theme.Smooth(g);
            using (var path = te.Mine ? Theme.Round(r, rad, rad, 0, rad) : Theme.Round(r, rad, rad, rad, 0))
            {
                using (var b = new SolidBrush(te.Mine ? P.Mine : P.Other)) g.FillPath(b, path);
                if (!te.Mine) using (var pen = new Pen(P.Line)) g.DrawPath(pen, path);
            }
            int padX = Theme.S(12), padY = Theme.S(8);
            int cy = r.Y + padY;
            Color fg = te.Mine ? P.OnMine : P.OnOther;
            if (te.ShowSender)
            {
                Theme.Text(g, Theme.Pretty(te.Sender), Theme.SmallBold, new Rectangle(r.X + padX, cy, r.Width - padX * 2, Theme.Small.Height), Theme.AvatarColor(te.Sender));
                cy += Theme.Small.Height + Theme.S(2);
            }
            TextRenderer.DrawText(g, te.Text, Theme.Body, new Rectangle(r.X + padX, cy, te.TextW + Theme.S(6), te.TextH), te.Ok ? fg : P.Muted, WrapFlags);
            cy += te.TextH + Theme.S(3);
            Color tc = te.Mine ? Color.FromArgb(150, fg) : P.Muted;
            int tickW = te.Mine ? Theme.S(22) : 0;
            Theme.Text(g, te.Time.ToString("HH:mm"), Theme.MonoSmall, new Rectangle(r.X + padX, cy, r.Width - padX * 2 - tickW, Theme.MonoSmall.Height), tc, right: true);
            if (te.Mine && te.Delivery > 0)
                PaintTicks(g, new Rectangle(r.Right - padX - Theme.S(18), cy + Theme.S(1), Theme.S(18), Theme.MonoSmall.Height - Theme.S(2)),
                    te.Delivery >= 2, te.Delivery >= 2 ? Color.FromArgb(210, P.OnMine) : Color.FromArgb(150, P.OnMine));
        }

        /// <summary>Vẽ dấu ✓ (một nét) hoặc ✓✓ (hai nét chồng) bằng đường thẳng - không phụ thuộc font.</summary>
        static void PaintTicks(Graphics g, Rectangle r, bool dbl, Color c)
        {
            Theme.Smooth(g);
            int h = Math.Min(r.Height, Theme.S(9));
            int y0 = r.Y + (r.Height - h) / 2;
            using (var pen = new Pen(c, Math.Max(1.4f, Theme.S(1.5f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                int step = Theme.S(5);
                for (int i = 0; i < (dbl ? 2 : 1); i++)
                {
                    int x = r.X + i * step + (dbl ? 0 : step / 2);
                    g.DrawLines(pen, new[] { new Point(x, y0 + h / 2), new Point(x + h / 3 + 1, y0 + h - 1), new Point(x + h - 1 + h / 4, y0) });
                }
            }
        }

        Rectangle CardRect(FileEntry fe, int y)
        {
            int margin = Theme.S(24);
            int w = Math.Min(MaxBubble, Theme.S(400));
            int x = fe.Mine ? Width - margin - w - Theme.S(8) : margin;
            return new Rectangle(x, y, w, fe.ContentH);
        }

        List<KeyValuePair<Rectangle, string>> ButtonRects(FileEntry fe, Rectangle card)
        {
            var list = new List<KeyValuePair<Rectangle, string>>();
            int pad = Theme.S(14);
            int x = card.X + pad + Theme.S(3);
            int y = card.Bottom - pad - Theme.S(28) + Theme.S(2);
            foreach (var b in fe.Buttons)
            {
                int w = TextRenderer.MeasureText(b.Label, Theme.SmallBold).Width + Theme.S(26);
                list.Add(new KeyValuePair<Rectangle, string>(new Rectangle(x, y, w, Theme.S(28)), b.Action));
                x += w + Theme.S(8);
            }
            return list;
        }

        void PaintCard(Graphics g, FileEntry fe, int y)
        {
            var P = Theme.P;
            var r = CardRect(fe, y);
            Theme.Smooth(g);
            int rad = Theme.S(7);
            using (var path = Theme.Round(r, rad))
            {
                using (var b = new SolidBrush(P.Other)) g.FillPath(b, path);
                using (var pen = new Pen(P.Line)) g.DrawPath(pen, path);
            }
            using (var b = new SolidBrush(fe.Failed ? P.Danger : fe.Mine ? P.Accent : P.Muted))
                g.FillRectangle(b, r.X, r.Y + Theme.S(10), Theme.S(3), r.Height - Theme.S(20));

            int pad = Theme.S(14);
            var icon = new Rectangle(r.X + pad + Theme.S(3), r.Y + pad, Theme.S(40), Theme.S(50));
            PaintFileIcon(g, icon, fe.FileName);

            int tx = icon.Right + Theme.S(12), tw = r.Right - tx - pad;
            Theme.Text(g, fe.FileName, Theme.BodyBold, new Rectangle(tx, r.Y + pad, tw, Theme.S(20)), P.OnOther);
            string dir = fe.Mine ? "gửi " + Theme.Pretty(fe.Peer) : "từ " + Theme.Pretty(fe.Peer);
            Color sc = fe.Failed ? P.Danger : fe.Finished ? P.Ok : P.Muted;
            int lh = Theme.MonoSmall.Height + Theme.S(2);
            Theme.Text(g, Theme.FormatBytes(fe.Size) + "  ·  " + dir, Theme.MonoSmall, new Rectangle(tx, r.Y + pad + Theme.S(22), tw, lh), P.Muted);
            Theme.Text(g, fe.Status, Theme.MonoSmall, new Rectangle(tx, r.Y + pad + Theme.S(22) + lh + Theme.S(2), tw, lh), sc);

            int by = r.Y + pad + Theme.S(50) + Theme.S(8);
            if (fe.Progress >= 0)
            {
                var track = new Rectangle(r.X + pad + Theme.S(3), by, r.Width - pad * 2 - Theme.S(3), Theme.S(4));
                using (var path = Theme.Round(track, Theme.S(2))) using (var b = new SolidBrush(P.Line)) g.FillPath(b, path);
                int fw = (int)(track.Width * Math.Max(0, Math.Min(1, fe.Progress)));
                if (fw > 1)
                {
                    var fill = new Rectangle(track.X, track.Y, fw, track.Height);
                    using (var path = Theme.Round(fill, Theme.S(2))) using (var b = new SolidBrush(P.Accent)) g.FillPath(b, path);
                }
            }

            foreach (var kv in ButtonRects(fe, r))
            {
                CardButton? cb = null;
                foreach (var b in fe.Buttons) if (b.Action == kv.Value) cb = b;
                if (cb == null) continue;
                using (var path = Theme.Round(kv.Key, Theme.S(5)))
                {
                    if (cb.Primary) using (var b = new SolidBrush(P.Accent)) g.FillPath(b, path);
                    else using (var pen = new Pen(P.Line)) g.DrawPath(pen, path);
                }
                Theme.Text(g, cb.Label, Theme.SmallBold, kv.Key, cb.Primary ? P.OnAccent : P.OnOther, center: true);
            }
        }

        static void PaintFileIcon(Graphics g, Rectangle r, string fileName)
        {
            var P = Theme.P;
            int fold = r.Width / 3;
            var pts = new[] { new Point(r.X, r.Y), new Point(r.Right - fold, r.Y), new Point(r.Right, r.Y + fold), new Point(r.Right, r.Bottom), new Point(r.X, r.Bottom) };
            using (var b = new SolidBrush(P.Hover)) g.FillPolygon(b, pts);
            using (var pen = new Pen(P.Line)) { g.DrawPolygon(pen, pts); g.DrawLine(pen, r.Right - fold, r.Y, r.Right - fold, r.Y + fold); g.DrawLine(pen, r.Right - fold, r.Y + fold, r.Right, r.Y + fold); }
            string ext = System.IO.Path.GetExtension(fileName);
            ext = ext.Length > 1 ? ext.Substring(1).ToUpperInvariant() : "FILE";
            if (ext.Length > 4) ext = ext.Substring(0, 4);
            Theme.Text(g, ext, Theme.MonoSmall, new Rectangle(r.X, r.Y + r.Height / 2, r.Width, r.Height / 2 - Theme.S(2)), P.Accent, center: true);
        }

        // ---------------------------------------------------------------- chuột

        bool HitButton(Point p, out FileEntry? entry, out string action)
        {
            entry = null; action = "";
            int y = p.Y + ScrollY;
            foreach (var e in _entries)
            {
                var fe = e as FileEntry;
                if (fe == null || y < fe.Top || y > fe.Top + fe.Height) continue;
                var card = CardRect(fe, fe.ContentY);
                foreach (var kv in ButtonRects(fe, card))
                {
                    var rr = kv.Key;
                    if (rr.Contains(new Point(p.X, y))) { entry = fe; action = kv.Value; return true; }
                }
            }
            return false;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            FileEntry? fe; string a;
            Cursor = HitButton(e.Location, out fe, out a) ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            FileEntry? fe; string a;
            if (e.Button == MouseButtons.Left && HitButton(e.Location, out fe, out a) && fe != null && CardAction != null)
                CardAction(fe, a);
            else if (e.Button == MouseButtons.Right)
            {
                int y = e.Y + ScrollY;
                foreach (var en in _entries)
                {
                    var te = en as TextEntry;
                    if (te == null || y < te.ContentY || y > te.ContentY + te.ContentH) continue;
                    if (BubbleRect(te, te.ContentY).Contains(new Point(e.X, y))) { _menuTarget = te; _menu.Show(this, e.Location); }
                }
            }
            base.OnMouseClick(e);
        }
    }
}
