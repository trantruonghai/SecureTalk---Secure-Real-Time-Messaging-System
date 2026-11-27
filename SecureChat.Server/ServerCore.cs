using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace SecureChat.Server
{
    public class ServerCore
    {
        private const int MaxPayloadLength = 200000;
        private const int HistoryLimit = 200;
        private const string ServerName = "SERVER";
        /// <summary>Tên "người nhận" đặc biệt của phòng chat chung (không thể trùng username vì có ký tự '#').</summary>
        public const string PublicRoom = "#all";
        private const int MaxSignalLength = 4000;
        private static readonly Regex UsernameRegex = new Regex("^[A-Za-z0-9_]{3,20}$");

        private TcpListener listener;
        private volatile bool isRunning = false;
        // username (không phân biệt hoa/thường) -> kết nối đang online
        private Dictionary<string, ClientConnection> onlineClients = new Dictionary<string, ClientConnection>(StringComparer.OrdinalIgnoreCase);
        private List<ClientConnection> allConnections = new List<ClientConnection>();
        private DatabaseManager dbManager;
        private readonly object lockObj = new object();

        public int Port { get; private set; }

        /// <summary>Số kết nối TCP đang mở (kể cả chưa đăng nhập).</summary>
        public int ConnectionCount
        {
            get { lock (lockObj) { return allConnections.Count; } }
        }

        /// <param name="port">0 = để hệ điều hành chọn cổng trống (dùng khi test).</param>
        public ServerCore(int port, string dbPath = "securechat.db")
        {
            listener = new TcpListener(IPAddress.Any, port);
            dbManager = new DatabaseManager(dbPath);
        }

        public void Start()
        {
            Listen();
            AcceptLoop();
        }

        public void Listen()
        {
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            isRunning = true;
            dbManager.ResetAllStatus();
            Console.WriteLine($"[SERVER] Đang khởi động và lắng nghe kết nối trên cổng {Port}...");
        }

        public void AcceptLoop()
        {
            while (isRunning)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch (SocketException) { break; }          // listener đã bị Stop()
                catch (ObjectDisposedException) { break; }

                Thread clientThread = new Thread(() => HandleClient(client));
                clientThread.IsBackground = true;
                clientThread.Start();
            }
        }

        public void Stop()
        {
            isRunning = false;
            listener.Stop();
            List<ClientConnection> toClose;
            lock (lockObj) { toClose = allConnections.ToList(); }
            foreach (var c in toClose) c.Close();
        }

        // ---------------------------------------------------------------- mỗi client một luồng

        private void HandleClient(TcpClient client)
        {
            ClientConnection connection = new ClientConnection(client);
            lock (lockObj) { allConnections.Add(connection); }
            Console.WriteLine($"[CONNECT] {connection.Endpoint}");

            try
            {
                StreamReader reader = new StreamReader(client.GetStream(), new UTF8Encoding(false));

                while (client.Connected)
                {
                    string? messageJson = reader.ReadLine();
                    if (messageJson == null) break;          // client đóng kết nối
                    if (messageJson.Length == 0) continue;

                    Packet? packet;
                    try { packet = Packet.FromJson(messageJson); }
                    catch (JsonException)
                    {
                        Console.WriteLine($"[WARN] Gói tin sai định dạng từ {connection.Endpoint}");
                        continue;
                    }
                    if (packet == null || string.IsNullOrEmpty(packet.Type)) continue;

                    try
                    {
                        Dispatch(packet, connection);
                    }
                    catch (Exception ex) when (!(ex is IOException || ex is ObjectDisposedException || ex is SocketException))
                    {
                        Console.WriteLine($"[ERROR] Lỗi xử lý {packet.Type}: {ex.Message}");
                        Fail(connection, packet.Type, "Lỗi xử lý trên server.");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException)
            {
                // client ngắt đột ngột
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Lỗi kết nối client: {ex.Message}");
            }
            finally
            {
                // Dọn dẹp tuyệt đối không được ném lỗi ra ngoài: một exception không bắt trong luồng sẽ làm sập cả server.
                try { Logout(connection); }
                catch (Exception ex) { Console.WriteLine($"[ERROR] Lỗi khi đăng xuất {connection.Endpoint}: {ex.Message}"); }
                lock (lockObj) { allConnections.Remove(connection); }
                connection.Close();
                Console.WriteLine($"[DISCONNECT] {connection.Endpoint}");
            }
        }

        private void Dispatch(Packet packet, ClientConnection conn)
        {
            if (packet.Payload != null && packet.Payload.Length > MaxPayloadLength)
            {
                Fail(conn, packet.Type, "Gói tin quá lớn.");
                return;
            }

            switch (packet.Type.ToUpper())
            {
                case "REGISTER": HandleRegister(packet, conn); break;
                case "LOGIN": HandleLogin(packet, conn); break;
                case "LOGOUT": Logout(conn); break;
                case "CHAT": HandleChat(packet, conn); break;
                case "GET_HISTORY": HandleGetHistory(packet, conn); break;
                case "GET_PUBLIC_KEY": HandleGetPublicKey(packet, conn); break;
                case "GET_USERS": HandleGetUsers(packet, conn); break;
                case "TYPING": HandleTyping(packet, conn); break;
                case "SET_AVATAR": HandleSetAvatar(packet, conn); break;
                case "CHANGE_PASSWORD": HandleChangePassword(packet, conn); break;
                case "SET_RECOVERY": HandleSetRecovery(packet, conn); break;
                case "RESET_PASSWORD": HandleResetPassword(packet, conn); break;
                case "FILE_OFFER":
                case "FILE_ACCEPT":
                case "FILE_DECLINE":
                case "FILE_CANCEL": HandleFileSignal(packet, conn); break;
                case "STATUS_UPDATE": break; // Server tự quản lý trạng thái, bỏ qua
                default:
                    conn.Send(new Packet { Type = "ERROR", Sender = ServerName, Payload = $"Loại gói tin không hợp lệ: {packet.Type}" });
                    break;
            }
        }

        // ---------------------------------------------------------------- phản hồi

        private static void Respond(ClientConnection conn, string requestType, string payload)
        {
            conn.Send(new Packet
            {
                Type = requestType.ToUpper() + "_RESPONSE",
                Sender = ServerName,
                Receiver = conn.Username ?? "",
                Payload = payload
            });
        }

        /// <summary>Lỗi: với yêu cầu có phản hồi thì trả *_RESPONSE "FAIL: ...", còn lại (CHAT...) trả gói ERROR.</summary>
        private static void Fail(ClientConnection conn, string requestType, string reason)
        {
            switch (requestType.ToUpper())
            {
                case "REGISTER":
                case "LOGIN":
                case "GET_HISTORY":
                case "GET_PUBLIC_KEY":
                case "GET_USERS":
                case "SET_AVATAR":
                case "CHANGE_PASSWORD":
                case "SET_RECOVERY":
                case "RESET_PASSWORD":
                    Respond(conn, requestType, "FAIL: " + reason);
                    break;
                default:
                    conn.Send(new Packet { Type = "ERROR", Sender = ServerName, Payload = reason });
                    break;
            }
        }

        // ---------------------------------------------------------------- REGISTER / LOGIN / LOGOUT

        private void HandleRegister(Packet packet, ClientConnection conn)
        {
            string username = (packet.Sender ?? "").Trim();
            RegisterRequest? req = Packet.ParsePayload<RegisterRequest>(packet.Payload ?? "");

            if (!UsernameRegex.IsMatch(username))
            {
                Fail(conn, packet.Type, "Tên đăng nhập gồm 3-20 ký tự: chữ, số hoặc dấu gạch dưới.");
                return;
            }
            if (req == null || string.IsNullOrWhiteSpace(req.PasswordHash) || req.PasswordHash.Length > 200)
            {
                Fail(conn, packet.Type, "Dữ liệu đăng ký không hợp lệ.");
                return;
            }
            if (!IsValidPublicKey(req.PublicKey))
            {
                Fail(conn, packet.Type, "Public key không hợp lệ.");
                return;
            }

            string? recovery = string.IsNullOrWhiteSpace(req.RecoveryHash) || req.RecoveryHash.Length > 200 ? null : req.RecoveryHash;
            bool regSuccess = dbManager.RegisterUser(username, req.PasswordHash, req.PublicKey, recovery);
            if (regSuccess)
            {
                Console.WriteLine($"[AUTH] Đăng ký mới: {username}");
                Respond(conn, packet.Type, "SUCCESS");
            }
            else
            {
                Fail(conn, packet.Type, "Tên đăng nhập đã tồn tại.");
            }
        }

        private static bool IsValidPublicKey(string? key)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            try
            {
                using (var rsa = RSA.Create())
                {
                    rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
                    return true;
                }
            }
            catch (Exception ex) when (ex is CryptographicException || ex is FormatException)
            {
                return false;
            }
        }

        private void HandleLogin(Packet packet, ClientConnection conn)
        {
            // Client /logout rồi đăng nhập lại trên cùng kết nối = đăng xuất phiên cũ.
            if (conn.Username != null) Logout(conn);

            string username = (packet.Sender ?? "").Trim();
            bool loginSuccess = username.Length > 0 && dbManager.ValidateUser(username, packet.Payload ?? "");
            if (!loginSuccess)
            {
                Console.WriteLine($"[AUTH] Đăng nhập thất bại: '{username}' từ {conn.Endpoint}");
                Fail(conn, packet.Type, "Sai tên đăng nhập hoặc mật khẩu.");
                return;
            }

            string canonical = dbManager.FindUser(username) ?? username;
            bool alreadyOnline;
            lock (lockObj)
            {
                alreadyOnline = onlineClients.ContainsKey(canonical);
                if (!alreadyOnline)
                {
                    onlineClients.Add(canonical, conn);
                    conn.Username = canonical;
                }
            }
            if (alreadyOnline)
            {
                Fail(conn, packet.Type, "Tài khoản đang đăng nhập ở nơi khác.");
                return;
            }

            dbManager.SetStatus(canonical, "Online");
            Console.WriteLine($"[AUTH] User '{canonical}' đã đăng nhập thành công.");
            Respond(conn, packet.Type, "SUCCESS");

            // 1) cho người mới biết ai đang online, 2) báo mọi người khác là người này vừa online
            List<string> others;
            lock (lockObj) { others = onlineClients.Keys.Where(k => !k.Equals(canonical, StringComparison.OrdinalIgnoreCase)).ToList(); }
            foreach (string other in others)
                conn.Send(StatusPacket(other, "ONLINE"));
            Broadcast(StatusPacket(canonical, "ONLINE"), canonical);
        }

        private void Logout(ClientConnection conn)
        {
            string? name = conn.Username;
            if (name == null) return;

            conn.Username = null;
            lock (lockObj)
            {
                // chỉ gỡ nếu đúng kết nối này (tránh xóa nhầm phiên đăng nhập khác của cùng tài khoản)
                if (onlineClients.TryGetValue(name, out ClientConnection? current) && ReferenceEquals(current, conn))
                    onlineClients.Remove(name);
            }
            try { dbManager.SetStatus(name, "Offline"); }
            catch (Exception ex) { Console.WriteLine($"[ERROR] Không cập nhật được Status của '{name}': {ex.Message}"); }
            Console.WriteLine($"[DISCONNECT] User '{name}' đã đăng xuất / ngắt kết nối.");
            Broadcast(StatusPacket(name, "OFFLINE"), null);
        }

        private static Packet StatusPacket(string username, string status) =>
            new Packet { Type = "STATUS_UPDATE", Sender = username, Receiver = "", Payload = status };

        /// <summary>Gửi một gói cho mọi người đang online (trừ exceptUser). Lỗi của một client không ảnh hưởng client khác.</summary>
        private void Broadcast(Packet packet, string? exceptUser)
        {
            List<KeyValuePair<string, ClientConnection>> snapshot;
            lock (lockObj) { snapshot = onlineClients.ToList(); }
            foreach (var kv in snapshot)
            {
                if (exceptUser != null && kv.Key.Equals(exceptUser, StringComparison.OrdinalIgnoreCase)) continue;
                try { kv.Value.Send(packet); }
                catch (Exception) { /* client đã rớt, luồng của nó sẽ tự dọn */ }
            }
        }

        // ---------------------------------------------------------------- CHAT / HISTORY / PUBLIC KEY

        private void HandleChat(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }
            if (string.IsNullOrWhiteSpace(packet.Payload)) return;

            // Phòng chat chung: lưu một bản (Receiver = "#all") rồi phát cho mọi người đang online.
            if (string.Equals((packet.Receiver ?? "").Trim(), PublicRoom, StringComparison.Ordinal))
            {
                Packet pub = new Packet
                {
                    Type = "CHAT",
                    Sender = conn.Username,
                    Receiver = PublicRoom,
                    Payload = packet.Payload,
                    Timestamp = DateTime.UtcNow
                };
                dbManager.SaveMessage(pub.Sender, pub.Receiver, pub.Payload, pub.Timestamp);
                Console.WriteLine($"[CHAT] Tin nhắn phòng chung từ {pub.Sender}");
                Broadcast(pub, conn.Username);
                return;
            }

            string? receiver = dbManager.FindUser((packet.Receiver ?? "").Trim());
            if (receiver == null) { Fail(conn, packet.Type, $"Người nhận '{packet.Receiver}' không tồn tại."); return; }

            // Không tin Sender/Timestamp do Client gửi: dùng danh tính của phiên đăng nhập và giờ của Server.
            Packet message = new Packet
            {
                Type = "CHAT",
                Sender = conn.Username,
                Receiver = receiver,
                Payload = packet.Payload,   // đã mã hóa từ Client, Server không đọc được
                Timestamp = DateTime.UtcNow
            };

            dbManager.SaveMessage(message.Sender, message.Receiver, message.Payload, message.Timestamp);
            Console.WriteLine($"[CHAT] Tin nhắn từ {message.Sender} gửi tới {message.Receiver}");

            // lưu cả khi người nhận offline -> xem lại qua GET_HISTORY
            ClientConnection? target;
            lock (lockObj) { onlineClients.TryGetValue(receiver, out target); }
            if (target != null)
            {
                try { target.Send(message); }
                catch (Exception) { /* người nhận vừa rớt mạng, tin đã được lưu */ }
            }
        }

        private void HandleGetHistory(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }
            string partner = (packet.Receiver ?? "").Trim();
            if (partner.Length == 0) { Fail(conn, packet.Type, "Thiếu tên người đối thoại."); return; }

            List<Packet> history = string.Equals(partner, PublicRoom, StringComparison.Ordinal)
                ? dbManager.GetPublicHistory(HistoryLimit)
                : dbManager.GetHistory(conn.Username, partner, HistoryLimit);
            Respond(conn, packet.Type, JsonSerializer.Serialize(history));
        }

        private void HandleGetPublicKey(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }
            string? key = dbManager.GetPublicKey((packet.Receiver ?? "").Trim());
            if (key == null) { Fail(conn, packet.Type, "Không tìm thấy người dùng."); return; }

            Respond(conn, packet.Type, key); // thành công: Payload chính là public key (Base64)
        }

        // ---------------------------------------------------------------- GET_USERS / TYPING / FILE_*

        /// <summary>Danh bạ: mọi tài khoản + public key + đang online hay không (để chat chung và hiển thị ai on/off).</summary>
        private void HandleGetUsers(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }

            HashSet<string> online;
            lock (lockObj) { online = new HashSet<string>(onlineClients.Keys, StringComparer.OrdinalIgnoreCase); }

            var avatars = dbManager.GetAvatars();
            var list = dbManager.GetAllUsers()
                .Select(u => new { Username = u.Username, PublicKey = u.PublicKey, Online = online.Contains(u.Username),
                                   Avatar = avatars.TryGetValue(u.Username, out int av) ? av : 0 })
                .ToList();
            Respond(conn, packet.Type, JsonSerializer.Serialize(list));
        }

        // ---------------------------------------------------------------- avatar / mật khẩu / khôi phục

        private const int MaxAvatar = 5;          // 0 = chữ cái đầu, 1..5 = 5 avatar thú cưng
        private const int MaxResetFails = 5;      // sai mã khôi phục quá 5 lần -> khóa tạm
        private static readonly TimeSpan ResetLock = TimeSpan.FromMinutes(10);
        private readonly Dictionary<string, (int Fails, DateTime First)> resetAttempts =
            new Dictionary<string, (int, DateTime)>(StringComparer.OrdinalIgnoreCase);

        private void HandleSetAvatar(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }
            if (!int.TryParse((packet.Payload ?? "").Trim(), out int a) || a < 0 || a > MaxAvatar)
            {
                Fail(conn, packet.Type, "Avatar không hợp lệ.");
                return;
            }
            dbManager.SetAvatar(conn.Username, a);
            Console.WriteLine($"[PROFILE] {conn.Username} đổi avatar -> {a}");
            Respond(conn, packet.Type, "SUCCESS");
            Broadcast(new Packet { Type = "AVATAR_UPDATE", Sender = conn.Username, Receiver = "", Payload = a.ToString() }, conn.Username);
        }

        private void HandleChangePassword(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }
            var req = Packet.ParsePayload<ChangePasswordRequest>(packet.Payload ?? "");
            if (req == null || string.IsNullOrWhiteSpace(req.NewHash) || req.NewHash.Length > 200)
            {
                Fail(conn, packet.Type, "Dữ liệu không hợp lệ.");
                return;
            }
            if (!dbManager.ChangePassword(conn.Username, req.OldHash ?? "", req.NewHash))
            {
                Console.WriteLine($"[AUTH] Đổi mật khẩu thất bại (sai mật khẩu cũ): {conn.Username}");
                Fail(conn, packet.Type, "Mật khẩu hiện tại không đúng.");
                return;
            }
            Console.WriteLine($"[AUTH] {conn.Username} đã đổi mật khẩu.");
            Respond(conn, packet.Type, "SUCCESS");
        }

        private void HandleSetRecovery(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }
            var req = Packet.ParsePayload<SetRecoveryRequest>(packet.Payload ?? "");
            if (req == null || string.IsNullOrWhiteSpace(req.RecoveryHash) || req.RecoveryHash.Length > 200)
            {
                Fail(conn, packet.Type, "Dữ liệu không hợp lệ.");
                return;
            }
            if (!dbManager.ValidateUser(conn.Username, req.PasswordHash ?? ""))
            {
                Fail(conn, packet.Type, "Mật khẩu hiện tại không đúng.");
                return;
            }
            dbManager.SetRecovery(conn.Username, req.RecoveryHash);
            Console.WriteLine($"[AUTH] {conn.Username} tạo mã khôi phục mới.");
            Respond(conn, packet.Type, "SUCCESS");
        }

        private void HandleResetPassword(Packet packet, ClientConnection conn)
        {
            string username = (packet.Sender ?? "").Trim();
            var req = Packet.ParsePayload<ResetPasswordRequest>(packet.Payload ?? "");
            if (req == null || username.Length == 0 || string.IsNullOrWhiteSpace(req.NewHash) || req.NewHash.Length > 200
                || string.IsNullOrWhiteSpace(req.RecoveryHash) || string.IsNullOrWhiteSpace(req.NewRecoveryHash) || req.NewRecoveryHash.Length > 200)
            {
                Fail(conn, packet.Type, "Dữ liệu không hợp lệ.");
                return;
            }

            lock (lockObj)
            {
                if (resetAttempts.TryGetValue(username, out var att))
                {
                    if (DateTime.UtcNow - att.First > ResetLock) resetAttempts.Remove(username);
                    else if (att.Fails >= MaxResetFails)
                    {
                        Fail(conn, packet.Type, "Nhập sai quá nhiều lần. Hãy thử lại sau 10 phút.");
                        return;
                    }
                }
            }

            if (!dbManager.ResetPassword(username, req.RecoveryHash, req.NewHash, req.NewRecoveryHash))
            {
                lock (lockObj)
                {
                    resetAttempts.TryGetValue(username, out var att);
                    resetAttempts[username] = (att.Fails + 1, att.Fails == 0 ? DateTime.UtcNow : att.First);
                }
                Console.WriteLine($"[AUTH] Đặt lại mật khẩu thất bại: '{username}' từ {conn.Endpoint}");
                Fail(conn, packet.Type, "Tên đăng nhập hoặc mã khôi phục không đúng (tài khoản cũ chưa tạo mã thì không khôi phục được).");
                return;
            }
            lock (lockObj) { resetAttempts.Remove(username); }
            Console.WriteLine($"[AUTH] '{username}' đã đặt lại mật khẩu bằng mã khôi phục.");
            Respond(conn, packet.Type, "SUCCESS");
        }

        /// <summary>"Đang nhập..." — chuyển tiếp tới người nhận (hoặc cả phòng chung), không lưu gì.</summary>
        private void HandleTyping(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) return;
            string receiver = (packet.Receiver ?? "").Trim();
            Packet note = new Packet { Type = "TYPING", Sender = conn.Username, Receiver = receiver, Timestamp = DateTime.UtcNow };

            if (string.Equals(receiver, PublicRoom, StringComparison.Ordinal))
            {
                note.Receiver = PublicRoom;
                Broadcast(note, conn.Username);
                return;
            }
            ClientConnection? target = FindOnline(receiver);
            if (target == null) return;
            note.Receiver = target.Username ?? receiver;
            try { target.Send(note); } catch (Exception) { }
        }

        private ClientConnection? FindOnline(string username)
        {
            lock (lockObj)
            {
                onlineClients.TryGetValue(username, out ClientConnection? c);
                return c;
            }
        }

        /// <summary>
        /// Chuyển tiếp tín hiệu gửi file giữa hai client (FILE_OFFER / FILE_ACCEPT / FILE_DECLINE / FILE_CANCEL).
        /// Server KHÔNG nhận nội dung file: file đi thẳng client -> client bằng giao thức TCP của bài file transfer.
        /// Với FILE_ACCEPT, server thêm trường "Host" = địa chỉ IP mà server thấy của người nhận để người gửi biết đường kết nối.
        /// </summary>
        private void HandleFileSignal(Packet packet, ClientConnection conn)
        {
            if (conn.Username == null) { Fail(conn, packet.Type, "Bạn chưa đăng nhập."); return; }
            if ((packet.Payload ?? "").Length > MaxSignalLength) { Fail(conn, packet.Type, "Gói tin quá lớn."); return; }

            JsonObject? body;
            try { body = JsonNode.Parse(packet.Payload ?? "") as JsonObject; }
            catch (JsonException) { body = null; }
            if (body == null || body["Id"] == null) { Fail(conn, packet.Type, "Dữ liệu gửi file không hợp lệ."); return; }

            string requested = (packet.Receiver ?? "").Trim();
            string? receiver = dbManager.FindUser(requested);
            ClientConnection? target = receiver == null ? null : FindOnline(receiver);
            string type = packet.Type.ToUpper();

            if (target == null)
            {
                // Người kia không online: báo lại cho người gửi bằng FILE_DECLINE để giao diện đóng yêu cầu.
                if (type == "FILE_OFFER")
                {
                    var reply = new JsonObject
                    {
                        ["Id"] = body["Id"]!.GetValue<string>(),
                        ["Reason"] = $"'{requested}' đang offline nên chưa nhận được file."
                    };
                    conn.Send(new Packet { Type = "FILE_DECLINE", Sender = receiver ?? requested, Receiver = conn.Username, Payload = reply.ToJsonString() });
                }
                return;
            }

            if (type == "FILE_ACCEPT")
                body["Host"] = ResolveHostFor(conn, target);

            Console.WriteLine($"[FILE] {type} {conn.Username} -> {target.Username}");
            try
            {
                target.Send(new Packet
                {
                    Type = type,
                    Sender = conn.Username,
                    Receiver = target.Username ?? requested,
                    Payload = body.ToJsonString(),
                    Timestamp = DateTime.UtcNow
                });
            }
            catch (Exception) { /* người nhận vừa rớt mạng */ }
        }

        /// <summary>
        /// Địa chỉ để <paramref name="viewer"/> kết nối tới <paramref name="owner"/>.
        /// Hai máy cùng LAN: IP mà server thấy. Nếu owner kết nối từ chính máy server (127.0.0.1) mà viewer ở máy khác,
        /// dùng IP LAN của máy server.
        /// </summary>
        private static string ResolveHostFor(ClientConnection owner, ClientConnection viewer)
        {
            IPAddress ownerAddr = AddressOf(owner);
            if (!IPAddress.IsLoopback(ownerAddr)) return ownerAddr.ToString();
            if (IPAddress.IsLoopback(AddressOf(viewer))) return "127.0.0.1";
            return FirstLanAddress() ?? "127.0.0.1";
        }

        private static IPAddress AddressOf(ClientConnection c)
        {
            IPAddress a = (c.Client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.Loopback;
            return a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;
        }

        private static string? FirstLanAddress()
        {
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) return ua.Address.ToString();
                }
            }
            catch (Exception) { }
            return null;
        }

        // ---------------------------------------------------------------- một kết nối TCP

        /// <summary>Gắn với mỗi TcpClient một StreamWriter + khóa ghi riêng, vì nhiều luồng có thể cùng gửi vào một client.</summary>
        private class ClientConnection
        {
            private readonly StreamWriter writer;
            private readonly object writeLock = new object();

            public TcpClient Client { get; }
            public string Endpoint { get; }
            public string? Username { get; set; }

            public ClientConnection(TcpClient client)
            {
                Client = client;
                Endpoint = client.Client.RemoteEndPoint?.ToString() ?? "?";
                writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            }

            public void Send(Packet packet)
            {
                lock (writeLock) { writer.WriteLine(packet.ToJson()); }
            }

            public void Close()
            {
                try { Client.Close(); } catch (Exception) { }
            }
        }
    }
}
