using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SecureChat.Client.Gui.Ui
{
    public enum Glyph { None, Send, Attach, Moon, Sun, Logout, Folder, Close, Lock, Trash, Gear, Eye, EyeOff }
    public enum BtnKind { Primary, Ghost, Icon }

    /// <summary>Nút phẳng tự vẽ: chữ và/hoặc biểu tượng vẽ bằng nét (không dùng emoji, không phụ thuộc font).</summary>
    public sealed class FlatButton : Control
    {
        bool _hover, _down;
        public BtnKind Kind { get; set; }
        public Glyph Icon { get; set; }

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
            Cursor = Cursors.Hand;
            Font = Theme.BodyBold;
            Theme.Changed += OnTheme;
        }
        void OnTheme() { Invalidate(); }
        protected override void Dispose(bool d) { if (d) Theme.Changed -= OnTheme; base.Dispose(d); }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            g.Clear(Parent != null ? Parent.BackColor : P.Bg);
            Theme.Smooth(g);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill, fg, line = Color.Empty;
            if (Kind == BtnKind.Primary)
            {
                fill = _down ? Shade(P.Accent, -25) : _hover ? Shade(P.Accent, 15) : P.Accent;
                fg = P.OnAccent;
            }
            else
            {
                fill = _down ? P.Line : _hover ? P.Hover : Color.Transparent;
                fg = P.Text;
                if (Kind == BtnKind.Ghost) line = P.Line;
            }
            if (!Enabled) { fg = P.Muted; if (Kind == BtnKind.Primary) fill = P.Line; }

            using (var path = Theme.Round(r, Theme.S(5)))
            {
                if (fill != Color.Transparent) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (line != Color.Empty) using (var p = new Pen(line)) g.DrawPath(p, path);
            }

            int gl = Theme.S(16);
            bool hasText = !string.IsNullOrEmpty(Text);
            int textW = hasText ? TextRenderer.MeasureText(g, Text, Font, new Size(1000, 100), TextFormatFlags.NoPadding).Width : 0;
            int gap = (Icon != Glyph.None && hasText) ? Theme.S(8) : 0;
            int total = (Icon != Glyph.None ? gl : 0) + gap + textW;
            int x = (Width - total) / 2;
            if (Icon != Glyph.None)
            {
                Draw(g, Icon, new Rectangle(x, (Height - gl) / 2, gl, gl), fg);
                x += gl + gap;
            }
            if (hasText)
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, textW + 2, Height), fg,
                    TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }

        static Color Shade(Color c, int d)
        {
            Func<int, int> k = v => Math.Max(0, Math.Min(255, v + d));
            return Color.FromArgb(c.A, k(c.R), k(c.G), k(c.B));
        }

        public static void Draw(Graphics g, Glyph icon, Rectangle r, Color c)
        {
            Theme.Smooth(g);
            float w = Math.Max(1.5f, r.Width / 9f);
            using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var br = new SolidBrush(c))
            {
                float x = r.X, y = r.Y, s = r.Width;
                switch (icon)
                {
                    case Glyph.Send:   // máy bay giấy
                        g.FillPolygon(br, new[] { new PointF(x + 1, y + s * .5f), new PointF(x + s - 1, y + 1), new PointF(x + s * .62f, y + s - 1), new PointF(x + s * .46f, y + s * .6f) });
                        break;
                    case Glyph.Attach: // kẹp giấy: viên thuốc nghiêng
                        {
                            var st = g.Save();
                            g.TranslateTransform(x + s / 2, y + s / 2);
                            g.RotateTransform(-45);
                            var cap = new Rectangle((int)(-s * .22f), (int)(-s * .5f), (int)(s * .44f), (int)(s * 1.0f));
                            using (var path = Theme.Round(cap, cap.Width / 2)) g.DrawPath(pen, path);
                            g.DrawLine(pen, 0, -s * .22f, 0, s * .2f);
                            g.Restore(st);
                        }
                        break;
                    case Glyph.Moon:   // nửa mặt trăng
                        using (var path = new GraphicsPath())
                        {
                            path.AddArc(x + 1, y + 1, s - 2, s - 2, 90, 180);
                            path.AddArc(x + s * .3f, y + 1, s * .6f, s - 2, 270, -180);
                            g.FillPath(br, path);
                        }
                        break;
                    case Glyph.Sun:
                        g.FillEllipse(br, x + s * .3f, y + s * .3f, s * .4f, s * .4f);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            g.DrawLine(pen, x + s / 2 + (float)Math.Cos(a) * s * .36f, y + s / 2 + (float)Math.Sin(a) * s * .36f,
                                            x + s / 2 + (float)Math.Cos(a) * s * .5f, y + s / 2 + (float)Math.Sin(a) * s * .5f);
                        }
                        break;
                    case Glyph.Logout:
                        g.DrawLines(pen, new[] { new PointF(x + s * .45f, y + 1), new PointF(x + 1, y + 1), new PointF(x + 1, y + s - 1), new PointF(x + s * .45f, y + s - 1) });
                        g.DrawLine(pen, x + s * .35f, y + s / 2, x + s - 1, y + s / 2);
                        g.DrawLines(pen, new[] { new PointF(x + s * .68f, y + s * .28f), new PointF(x + s - 1, y + s / 2), new PointF(x + s * .68f, y + s * .72f) });
                        break;
                    case Glyph.Folder:
                        g.DrawLines(pen, new[] { new PointF(x + 1, y + s * .2f), new PointF(x + s * .4f, y + s * .2f), new PointF(x + s * .52f, y + s * .34f),
                            new PointF(x + s - 1, y + s * .34f), new PointF(x + s - 1, y + s * .85f), new PointF(x + 1, y + s * .85f), new PointF(x + 1, y + s * .2f) });
                        break;
                    case Glyph.Lock:   // ổ khóa
                        g.DrawArc(pen, x + s * .25f, y + 1, s * .5f, s * .6f, 180, 180);
                        g.DrawRectangle(pen, x + s * .12f, y + s * .45f, s * .76f, s * .5f);
                        g.FillEllipse(br, x + s * .44f, y + s * .62f, s * .12f, s * .12f);
                        break;
                    case Glyph.Trash:  // thùng rác
                        g.DrawLine(pen, x + 1, y + s * .2f, x + s - 1, y + s * .2f);
                        g.DrawLine(pen, x + s * .35f, y + s * .2f, x + s * .35f, y + 1);
                        g.DrawLine(pen, x + s * .35f, y + 1, x + s * .65f, y + 1);
                        g.DrawLine(pen, x + s * .65f, y + 1, x + s * .65f, y + s * .2f);
                        g.DrawLines(pen, new[] { new PointF(x + s * .18f, y + s * .2f), new PointF(x + s * .25f, y + s - 1), new PointF(x + s * .75f, y + s - 1), new PointF(x + s * .82f, y + s * .2f) });
                        break;
                    case Glyph.Eye:
                    case Glyph.EyeOff:   // con mắt (EyeOff có gạch chéo)
                    {
                        g.DrawArc(pen, x, y + s * .18f, s, s * .64f, 200, 140);
                        g.DrawArc(pen, x, y + s * .18f, s, s * .64f, 20, 140);
                        g.DrawEllipse(pen, x + s * .36f, y + s * .36f, s * .28f, s * .28f);
                        if (icon == Glyph.EyeOff) g.DrawLine(pen, x + s * .12f, y + s * .92f, x + s * .88f, y + s * .08f);
                        break;
                    }
                    case Glyph.Gear:   // bánh răng
                    {
                        float cx = x + s / 2f, cy = y + s / 2f;
                        g.DrawEllipse(pen, cx - s * .2f, cy - s * .2f, s * .4f, s * .4f);
                        for (int k = 0; k < 8; k++)
                        {
                            double an = k * Math.PI / 4;
                            g.DrawLine(pen, cx + (float)Math.Cos(an) * s * .32f, cy + (float)Math.Sin(an) * s * .32f,
                                            cx + (float)Math.Cos(an) * s * .48f, cy + (float)Math.Sin(an) * s * .48f);
                        }
                        break;
                    }
                    case Glyph.Close:
                        g.DrawLine(pen, x + 2, y + 2, x + s - 2, y + s - 2);
                        g.DrawLine(pen, x + s - 2, y + 2, x + 2, y + s - 2);
                        break;
                }
            }
        }
    }

    /// <summary>Ô nhập có viền tự vẽ (viền đổi sang màu nhấn khi focus). Một dòng hoặc nhiều dòng tự giãn.</summary>
    public sealed class InputBox : Control
    {
        readonly TextBox _tb = new TextBox();
        bool _focus, _error;
        int _maxLines = 1;
        /// <summary>true -> viền đỏ (dùng cho validation); tự tắt khi người dùng gõ lại.</summary>
        public bool HasError { get { return _error; } set { _error = value; Invalidate(); } }
        public event EventHandler? EnterPressed;
        public event EventHandler? DesiredHeightChanged;
        public event EventHandler? TextEdited;

        public InputBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
            _tb.BorderStyle = BorderStyle.None;
            _tb.Font = Theme.Body;
            _tb.GotFocus += delegate { _focus = true; Invalidate(); };
            _tb.LostFocus += delegate { _focus = false; Invalidate(); };
            _tb.TextChanged += delegate { if (_error) { _error = false; Invalidate(); } if (TextEdited != null) TextEdited(this, EventArgs.Empty); UpdateHeight(); };
            _tb.KeyDown += OnKeyDown;
            Controls.Add(_tb);
            Theme.Changed += ApplyTheme;
            ApplyTheme();
            Height = Theme.S(40);
        }

        void ApplyTheme()
        {
            _tb.BackColor = Theme.P.Input;
            _tb.ForeColor = Theme.P.Text;
            Invalidate();
        }
        protected override void Dispose(bool d) { if (d) Theme.Changed -= ApplyTheme; base.Dispose(d); }

        public override string Text { get { return _tb.Text; } set { _tb.Text = value; } }
        public bool Password { get { return _tb.UseSystemPasswordChar; } set { _tb.UseSystemPasswordChar = value; } }
        public int MaxLength { get { return _tb.MaxLength; } set { _tb.MaxLength = value; } }
        public bool SubmitOnEnter { get; set; }
        public int MaxLines { get { return _maxLines; } set { _maxLines = Math.Max(1, value); _tb.Multiline = _maxLines > 1; _tb.WordWrap = _maxLines > 1; LayoutInner(); } }
        public string Hint
        {
            get { return _hint; }
            set { _hint = value; SetPlaceholder(); }
        }
        string _hint = "";
        void SetPlaceholder()
        {
#if NET5_0_OR_GREATER
            _tb.PlaceholderText = _hint;
#endif
        }
        public new void Focus() { _tb.Focus(); }
        public void SelectAllText() { _tb.SelectAll(); }
        public void InsertText(string s) { _tb.SelectedText = s; }

        void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift && SubmitOnEnter)
            {
                e.SuppressKeyPress = true; e.Handled = true;
                if (EnterPressed != null) EnterPressed(this, EventArgs.Empty);
            }
            else if (e.Control && e.KeyCode == Keys.A) { _tb.SelectAll(); e.SuppressKeyPress = true; }
        }

        /// <summary>Chiều cao mong muốn theo số dòng hiện có (tối đa MaxLines).</summary>
        public int DesiredHeight
        {
            get
            {
                int pad = Theme.S(10);
                int lineH = TextRenderer.MeasureText("Ag", _tb.Font).Height;
                if (_maxLines <= 1) return lineH + pad * 2 + Theme.S(2);
                int w = Math.Max(20, Width - Theme.S(24));
                int h = TextRenderer.MeasureText(_tb.Text.Length == 0 ? "A" : _tb.Text + "A", _tb.Font, new Size(w, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
                h = Math.Min(h, lineH * _maxLines);
                return Math.Max(h, lineH) + pad * 2;
            }
        }

        void UpdateHeight()
        {
            int h = DesiredHeight;
            if (h != Height) { Height = h; if (DesiredHeightChanged != null) DesiredHeightChanged(this, EventArgs.Empty); }
            LayoutInner();
        }

        void LayoutInner()
        {
            int padX = Theme.S(12), padY = Theme.S(10);
            _tb.SetBounds(padX, padY, Math.Max(10, Width - padX * 2), Math.Max(10, Height - padY * 2));
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutInner(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            g.Clear(Parent != null ? Parent.BackColor : P.Bg);
            Theme.Smooth(g);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(r, Theme.S(6)))
            {
                using (var b = new SolidBrush(P.Input)) g.FillPath(b, path);
                using (var pen = new Pen(_error ? P.Danger : _focus ? P.Accent : P.Line, _focus || _error ? 1.5f : 1f)) g.DrawPath(pen, path);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e) { _tb.Focus(); base.OnMouseDown(e); }
    }

    /// <summary>Hàng chấm tròn chọn bộ màu giao diện (4 màu). Bấm để đổi ngay và lưu lại.</summary>
    public sealed class SchemePicker : Control
    {
        readonly ToolTip _tip = new ToolTip();
        int _dot = 16, _gap = 8, _hover = -1;

        public int Dot { get { return _dot; } set { _dot = value; _gap = Math.Max(6, value / 2); FitSize(); } }

        public SchemePicker()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
            FitSize();
            Theme.Changed += OnTheme;
        }

        void OnTheme() { Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) { Theme.Changed -= OnTheme; _tip.Dispose(); } base.Dispose(disposing); }

        void FitSize() { Size = new Size(4 * (_dot + 6) + 3 * _gap, _dot + 8); }

        Rectangle DotRect(int i) { return new Rectangle(i * (_dot + 6 + _gap) + 3, 4, _dot, _dot); }

        int HitTest(Point p)
        {
            for (int i = 0; i < 4; i++) { var r = DotRect(i); r.Inflate(4, 4); if (r.Contains(p)) return i; }
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g);
            for (int i = 0; i < 4; i++)
            {
                var r = DotRect(i);
                if (i == _hover && i != Theme.Scheme) r.Inflate(1, 1);
                using (var b = new SolidBrush(Theme.SchemeAccent(i))) g.FillEllipse(b, r);
                if (i == Theme.Scheme)
                {
                    var ring = DotRect(i); ring.Inflate(4, 4);
                    using (var pen = new Pen(Theme.P.Text, 1.8f)) g.DrawEllipse(pen, ring);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != _hover) { _hover = h; Invalidate(); if (h >= 0) _tip.SetToolTip(this, Theme.SchemeNames[h]); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h >= 0 && h != Theme.Scheme) { Theme.SetScheme(h); Settings.SaveScheme(h); }
            base.OnMouseClick(e);
        }
    }
}
