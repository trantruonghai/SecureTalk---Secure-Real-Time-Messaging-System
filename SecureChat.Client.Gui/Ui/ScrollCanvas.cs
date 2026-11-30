using System;
using System.Drawing;
using System.Windows.Forms;

namespace SecureChat.Client.Gui.Ui
{
    /// <summary>
    /// Nền cho các danh sách tự vẽ: cuộn bằng chuột/bánh xe, thanh cuộn mảnh vẽ tay (hợp cả giao diện tối).
    /// Lớp con chỉ cần cho biết ContentHeight và vẽ nội dung với toạ độ đã trừ scroll.
    /// </summary>
    public abstract class ScrollCanvas : Control
    {
        int _scroll;
        bool _dragThumb, _hoverBar;
        int _dragOffset;

        protected ScrollCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = false;
            Theme.Changed += OnTheme;
        }

        void OnTheme() { Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= OnTheme; base.Dispose(disposing); }

        protected abstract int ContentHeight { get; }
        protected abstract void PaintContent(Graphics g, int scroll);

        public int ScrollY { get { return _scroll; } }
        int Max { get { return Math.Max(0, ContentHeight - Height); } }

        public bool AtBottom { get { return _scroll >= Max - Theme.S(48); } }

        public void ScrollToBottom() { _scroll = Max; Invalidate(); }
        public void ScrollToTop() { _scroll = 0; Invalidate(); }

        protected void ClampScroll()
        {
            if (_scroll > Max) _scroll = Max;
            if (_scroll < 0) _scroll = 0;
        }

        protected override void OnResize(EventArgs e) { ClampScroll(); base.OnResize(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            ClampScroll();
            PaintContent(e.Graphics, _scroll);
            PaintBar(e.Graphics);
        }

        Rectangle Thumb()
        {
            int total = ContentHeight;
            if (total <= Height || Height <= 0) return Rectangle.Empty;
            int h = Math.Max(Theme.S(36), (int)((long)Height * Height / total));
            int y = (int)((long)(Height - h) * _scroll / Math.Max(1, Max));
            int w = _hoverBar || _dragThumb ? Theme.S(8) : Theme.S(5);
            return new Rectangle(Width - w - Theme.S(3), y, w, h);
        }

        void PaintBar(Graphics g)
        {
            var t = Thumb();
            if (t.IsEmpty) return;
            Theme.Smooth(g);
            using (var path = Theme.Round(t, t.Width / 2))
            using (var b = new SolidBrush(Color.FromArgb(_hoverBar || _dragThumb ? 190 : 120, Theme.P.Muted)))
                g.FillPath(b, path);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int step = Theme.S(64);
            _scroll -= Math.Sign(e.Delta) * step * Math.Max(1, Math.Abs(e.Delta) / 120);
            ClampScroll();
            Invalidate();
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var t = Thumb();
            if (e.Button == MouseButtons.Left && !t.IsEmpty && e.X >= Width - Theme.S(16))
            {
                if (t.Contains(new Point(t.X, e.Y))) { _dragThumb = true; _dragOffset = e.Y - t.Y; }
                else
                {   // bấm vào rãnh: nhảy tới vị trí đó
                    _scroll = (int)((long)Max * e.Y / Math.Max(1, Height));
                    ClampScroll(); Invalidate();
                }
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hover = !Thumb().IsEmpty && e.X >= Width - Theme.S(16);
            if (hover != _hoverBar) { _hoverBar = hover; Invalidate(); }
            if (_dragThumb)
            {
                var t = Thumb();
                int room = Math.Max(1, Height - t.Height);
                _scroll = (int)((long)Max * (e.Y - _dragOffset) / room);
                ClampScroll(); Invalidate();
                return;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { _dragThumb = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseLeave(EventArgs e) { if (_hoverBar) { _hoverBar = false; Invalidate(); } base.OnMouseLeave(e); }
    }
}
