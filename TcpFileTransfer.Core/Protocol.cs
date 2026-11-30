using System.Net.Sockets;
using System.Text;

namespace TcpFileTransfer.Core;

/// <summary>Hằng số giao thức + hàm tiện ích dùng chung cho client và server.</summary>
public static class Protocol
{
    public const byte Welcome = 0x10;
    public const byte SendCommand = 0x01;
    public const byte Ready = 0x11;
    public const byte Ack = 0x12;
    public const byte Nack = 0x13;

    public const long MaxFileSize = 1024L * 1024 * 1024; // 1 GiB
    public const int ChunkSize = 64 * 1024;              // 64 KiB
    public const int DigestLength = 32;                  // SHA-256

    /// <summary>Gửi trọn vẹn toàn bộ dữ liệu (Send có thể gửi ít hơn yêu cầu).</summary>
    public static void SendAll(Socket socket, ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            int sent = socket.Send(data);
            if (sent <= 0)
                throw new IOException("Socket send failed.");
            data = data[sent..];
        }
    }

    /// <summary>Đọc đúng <paramref name="count"/> byte (Receive có thể trả về ít hơn).</summary>
    public static byte[] ReceiveExactly(Socket socket, int count)
    {
        byte[] result = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int received = socket.Receive(result.AsSpan(offset));
            if (received == 0)
                throw new EndOfStreamException("The peer closed the connection unexpectedly.");
            offset += received;
        }
        return result;
    }

    public static void ValidateFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName is "." or ".." ||
            fileName.Contains('/') ||
            fileName.Contains('\\') ||
            fileName != Path.GetFileName(fileName) ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidDataException("Unsupported or unsafe filename.");
        }
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KiB", "MiB", "GiB" };
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.##} {units[unit]}";
    }

    public static string FormatDuration(TimeSpan? span)
    {
        if (span is null) return "--:--";
        TimeSpan s = span.Value;
        return s.TotalHours >= 1
            ? $"{(int)s.TotalHours}:{s.Minutes:00}:{s.Seconds:00}"
            : $"{s.Minutes:00}:{s.Seconds:00}";
    }

    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);
}
