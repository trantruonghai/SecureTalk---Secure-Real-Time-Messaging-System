using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using SecureChat.Client.Services;

namespace SecureChat.Client.Gui.Ui
{
    /// <summary>Nền chung cho các hộp thoại nhỏ: theo bảng màu hiện tại, không viền hệ thống rườm rà.</summary>
    internal abstract class DialogBase : Form
    {
        protected DialogBase(string title, int w, int h)
        {
            Text = title;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(w), Theme.S(h));
            Theme.Changed += Recolor;
            FormClosed += delegate { Theme.Changed -= Recolor; };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(this, Theme.Dark); }

        void Recolor() { Native.DarkTitleBar(this, Theme.Dark); ApplyColors(); Invalidate(true); }
        protected virtual void ApplyColors() { BackColor = Theme.P.Panel; }

        protected Label Caption(string text, int x, int y)
        {
            var l = new Label { Text = text, Font = Theme.MonoSmall, AutoSize = true, Location = new Point(Theme.S(x), Theme.S(y)) };
            Controls.Add(l); _captions.Add(l); return l;
        }

        protected Label Para(string text, int x, int y, int w, int h, Font? font = null)
        {
            var l = new Label { Text = text, Font = font ?? Theme.Small, AutoSize = false, Bounds = new Rectangle(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h)) };
            Controls.Add(l); _paras.Add(l); return l;
        }

        readonly System.Collections.Generic.List<Label> _captions = new System.Collections.Generic.List<Label>();
        readonly System.Collections.Generic.List<Label> _paras = new System.Collections.Generic.List<Label>();

        protected void Colorize()
        {
            var P = Theme.P;
            BackColor = P.Panel;
            foreach (var l in _captions) { l.BackColor = P.Panel; l.ForeColor = P.Muted; }
            foreach (var l in _paras) { l.BackColor = P.Panel; if (l.Tag as string != "keep") l.ForeColor = P.Text; }
        }
    }

    /// <summary>Hiển thị mã khôi phục đúng một lần, kèm nút sao chép. Người dùng phải bấm "Đã lưu" mới đóng được.</summary>
    internal sealed class RecoveryCodeDialog : DialogBase
    {
        readonly string _code;
        readonly Label _codeLabel;
        readonly FlatButton _copy = new FlatButton(), _ok = new FlatButton();

        RecoveryCodeDialog(string code, string intro) : base("Mã khôi phục tài khoản", 480, 330)
        {
            _code = code;
            Para("Lưu mã này lại", 28, 22, 420, 30, Theme.Title);
            Para(intro, 28, 58, 424, 62);

            _codeLabel = new Label
            {
                Text = code, Font = new Font(Theme.Mono.FontFamily, 22f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(Theme.S(28), Theme.S(130), Theme.S(424), Theme.S(64))
            };
            Controls.Add(_codeLabel);
            Para("Mã chỉ hiện một lần. Server chỉ lưu bản băm nên không ai khôi phục lại giúp bạn được. Mỗi mã chỉ dùng được một lần, dùng xong sẽ có mã mới.", 28, 206, 424, 48);

            _copy.Text = "Sao chép"; _copy.Kind = BtnKind.Ghost; _copy.Bounds = new Rectangle(Theme.S(28), Theme.S(266), Theme.S(130), Theme.S(42));
            _copy.Click += delegate { try { Clipboard.SetText(_code); _copy.Text = "Đã chép ✓"; } catch (Exception) { _copy.Text = "Không chép được"; } };
            _ok.Text = "Tôi đã lưu mã"; _ok.Kind = BtnKind.Primary; _ok.Bounds = new Rectangle(Theme.S(170), Theme.S(266), Theme.S(282), Theme.S(42));
            _ok.Click += delegate { DialogResult = DialogResult.OK; };
            Controls.Add(_copy); Controls.Add(_ok);
            ControlBox = false;
            ApplyColors();
        }

        protected override void ApplyColors()
        {
            Colorize();
            _codeLabel.BackColor = Theme.P.Input; _codeLabel.ForeColor = Theme.P.Accent;
        }

        public static void Show(IWin32Window? owner, string code, string intro)
        {
            using (var d = new RecoveryCodeDialog(code, intro)) d.ShowDialog(owner);
        }
    }

    /// <summary>"Quên mật khẩu": nhập tên đăng nhập + mã khôi phục + mật khẩu mới.</summary>
    internal sealed class ForgotPasswordDialog : DialogBase
    {
        readonly AuthService _auth;
        readonly Func<Task> _ensureConnected;
        readonly InputBox _user = new InputBox(), _code = new InputBox(), _pw1 = new InputBox(), _pw2 = new InputBox();
        readonly FlatButton _go = new FlatButton(), _cancel = new FlatButton();
        readonly Label _status;
        bool _busy;

        public string? ResetUser { get; private set; }

        public ForgotPasswordDialog(AuthService auth, string username, Func<Task> ensureConnected) : base("Quên mật khẩu", 460, 560)
        {
            _auth = auth; _ensureConnected = ensureConnected;
            Para("Đặt lại mật khẩu", 32, 22, 400, 30, Theme.Title);
            Para("Nhập mã khôi phục bạn nhận được lúc đăng ký (dạng XXXXX-XXXXX).", 32, 56, 396, 36);

            int y = 104;
            Caption("TÊN ĐĂNG NHẬP", 32, y); _user.Hint = "vd: hai_tran"; _user.MaxLength = 20; _user.Text = username; Place(_user, 32, y + 20); y += 76;
            Caption("MÃ KHÔI PHỤC", 32, y); _code.Hint = "XXXXX-XXXXX"; _code.MaxLength = 12; Place(_code, 32, y + 20); y += 76;
            Caption("MẬT KHẨU MỚI", 32, y); _pw1.Password = true; _pw1.Hint = "ít nhất 6 ký tự"; Place(_pw1, 32, y + 20); y += 76;
            Caption("NHẬP LẠI MẬT KHẨU MỚI", 32, y); _pw2.Password = true; _pw2.Hint = "••••••••"; Place(_pw2, 32, y + 20);

            _status = Para("", 32, 424, 396, 44, Theme.Small);
            _status.Tag = "keep";

            _go.Text = "Đặt lại mật khẩu"; _go.Kind = BtnKind.Primary; _go.Bounds = new Rectangle(Theme.S(32), Theme.S(484), Theme.S(230), Theme.S(42));
            _cancel.Text = "Hủy"; _cancel.Kind = BtnKind.Ghost; _cancel.Bounds = new Rectangle(Theme.S(274), Theme.S(484), Theme.S(154), Theme.S(42));
            _go.Click += async delegate { await SubmitAsync(); };
            _cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            foreach (var b in new[] { _user, _code, _pw1, _pw2 }) { b.SubmitOnEnter = true; b.EnterPressed += async delegate { await SubmitAsync(); }; }
            Controls.Add(_go); Controls.Add(_cancel);
            AcceptButton = null;
            ApplyColors();
        }

        void Place(InputBox b, int x, int y)
        {
            b.SetBounds(Theme.S(x), Theme.S(y), Theme.S(396), b.Height);
            Controls.Add(b);
        }

        protected override void ApplyColors() { Colorize(); }

        void Say(string text, bool bad)
        {
            _status.Text = text; _status.ForeColor = bad ? Theme.P.Danger : Theme.P.Ok;
        }

        async Task SubmitAsync()
        {
            if (_busy) return;
            foreach (var b in new[] { _user, _code, _pw1, _pw2 }) b.HasError = false;
            string user = _user.Text.Trim();
            if (user.Length == 0) { _user.HasError = true; _user.Focus(); Say("✗ Chưa nhập tên đăng nhập.", true); return; }
            if (_code.Text.Trim().Length == 0) { _code.HasError = true; _code.Focus(); Say("✗ Chưa nhập mã khôi phục.", true); return; }
            if (_pw1.Text.Length < 6) { _pw1.HasError = true; _pw1.Focus(); Say("✗ Mật khẩu mới phải có ít nhất 6 ký tự.", true); return; }
            if (_pw1.Text != _pw2.Text) { _pw2.HasError = true; _pw2.Focus(); Say("✗ Hai mật khẩu mới không giống nhau.", true); return; }

            _busy = true; _go.Enabled = false; Say("Đang xử lý…", false);
            try
            {
                await _ensureConnected();
                var res = await _auth.ResetPasswordAsync(user, _code.Text.Trim(), _pw1.Text);
                if (!res.Ok) { _code.HasError = true; Say("✗ " + res.Message, true); return; }
                ResetUser = user;
                if (_auth.LastRecoveryCode != null)
                    RecoveryCodeDialog.Show(this, _auth.LastRecoveryCode,
                        "Mật khẩu đã được đặt lại. Mã cũ đã dùng xong, đây là mã khôi phục MỚI của bạn.");
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { Say("✗ " + ex.Message, true); }
            finally { _busy = false; _go.Enabled = true; }
        }
    }

    /// <summary>Cài đặt tài khoản: avatar, màu giao diện, đổi mật khẩu, mã khôi phục.</summary>
    internal sealed class SettingsDialog : DialogBase
    {
        readonly AuthService _auth;
        readonly string _me;
        readonly Action<int> _avatarChosen;
        readonly Panel _avatars = new Panel();
        readonly SchemePicker _scheme = new SchemePicker { Dot = 22 };
        readonly FlatButton _dark = new FlatButton(), _change = new FlatButton(), _recovery = new FlatButton(), _close = new FlatButton(), _pinSet = new FlatButton(), _pinDel = new FlatButton();
        readonly InputBox _old = new InputBox(), _new1 = new InputBox(), _new2 = new InputBox();
        readonly Label _status;
        int _hover = -1;
        bool _busy;

        public SettingsDialog(AuthService auth, string me, Action<int> avatarChosen) : base("Cài đặt", 500, 800)
        {
            _auth = auth; _me = me; _avatarChosen = avatarChosen;
            Para("Cài đặt", 28, 18, 300, 30, Theme.Title);

            Caption("ẢNH ĐẠI DIỆN", 28, 62);
            _avatars.Bounds = new Rectangle(Theme.S(28), Theme.S(84), Theme.S(444), Theme.S(70));
            _avatars.Paint += PaintAvatars; _avatars.MouseMove += AvatarMove; _avatars.MouseLeave += delegate { _hover = -1; _avatars.Invalidate(); };
            _avatars.MouseClick += AvatarClick; _avatars.Cursor = Cursors.Hand;
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(_avatars, true);
            Controls.Add(_avatars);

            Caption("MÀU GIAO DIỆN", 28, 176);
            _scheme.Location = new Point(Theme.S(28), Theme.S(198));
            Controls.Add(_scheme);
            _dark.Kind = BtnKind.Ghost; _dark.Bounds = new Rectangle(Theme.S(300), Theme.S(194), Theme.S(172), Theme.S(36));
            _dark.Click += delegate { Theme.Set(!Theme.Dark); Settings.SaveDark(Theme.Dark); };
            Controls.Add(_dark);

            Caption("ĐỔI MẬT KHẨU", 28, 254);
            _old.Password = true; _old.Hint = "mật khẩu hiện tại"; _new1.Password = true; _new1.Hint = "mật khẩu mới (≥ 6 ký tự)"; _new2.Password = true; _new2.Hint = "nhập lại mật khẩu mới";
            int y = 276;
            foreach (var b in new[] { _old, _new1, _new2 }) { b.SetBounds(Theme.S(28), Theme.S(y), Theme.S(444), b.Height); Controls.Add(b); y += 50; }
            _change.Text = "Đổi mật khẩu"; _change.Kind = BtnKind.Primary; _change.Bounds = new Rectangle(Theme.S(28), Theme.S(y + 4), Theme.S(200), Theme.S(40));
            _change.Click += async delegate { await ChangeAsync(); };
            Controls.Add(_change);

            Caption("MÃ KHÔI PHỤC (DÙNG KHI QUÊN MẬT KHẨU)", 28, y + 66);
            Para("Tạo mã mới nếu bạn chưa có mã (tài khoản tạo từ bản cũ) hoặc lỡ làm mất. Cần nhập mật khẩu hiện tại ở ô đầu tiên phía trên.", 28, y + 88, 444, 46);
            _recovery.Text = "Tạo mã khôi phục mới"; _recovery.Kind = BtnKind.Ghost; _recovery.Bounds = new Rectangle(Theme.S(28), Theme.S(y + 138), Theme.S(230), Theme.S(40));
            _recovery.Click += async delegate { await RecoveryAsync(); };
            Controls.Add(_recovery);

            Caption("MÃ PIN ẨN TIN NHẮN (4 SỐ)", 28, y + 196);
            _pinSet.Kind = BtnKind.Ghost; _pinSet.Bounds = new Rectangle(Theme.S(28), Theme.S(y + 218), Theme.S(230), Theme.S(40));
            _pinDel.Text = "Xóa mã PIN"; _pinDel.Kind = BtnKind.Ghost; _pinDel.Bounds = new Rectangle(Theme.S(270), Theme.S(y + 218), Theme.S(150), Theme.S(40));
            _pinSet.Click += delegate { SetPin(); };
            _pinDel.Click += delegate { RemovePin(); };
            Controls.Add(_pinSet); Controls.Add(_pinDel);

            _status = Para("", 28, y + 272, 444, 44, Theme.Small); _status.Tag = "keep";
            _close.Text = "Đóng"; _close.Kind = BtnKind.Ghost; _close.Bounds = new Rectangle(Theme.S(372), Theme.S(y + 320), Theme.S(100), Theme.S(40));
            _close.Click += delegate { Close(); };
            Controls.Add(_close);

            ClientSize = new Size(Theme.S(500), Theme.S(y + 378));
            ApplyColors();
        }

        protected override void ApplyColors()
        {
            Colorize();
            _dark.Text = Theme.Dark ? "☀  Chế độ sáng" : "☾  Chế độ tối";
            _pinSet.Text = PinStore.Has(_me) ? "Đổi mã PIN" : "Đặt mã PIN";
            _pinDel.Visible = PinStore.Has(_me);
            _avatars.BackColor = Theme.P.Panel; _avatars.Invalidate();
        }

        void Say(string text, bool bad) { _status.Text = text; _status.ForeColor = bad ? Theme.P.Danger : Theme.P.Ok; }

        // ---- avatar ----
        Rectangle Tile(int i) { int s = Theme.S(58), gap = Theme.S(14); return new Rectangle(i * (s + gap) + Theme.S(4), Theme.S(6), s, s); }

        void PaintAvatars(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P; Theme.Smooth(g);
            int current = Theme.AvatarOf(_me);
            for (int i = 0; i <= 5; i++)
            {
                var r = Tile(i);
                if (i == 0)
                {
                    using (var path = Theme.Round(r, Math.Max(3, r.Width / 6))) using (var b = new SolidBrush(Theme.AvatarColor(_me))) g.FillPath(b, path);
                    TextRenderer.DrawText(g, Theme.Initials(_me), Theme.Title, r, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                else AvatarArt.Draw(g, r, i);
                if (i == current)
                {
                    var ring = r; ring.Inflate(Theme.S(4), Theme.S(4));
                    using (var path = Theme.Round(ring, Math.Max(3, ring.Width / 6))) using (var pen = new Pen(P.Accent, 2.5f)) g.DrawPath(pen, path);
                }
                else if (i == _hover)
                {
                    var ring = r; ring.Inflate(Theme.S(3), Theme.S(3));
                    using (var path = Theme.Round(ring, Math.Max(3, ring.Width / 6))) using (var pen = new Pen(P.Line, 2f)) g.DrawPath(pen, path);
                }
            }
            Theme.Text(g, AvatarArt.Names[_hover >= 0 ? _hover : current], Theme.MonoSmall, new Rectangle(0, Theme.S(68) - Theme.S(6), _avatars.Width, Theme.S(16)), P.Muted);
        }

        int HitAvatar(Point p) { for (int i = 0; i <= 5; i++) if (Tile(i).Contains(p)) return i; return -1; }

        void AvatarMove(object? s, MouseEventArgs e) { int h = HitAvatar(e.Location); if (h != _hover) { _hover = h; _avatars.Invalidate(); } }

        async void AvatarClick(object? s, MouseEventArgs e)
        {
            int i = HitAvatar(e.Location);
            if (i < 0 || i == Theme.AvatarOf(_me) || _busy) return;
            _busy = true;
            try
            {
                var res = await _auth.SetAvatarAsync(i);
                if (res.Ok) { Theme.SetAvatar(_me, i); _avatarChosen(i); _avatars.Invalidate(); Say("✓ Đã đổi avatar.", false); }
                else Say("✗ " + res.Message, true);
            }
            catch (Exception ex) { Say("✗ " + ex.Message, true); }
            finally { _busy = false; }
        }

        // ---- mã PIN ẩn tin nhắn ----
        void SetPin()
        {
            using (var dlg = new PinDialog(PinStore.Has(_me) ? PinMode.Change : PinMode.Set, _me))
                if (dlg.ShowDialog(this) == DialogResult.OK) Say("✓ Đã lưu mã PIN. Bấm biểu tượng con mắt trong khung chat để ẩn tin nhắn.", false);
            ApplyColors();
        }

        void RemovePin()
        {
            using (var dlg = new PinDialog(PinMode.Verify, _me, "Nhập PIN để xóa mã PIN"))
                if (dlg.ShowDialog(this) == DialogResult.OK) { PinStore.Clear(_me); Say("✓ Đã xóa mã PIN.", false); }
            ApplyColors();
        }

        // ---- mật khẩu / mã khôi phục ----
        async Task ChangeAsync()
        {
            if (_busy) return;
            foreach (var b in new[] { _old, _new1, _new2 }) b.HasError = false;
            if (_old.Text.Length == 0) { _old.HasError = true; _old.Focus(); Say("✗ Nhập mật khẩu hiện tại.", true); return; }
            if (_new1.Text.Length < 6) { _new1.HasError = true; _new1.Focus(); Say("✗ Mật khẩu mới phải có ít nhất 6 ký tự.", true); return; }
            if (_new1.Text != _new2.Text) { _new2.HasError = true; _new2.Focus(); Say("✗ Hai mật khẩu mới không giống nhau.", true); return; }
            _busy = true; _change.Enabled = false;
            try
            {
                var res = await _auth.ChangePasswordAsync(_old.Text, _new1.Text);
                if (res.Ok) { Say("✓ Đã đổi mật khẩu. Lần đăng nhập sau dùng mật khẩu mới.", false); _old.Text = _new1.Text = _new2.Text = ""; }
                else { _old.HasError = true; Say("✗ " + res.Message, true); }
            }
            catch (Exception ex) { Say("✗ " + ex.Message, true); }
            finally { _busy = false; _change.Enabled = true; }
        }

        async Task RecoveryAsync()
        {
            if (_busy) return;
            _old.HasError = false;
            if (_old.Text.Length == 0) { _old.HasError = true; _old.Focus(); Say("✗ Nhập mật khẩu hiện tại ở ô đầu tiên của mục Đổi mật khẩu.", true); return; }
            _busy = true; _recovery.Enabled = false;
            try
            {
                var res = await _auth.CreateRecoveryCodeAsync(_old.Text);
                if (!res.Ok) { _old.HasError = true; Say("✗ " + res.Message, true); return; }
                Say("✓ Đã tạo mã khôi phục mới (mã cũ hết hiệu lực).", false);
                RecoveryCodeDialog.Show(this, _auth.LastRecoveryCode!, "Đây là mã khôi phục mới của bạn. Mã cũ (nếu có) không còn dùng được.");
            }
            catch (Exception ex) { Say("✗ " + ex.Message, true); }
            finally { _busy = false; _recovery.Enabled = true; }
        }
    }

    /// <summary>
    /// Mã PIN 4 số để ẩn/mở tin nhắn. Chỉ lưu trên máy này dưới dạng băm PBKDF2 + salt (không lưu PIN thô).
    /// Đây là khóa riêng tư màn hình, không phải mã hóa dữ liệu. Sai 5 lần thì khóa 30 giây.
    /// </summary>
    internal static class PinStore
    {
        const int MaxFails = 5;
        static readonly Dictionary<string, (int Fails, DateTime Until)> Attempts = new Dictionary<string, (int, DateTime)>();

        static string PathFor(string user)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SecureChat");
            Directory.CreateDirectory(dir);
            string safe = new string(user.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
            return Path.Combine(dir, "pin_" + safe.ToLowerInvariant() + ".dat");
        }

        static byte[] Derive(string pin, byte[] salt)
        {
            return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, 100000, HashAlgorithmName.SHA256, 32);
        }

        public static bool Has(string user) { return File.Exists(PathFor(user)); }

        public static void Set(string user, string pin)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            File.WriteAllText(PathFor(user), Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(Derive(pin, salt)));
            lock (Attempts) Attempts.Remove(user.ToLowerInvariant());
        }

        public static void Clear(string user)
        {
            try { File.Delete(PathFor(user)); } catch (Exception) { }
        }

        /// <summary>Số giây còn bị khóa do nhập sai nhiều lần (0 = được nhập).</summary>
        public static int LockedSeconds(string user)
        {
            lock (Attempts)
            {
                (int Fails, DateTime Until) a;
                if (Attempts.TryGetValue(user.ToLowerInvariant(), out a) && a.Until > DateTime.UtcNow)
                    return (int)Math.Ceiling((a.Until - DateTime.UtcNow).TotalSeconds);
                return 0;
            }
        }

        public static int FailsLeft(string user)
        {
            lock (Attempts)
            {
                (int Fails, DateTime Until) a;
                return Attempts.TryGetValue(user.ToLowerInvariant(), out a) ? Math.Max(0, MaxFails - a.Fails) : MaxFails;
            }
        }

        public static bool Verify(string user, string pin)
        {
            string key = user.ToLowerInvariant();
            if (LockedSeconds(user) > 0) return false;
            bool ok = false;
            try
            {
                var parts = File.ReadAllText(PathFor(user)).Trim().Split(':');
                ok = parts.Length == 2 && CryptographicOperations.FixedTimeEquals(
                    Derive(pin, Convert.FromBase64String(parts[0])), Convert.FromBase64String(parts[1]));
            }
            catch (Exception) { ok = false; }

            lock (Attempts)
            {
                if (ok) { Attempts.Remove(key); return true; }
                (int Fails, DateTime Until) a;
                Attempts.TryGetValue(key, out a);
                int fails = a.Fails + 1;
                Attempts[key] = fails >= MaxFails ? (0, DateTime.UtcNow.AddSeconds(30)) : (fails, DateTime.MinValue);
                return false;
            }
        }
    }

    internal enum PinMode { Set, Verify, Change }

    /// <summary>Hộp nhập PIN 4 số: đặt PIN mới, nhập PIN để mở khóa, hoặc đổi PIN.</summary>
    internal sealed class PinDialog : DialogBase
    {
        readonly string _user;
        readonly PinMode _mode;
        readonly InputBox[] _boxes;
        readonly Label _status;
        readonly FlatButton _ok = new FlatButton(), _cancel = new FlatButton();

        static int FieldCount(PinMode m) { return m == PinMode.Verify ? 1 : m == PinMode.Set ? 2 : 3; }
        static string TitleOf(PinMode m) { return m == PinMode.Verify ? "Mở khóa tin nhắn" : m == PinMode.Set ? "Đặt mã PIN" : "Đổi mã PIN"; }

        public PinDialog(PinMode mode, string user, string? heading = null) : base(TitleOf(mode), 400, 236 + 72 * FieldCount(mode))
        {
            _user = user; _mode = mode;
            Para(heading ?? (mode == PinMode.Verify ? "Nhập mã PIN để mở khóa" : mode == PinMode.Set ? "Đặt mã PIN 4 số" : "Đổi mã PIN"), 30, 22, 340, 30, Theme.Title);
            Para(mode == PinMode.Verify ? "Tin nhắn đang được ẩn. Nhập đúng 4 chữ số để xem lại."
               : mode == PinMode.Set ? "PIN dùng để mở lại tin nhắn đã ẩn. Chỉ lưu trên máy này, hãy nhớ kỹ."
               : "Nhập PIN hiện tại, sau đó chọn PIN mới.", 30, 56, 340, 40);

            string[] caps = mode == PinMode.Verify ? new[] { "MÃ PIN" }
                          : mode == PinMode.Set ? new[] { "PIN MỚI (4 SỐ)", "NHẬP LẠI PIN" }
                          : new[] { "PIN HIỆN TẠI", "PIN MỚI (4 SỐ)", "NHẬP LẠI PIN MỚI" };
            _boxes = new InputBox[caps.Length];
            int y = 104;
            for (int i = 0; i < caps.Length; i++)
            {
                Caption(caps[i], 30, y);
                var b = new InputBox { Password = true, MaxLength = 4, Hint = "••••", SubmitOnEnter = true };
                b.SetBounds(Theme.S(30), Theme.S(y + 20), Theme.S(340), b.Height);
                var self = b;
                b.TextEdited += delegate
                {
                    string t = new string(self.Text.Where(char.IsDigit).ToArray());
                    if (t != self.Text) self.Text = t;
                    if (_mode == PinMode.Verify && t.Length == 4) Submit();
                };
                b.EnterPressed += delegate { Submit(); };
                Controls.Add(b); _boxes[i] = b; y += 72;
            }
            _status = Para("", 30, y, 340, 40, Theme.Small); _status.Tag = "keep";

            _ok.Text = mode == PinMode.Verify ? "Mở khóa" : "Lưu PIN"; _ok.Kind = BtnKind.Primary;
            _ok.Bounds = new Rectangle(Theme.S(30), Theme.S(y + 50), Theme.S(180), Theme.S(42));
            _cancel.Text = "Hủy"; _cancel.Kind = BtnKind.Ghost;
            _cancel.Bounds = new Rectangle(Theme.S(222), Theme.S(y + 50), Theme.S(148), Theme.S(42));
            _ok.Click += delegate { Submit(); };
            _cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            Controls.Add(_ok); Controls.Add(_cancel);
            ClientSize = new Size(Theme.S(400), Theme.S(y + 112));
            Shown += delegate { _boxes[0].Focus(); };
            ApplyColors();
        }

        protected override void ApplyColors() { Colorize(); }

        void Say(string text, bool bad) { _status.Text = text; _status.ForeColor = bad ? Theme.P.Danger : Theme.P.Ok; }

        bool CheckOld(InputBox box)
        {
            int wait = PinStore.LockedSeconds(_user);
            if (wait > 0) { box.HasError = true; Say("✗ Nhập sai nhiều lần. Thử lại sau " + wait + " giây.", true); return false; }
            if (box.Text.Length != 4) { box.HasError = true; box.Focus(); Say("✗ PIN gồm đúng 4 chữ số.", true); return false; }
            if (PinStore.Verify(_user, box.Text)) return true;
            box.HasError = true; box.Text = ""; box.Focus();
            int wait2 = PinStore.LockedSeconds(_user);
            Say(wait2 > 0 ? "✗ Sai PIN 5 lần. Khóa " + wait2 + " giây." : "✗ Sai PIN. Còn " + PinStore.FailsLeft(_user) + " lần thử.", true);
            return false;
        }

        void Submit()
        {
            foreach (var b in _boxes) b.HasError = false;
            if (_mode == PinMode.Verify)
            {
                if (_boxes[0].Text.Length != 4) return;     // chờ gõ đủ 4 số
                if (CheckOld(_boxes[0])) DialogResult = DialogResult.OK;
                return;
            }
            int n = _boxes.Length - 2;   // vị trí ô "PIN mới"
            if (_mode == PinMode.Change && !CheckOld(_boxes[0])) return;
            if (_boxes[n].Text.Length != 4) { _boxes[n].HasError = true; _boxes[n].Focus(); Say("✗ PIN mới phải đúng 4 chữ số.", true); return; }
            if (_boxes[n].Text != _boxes[n + 1].Text) { _boxes[n + 1].HasError = true; _boxes[n + 1].Focus(); Say("✗ Hai lần nhập PIN không giống nhau.", true); return; }
            PinStore.Set(_user, _boxes[n].Text);
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>Danh sách cuộc trò chuyện đang bị ẩn của từng tài khoản (%AppData%\SecureChat\hidden_{user}.txt) - còn nguyên sau khi đăng xuất.</summary>
    internal static class HiddenStore
    {
        static string PathFor(string user)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SecureChat");
            Directory.CreateDirectory(dir);
            string safe = new string(user.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
            return Path.Combine(dir, "hidden_" + safe.ToLowerInvariant() + ".txt");
        }

        public static List<string> Load(string user)
        {
            try { var p = PathFor(user); return File.Exists(p) ? File.ReadAllLines(p).Where(l => l.Trim().Length > 0).Select(l => l.Trim()).ToList() : new List<string>(); }
            catch (Exception) { return new List<string>(); }
        }

        public static void Save(string user, IEnumerable<string> keys)
        {
            try { File.WriteAllLines(PathFor(user), keys); }
            catch (Exception) { /* không lưu được thì chỉ mất trạng thái ẩn sau khi thoát */ }
        }
    }
}
