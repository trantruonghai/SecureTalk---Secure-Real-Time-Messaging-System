using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SecureChat.Client.Gui.Ui
{
    public sealed class ContactRow
    {
        public string Key = "";          // "#all" hoặc username
        public string Name = "";
        public bool Online;
        public int Unread;
        public string Preview = "";
        public bool IsRoom;
        public string? Header;           // != null: dòng tiêu đề nhóm
    }

    /// <summary>Danh sách phòng chung + người dùng, nhóm Trực tuyến / Ngoại tuyến.</summary>
    public sealed class ContactList : ScrollCanvas
    {
        List<ContactRow> _rows = new List<ContactRow>();
        int _hover = -1;
        public string? SelectedKey { get; set; }
        public event Action<string>? Chosen;

        int RowH(ContactRow r) { return r.Header != null ? Theme.S(32) : Theme.S(58); }

        public void SetRows(List<ContactRow> rows) { _rows = rows; ClampScroll(); Invalidate(); }

        protected override int ContentHeight { get { int h = Theme.S(6); foreach (var r in _rows) h += RowH(r); return h + Theme.S(8); } }

        int RowAt(int y)
        {
            int top = Theme.S(6) - ScrollY;
            for (int i = 0; i < _rows.Count; i++)
            {
                int h = RowH(_rows[i]);
                if (y >= top && y < top + h) return i;
                top += h;
            }
            return -1;
        }

        protected override void PaintContent(Graphics g, int scroll)
        {
            var P = Theme.P;
            int y = Theme.S(6) - scroll;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i]; int h = RowH(r);
                if (y + h >= 0 && y <= Height)
                {
                    if (r.Header != null) PaintHeader(g, r, y, h);
                    else PaintContact(g, r, new Rectangle(0, y, Width, h), i == _hover);
                }
                y += h;
            }
        }

        void PaintHeader(Graphics g, ContactRow r, int y, int h)
        {
            Theme.Text(g, r.Header!.ToUpperInvariant(), Theme.MonoSmall, new Rectangle(Theme.S(18), y + Theme.S(8), Width - Theme.S(36), h - Theme.S(8)), Theme.P.Muted);
        }

        void PaintContact(Graphics g, ContactRow r, Rectangle rc, bool hover)
        {
            var P = Theme.P;
            bool sel = string.Equals(r.Key, SelectedKey, StringComparison.OrdinalIgnoreCase);
            Color bg = sel ? P.Selected : hover ? P.Hover : P.Sidebar;
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, rc);
            if (sel) using (var b = new SolidBrush(P.Accent)) g.FillRectangle(b, rc.X, rc.Y + Theme.S(8), Theme.S(3), rc.Height - Theme.S(16));

            int av = Theme.S(38);
            var avRect = new Rectangle(rc.X + Theme.S(16), rc.Y + (rc.Height - av) / 2, av, av);
            Theme.Avatar(g, avRect, r.Name, r.IsRoom);   // avatar dùng chữ cái đầu

            if (!r.IsRoom)
            {   // chấm trạng thái, viền cùng màu nền để "khoét" khỏi avatar
                int d = Theme.S(12);
                var dot = new Rectangle(avRect.Right - d + Theme.S(3), avRect.Bottom - d + Theme.S(3), d, d);
                Theme.Smooth(g);
                using (var b = new SolidBrush(bg)) g.FillEllipse(b, dot.X - 2, dot.Y - 2, d + 4, d + 4);
                using (var b = new SolidBrush(r.Online ? P.Online : P.Line)) g.FillEllipse(b, dot);
            }

            int tx = avRect.Right + Theme.S(12);
            int right = rc.Right - Theme.S(14);
            int badgeW = 0;
            if (r.Unread > 0)
            {
                string t = r.Unread > 99 ? "99+" : r.Unread.ToString();
                int w = Math.Max(Theme.S(20), TextRenderer.MeasureText(t, Theme.SmallBold).Width + Theme.S(10));
                var br = new Rectangle(right - w, rc.Y + (rc.Height - Theme.S(20)) / 2, w, Theme.S(20));
                Theme.Smooth(g);
                using (var path = Theme.Round(br, Theme.S(10))) using (var b = new SolidBrush(P.Accent)) g.FillPath(b, path);
                Theme.Text(g, t, Theme.SmallBold, br, P.OnAccent, center: true);
                badgeW = w + Theme.S(8);
            }
            int tw = right - tx - badgeW;
            Color nameCol = r.IsRoom || r.Online || r.Unread > 0 ? P.Text : P.Muted;
            Theme.Text(g, Theme.Pretty(r.Name), r.Unread > 0 ? Theme.BodyBold : Theme.Body, new Rectangle(tx, rc.Y + Theme.S(10), tw, Theme.S(20)), nameCol);
            string sub = r.Preview.Length > 0 ? r.Preview : (r.IsRoom ? "Mọi người đều thấy" : r.Online ? "đang online" : "ngoại tuyến · bấm để xem lại đoạn chat");
            Theme.Text(g, sub, Theme.Small, new Rectangle(tx, rc.Y + Theme.S(31), tw, Theme.S(18)), r.Unread > 0 ? P.Text : P.Muted);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = RowAt(e.Y);
            bool clickable = i >= 0 && _rows[i].Header == null;
            int nh = clickable ? i : -1;
            if (nh != _hover) { _hover = nh; Cursor = clickable ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.X < Width - Theme.S(16))
            {
                int i = RowAt(e.Y);
                if (i >= 0 && _rows[i].Header == null && Chosen != null) Chosen(_rows[i].Key);
            }
            base.OnMouseClick(e);
        }
    }
}
