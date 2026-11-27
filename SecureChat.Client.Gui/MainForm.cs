using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SecureChat.Client.Gui.Ui;
using SecureChat.Client.Models;
using SecureChat.Client.Network;
using SecureChat.Client.Services;

namespace SecureChat.Client.Gui
{
    /// <summary>
    /// Cửa sổ chính: danh sách phòng chung + người dùng (trực tuyến / ngoại tuyến) bên trái,
    /// hội thoại bên phải (tin nhắn, thẻ gửi/nhận file, "đang nhập...").
    /// </summary>
    public sealed class MainForm : Form
    {
        const string Room = PacketType.PublicRoom;
        const string DecryptFailed = "[không giải mã được]";
        static readonly string[] RiskyExt = { ".exe", ".bat", ".cmd", ".com", ".msi", ".scr", ".ps1", ".vbs", ".js", ".jar", ".lnk", ".reg", ".hta" };

        sealed class Convo
        {
            public string Key = "";
            public List<ChatEntry> Entries = new List<ChatEntry>();
            public List<TextEntry> LiveWhileLoading = new List<TextEntry>();
            public int Unread;
            public string Preview = "";
            public DateTime LastActivity = DateTime.MinValue;
            public bool Loaded, Loading;
        }

        readonly ClientNetworkHandler _net;
        readonly ChatService _chat;
        readonly FileTransferService _files;
        readonly ClientState _state;
        readonly string _me;

        readonly Dictionary<string, Convo> _convos = new Dictionary<string, Convo>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, bool> _online = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, FileEntry> _cards = new Dictionary<string, FileEntry>();
        readonly Dictionary<string, Dictionary<string, DateTime>> _typing = new Dictionary<string, Dictionary<string, DateTime>>(StringComparer.OrdinalIgnoreCase);
        string _current = Room;
        DateTime _lastTypingSent = DateTime.MinValue;
        int _tick;
        readonly DateTime _sessionStart = DateTime.Now;
        bool _logoutSent, _disconnectHandled;

        // giao diện
        readonly Panel _left = new Panel(), _brand = new Panel(), _searchWrap = new Panel(), _userBar = new Panel();
        readonly Panel _right = new Panel(), _header = new Panel(), _typingBar = new Panel(), _composer = new Panel();
        readonly InputBox _search = new InputBox(), _input = new InputBox();
        readonly ContactList _list = new ContactList();
        readonly MessageView _view = new MessageView();
        readonly FlatButton _themeBtn = new FlatButton(), _logoutBtn = new FlatButton(), _attach = new FlatButton(), _send = new FlatButton();
        readonly FlatButton _gearBtn = new FlatButton(), _hideBtn = new FlatButton(), _unlockBtn = new FlatButton();
        readonly Panel _cover = new Panel();
        readonly HashSet<string> _hiddenConvos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool IsHidden(string key) { return _hiddenConvos.Contains(key); }
        readonly SchemePicker _scheme = new SchemePicker { Dot = 12 };
        readonly SecureChat.Client.Services.AuthService _auth;
        readonly FlatButton _infoBtn = new FlatButton(), _clearBtn = new FlatButton(), _folderBtn = new FlatButton();
        readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();

        /// <summary>true nếu người dùng bấm Đăng xuất (hoặc mất kết nối) -> Program quay lại màn hình đăng nhập.</summary>
        public bool LoggedOut { get; private set; }

        public MainForm(ClientNetworkHandler net, ChatService chat, FileTransferService files, ClientState state)
        {
            _net = net; _chat = chat; _files = files; _state = state;
            _auth = new SecureChat.Client.Services.AuthService(net, state);
            foreach (var k in HiddenStore.Load(_me)) _hiddenConvos.Add(k);   // cuộc trò chuyện đã ẩn từ các lần trước
            _me = state.Username ?? "";

            Text = "SecureChat - " + _me;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.Body;
            MinimumSize = new Size(Theme.S(900), Theme.S(580));
            Size = new Size(Theme.S(1180), Theme.S(760));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            KeyDown += delegate (object? s, KeyEventArgs e) { if (e.Control && e.KeyCode == Keys.L) { e.SuppressKeyPress = true; e.Handled = true; ToggleHide(); } };

            BuildLayout();
            Theme.Changed += ApplyTheme;
            ApplyTheme();

            foreach (var kv in _state.Online) if (!IsMe(kv.Key)) _online[kv.Key] = kv.Value;

            _chat.MessageReceived += OnPrivate;
            _chat.PublicMessageReceived += OnPublic;
            _chat.StatusChanged += OnStatus;
            _chat.AvatarChanged += OnAvatar;
            _chat.ErrorReceived += OnServerError;
            _chat.TypingReceived += OnTyping;
            _files.OfferReceived += OnOffer;
            _files.OfferWithdrawn += OnOfferWithdrawn;
            _files.OutgoingChanged += OnOutgoing;
            _files.Progress += OnProgress;
            _files.IncomingFinished += OnIncomingFinished;
            _net.Disconnected += OnDisconnected;

            _timer.Interval = 1000;
            _timer.Tick += OnTick;
            _timer.Start();

            Load += async delegate { await RefreshUsersAsync(); Select(Room); };
            Activated += delegate { Text = "SecureChat - " + _me; };
            FormClosing += delegate { LogoutSync(); };
            FormClosed += delegate
            {
                _timer.Stop();
                Theme.Changed -= ApplyTheme;
                _chat.MessageReceived -= OnPrivate;
                _chat.PublicMessageReceived -= OnPublic;
                _chat.StatusChanged -= OnStatus;
                _chat.AvatarChanged -= OnAvatar;
                _chat.ErrorReceived -= OnServerError;
                _chat.TypingReceived -= OnTyping;
                _files.OfferReceived -= OnOffer;
                _files.OfferWithdrawn -= OnOfferWithdrawn;
                _files.OutgoingChanged -= OnOutgoing;
                _files.Progress -= OnProgress;
                _files.IncomingFinished -= OnIncomingFinished;
                _net.Disconnected -= OnDisconnected;
                _files.Dispose();
            };
        }

        bool IsMe(string name) { return string.Equals(name, _me, StringComparison.OrdinalIgnoreCase); }
        string SaveDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "SecureChat", _me); } }

        // ============================================================ giao diện

        void BuildLayout()
        {
            // ---- cột trái ----
            _left.Dock = DockStyle.Left; _left.Width = Theme.S(310);

            _brand.Dock = DockStyle.Top; _brand.Height = Theme.S(70);
            _brand.Paint += PaintBrand;
            _themeBtn.Kind = BtnKind.Icon; _themeBtn.Click += delegate { Theme.Set(!Theme.Dark); Settings.SaveDark(Theme.Dark); };
            _brand.Controls.Add(_themeBtn); _brand.Controls.Add(_scheme);
            _brand.Resize += delegate
            {
                _themeBtn.SetBounds(_brand.Width - Theme.S(54), Theme.S(18), Theme.S(36), Theme.S(36));
                _scheme.Location = new Point(_themeBtn.Left - _scheme.Width - Theme.S(4), Theme.S(26));
            };

            _searchWrap.Dock = DockStyle.Top; _searchWrap.Height = Theme.S(58);
            _search.Hint = "Tìm người dùng"; _search.TextEdited += delegate { RebuildContacts(); };
            _searchWrap.Controls.Add(_search);
            _searchWrap.Resize += delegate { _search.SetBounds(Theme.S(16), Theme.S(4), _searchWrap.Width - Theme.S(32), _search.Height); };

            _userBar.Dock = DockStyle.Bottom; _userBar.Height = Theme.S(68);
            _userBar.Paint += PaintUserBar;
            _logoutBtn.Kind = BtnKind.Icon; _logoutBtn.Icon = Glyph.Logout;
            _logoutBtn.Click += delegate { Logout(); };
            _gearBtn.Kind = BtnKind.Icon; _gearBtn.Icon = Glyph.Gear;
            _gearBtn.Click += delegate { OpenSettings(); };
            _userBar.Controls.Add(_logoutBtn); _userBar.Controls.Add(_gearBtn);
            _userBar.Resize += delegate
            {
                _logoutBtn.SetBounds(_userBar.Width - Theme.S(54), Theme.S(16), Theme.S(36), Theme.S(36));
                _gearBtn.SetBounds(_userBar.Width - Theme.S(96), Theme.S(16), Theme.S(36), Theme.S(36));
            };

            _list.Dock = DockStyle.Fill;
            _list.Chosen += Select;

            _left.Controls.Add(_list);
            _left.Controls.Add(_userBar);
            _left.Controls.Add(_searchWrap);
            _left.Controls.Add(_brand);

            // ---- cột phải ----
            _right.Dock = DockStyle.Fill;

            _header.Dock = DockStyle.Top; _header.Height = Theme.S(72);
            _header.Paint += PaintHeader;
            // Góc phải header: chỉ các nút liên quan tới cuộc trò chuyện (gửi file nằm ở icon kẹp giấy cạnh ô nhập)
            _infoBtn.Kind = BtnKind.Icon; _infoBtn.Icon = Glyph.Lock; _infoBtn.Click += delegate { ShowKeyInfo(); };
            _clearBtn.Kind = BtnKind.Icon; _clearBtn.Icon = Glyph.Trash; _clearBtn.Click += delegate { ClearCurrent(); };
            _folderBtn.Kind = BtnKind.Icon; _folderBtn.Icon = Glyph.Folder;
            _folderBtn.Click += delegate { OpenReceivedFolder(); };
            _hideBtn.Kind = BtnKind.Icon; _hideBtn.Icon = Glyph.Eye; _hideBtn.Click += delegate { ToggleHide(); };
            _header.Controls.Add(_hideBtn);
            _header.Controls.Add(_infoBtn); _header.Controls.Add(_clearBtn); _header.Controls.Add(_folderBtn);
            _header.Resize += delegate
            {
                int bw = Theme.S(38), gap = Theme.S(6), x = _header.Width - Theme.S(22) - bw;
                _folderBtn.SetBounds(x, Theme.S(18), bw, Theme.S(36)); x -= bw + gap;
                _clearBtn.SetBounds(x, Theme.S(18), bw, Theme.S(36)); x -= bw + gap;
                _infoBtn.SetBounds(x, Theme.S(18), bw, Theme.S(36)); x -= bw + gap;
                _hideBtn.SetBounds(x, Theme.S(18), bw, Theme.S(36));
            };

            _view.Dock = DockStyle.Fill;
            _view.CardAction += OnCardAction;
            _view.AllowDrop = true;
            _view.DragEnter += OnDragEnter;
            _view.DragDrop += OnDragDrop;

            _typingBar.Dock = DockStyle.Bottom; _typingBar.Height = Theme.S(22);
            _typingBar.Paint += delegate (object? s, PaintEventArgs e)
            {
                string t = TypingText();
                if (t.Length > 0) Theme.Text(e.Graphics, t, Theme.MonoSmall, new Rectangle(Theme.S(26), 0, _typingBar.Width - Theme.S(52), _typingBar.Height), Theme.P.Muted);
            };

            _composer.Dock = DockStyle.Bottom; _composer.Height = Theme.S(78);
            _attach.Kind = BtnKind.Icon; _attach.Icon = Glyph.Attach; _attach.Click += delegate { PickAndSendFiles(); };
            _send.Kind = BtnKind.Primary; _send.Icon = Glyph.Send; _send.Text = "Gửi"; _send.Click += delegate { SubmitInput(); };
            _input.MaxLines = 5; _input.SubmitOnEnter = true; _input.MaxLength = 4000;
            _input.Hint = "Nhập tin nhắn - Enter để gửi, Shift+Enter xuống dòng";
            _input.EnterPressed += delegate { SubmitInput(); };
            _input.DesiredHeightChanged += delegate { LayoutComposer(); };
            _input.TextEdited += delegate { NotifyTyping(); };
            _composer.Controls.Add(_attach); _composer.Controls.Add(_input); _composer.Controls.Add(_send);
            _composer.Resize += delegate { LayoutComposer(); };

            // Tấm che phủ khung tin nhắn khi đang "ẩn tin nhắn" (thêm trước _view để nằm phía trên)
            _cover.Dock = DockStyle.Fill; _cover.Visible = false;
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(_cover, true);
            _cover.Paint += PaintCover;
            _unlockBtn.Text = "Nhập PIN để mở khóa"; _unlockBtn.Kind = BtnKind.Primary; _unlockBtn.Icon = Glyph.Lock;
            _unlockBtn.Click += delegate { ToggleHide(); };
            _cover.Controls.Add(_unlockBtn);
            _cover.Resize += delegate { _unlockBtn.SetBounds((_cover.Width - Theme.S(230)) / 2, _cover.Height / 2 + Theme.S(60), Theme.S(230), Theme.S(44)); };
            _right.Controls.Add(_cover);
            _right.Controls.Add(_view);
            _right.Controls.Add(_typingBar);
            _right.Controls.Add(_composer);
            _right.Controls.Add(_header);

            Controls.Add(_right);
            Controls.Add(_left);
        }

        void LayoutComposer()
        {
            int pad = Theme.S(14);
            int ih = _input.Height;
            _composer.Height = ih + pad * 2;
            int btn = Theme.S(42);
            _attach.SetBounds(Theme.S(14), pad + (ih - btn) / 2 + (ih > btn ? 0 : 0), btn, btn);
            if (ih > btn) _attach.Top = pad + ih - btn;
            int sendW = Theme.S(96);
            _send.SetBounds(_composer.Width - sendW - Theme.S(22), ih > btn ? pad + ih - btn : pad, sendW, btn);
            _input.SetBounds(Theme.S(64), pad, _composer.Width - Theme.S(64) - sendW - Theme.S(34), ih);
        }

        void ApplyTheme()
        {
            var P = Theme.P;
            BackColor = P.Bg;
            _left.BackColor = P.Sidebar; _brand.BackColor = P.Sidebar; _searchWrap.BackColor = P.Sidebar; _userBar.BackColor = P.Sidebar; _list.BackColor = P.Sidebar;
            _right.BackColor = P.Bg; _header.BackColor = P.Panel; _typingBar.BackColor = P.Bg; _composer.BackColor = P.Bg; _view.BackColor = P.Bg;
            _themeBtn.Icon = Theme.Dark ? Glyph.Sun : Glyph.Moon;
            _cover.BackColor = Theme.P.Bg; _cover.Invalidate();
            Native.DarkTitleBar(this, Theme.Dark);
            foreach (var c in new Control[] { _left, _brand, _searchWrap, _userBar, _header, _typingBar, _composer }) c.Invalidate(true);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(this, Theme.Dark); }

        void PaintBrand(object? s, PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            using (var fb = new Font(Theme.Big.FontFamily, 17f, FontStyle.Bold))
            using (var fr = new Font(Theme.Big.FontFamily, 17f, FontStyle.Regular))
            {
                var w1 = TextRenderer.MeasureText("Secure", fb, new Size(1000, 100), TextFormatFlags.NoPadding);
                int x = Theme.S(18), y = Theme.S(20);
                TextRenderer.DrawText(g, "Secure", fb, new Point(x, y), P.Text, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "Chat", fr, new Point(x + w1.Width - Theme.S(2), y), P.Accent, TextFormatFlags.NoPadding);
            }
        }

        void PaintUserBar(object? s, PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            using (var pen = new Pen(P.Line)) g.DrawLine(pen, 0, 0, _userBar.Width, 0);
            var av = new Rectangle(Theme.S(16), Theme.S(15), Theme.S(38), Theme.S(38));
            Theme.Avatar(g, av, _me);
            Theme.Text(g, Theme.Pretty(_me), Theme.BodyBold, new Rectangle(av.Right + Theme.S(12), Theme.S(14), _userBar.Width - Theme.S(170), Theme.S(20)), P.Text);
            using (var b = new SolidBrush(P.Online)) { Theme.Smooth(g); g.FillEllipse(b, av.Right + Theme.S(12), Theme.S(40), Theme.S(8), Theme.S(8)); }
            Theme.Text(g, "bạn · đang online", Theme.MonoSmall, new Rectangle(av.Right + Theme.S(26), Theme.S(36), _userBar.Width - Theme.S(190), Theme.S(16)), P.Muted);
        }

        void PaintHeader(object? s, PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            using (var pen = new Pen(P.Line)) g.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            bool room = _current == Room;
            var av = new Rectangle(Theme.S(24), Theme.S(15), Theme.S(42), Theme.S(42));
            Theme.Avatar(g, av, room ? "#" : _current, room);
            int tx = av.Right + Theme.S(14), tw = _header.Width - tx - Theme.S(200);
            Theme.Text(g, room ? "Phòng chung" : Theme.Pretty(_current), Theme.Title, new Rectangle(tx, Theme.S(11), tw, Theme.S(28)), P.Text);
            string sub;
            if (room) sub = (_online.Values.Count(v => v) + 1) + " người online  ·  tin nhắn mã hóa cho từng thành viên";
            else sub = IsOnline(_current) ? "đang online  ·  mã hóa đầu cuối" : "ngoại tuyến  ·  tin sẽ được giao khi họ đăng nhập";
            Theme.Text(g, sub, Theme.MonoSmall, new Rectangle(tx, Theme.S(41), tw, Theme.S(18)), P.Muted);
        }

        bool IsOnline(string user) { bool o; return _online.TryGetValue(user, out o) && o; }

        void UpdateChrome()
        {
            bool hid = IsHidden(_current);
            _cover.Visible = hid;
            _hideBtn.Icon = hid ? Glyph.EyeOff : Glyph.Eye;
            bool priv = _current != Room;
            _attach.Visible = priv;
            _attach.Enabled = priv && IsOnline(_current);
            _infoBtn.Visible = priv;
            _header.Invalidate();
        }

        // ============================================================ danh bạ

        Convo Get(string key)
        {
            Convo c;
            if (!_convos.TryGetValue(key, out c)) { c = new Convo { Key = key }; _convos[key] = c; }
            return c;
        }

        void RebuildContacts()
        {
            string q = _search.Text.Trim();
            var rows = new List<ContactRow>();
            var room = Get(Room);
            rows.Add(new ContactRow { Header = "Phòng chung" });
            rows.Add(new ContactRow { Key = Room, Name = "Phòng chung", IsRoom = true, Preview = IsHidden(Room) ? "" : room.Preview, Unread = room.Unread });

            var names = _online.Keys.Where(n => !IsMe(n) && (q.Length == 0 || n.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            Func<string, DateTime> act = n => Get(n).LastActivity;
            var on = names.Where(IsOnline).OrderByDescending(act).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var off = names.Where(n => !IsOnline(n)).OrderByDescending(act).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

            rows.Add(new ContactRow { Header = "Trực tuyến · " + on.Count });
            foreach (var n in on) rows.Add(ToRow(n, true));
            if (on.Count == 0) rows.Add(new ContactRow { Header = q.Length > 0 ? "(không có kết quả)" : "(chưa có ai khác online)" });
            if (off.Count > 0)
            {
                rows.Add(new ContactRow { Header = "Ngoại tuyến · " + off.Count });
                foreach (var n in off) rows.Add(ToRow(n, false));
            }
            _list.SelectedKey = _current;
            _list.SetRows(rows);

            int total = _convos.Values.Sum(c => c.Unread);
            if (!Focused && !ContainsFocus && total > 0) Text = "(" + total + ") SecureChat - " + _me;
        }

        ContactRow ToRow(string name, bool online)
        {
            var c = Get(name);
            return new ContactRow { Key = name, Name = name, Online = online, Unread = c.Unread, Preview = IsHidden(name) && c.Preview.Length > 0 ? "Tin nhắn đã ẩn" : c.Preview };
        }

        async Task RefreshUsersAsync()
        {
            try
            {
                var users = await _chat.GetUsersAsync(true);
                OnUi(delegate
                {
                    foreach (var u in users) { Theme.SetAvatar(u.Username, u.Avatar); if (!IsMe(u.Username)) _online[u.Username] = u.Online; }
                    RebuildContacts(); UpdateChrome(); _userBar.Invalidate(); _header.Invalidate();
                });
            }
            catch (Exception) { /* lần sau thử lại */ }
        }

        void OnTick(object? s, EventArgs e)
        {
            _tick++;
            if (_tick % 20 == 0) _ = RefreshUsersAsync();
            // hết hạn "đang nhập"
            bool changed = false;
            var now = DateTime.UtcNow;
            foreach (var d in _typing.Values)
                foreach (var k in d.Where(kv => (now - kv.Value).TotalSeconds > 4).Select(kv => kv.Key).ToList()) { d.Remove(k); changed = true; }
            if (changed) _typingBar.Invalidate();
        }

        // ============================================================ chọn hội thoại + lịch sử

        void Select(string key)
        {
            _current = key;
            var c = Get(key);
            c.Unread = 0;
            _view.EmptyText = key == Room ? "Phòng chung còn trống. Gõ gì đó để mở đầu." : "Chưa có tin nhắn với " + Theme.Pretty(key) + ".";
            _view.Bind(c.Entries, key == Room);
            RebuildContacts(); UpdateChrome(); _typingBar.Invalidate();
            _input.Focus();
            if (!c.Loaded && !c.Loading) _ = LoadHistoryAsync(c);
        }

        async Task LoadHistoryAsync(Convo c)
        {
            c.Loading = true;
            try
            {
                var items = c.Key == Room ? await _chat.GetPublicHistoryAsync() : await _chat.GetHistoryAsync(c.Key);
                OnUi(delegate
                {
                    var hist = new List<ChatEntry>();
                    foreach (var h in items)
                        hist.Add(new TextEntry { Sender = h.Sender, Text = h.Text, Time = ToLocal(h.Timestamp), Mine = IsMe(h.Sender), Ok = h.Decrypted, Delivery = IsMe(h.Sender) ? 1 : 0 });

                    // bỏ các tin "sống" đã nằm trong lịch sử (tin đến trong lúc đang tải)
                    foreach (var live in c.LiveWhileLoading)
                        if (items.Any(h => h.Sender == live.Sender && h.Text == live.Text && Math.Abs((ToLocal(h.Timestamp) - live.Time).TotalSeconds) < 3))
                            c.Entries.Remove(live);
                    c.LiveWhileLoading.Clear();
                    if (c.Key != Room) hist = MergeFileHistory(c.Key, hist);
                    c.Entries.InsertRange(0, hist);
                    c.Loaded = true; c.Loading = false;
                    if (items.Count > 0 && c.Preview.Length == 0)
                    {
                        var last = items[items.Count - 1];
                        c.Preview = (c.Key == Room ? Theme.Pretty(last.Sender) + ": " : "") + OneLine(last.Text);
                        c.LastActivity = last.Timestamp;
                    }
                    if (_current == c.Key) _view.Changed(true);
                    RebuildContacts();
                });
            }
            catch (Exception ex)
            {
                c.Loading = false;
                OnUi(delegate { AddNote(c, "Không tải được lịch sử: " + ex.Message, true); });
            }
        }

        /// <summary>Trộn thẻ file đã lưu trên máy vào lịch sử tin nhắn theo thứ tự thời gian.</summary>
        List<ChatEntry> MergeFileHistory(string peer, List<ChatEntry> texts)
        {
            var saved = FileHistory.Load(_me, peer);
            if (saved.Count == 0) return texts;
            var all = new List<ChatEntry>(texts);
            foreach (var s in saved)
            {
                if (_cards.ContainsKey(s.Id)) continue;     // thẻ của phiên này đã nằm trong danh sách
                var fe = new FileEntry { Id = s.Id, Mine = s.Mine, Peer = s.Peer, FileName = s.FileName, Size = s.Size, Time = s.Time,
                                         Status = s.Status, Failed = s.Failed, Finished = s.Finished, SavedPath = s.SavedPath };
                if (s.Finished && !s.Mine && s.SavedPath != null && File.Exists(s.SavedPath))
                {
                    fe.Buttons.Add(new CardButton("open", "Mở", true));
                    fe.Buttons.Add(new CardButton("folder", "Thư mục"));
                }
                else if (s.Finished && !s.Mine) fe.Status = "Đã nhận trước đó · file không còn ở vị trí cũ";
                _cards[fe.Id] = fe;
                all.Add(fe);
            }
            return all.Select((e, i) => new { e, i, t = e is TextEntry ? ((TextEntry)e).Time : ((FileEntry)e).Time })
                      .OrderBy(x => x.t).ThenBy(x => x.i).Select(x => x.e).ToList();
        }

        // ============================================================ thông tin khóa / xóa hội thoại

        static string Fingerprint(string publicKey)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(publicKey ?? ""));
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 16; i++) { if (i > 0 && i % 2 == 0) sb.Append(' '); sb.Append(h[i].ToString("X2")); }
                return sb.ToString();
            }
        }

        async void ShowKeyInfo()
        {
            if (_current == Room) return;
            string peer = _current;
            try
            {
                var users = await _chat.GetUsersAsync(true);
                var u = users.FirstOrDefault(x => string.Equals(x.Username, peer, StringComparison.OrdinalIgnoreCase));
                if (u == null) { MessageBox.Show(this, "Không tìm thấy khóa công khai của " + Theme.Pretty(peer) + ".", "SecureChat"); return; }
                string msg = "Dấu vân tay khóa công khai RSA (SHA-256, 16 byte đầu)\n\n" +
                             "Của bạn (" + Theme.Pretty(_me) + "):\n" + Fingerprint(_state.Keys!.PublicKey) + "\n\n" +
                             "Của " + Theme.Pretty(peer) + ":\n" + Fingerprint(u.PublicKey) + "\n\n" +
                             "Hãy so sánh dòng của họ với dòng hiển thị trên máy họ (qua điện thoại / gặp trực tiếp). " +
                             "Nếu khớp thì không có ai chen giữa (MITM) khi trao đổi khóa.";
                MessageBox.Show(this, msg, "Khóa mã hóa · " + Theme.Pretty(peer), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { AddNote(Get(peer), "Không lấy được thông tin khóa: " + ex.Message, true); }
        }

        void ClearCurrent()
        {
            var c = Get(_current);
            string who = _current == Room ? "Phòng chung" : Theme.Pretty(_current);
            if (MessageBox.Show(this, "Xóa các tin đang hiển thị trong \"" + who + "\"?\n\nChỉ xóa trên máy này, lịch sử lưu trên server và máy người kia không đổi.",
                    "Xóa lịch sử hiển thị", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            c.Entries.Clear(); c.LiveWhileLoading.Clear(); c.Loaded = true; c.Preview = "";
            _view.Changed(true); RebuildContacts();
        }

        // ============================================================ gửi / nhận tin nhắn

        void SubmitInput()
        {
            string text = _input.Text.Trim();
            if (text.Length == 0) return;
            _input.Text = "";
            _ = SendTextAsync(_current, text);
        }

        async Task SendTextAsync(string key, string text)
        {
            var c = Get(key);
            try
            {
                if (key == Room) await _chat.SendPublicAsync(text); else await _chat.SendChatAsync(key, text);
                OnUi(delegate
                {
                    // ✓ = server đã nhận; ✓✓ = đối phương đang online nên tin được chuyển thẳng tới máy họ
                    int delivery = key == Room || IsOnline(key) ? 2 : 1;
                    AddEntry(c, new TextEntry { Sender = _me, Text = text, Time = DateTime.Now, Mine = true, Delivery = delivery }, true);
                    c.Preview = "Bạn: " + OneLine(text); c.LastActivity = DateTime.UtcNow; RebuildContacts();
                });
            }
            catch (Exception ex)
            {
                OnUi(delegate
                {
                    AddNote(c, "Không gửi được: " + ex.Message, true);
                    if (_current == key && _input.Text.Length == 0) _input.Text = text;
                });
            }
        }

        void OnPrivate(string sender, string text, DateTime utc) { OnUi(delegate { Incoming(sender, sender, text, utc); }); }
        void OnPublic(string sender, string text, DateTime utc) { OnUi(delegate { Incoming(Room, sender, text, utc); }); }

        void Incoming(string key, string sender, string text, DateTime utc)
        {
            var c = Get(key);
            var e = new TextEntry { Sender = sender, Text = text, Time = ToLocal(utc), Mine = false, Ok = text != DecryptFailed };
            AddEntry(c, e, false);
            if (!c.Loaded) c.LiveWhileLoading.Add(e);
            c.Preview = (key == Room ? Theme.Pretty(sender) + ": " : "") + OneLine(text);
            c.LastActivity = DateTime.UtcNow;
            ClearTyping(key, sender);
            Alert(c);
            RebuildContacts();
        }

        void AddEntry(Convo c, ChatEntry e, bool stick)
        {
            c.Entries.Add(e);
            if (_current == c.Key) _view.Changed(stick);
        }

        void AddNote(Convo c, string text, bool error)
        {
            AddEntry(c, new NoteEntry { Text = text, Error = error }, true);
        }

        void Alert(Convo c)
        {
            bool looking = _current == c.Key && ContainsFocus && WindowState != FormWindowState.Minimized;
            if (looking) return;
            if (_current != c.Key) c.Unread++;
            if (!ContainsFocus || WindowState == FormWindowState.Minimized) Native.Flash(this);
        }

        void OnServerError(string message)
        {
            OnUi(delegate { AddNote(Get(_current), "Máy chủ báo: " + message, true); });
        }

        // ============================================================ ẩn tin nhắn bằng PIN 4 số

        void PaintCover(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            int cx = _cover.Width / 2, cy = _cover.Height / 2;
            var ring = new Rectangle(cx - Theme.S(44), cy - Theme.S(110), Theme.S(88), Theme.S(88));
            Theme.Smooth(g);
            using (var b = new SolidBrush(P.Hover)) g.FillEllipse(b, ring);
            FlatButton.Draw(g, Glyph.Lock, new Rectangle(ring.X + Theme.S(24), ring.Y + Theme.S(22), Theme.S(40), Theme.S(40)), P.Accent);
            Theme.Text(g, _current == Room ? "Phòng chung đang được ẩn" : "Cuộc trò chuyện với " + Theme.Pretty(_current) + " đang được ẩn", Theme.Title, new Rectangle(0, cy - Theme.S(8), _cover.Width, Theme.S(30)), P.Text, center: true);
            Theme.Text(g, "Nhập mã PIN 4 số để xem lại (phím tắt: Ctrl+L)", Theme.Small, new Rectangle(0, cy + Theme.S(24), _cover.Width, Theme.S(22)), P.Muted, center: true);
        }

        /// <summary>Ẩn / hiện RIÊNG cuộc trò chuyện đang mở (không ảnh hưởng người khác). Trạng thái được lưu trên máy.</summary>
        void ToggleHide()
        {
            string key = _current;
            if (IsHidden(key))
            {
                using (var d = new PinDialog(PinMode.Verify, _me))
                    if (d.ShowDialog(this) == DialogResult.OK) SetHidden(key, false);
                return;
            }
            if (!PinStore.Has(_me))
            {
                using (var d = new PinDialog(PinMode.Set, _me, "Đặt mã PIN trước khi ẩn"))
                    if (d.ShowDialog(this) != DialogResult.OK) return;
            }
            SetHidden(key, true);
        }

        void SetHidden(string key, bool hidden)
        {
            if (hidden) _hiddenConvos.Add(key); else _hiddenConvos.Remove(key);
            HiddenStore.Save(_me, _hiddenConvos);
            RebuildContacts(); UpdateChrome(); _hideBtn.Invalidate();
            if (!hidden) _view.Changed(true);
        }

        void OnAvatar(string user, int avatar)
        {
            OnUi(delegate { Theme.SetAvatar(user, avatar); RebuildContacts(); _header.Invalidate(); _userBar.Invalidate(); });
        }

        void OpenSettings()
        {
            using (var d = new SettingsDialog(_auth, _me, delegate(int a) { _userBar.Invalidate(); RebuildContacts(); _header.Invalidate(); }))
                d.ShowDialog(this);
        }

        void OnStatus(string user, bool online)
        {
            OnUi(delegate
            {
                if (IsMe(user)) return;
                bool known = _online.ContainsKey(user);
                _online[user] = online;
                if (online) UpgradeTicks(user);
                RebuildContacts(); UpdateChrome();
                if (!known) _ = RefreshUsersAsync();
            });
        }

        /// <summary>Đối phương vừa online -> các tin ✓ đang chờ được giao chuyển thành ✓✓.</summary>
        void UpgradeTicks(string user)
        {
            Convo c;
            if (!_convos.TryGetValue(user, out c)) return;
            bool any = false;
            foreach (var e in c.Entries) { var te = e as TextEntry; if (te != null && te.Mine && te.Delivery == 1 && c.Loaded && (DateTime.Now - te.Time).TotalHours < 24 && te.Time >= _sessionStart) { te.Delivery = 2; any = true; } }
            if (any && _current == user) _view.Changed();
        }

        // ============================================================ "đang nhập..."

        void NotifyTyping()
        {
            if (_input.Text.Length == 0) return;
            if ((DateTime.UtcNow - _lastTypingSent).TotalSeconds < 2.5) return;
            _lastTypingSent = DateTime.UtcNow;
            _ = _chat.SendTypingAsync(_current);
        }

        void OnTyping(string sender, string receiver)
        {
            OnUi(delegate
            {
                if (IsMe(sender)) return;
                string key = receiver == Room ? Room : sender;
                Dictionary<string, DateTime> d;
                if (!_typing.TryGetValue(key, out d)) { d = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); _typing[key] = d; }
                d[sender] = DateTime.UtcNow;
                if (key == _current) _typingBar.Invalidate();
            });
        }

        void ClearTyping(string key, string sender)
        {
            Dictionary<string, DateTime> d;
            if (_typing.TryGetValue(key, out d) && d.Remove(sender) && key == _current) _typingBar.Invalidate();
        }

        string TypingText()
        {
            Dictionary<string, DateTime> d;
            if (!_typing.TryGetValue(_current, out d) || d.Count == 0) return "";
            var names = d.Keys.ToList();
            if (names.Count > 3) return "Nhiều người đang nhập…";
            return string.Join(", ", names.Select(Theme.Pretty)) + " đang nhập…";
        }

        // ============================================================ gửi / nhận file

        void PickAndSendFiles()
        {
            if (_current == Room || !IsOnline(_current)) return;
            using (var dlg = new OpenFileDialog { Title = "Chọn file gửi cho " + Theme.Pretty(_current), Multiselect = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                foreach (var f in dlg.FileNames) _ = SendFileAsync(_current, f);
            }
        }

        async Task SendFileAsync(string peer, string path)
        {
            var c = Get(peer);
            try
            {
                var offer = await _files.SendOfferAsync(peer, path);
                OnUi(delegate
                {
                    var fe = new FileEntry { Id = offer.Id, Mine = true, Peer = peer, FileName = offer.FileName, Size = offer.Size, Time = DateTime.Now, Status = "Chờ " + Theme.Pretty(peer) + " đồng ý nhận…" };
                    fe.Buttons.Add(new CardButton("cancel", "Hủy"));
                    _cards[fe.Id] = fe;
                    AddEntry(c, fe, true);
                    c.Preview = "Bạn gửi file: " + offer.FileName; c.LastActivity = DateTime.UtcNow; RebuildContacts();
                });
            }
            catch (Exception ex) { OnUi(delegate { AddNote(c, "Không gửi được file: " + ex.Message, true); }); }
        }

        void OnDragEnter(object? s, DragEventArgs e)
        {
            e.Effect = _current != Room && IsOnline(_current) && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        void OnDragDrop(object? s, DragEventArgs e)
        {
            if (_current == Room || !IsOnline(_current) || e.Data == null) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            foreach (var f in files) if (File.Exists(f)) _ = SendFileAsync(_current, f);
        }

        void OnOffer(FileOffer o)
        {
            OnUi(delegate
            {
                var c = Get(o.Peer);
                var fe = new FileEntry { Id = o.Id, Mine = false, Peer = o.Peer, FileName = o.FileName, Size = o.Size, Time = DateTime.Now, Status = Theme.Pretty(o.Peer) + " muốn gửi file cho bạn" };
                fe.Buttons.Add(new CardButton("accept", "Nhận", true));
                fe.Buttons.Add(new CardButton("decline", "Từ chối"));
                _cards[fe.Id] = fe;
                if (!_online.ContainsKey(o.Peer)) { _online[o.Peer] = true; }
                AddEntry(c, fe, false);
                c.Preview = "Gửi file: " + o.FileName; c.LastActivity = DateTime.UtcNow;
                Alert(c); RebuildContacts();
            });
        }

        void OnOfferWithdrawn(string id)
        {
            OnUi(delegate { FileEntry fe; if (_cards.TryGetValue(id, out fe)) Finish(fe, true, "Người gửi đã hủy.", null); });
        }

        void OnOutgoing(string id, OutgoingState state, string message)
        {
            OnUi(delegate
            {
                FileEntry fe;
                if (!_cards.TryGetValue(id, out fe)) return;
                switch (state)
                {
                    case OutgoingState.WaitingForAnswer: fe.Status = message; break;
                    case OutgoingState.Sending:
                        fe.Status = "Đang kết nối…"; fe.Progress = 0;
                        fe.Buttons.Clear(); fe.Buttons.Add(new CardButton("pause", "Tạm dừng")); fe.Buttons.Add(new CardButton("cancel", "Hủy"));
                        Touch(fe); break;
                    case OutgoingState.Done: Finish(fe, false, "Đã gửi · " + Theme.Pretty(fe.Peer) + " xác minh SHA-256 khớp", null, true); break;
                    default: Finish(fe, true, message, null); break;
                }
                Touch(fe);
            });
        }

        void OnProgress(TransferInfo p)
        {
            OnUi(delegate
            {
                FileEntry fe;
                if (!_cards.TryGetValue(p.Id, out fe) || fe.Finished || fe.Failed) return;
                fe.Progress = p.Percent / 100.0;
                string pct = p.Percent.ToString("0") + "%";
                if (p.Paused) fe.Status = "Tạm dừng · " + pct;
                else
                {
                    string eta = p.Remaining.HasValue ? " · còn " + (p.Remaining.Value.TotalHours >= 1 ? ((int)p.Remaining.Value.TotalHours).ToString() + ":" : "") + p.Remaining.Value.Minutes.ToString("00") + ":" + p.Remaining.Value.Seconds.ToString("00") : "";
                    string speed = p.BytesPerSecond > 0 ? " · " + Theme.FormatBytes((long)p.BytesPerSecond) + "/s" : "";
                    fe.Status = (p.Incoming ? "Đang nhận " : "Đang gửi ") + pct + speed + eta;
                }
                if (fe.Mine)
                {
                    string wantPause = p.Paused ? "resume" : "pause";
                    if (fe.Buttons.Count == 0 || fe.Buttons[0].Action != wantPause)
                    {
                        fe.Buttons.Clear();
                        fe.Buttons.Add(new CardButton(wantPause, p.Paused ? "Tiếp tục" : "Tạm dừng", p.Paused));
                        fe.Buttons.Add(new CardButton("cancel", "Hủy"));
                    }
                }
                Touch(fe);
            });
        }

        void OnIncomingFinished(string id, bool ok, string message, string? path)
        {
            OnUi(delegate
            {
                FileEntry fe;
                if (!_cards.TryGetValue(id, out fe)) return;
                if (ok) Finish(fe, false, "Đã lưu · SHA-256 khớp", path, true);
                else Finish(fe, true, message, null);
                Touch(fe);
            });
        }

        void Finish(FileEntry fe, bool failed, string status, string? path, bool done = false)
        {
            fe.Failed = failed; fe.Finished = done; fe.Status = status; fe.SavedPath = path;
            fe.Progress = -1; fe.Buttons.Clear();
            FileHistory.Save(_me, fe);
            if (done && !fe.Mine && path != null)
            {
                fe.Buttons.Add(new CardButton("open", "Mở", true));
                fe.Buttons.Add(new CardButton("folder", "Thư mục"));
            }
            Touch(fe);
        }

        void Touch(FileEntry fe) { if (fe.Peer.Equals(_current, StringComparison.OrdinalIgnoreCase)) _view.Changed(); }

        async void OnCardAction(FileEntry fe, string action)
        {
            try
            {
                switch (action)
                {
                    case "accept":
                        Directory.CreateDirectory(SaveDir);
                        fe.Status = "Đang chờ " + Theme.Pretty(fe.Peer) + " kết nối…";
                        fe.Buttons.Clear(); fe.Buttons.Add(new CardButton("cancel", "Hủy"));
                        Touch(fe);
                        await _files.AcceptAsync(fe.Id, SaveDir);
                        break;
                    case "decline":
                        await _files.DeclineAsync(fe.Id);
                        Finish(fe, false, "Bạn đã từ chối.", null);
                        break;
                    case "cancel":
                        if (fe.Mine) await _files.CancelOutgoingAsync(fe.Id);
                        else { _files.CancelIncoming(fe.Id); Finish(fe, true, "Bạn đã hủy.", null); }
                        break;
                    case "pause": _files.Pause(fe.Id); break;
                    case "resume": _files.Resume(fe.Id); break;
                    case "open": OpenFile(fe.SavedPath); break;
                    case "folder": ShowInFolder(fe.SavedPath); break;
                }
            }
            catch (Exception ex) { AddNote(Get(fe.Peer), "Lỗi: " + ex.Message, true); }
        }

        void OpenFile(string? path)
        {
            if (path == null || !File.Exists(path)) { MessageBox.Show(this, "Không tìm thấy file (có thể đã bị di chuyển).", "SecureChat"); return; }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (Array.IndexOf(RiskyExt, ext) >= 0 &&
                MessageBox.Show(this, "Đây là file chạy được (" + ext + ") do người khác gửi. Chỉ mở nếu bạn tin người gửi.\n\nVẫn mở?", "Cảnh báo",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        void ShowInFolder(string? path)
        {
            if (path != null && File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
            else OpenReceivedFolder();
        }

        void OpenReceivedFolder()
        {
            Directory.CreateDirectory(SaveDir);
            Process.Start(new ProcessStartInfo(SaveDir) { UseShellExecute = true });
        }

        // ============================================================ đăng xuất / mất kết nối

        void Logout() { LoggedOut = true; Close(); }

        void OnDisconnected()
        {
            OnUi(delegate
            {
                if (_disconnectHandled || LoggedOut) return;
                _disconnectHandled = true;
                MessageBox.Show(this, "Mất kết nối tới máy chủ. Bạn sẽ quay lại màn hình đăng nhập.", "SecureChat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                LoggedOut = true;
                Close();
            });
        }

        void LogoutSync()
        {
            if (_logoutSent) return;
            _logoutSent = true;
            try { Task.Run(() => _chat.LogoutAsync()).Wait(1500); }
            catch (Exception) { /* mất kết nối thì server tự đánh dấu offline */ }
        }

        // ============================================================ tiện ích

        void OnUi(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
        }

        static DateTime ToLocal(DateTime t) { return (t.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : t).ToLocalTime(); }

        static string OneLine(string s)
        {
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 48 ? s.Substring(0, 48) + "…" : s;
        }
    }
}
