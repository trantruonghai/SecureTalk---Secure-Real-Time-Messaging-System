using System.Security.Cryptography;
using System.Text.Json;
using SecureChat.Client.Models;
using SecureChat.Client.Network;
using SecureChat.Client.Security;

namespace SecureChat.Client.Services;

/// <summary>Một dòng trong danh bạ do server trả về.</summary>
public record UserInfo(string Username, string PublicKey, bool Online, int Avatar = 0);

/// <summary>
/// Gửi/nhận tin nhắn mã hóa, lịch sử chat và trạng thái online/offline (theo docs/PROTOCOL.md của Server).
///  - Gửi: GET_PUBLIC_KEY (người nhận) -> MessageCipher.Encrypt(text, keyNgườiNhận, keyCủaMình) -> CHAT.
///    Mã hóa cho cả hai để người gửi cũng đọc lại được lịch sử.
///  - GET_HISTORY: Payload = mảng JSON các gói CHAT (bản mã), hoặc "FAIL: ...".
///  - STATUS_UPDATE: Sender = username, Payload = ONLINE | OFFLINE.
///  - ERROR: Server báo lỗi cho các gói không có phản hồi (vd CHAT).
/// </summary>
public class ChatService
{
    private readonly ClientNetworkHandler _net;
    private readonly ClientState _state;
    private readonly Dictionary<string, string> _publicKeys = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string, string, DateTime>? MessageReceived;   // sender, text, time
    public event Action<string, bool>? StatusChanged;                 // user, isOnline
    public event Action<string, int>? AvatarChanged;                  // user, số avatar
    public event Action<string>? ErrorReceived;                       // nội dung lỗi từ Server
    public event Action<string, string, DateTime>? PublicMessageReceived; // phòng chung: sender, text, time
    public event Action<string, string>? TypingReceived;             // sender, receiver ("#all" hoặc tên mình)

    private readonly SemaphoreSlim _usersLock = new(1, 1);
    private List<UserInfo> _users = new();
    private DateTime _usersFetchedAt = DateTime.MinValue;

    public ChatService(ClientNetworkHandler net, ClientState state)
    {
        _net = net;
        _state = state;
        _net.PacketReceived += OnPacket;
    }

    private void OnPacket(Packet p)
    {
        switch (p.Type)
        {
            case PacketType.Chat:
                var (text, _) = TryDecrypt(p.Payload);
                if (p.Receiver == PacketType.PublicRoom)
                    PublicMessageReceived?.Invoke(p.Sender, text, p.Timestamp);
                else
                    MessageReceived?.Invoke(p.Sender, text, p.Timestamp);
                break;

            case PacketType.Typing:
                TypingReceived?.Invoke(p.Sender, p.Receiver);
                break;

            case PacketType.StatusUpdate:
                bool online = p.Payload.Equals("ONLINE", StringComparison.OrdinalIgnoreCase);
                _state.Online[p.Sender] = online;
                StatusChanged?.Invoke(p.Sender, online);
                break;

            case PacketType.AvatarUpdate:
                if (int.TryParse(p.Payload, out var av)) AvatarChanged?.Invoke(p.Sender, av);
                break;

            case PacketType.Error:
                ErrorReceived?.Invoke(p.Payload);
                break;
        }
    }

    /// <summary>Mã hóa tin cho người nhận (và cho chính mình) rồi gửi gói CHAT.</summary>
    public async Task SendChatAsync(string to, string text)
    {
        var theirKey = await GetPublicKeyAsync(to);
        var envelope = MessageCipher.Encrypt(text, theirKey, _state.Keys!.PublicKey);

        await _net.SendAsync(new Packet
        {
            Type = PacketType.Chat, Sender = _state.Username!, Receiver = to, Payload = envelope
        });
    }

    // ---------------------------------------------------------------- danh bạ + phòng chung

    /// <summary>Mọi tài khoản + trạng thái online. Kết quả được nhớ 3 giây để nhiều lời gọi liên tiếp không dồn lên server.</summary>
    public async Task<List<UserInfo>> GetUsersAsync(bool force = false)
    {
        await _usersLock.WaitAsync();
        try
        {
            if (!force && (DateTime.UtcNow - _usersFetchedAt).TotalSeconds < 3) return _users;

            var resp = await _net.RequestAsync(new Packet { Type = PacketType.GetUsers, Sender = _state.Username! });
            ThrowIfFail(resp.Payload);

            _users = JsonSerializer.Deserialize<List<UserInfo>>(resp.Payload,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            _usersFetchedAt = DateTime.UtcNow;
            foreach (var u in _users) _publicKeys[u.Username] = u.PublicKey;
            return _users;
        }
        finally { _usersLock.Release(); }
    }

    /// <summary>
    /// Gửi vào phòng chung: mã hóa một lần bằng AES, khóa AES được bọc RSA cho TẤT CẢ tài khoản đang có
    /// (người đăng ký sau đó sẽ không đọc được tin cũ - đúng bản chất mã hóa đầu cuối).
    /// </summary>
    public async Task SendPublicAsync(string text)
    {
        var users = await GetUsersAsync(force: true);
        var keys = users.Select(u => u.PublicKey).Append(_state.Keys!.PublicKey).Distinct().ToArray();
        var envelope = MessageCipher.Encrypt(text, keys);

        await _net.SendAsync(new Packet
        {
            Type = PacketType.Chat, Sender = _state.Username!, Receiver = PacketType.PublicRoom, Payload = envelope
        });
    }

    /// <summary>Lịch sử phòng chung; tin không giải mã được (gửi trước khi mình đăng ký) bị bỏ qua.</summary>
    public async Task<List<HistoryItem>> GetPublicHistoryAsync()
    {
        var all = await GetHistoryAsync(PacketType.PublicRoom);
        return all.Where(h => h.Decrypted).ToList();
    }

    /// <summary>Báo "đang nhập..." (partner = tên người hoặc "#all"). Lỗi mạng thì bỏ qua.</summary>
    public async Task SendTypingAsync(string partner)
    {
        try
        {
            await _net.SendAsync(new Packet { Type = PacketType.Typing, Sender = _state.Username!, Receiver = partner });
        }
        catch (IOException) { }
    }

    private async Task<string> GetPublicKeyAsync(string user)
    {
        if (_publicKeys.TryGetValue(user, out var cached)) return cached;

        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.GetPublicKey, Sender = _state.Username!, Receiver = user
        });
        ThrowIfFail(resp.Payload);

        _publicKeys[user] = resp.Payload;
        return resp.Payload;
    }

    public async Task<List<HistoryItem>> GetHistoryAsync(string partner)
    {
        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.GetHistory, Sender = _state.Username!, Receiver = partner
        });
        ThrowIfFail(resp.Payload);

        var packets = JsonSerializer.Deserialize<List<Packet>>(resp.Payload,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();

        return packets
            .OrderBy(p => p.Timestamp)
            .Select(p =>
            {
                var (text, ok) = TryDecrypt(p.Payload);
                return new HistoryItem(p.Sender, p.Receiver, text, p.Timestamp, ok);
            })
            .ToList();
    }

    /// <summary>Báo Server đánh dấu OFFLINE; lỗi mạng thì bỏ qua (Server tự phát hiện khi socket đóng).</summary>
    public async Task LogoutAsync()
    {
        try
        {
            await _net.SendAsync(new Packet { Type = PacketType.Logout, Sender = _state.Username ?? "" });
        }
        catch (IOException) { }
        _publicKeys.Clear();
    }

    private static void ThrowIfFail(string payload)
    {
        if (payload.StartsWith("FAIL:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(payload[5..].Trim());
    }

    /// <summary>Giải mã bằng khóa riêng của mình; lỗi thì trả thông báo thay vì làm app crash.</summary>
    private (string Text, bool Ok) TryDecrypt(string payload)
    {
        try
        {
            return (MessageCipher.Decrypt(payload, _state.Keys!.PrivateKey), true);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return ("[không giải mã được]", false);
        }
    }
}
