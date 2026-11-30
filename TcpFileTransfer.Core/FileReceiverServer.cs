using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace TcpFileTransfer.Core;

public sealed record ReceiveProgress(string FileName, long BytesReceived, long TotalBytes, bool Completed)
{
    public double Percent => TotalBytes == 0 ? 100.0 : BytesReceived * 100.0 / TotalBytes;
}

/// <summary>
/// Server TCP nhận file (đồng bộ, mỗi lần một client, mỗi kết nối một file).
/// Vòng lặp Accept chạy ở luồng nền để không làm treo giao diện.
/// </summary>
public sealed class FileReceiverServer : IDisposable
{
    private readonly object _lock = new();
    private Socket? _listener;
    private Socket? _activeClient;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    /// <summary>
    /// Nếu client im lặng quá lâu (kể cả khi đang tạm dừng) server sẽ bỏ phiên để không bị treo mãi.
    /// Mặc định 10 phút.
    /// </summary>
    public int ReceiveTimeoutMs { get; set; } = 10 * 60 * 1000;

    /// <summary>
    /// true = chỉ phục vụ ĐÚNG MỘT phiên rồi tự đóng cổng (dùng khi ghép vào SecureChat:
    /// người nhận mở cổng tạm sau khi bấm "Nhận", xong file là đóng). Mặc định false như bài lab gốc.
    /// </summary>
    public bool SingleSession { get; set; }

    /// <summary>true khi đang có một client kết nối và truyền dữ liệu.</summary>
    public bool ActiveSession => _activeClient is not null;

    /// <summary>
    /// true = nếu file trùng tên thì tự lưu thành "ten (1).ext" thay vì NACK.
    /// Mặc định false: giữ đúng yêu cầu bài lab (trùng tên -> NACK).
    /// </summary>
    public bool AutoRenameDuplicates { get; set; }

    public bool IsRunning => _listener is not null;
    public int LocalPort => (_listener?.LocalEndPoint as IPEndPoint)?.Port ?? 0;
    public string OutputDirectory { get; private set; } = "";

    public event Action<string>? LogMessage;
    public event Action<ReceiveProgress>? ProgressChanged;
    public event Action<string>? FileSaved;

    /// <summary>Một phiên kết thúc (true = đã nhận và xác minh xong, false = bị từ chối/lỗi/ngắt).</summary>
    public event Action<bool>? SessionFinished;

    public void Start(IPAddress address, int port, string outputDirectory)
    {
        if (IsRunning)
            throw new InvalidOperationException("Server đang chạy.");

        Directory.CreateDirectory(outputDirectory);
        OutputDirectory = Path.GetFullPath(outputDirectory);

        Socket listener = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            listener.Bind(new IPEndPoint(address, port));
            listener.Listen(5);
        }
        catch
        {
            listener.Dispose();
            throw;
        }

        _listener = listener;
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        string outDir = OutputDirectory;

        Log($"Server đang lắng nghe tại {listener.LocalEndPoint}");
        Log($"Thư mục lưu file: {outDir}");

        _loop = Task.Run(() => AcceptLoop(listener, outDir, token));
    }

    public void Stop()
    {
        if (!IsRunning) return;

        _cts?.Cancel();
        try { _listener?.Close(); } catch { /* ignore */ }
        lock (_lock)
        {
            try { _activeClient?.Close(); } catch { /* ignore */ }
        }

        try { _loop?.Wait(3000); } catch { /* ignore */ }

        _listener = null;
        _loop = null;
        Log("Server đã dừng.");
    }

    public void Dispose() => Stop();

    private void AcceptLoop(Socket listener, string outDir, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = listener.Accept();
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException ex)
            {
                Log($"Lỗi Accept: {ex.Message}");
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            lock (_lock) { _activeClient = client; }
            try
            {
                bool ok;
                using (client)
                {
                    client.ReceiveTimeout = ReceiveTimeoutMs;
                    Log($"Client kết nối: {client.RemoteEndPoint}");
                    ok = HandleClient(client, outDir);
                    Log("Phiên làm việc kết thúc.");
                }
                SessionFinished?.Invoke(ok);
            }
            finally
            {
                lock (_lock) { _activeClient = null; }
            }

            if (SingleSession)
            {
                try { listener.Close(); } catch { /* ignore */ }
                break;
            }
        }
    }

    private bool HandleClient(Socket client, string outputDirectory)
    {
        string? temporaryPath = null;
        string fileName = "";
        long fileSize = 0;

        try
        {
            Protocol.SendAll(client, new[] { Protocol.Welcome });

            byte command = Protocol.ReceiveExactly(client, 1)[0];
            if (command != Protocol.SendCommand)
                throw new InvalidDataException("Unsupported command.");

            int nameLength = BinaryPrimitives.ReadInt32BigEndian(Protocol.ReceiveExactly(client, 4));
            if (nameLength is < 1 or > 255)
                throw new InvalidDataException("Filename length must be between 1 and 255 bytes.");

            fileName = Protocol.StrictUtf8.GetString(Protocol.ReceiveExactly(client, nameLength));
            Protocol.ValidateFileName(fileName);

            fileSize = BinaryPrimitives.ReadInt64BigEndian(Protocol.ReceiveExactly(client, 8));
            if (fileSize < 0 || fileSize > Protocol.MaxFileSize)
                throw new InvalidDataException("File size is outside the allowed range (0..1 GiB).");

            string destinationPath = Path.Combine(outputDirectory, fileName);
            if (AutoRenameDuplicates)
                destinationPath = UniquePath(outputDirectory, fileName);
            else if (File.Exists(destinationPath))
                throw new IOException("A file with this name already exists.");

            temporaryPath = Path.Combine(outputDirectory, $".{Guid.NewGuid():N}.part");

            Protocol.SendAll(client, new[] { Protocol.Ready });
            Log($"Đang nhận {fileName} ({Protocol.FormatBytes(fileSize)}) ...");
            ProgressChanged?.Invoke(new ReceiveProgress(fileName, 0, fileSize, false));

            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (FileStream output = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[Protocol.ChunkSize];
                long remaining = fileSize;
                long received = 0;
                Stopwatch throttle = Stopwatch.StartNew();
                long lastTicks = 0;

                while (remaining > 0)
                {
                    int requested = (int)Math.Min(buffer.Length, remaining);
                    int count = client.Receive(buffer.AsSpan(0, requested));
                    if (count == 0)
                        throw new EndOfStreamException("Client disconnected before the full file arrived.");

                    output.Write(buffer, 0, count);
                    hash.AppendData(buffer.AsSpan(0, count));
                    remaining -= count;
                    received += count;

                    if (throttle.ElapsedTicks - lastTicks >= Stopwatch.Frequency / 20 || remaining == 0)
                    {
                        lastTicks = throttle.ElapsedTicks;
                        ProgressChanged?.Invoke(new ReceiveProgress(fileName, received, fileSize, false));
                    }
                }

                output.Flush();
            }

            byte[] senderDigest = Protocol.ReceiveExactly(client, Protocol.DigestLength);
            byte[] receiverDigest = hash.GetHashAndReset();

            if (!CryptographicOperations.FixedTimeEquals(senderDigest, receiverDigest))
                throw new InvalidDataException("SHA-256 verification failed.");

            File.Move(temporaryPath, destinationPath, overwrite: false);
            temporaryPath = null;

            Protocol.SendAll(client, new[] { Protocol.Ack });
            ProgressChanged?.Invoke(new ReceiveProgress(fileName, fileSize, fileSize, true));
            Log($"ACK — đã lưu và xác minh: {destinationPath}");
            FileSaved?.Invoke(destinationPath);
            return true;
        }
        catch (Exception ex)
        {
            Log($"Từ chối / lỗi: {ex.Message}");
            TrySendNack(client);

            if (temporaryPath is not null)
            {
                try
                {
                    if (File.Exists(temporaryPath))
                    {
                        File.Delete(temporaryPath);
                        Log("Đã xóa file tạm (.part).");
                    }
                }
                catch (IOException)
                {
                    Log("Cảnh báo: không xóa được file tạm.");
                }
            }
            return false;
        }
    }

    /// <summary>"a.txt" đã có -> "a (1).txt", "a (2).txt", ...</summary>
    private static string UniquePath(string directory, string fileName)
    {
        string path = Path.Combine(directory, fileName);
        if (!File.Exists(path)) return path;

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 1; i < 10000; i++)
        {
            path = Path.Combine(directory, $"{stem} ({i}){ext}");
            if (!File.Exists(path)) return path;
        }
        throw new IOException("Không tìm được tên file trống.");
    }

    private static void TrySendNack(Socket socket)
    {
        try { Protocol.SendAll(socket, new[] { Protocol.Nack }); }
        catch (SocketException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private void Log(string message) => LogMessage?.Invoke(message);
}
