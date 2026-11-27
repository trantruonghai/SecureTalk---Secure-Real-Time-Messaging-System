using System;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;
using SecureChat.Client.Gui.Ui;
using SecureChat.Client.Models;
using SecureChat.Client.Network;
using SecureChat.Client.Services;

namespace SecureChat.Client.Gui
{
    /// <summary>Màn hình đăng nhập / đăng ký.</summary>
    public sealed class LoginForm : Form
    {
        public ClientNetworkHandler Net { get; } = new ClientNetworkHandler();
        public ClientState State { get; } = new ClientState();
        public AuthService Auth { get; }
        public ChatService Chat { get; }
        public FileTransferService Files { get; }

        public string Host { get { return _host.Text.Trim(); } }
        public int PortNumber { get { int p; return int.TryParse(_port.Text, out p) ? p : 8888; } }

        readonly InputBox _host = new InputBox(), _port = new InputBox(), _user = new InputBox(), _pass = new InputBox();
        readonly FlatButton _login = new FlatButton(), _register = new FlatButton(), _theme = new FlatButton();
        readonly Panel _left = new Panel(), _right = new Panel();
        readonly Label[] _labels = new Label[4];
        readonly Label _status = new Label(), _conn = new Label(), _forgot = new Label();
        readonly SchemePicker _scheme = new SchemePicker();
        static readonly System.Text.RegularExpressions.Regex UserRx = new System.Text.RegularExpressions.Regex("^[A-Za-z0-9_]{3,20}$");
        bool _busy;

        public LoginForm(string host, int port)
        {
            Auth = new AuthService(Net, State);
            Chat = new ChatService(Net, State);
            Files = new FileTransferService(Net, State);

            Text = "SecureChat";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(860), Theme.S(580));
            Font = Theme.Body;

            _left.Dock = DockStyle.Left; _left.Width = Theme.S(360);
            _left.Paint += PaintLeft;
            _right.Dock = DockStyle.Fill;

            string[] names = { "MÁY CHỦ", "CỔNG", "TÊN ĐĂNG NHẬP", "MẬT KHẨU" };
            for (int i = 0; i < 4; i++)
            {
                _labels[i] = new Label { Text = names[i], Font = Theme.MonoSmall, AutoSize = true };
                _right.Controls.Add(_labels[i]);
            }

            _host.Text = host; _port.Text = port.ToString(); _port.MaxLength = 5;
            _user.Hint = "vd: hai_tran"; _user.MaxLength = 20;
            _pass.Password = true; _pass.Hint = "••••••••";
            foreach (var b in new[] { _host, _port, _user, _pass }) { b.SubmitOnEnter = true; b.EnterPressed += async delegate { await SubmitAsync(false); }; _right.Controls.Add(b); }

            _login.Text = "Đăng nhập"; _login.Kind = BtnKind.Primary;
            _register.Text = "Tạo tài khoản"; _register.Kind = BtnKind.Ghost;
            _login.Click += async delegate { await SubmitAsync(false); };
            _register.Click += async delegate { await SubmitAsync(true); };
            _theme.Kind = BtnKind.Icon; _theme.Click += delegate { ToggleTheme(); };
            _status.Font = Theme.Small; _status.AutoSize = false;
            _conn.Font = Theme.MonoSmall; _conn.AutoSize = false; _conn.TextAlign = ContentAlignment.MiddleLeft;
            _forgot.Text = "Quên mật khẩu?"; _forgot.AutoSize = true; _forgot.Cursor = Cursors.Hand;
            _forgot.Font = new Font(Theme.Small, FontStyle.Underline);
            _forgot.Click += async delegate { await OpenForgotAsync(); };
            _right.Controls.AddRange(new Control[] { _login, _register, _theme, _status, _conn, _forgot, _scheme });
            SetConn("Chưa kết nối", 0);

            Controls.Add(_right);
            Controls.Add(_left);
            _right.Resize += delegate { DoLayout(); };

            Theme.Changed += ApplyTheme;
            ApplyTheme();
            DoLayout();

            FormClosed += delegate
            {
                Theme.Changed -= ApplyTheme;
                if (DialogResult != DialogResult.OK) { Files.Dispose(); var _ = Net.DisposeAsync(); }
            };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(this, Theme.Dark); }

        void ToggleTheme() { Theme.Set(!Theme.Dark); Settings.SaveDark(Theme.Dark); Native.DarkTitleBar(this, Theme.Dark); }

        void ApplyTheme()
        {
            var P = Theme.P;
            BackColor = P.Panel; _right.BackColor = P.Panel; _left.BackColor = P.Mine;
            foreach (var l in _labels) { l.BackColor = P.Panel; l.ForeColor = P.Muted; }
            _status.BackColor = P.Panel; _conn.BackColor = P.Panel; _forgot.BackColor = P.Panel; _forgot.ForeColor = P.Accent; SetConn(_connText, _connState);
            _theme.Icon = Theme.Dark ? Glyph.Sun : Glyph.Moon;
            _left.Invalidate(); _right.Invalidate();
        }

        void DoLayout()
        {
            int w = _right.Width, m = Theme.S(48), fw = w - m * 2;
            int y = Theme.S(70);
            _theme.SetBounds(w - Theme.S(52), Theme.S(14), Theme.S(36), Theme.S(36));
            _conn.SetBounds(m, Theme.S(22), fw - Theme.S(110), Theme.S(22));
            _scheme.Location = new Point(w - Theme.S(52) - _scheme.Width - Theme.S(8), Theme.S(16));

            _labels[0].Location = new Point(m, y); _labels[1].Location = new Point(m + fw - Theme.S(110), y);
            y += Theme.S(20);
            _host.SetBounds(m, y, fw - Theme.S(122), _host.Height); _port.SetBounds(m + fw - Theme.S(110), y, Theme.S(110), _port.Height);
            y += _host.Height + Theme.S(22);
            _labels[2].Location = new Point(m, y); y += Theme.S(20);
            _user.SetBounds(m, y, fw, _user.Height); y += _user.Height + Theme.S(22);
            _labels[3].Location = new Point(m, y); y += Theme.S(20);
            _pass.SetBounds(m, y, fw, _pass.Height); y += _pass.Height + Theme.S(28);
            _login.SetBounds(m, y, Theme.S(150), Theme.S(42));
            _register.SetBounds(m + Theme.S(162), y, Theme.S(150), Theme.S(42));
            y += Theme.S(54);
            _forgot.Location = new Point(m, y);
            y += Theme.S(32);
            _status.SetBounds(m, y, fw, Theme.S(64));
        }

        void PaintLeft(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            Theme.Smooth(g);
            Color fg = P.OnMine;
            int m = Theme.S(44), W = _left.Width, H = _left.Height;

            // nền: vài vòng tròn mờ cho đỡ phẳng
            using (var b1 = new SolidBrush(Color.FromArgb(22, fg))) g.FillEllipse(b1, W - Theme.S(150), -Theme.S(110), Theme.S(300), Theme.S(300));
            using (var b2 = new SolidBrush(Color.FromArgb(16, fg))) g.FillEllipse(b2, -Theme.S(120), H - Theme.S(230), Theme.S(340), Theme.S(340));
            using (var b3 = new SolidBrush(Color.FromArgb(12, fg))) g.FillEllipse(b3, W - Theme.S(110), H - Theme.S(150), Theme.S(180), Theme.S(180));

            // huy hiệu: bong bóng chat có ổ khóa
            var badge = new Rectangle(m, Math.Max(Theme.S(60), (H - Theme.S(210)) / 2), Theme.S(72), Theme.S(72));
            Color badgeFill = Theme.Dark ? P.OnMine : P.Accent;
            Color glyph = Theme.Dark ? P.Accent : P.OnAccent;
            using (var path = Theme.Round(badge, Theme.S(22))) using (var b = new SolidBrush(badgeFill)) g.FillPath(b, path);
            float bw = badge.Width, bh = badge.Height;
            var bubble = new RectangleF(badge.X + bw * .2f, badge.Y + bh * .22f, bw * .6f, bh * .44f);
            using (var gb = new SolidBrush(glyph))
            {
                using (var path = Theme.Round(Rectangle.Round(bubble), (int)(bw * .12f))) g.FillPath(gb, path);
                g.FillPolygon(gb, new[] { new PointF(badge.X + bw * .32f, badge.Y + bh * .60f), new PointF(badge.X + bw * .30f, badge.Y + bh * .80f), new PointF(badge.X + bw * .52f, badge.Y + bh * .64f) });
            }
            float kx = bubble.X + bubble.Width / 2f, ky = bubble.Y + bubble.Height / 2f;
            using (var kb = new SolidBrush(badgeFill))
            {
                g.FillEllipse(kb, kx - bw * .06f, ky - bh * .11f, bw * .12f, bw * .12f);
                g.FillPolygon(kb, new[] { new PointF(kx - bw * .03f, ky), new PointF(kx + bw * .03f, ky), new PointF(kx + bw * .045f, ky + bh * .11f), new PointF(kx - bw * .045f, ky + bh * .11f) });
            }

            // tên ứng dụng: "Secure" đậm + "Chat" mảnh
            using (var fb = new Font(Theme.Display.FontFamily, 34f, FontStyle.Bold))
            using (var fr = new Font(Theme.Display.FontFamily, 34f, FontStyle.Regular))
            {
                int ty = badge.Bottom + Theme.S(22);
                var sz = TextRenderer.MeasureText("Secure", fb, new Size(1000, 200), TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "Secure", fb, new Point(m, ty), fg, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "Chat", fr, new Point(m + sz.Width - Theme.S(2), ty), Color.FromArgb(200, fg), TextFormatFlags.NoPadding);
            }
            TextRenderer.DrawText(g, "Trò chuyện riêng tư và an toàn", Theme.Body, new Point(m, badge.Bottom + Theme.S(84)),
                Color.FromArgb(215, fg), TextFormatFlags.NoPadding);
        }

        string _connText = "Chưa kết nối"; int _connState;   // 0 = chưa, 1 = đang kết nối, 2 = đã kết nối, 3 = lỗi

        void SetConn(string text, int state)
        {
            _connText = text; _connState = state;
            var P = Theme.P;
            _conn.Text = "●  " + text;
            _conn.ForeColor = state == 2 ? P.Ok : state == 3 ? P.Danger : state == 1 ? P.Accent : P.Muted;
        }

        /// <summary>Kiểm tra từng ô; ô sai được viền đỏ + đưa con trỏ vào, thông báo ghi rõ lỗi ngay dưới form.</summary>
        bool Validate(bool register, out int port)
        {
            port = 0;
            foreach (var b in new[] { _host, _port, _user, _pass }) b.HasError = false;
            string user = _user.Text.Trim(), pass = _pass.Text;
            var errors = new System.Collections.Generic.List<string>();
            InputBox? first = null;
            Action<InputBox, string> bad = (box, msg) => { box.HasError = true; errors.Add(msg); if (first == null) first = box; };

            if (_host.Text.Trim().Length == 0) bad(_host, "Chưa nhập địa chỉ máy chủ.");
            if (!int.TryParse(_port.Text.Trim(), out port) || port < 1 || port > 65535) bad(_port, "Cổng phải là số từ 1 đến 65535 (mặc định 8888).");
            if (user.Length == 0) bad(_user, "Chưa nhập tên đăng nhập.");
            else if (register && !UserRx.IsMatch(user)) bad(_user, "Tên đăng nhập 3-20 ký tự: chữ không dấu, số hoặc dấu gạch dưới.");
            if (pass.Length == 0) bad(_pass, "Chưa nhập mật khẩu.");
            else if (register && pass.Length < 6) bad(_pass, "Mật khẩu khi tạo tài khoản nên có ít nhất 6 ký tự.");

            if (errors.Count == 0) return true;
            SetStatus("✗ " + string.Join("\n✗ ", errors), true);
            if (first != null) first.Focus();
            return false;
        }

        async Task ConnectWithTimeoutAsync(string host, int port)
        {
            var connect = Net.ConnectAsync(host, port);
            var done = await Task.WhenAny(connect, Task.Delay(7000));
            if (done != connect) throw new TimeoutException("Quá 7 giây không có phản hồi từ " + host + ":" + port + " (kiểm tra IP, cổng và tường lửa).");
            await connect;
        }

        /// <summary>Kết nối tới máy chủ nếu chưa kết nối (dùng cho "Quên mật khẩu" khi chưa đăng nhập).</summary>
        async Task EnsureConnectedAsync()
        {
            if (Net.IsConnected) return;
            int port;
            int.TryParse(_port.Text.Trim(), out port);
            string host = _host.Text.Trim();
            SetConn("Đang kết nối " + host + ":" + port + "…", 1);
            try { await ConnectWithTimeoutAsync(host, port); }
            catch (Exception) { SetConn("Không kết nối được", 3); throw; }
            SetConn("Đã kết nối " + host + ":" + port, 2);
        }

        async Task OpenForgotAsync()
        {
            if (_busy) return;
            int port;
            _host.HasError = _port.HasError = false;
            if (_host.Text.Trim().Length == 0 || !int.TryParse(_port.Text.Trim(), out port) || port < 1 || port > 65535)
            {
                _host.HasError = _host.Text.Trim().Length == 0; _port.HasError = true;
                SetStatus("✗ Nhập đúng máy chủ và cổng trước khi đặt lại mật khẩu.", true);
                return;
            }
            using (var dlg = new ForgotPasswordDialog(Auth, _user.Text.Trim(), EnsureConnectedAsync))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    if (!string.IsNullOrEmpty(dlg.ResetUser)) _user.Text = dlg.ResetUser;
                    _pass.Text = ""; _pass.Focus();
                    SetStatus("✓ Đã đặt lại mật khẩu. Hãy đăng nhập bằng mật khẩu mới.", false);
                }
            }
            await Task.CompletedTask;
        }

        async Task SubmitAsync(bool register)
        {
            if (_busy) return;
            int port;
            if (!Validate(register, out port)) return;
            string user = _user.Text.Trim(), pass = _pass.Text;

            SetBusy(true);
            try
            {
                if (!Net.IsConnected)
                {
                    SetStatus("Đang kết nối tới máy chủ...", false);
                    SetConn("Đang kết nối " + _host.Text.Trim() + ":" + port + "…", 1);
                    await ConnectWithTimeoutAsync(_host.Text.Trim(), port);
                    SetConn("Đã kết nối " + _host.Text.Trim() + ":" + port, 2);
                }
                var res = register ? await Auth.RegisterAsync(user, pass) : await Auth.LoginAsync(user, pass);
                SetStatus((res.Ok ? "✓ " : "✗ ") + res.Message, !res.Ok);
                if (!res.Ok) (register ? _user : _pass).HasError = true;
                if (res.Ok && register)
                {
                    _pass.Focus();
                    if (Auth.LastRecoveryCode != null)
                        RecoveryCodeDialog.Show(this, Auth.LastRecoveryCode,
                            "Tài khoản đã được tạo. Nếu sau này quên mật khẩu, bạn cần mã này để đặt lại.");
                }
                if (res.Ok && !register) { DialogResult = DialogResult.OK; Close(); }
            }
            catch (SocketException ex) { SetConn("Không kết nối được", 3); _host.HasError = _port.HasError = true; SetStatus("✗ Không kết nối được tới " + _host.Text + ":" + port + " - " + ex.Message + "\nKiểm tra server đã chạy chưa, IP/cổng có đúng không.", true); }
            catch (Exception ex) when (ex is TimeoutException || ex is IOException || ex is InvalidOperationException)
            {
                if (!Net.IsConnected) { SetConn("Mất kết nối", 3); _host.HasError = _port.HasError = true; }
                SetStatus("✗ Lỗi: " + ex.Message, true);
            }
            finally { if (!IsDisposed) SetBusy(false); }
        }

        void SetBusy(bool busy)
        {
            _busy = busy;
            _login.Enabled = _register.Enabled = !busy;
            UseWaitCursor = busy;
        }

        void SetStatus(string text, bool error)
        {
            _status.Text = text;
            _status.ForeColor = error ? Theme.P.Danger : Theme.P.Ok;
        }
    }
}
