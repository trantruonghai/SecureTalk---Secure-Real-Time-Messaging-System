using System.Text.RegularExpressions;
using System.Text.Json;
using SecureChat.Client.Models;
using SecureChat.Client.Network;
using SecureChat.Client.Security;

namespace SecureChat.Client.Services;

/// <summary>
/// Đăng ký / đăng nhập theo docs/PROTOCOL.md của Server:
///  - REGISTER: Sender = username, Payload = {"PasswordHash","PublicKey"}  -> REGISTER_RESPONSE
///  - LOGIN:    Sender = username, Payload = PasswordHash                  -> LOGIN_RESPONSE
///  - Phản hồi: Payload = "SUCCESS" hoặc "FAIL: lý do"
/// </summary>
public class AuthService
{
    private const string ServerName = "SERVER";
    private static readonly Regex UsernameRegex = new("^[A-Za-z0-9_]{3,20}$");

    private readonly ClientNetworkHandler _net;
    private readonly ClientState _state;

    public AuthService(ClientNetworkHandler net, ClientState state)
    {
        _net = net;
        _state = state;
    }

    public async Task<(bool Ok, string Message)> RegisterAsync(string username, string password)
    {
        if (!UsernameRegex.IsMatch(username))
            return (false, "Tên đăng nhập phải 3-20 ký tự gồm chữ, số hoặc dấu gạch dưới.");

        var keys = RsaCrypto.GenerateKeyPair();
        var recoveryCode = PasswordHasher.NewRecoveryCode();
        var payload = JsonSerializer.Serialize(new
        {
            PasswordHash = PasswordHasher.Hash(username, password),
            keys.PublicKey,
            RecoveryHash = PasswordHasher.HashRecovery(username, recoveryCode)
        });

        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.Register, Sender = username, Receiver = ServerName, Payload = payload
        });

        if (!IsSuccess(resp)) return (false, CleanError(resp.Payload));

        LocalKeyStore.Save(username, keys); // giữ khóa riêng trên máy này
        LastRecoveryCode = recoveryCode;
        return (true, "Đăng ký thành công. Hãy đăng nhập.");
    }

    /// <summary>Mã khôi phục vừa được tạo (sau đăng ký / đặt lại mật khẩu) - GUI hiển thị đúng một lần.</summary>
    public string? LastRecoveryCode { get; private set; }

    /// <summary>Quên mật khẩu: đặt lại bằng mã khôi phục (không cần đăng nhập). Thành công thì có mã mới trong LastRecoveryCode.</summary>
    public async Task<(bool Ok, string Message)> ResetPasswordAsync(string username, string recoveryCode, string newPassword)
    {
        if (!UsernameRegex.IsMatch(username)) return (false, "Tên đăng nhập không hợp lệ.");
        if (string.IsNullOrWhiteSpace(recoveryCode)) return (false, "Chưa nhập mã khôi phục.");
        if (newPassword.Length < 6) return (false, "Mật khẩu mới phải có ít nhất 6 ký tự.");

        var newCode = PasswordHasher.NewRecoveryCode();
        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.ResetPassword, Sender = username, Receiver = ServerName,
            Payload = JsonSerializer.Serialize(new
            {
                RecoveryHash = PasswordHasher.HashRecovery(username, recoveryCode),
                NewHash = PasswordHasher.Hash(username, newPassword),
                NewRecoveryHash = PasswordHasher.HashRecovery(username, newCode)
            })
        });
        if (!IsSuccess(resp)) return (false, CleanError(resp.Payload));
        LastRecoveryCode = newCode;
        return (true, "Đã đặt lại mật khẩu.");
    }

    /// <summary>Đổi mật khẩu (đã đăng nhập, phải nhập mật khẩu hiện tại).</summary>
    public async Task<(bool Ok, string Message)> ChangePasswordAsync(string oldPassword, string newPassword)
    {
        if (newPassword.Length < 6) return (false, "Mật khẩu mới phải có ít nhất 6 ký tự.");
        var user = _state.Username!;
        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.ChangePassword, Sender = user, Receiver = ServerName,
            Payload = JsonSerializer.Serialize(new
            {
                OldHash = PasswordHasher.Hash(user, oldPassword),
                NewHash = PasswordHasher.Hash(user, newPassword)
            })
        });
        return IsSuccess(resp) ? (true, "Đã đổi mật khẩu.") : (false, CleanError(resp.Payload));
    }

    /// <summary>Tạo mã khôi phục mới (mã cũ mất hiệu lực). Cần mật khẩu hiện tại; dùng cho tài khoản cũ chưa có mã.</summary>
    public async Task<(bool Ok, string Message)> CreateRecoveryCodeAsync(string password)
    {
        var user = _state.Username!;
        var code = PasswordHasher.NewRecoveryCode();
        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.SetRecovery, Sender = user, Receiver = ServerName,
            Payload = JsonSerializer.Serialize(new
            {
                PasswordHash = PasswordHasher.Hash(user, password),
                RecoveryHash = PasswordHasher.HashRecovery(user, code)
            })
        });
        if (!IsSuccess(resp)) return (false, CleanError(resp.Payload));
        LastRecoveryCode = code;
        return (true, "Đã tạo mã khôi phục mới.");
    }

    /// <summary>Chọn avatar (0 = chữ cái đầu, 1..5 = thú cưng); server lưu và báo cho mọi người.</summary>
    public async Task<(bool Ok, string Message)> SetAvatarAsync(int avatar)
    {
        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.SetAvatar, Sender = _state.Username!, Receiver = ServerName, Payload = avatar.ToString()
        });
        return IsSuccess(resp) ? (true, "OK") : (false, CleanError(resp.Payload));
    }

    public async Task<(bool Ok, string Message)> LoginAsync(string username, string password)
    {
        var keys = LocalKeyStore.Load(username);
        if (keys == null)
            return (false, "Không tìm thấy khóa riêng của tài khoản này trên máy (hãy đăng ký trên máy này).");

        var resp = await _net.RequestAsync(new Packet
        {
            Type = PacketType.Login, Sender = username, Receiver = ServerName,
            Payload = PasswordHasher.Hash(username, password)
        });

        if (!IsSuccess(resp)) return (false, CleanError(resp.Payload));

        _state.Username = username;
        _state.Keys = keys;
        return (true, "Đăng nhập thành công.");
    }

    private static bool IsSuccess(Packet resp) =>
        resp.Payload.StartsWith("SUCCESS", StringComparison.OrdinalIgnoreCase);

    private static string CleanError(string payload) =>
        payload.StartsWith("FAIL:", StringComparison.OrdinalIgnoreCase) ? payload[5..].Trim() : payload;
}
