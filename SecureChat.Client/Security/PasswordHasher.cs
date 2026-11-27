using System.Security.Cryptography;
using System.Text;

namespace SecureChat.Client.Security;

/// <summary>
/// Băm mật khẩu ở Client (Server chỉ nhận và lưu bản băm, không bao giờ thấy mật khẩu thô).
/// PBKDF2-SHA256, 100.000 vòng, 32 byte -> Base64 (44 ký tự, Server giới hạn 200).
/// Salt cố định theo username ("SecureChat:" + username thường) để cùng 1 tài khoản luôn ra cùng 1 bản băm
/// ở mọi máy; salt riêng cho từng tài khoản nên 2 người cùng mật khẩu vẫn có bản băm khác nhau.
/// </summary>
public static class PasswordHasher
{
    private const int Iterations = 100_000;
    private const int HashBytes = 32;

    private const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // bỏ I, O, 0, 1 cho dễ đọc

    /// <summary>Mã khôi phục ngẫu nhiên dạng XXXXX-XXXXX (10 ký tự, ~50 bit).</summary>
    public static string NewRecoveryCode()
    {
        var chars = new char[10];
        for (int i = 0; i < chars.Length; i++) chars[i] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
        return new string(chars, 0, 5) + "-" + new string(chars, 5, 5);
    }

    /// <summary>Băm mã khôi phục (bỏ dấu gạch/khoảng trắng, không phân biệt hoa thường) - server chỉ lưu bản băm.</summary>
    public static string HashRecovery(string username, string code)
    {
        var norm = new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var salt = Encoding.UTF8.GetBytes("SecureChat:recovery:" + username.Trim().ToLowerInvariant());
        return Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(norm), salt, Iterations, HashAlgorithmName.SHA256, HashBytes));
    }

    public static string Hash(string username, string password)
    {
        var salt = Encoding.UTF8.GetBytes("SecureChat:" + username.Trim().ToLowerInvariant());
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return Convert.ToBase64String(hash);
    }
}
