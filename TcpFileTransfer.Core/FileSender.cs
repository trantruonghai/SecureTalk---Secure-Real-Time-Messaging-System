using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace TcpFileTransfer.Core;

public enum TransferOutcome { Success, Rejected, Cancelled, Failed }

public sealed record TransferResult(TransferOutcome Outcome, string Message);

public sealed record TransferProgress(
    long BytesTransferred,
    long TotalBytes,
    double BytesPerSecond,
    TimeSpan? Remaining,
    bool IsPaused)
{
    /// <summary>Phần trăm 0..100. File rỗng (0 byte) tính là 100%.</summary>
    public double Percent => TotalBytes == 0 ? 100.0 : BytesTransferred * 100.0 / TotalBytes;
}

/// <summary>
/// Gửi một file qua TCP theo giao thức của bài lab, có hỗ trợ Pause / Resume / Cancel.
/// Mỗi đối tượng chỉ dùng cho MỘT lần gửi. Hàm <see cref="Send"/> chạy đồng bộ (blocking),
/// nên giao diện phải gọi nó trong Task.Run.
/// </summary>
public sealed class FileSender
{
    private readonly ManualResetEventSlim _runGate = new(initialState: true); // set = đang chạy, reset = tạm dừng
    private readonly CancellationTokenSource _cts = new();
    private volatile Socket? _socket;
    private volatile int _delayPerChunkMs;

    /// <summary>Độ trễ nhân tạo sau mỗi chunk (ms) để dễ quan sát progress / pause khi demo. 0 = tắt.</summary>
    public int DelayPerChunkMs
    {
        get => _delayPerChunkMs;
        set => _delayPerChunkMs = Math.Max(0, value);
    }

    public bool IsPaused => !_runGate.IsSet;
    public bool IsCancelled => _cts.IsCancellationRequested;

    public event Action<TransferProgress>? ProgressChanged;
    public event Action<string>? LogMessage;

    /// <summary>Yêu cầu tạm dừng. Việc gửi dừng lại ở ranh giới chunk kế tiếp; kết nối TCP vẫn mở.</summary>
    public void Pause()
    {
        if (!_cts.IsCancellationRequested)
            _runGate.Reset();
    }

    /// <summary>Tiếp tục gửi từ đúng vị trí đã dừng.</summary>
    public void Resume() => _runGate.Set();

    /// <summary>Hủy: đóng socket (server sẽ xóa file .part) và đánh thức luồng đang chờ.</summary>
    public void Cancel()
    {
        _cts.Cancel();
        _runGate.Set();
        try { _socket?.Close(); } catch { /* ignore */ }
    }

    public TransferResult Send(string host, int port, string filePath)
    {
        CancellationToken token = _cts.Token;
        try
        {
            filePath = Path.GetFullPath(filePath);
            if (!File.Exists(filePath))
                return Fail($"Không tìm thấy file: {filePath}");

            using FileStream input = new(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                Protocol.ChunkSize, FileOptions.SequentialScan);
            long fileSize = input.Length;
            if (fileSize > Protocol.MaxFileSize)
                return Fail("File vượt quá giới hạn 1 GiB.");

            string fileName = Path.GetFileName(filePath);
            byte[] nameBytes = Encoding.UTF8.GetBytes(fileName);
            if (nameBytes.Length is < 1 or > 255)
                return Fail("Tên file phải dài 1..255 byte (UTF-8).");

            using Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            _socket = socket;
            token.ThrowIfCancellationRequested();

            Log($"Đang kết nối tới {host}:{port} ...");
            socket.Connect(host, port);
            Log("Đã kết nối.");

            byte welcome = Protocol.ReceiveExactly(socket, 1)[0];
            if (welcome != Protocol.Welcome)
                return Fail($"Lời chào không hợp lệ từ server: 0x{welcome:X2}");
            Log("Nhận WELCOME (0x10).");

            // --- Metadata: SEND | NameLength(4, big-endian) | Name(UTF-8) | FileSize(8, big-endian)
            byte[] header = new byte[1 + 4 + nameBytes.Length + 8];
            header[0] = Protocol.SendCommand;
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1, 4), nameBytes.Length);
            nameBytes.CopyTo(header, 5);
            BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(5 + nameBytes.Length, 8), fileSize);
            Protocol.SendAll(socket, header);
            Log($"Đã gửi metadata: {fileName} ({Protocol.FormatBytes(fileSize)}).");

            byte response = Protocol.ReceiveExactly(socket, 1)[0];
            if (response == Protocol.Nack)
                return new TransferResult(TransferOutcome.Rejected,
                    "Server từ chối (NACK) trước khi nhận dữ liệu — tên file không hợp lệ hoặc file đã tồn tại trên server.");
            if (response != Protocol.Ready)
                return Fail($"Phản hồi không mong đợi: 0x{response:X2}");
            Log("Server READY (0x11). Bắt đầu gửi nội dung file.");

            // --- Nội dung file theo từng chunk, có thể tạm dừng giữa các chunk
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[Protocol.ChunkSize];
            long sent = 0;
            Stopwatch active = Stopwatch.StartNew(); // chỉ tính thời gian KHÔNG bị tạm dừng
            long lastReportTicks = 0;
            Report(sent, fileSize, active, false);

            while (sent < fileSize)
            {
                token.ThrowIfCancellationRequested();

                if (!_runGate.IsSet)
                {
                    active.Stop();
                    Report(sent, fileSize, active, true);
                    Log($"Đã TẠM DỪNG tại {sent}/{fileSize} byte ({Percent(sent, fileSize):0.0}%).");
                    _runGate.Wait(token);
                    token.ThrowIfCancellationRequested();
                    active.Start();
                    Log("TIẾP TỤC gửi.");
                }

                int toRead = (int)Math.Min(buffer.Length, fileSize - sent);
                int count = input.Read(buffer, 0, toRead);
                if (count <= 0)
                    return Fail("File bị thay đổi (ngắn đi) trong lúc đang gửi.");

                Protocol.SendAll(socket, buffer.AsSpan(0, count));
                hash.AppendData(buffer.AsSpan(0, count));
                sent += count;

                if (active.ElapsedTicks - lastReportTicks >= Stopwatch.Frequency / 20 || sent == fileSize)
                {
                    lastReportTicks = active.ElapsedTicks;
                    Report(sent, fileSize, active, false);
                }

                int delay = _delayPerChunkMs;
                if (delay > 0)
                    token.WaitHandle.WaitOne(delay);
            }

            Report(sent, fileSize, active, false);

            // --- SHA-256 (32 byte thô) rồi chờ kết quả ACK/NACK
            byte[] digest = hash.GetHashAndReset();
            Protocol.SendAll(socket, digest);
            Log("Đã gửi SHA-256. Đang chờ server xác minh ...");

            byte result = Protocol.ReceiveExactly(socket, 1)[0];
            if (result == Protocol.Ack)
            {
                Log("ACK (0x12) — server đã xác minh và lưu file.");
                return new TransferResult(TransferOutcome.Success, "Gửi thành công — server đã xác minh SHA-256 (ACK).");
            }
            if (result == Protocol.Nack)
                return new TransferResult(TransferOutcome.Rejected, "Server từ chối (NACK) — SHA-256 không khớp hoặc lỗi khi lưu file.");
            return Fail($"Phản hồi không mong đợi: 0x{result:X2}");
        }
        catch (OperationCanceledException)
        {
            return Cancelled();
        }
        catch (Exception) when (_cts.IsCancellationRequested)
        {
            // Hủy bằng cách đóng socket -> các lệnh socket ném SocketException/ObjectDisposedException
            return Cancelled();
        }
        catch (EndOfStreamException)
        {
            return Fail("Server đã đóng kết nối đột ngột (có thể server đã từ chối hoặc bị tắt).");
        }
        catch (SocketException ex)
        {
            return Fail($"Lỗi mạng: {ex.Message}");
        }
        catch (IOException ex)
        {
            return Fail($"Lỗi I/O: {ex.Message}");
        }
        catch (Exception ex)
        {
            return Fail($"Lỗi: {ex.Message}");
        }
        finally
        {
            _socket = null;
        }
    }

    private TransferResult Cancelled()
    {
        Log("Đã HỦY truyền file. Server sẽ xóa file tạm (.part).");
        return new TransferResult(TransferOutcome.Cancelled, "Đã hủy truyền file.");
    }

    private TransferResult Fail(string message)
    {
        Log(message);
        return new TransferResult(TransferOutcome.Failed, message);
    }

    private void Log(string message) => LogMessage?.Invoke(message);

    private static double Percent(long done, long total) => total == 0 ? 100.0 : done * 100.0 / total;

    private void Report(long sent, long total, Stopwatch active, bool paused)
    {
        double seconds = active.Elapsed.TotalSeconds;
        double speed = seconds > 0.001 ? sent / seconds : 0;
        TimeSpan? remaining = speed > 1 && sent < total ? TimeSpan.FromSeconds((total - sent) / speed) : null;
        ProgressChanged?.Invoke(new TransferProgress(sent, total, speed, remaining, paused));
    }
}
