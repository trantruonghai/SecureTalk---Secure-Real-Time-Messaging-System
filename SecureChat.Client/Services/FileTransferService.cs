using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using SecureChat.Client.Models;
using SecureChat.Client.Network;
using TcpFileTransfer.Core;

namespace SecureChat.Client.Services;

public enum OutgoingState { WaitingForAnswer, Sending, Done, Declined, Cancelled, Failed, Expired }

public sealed record FileOffer(string Id, string Peer, string FileName, long Size);

public sealed record TransferInfo(string Id, bool Incoming, long Done, long Total, double BytesPerSecond, TimeSpan? Remaining, bool Paused)
{
    public double Percent => Total == 0 ? 100.0 : Done * 100.0 / Total;
}

/// <summary>
/// Gửi file giữa hai client, ghép từ bài TCP File Transfer (TcpFileTransfer.Core):
///  1. Người gửi gửi FILE_OFFER (tên + dung lượng) qua server chat; server chuyển cho người nhận.
///  2. Người nhận bấm Nhận: mở MỘT cổng tạm (FileReceiverServer, 1 phiên) rồi gửi FILE_ACCEPT {Id, Port};
///     server thêm Host (IP của người nhận) và chuyển lại cho người gửi.
///  3. Người gửi kết nối thẳng tới Host:Port và gửi file bằng FileSender (chunk 64 KiB, SHA-256, Pause/Resume/Cancel).
/// File KHÔNG đi qua server chat. Cổng tạm tự đóng khi xong file hoặc sau <see cref="AcceptWaitSeconds"/> giây không ai kết nối.
/// </summary>
public sealed class FileTransferService : IDisposable
{
    public int OfferWaitSeconds { get; set; } = 90;
    public int AcceptWaitSeconds { get; set; } = 90;

    private sealed class Outgoing
    {
        public required string Id, Peer, Path, FileName;
        public long Size;
        public FileSender? Sender;
        public bool CancelRequested;
        public CancellationTokenSource Wait = new();
    }

    private sealed class Incoming
    {
        public required FileOffer Offer;
        public FileReceiverServer? Server;
        public bool Finished;
        public string? SavedPath;
        public CancellationTokenSource Wait = new();
        public Stopwatch Clock = new();
    }

    private readonly ClientNetworkHandler _net;
    private readonly ClientState _state;
    private readonly Dictionary<string, Outgoing> _out = new();
    private readonly Dictionary<string, Incoming> _in = new();
    private readonly object _lock = new();

    /// <summary>Có người muốn gửi file cho mình.</summary>
    public event Action<FileOffer>? OfferReceived;
    /// <summary>Trạng thái một lần gửi đi (id, trạng thái, thông điệp).</summary>
    public event Action<string, OutgoingState, string>? OutgoingChanged;
    /// <summary>Tiến độ (cả gửi lẫn nhận).</summary>
    public event Action<TransferInfo>? Progress;
    /// <summary>Một file đến đã xong hoặc thất bại: (id, ok, thông điệp, đường dẫn file đã lưu).</summary>
    public event Action<string, bool, string, string?>? IncomingFinished;
    /// <summary>Người gửi huỷ lời đề nghị trước khi mình nhận.</summary>
    public event Action<string>? OfferWithdrawn;

    public FileTransferService(ClientNetworkHandler net, ClientState state)
    {
        _net = net;
        _state = state;
        _net.PacketReceived += OnPacket;
    }

    // ============================================================ người gửi

    /// <summary>Gửi lời đề nghị gửi file. Ném lỗi nếu file không hợp lệ. Trả về mã giao dịch.</summary>
    public async Task<FileOffer> SendOfferAsync(string peer, string filePath)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) throw new FileNotFoundException("Không tìm thấy file.", filePath);
        if (info.Length > Protocol.MaxFileSize) throw new InvalidOperationException("File vượt quá giới hạn 1 GiB.");

        var t = new Outgoing
        {
            Id = Guid.NewGuid().ToString("N")[..10], Peer = peer, Path = info.FullName,
            FileName = info.Name, Size = info.Length
        };
        lock (_lock) _out[t.Id] = t;

        var body = new JsonObject { ["Id"] = t.Id, ["FileName"] = t.FileName, ["Size"] = t.Size };
        try
        {
            await _net.SendAsync(new Packet
            {
                Type = PacketType.FileOffer, Sender = _state.Username!, Receiver = peer, Payload = body.ToJsonString()
            });
        }
        catch
        {
            lock (_lock) _out.Remove(t.Id);
            throw;
        }

        _ = ExpireOfferAsync(t);
        return new FileOffer(t.Id, peer, t.FileName, t.Size);
    }

    private async Task ExpireOfferAsync(Outgoing t)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(OfferWaitSeconds), t.Wait.Token); }
        catch (OperationCanceledException) { return; }

        bool expired;
        lock (_lock) expired = _out.ContainsKey(t.Id) && t.Sender == null && !t.CancelRequested;
        if (!expired) return;

        lock (_lock) _out.Remove(t.Id);
        await SignalAsync(PacketType.FileCancel, t.Peer, t.Id);
        OutgoingChanged?.Invoke(t.Id, OutgoingState.Expired, $"{t.Peer} không trả lời.");
    }

    /// <summary>Người gửi huỷ: trước khi được nhận thì rút lời đề nghị, đang gửi thì ngắt kết nối.</summary>
    public async Task CancelOutgoingAsync(string id)
    {
        Outgoing? t;
        lock (_lock) _out.TryGetValue(id, out t);
        if (t == null) return;

        t.CancelRequested = true;
        t.Wait.Cancel();
        if (t.Sender != null) { t.Sender.Cancel(); return; } // kết quả báo qua OutgoingChanged khi Send() thoát

        lock (_lock) _out.Remove(id);
        await SignalAsync(PacketType.FileCancel, t.Peer, id);
        OutgoingChanged?.Invoke(id, OutgoingState.Cancelled, "Bạn đã hủy.");
    }

    public void Pause(string id) { lock (_lock) { if (_out.TryGetValue(id, out var t)) t.Sender?.Pause(); } }
    public void Resume(string id) { lock (_lock) { if (_out.TryGetValue(id, out var t)) t.Sender?.Resume(); } }

    private void StartSending(Outgoing t, string host, int port)
    {
        var sender = new FileSender();
        t.Sender = sender;
        t.Wait.Cancel();
        OutgoingChanged?.Invoke(t.Id, OutgoingState.Sending, $"Đang gửi tới {t.Peer}...");

        sender.ProgressChanged += p => Progress?.Invoke(
            new TransferInfo(t.Id, false, p.BytesTransferred, p.TotalBytes, p.BytesPerSecond, p.Remaining, p.IsPaused));

        _ = Task.Run(() =>
        {
            var result = sender.Send(host, port, t.Path);
            lock (_lock) _out.Remove(t.Id);
            var state = result.Outcome switch
            {
                TransferOutcome.Success => OutgoingState.Done,
                TransferOutcome.Cancelled => OutgoingState.Cancelled,
                _ => OutgoingState.Failed
            };
            OutgoingChanged?.Invoke(t.Id, state, result.Message);
        });
    }

    // ============================================================ người nhận

    /// <summary>Đồng ý nhận: mở cổng tạm, báo cổng cho người gửi.</summary>
    public async Task AcceptAsync(string id, string saveDirectory)
    {
        Incoming? inc;
        lock (_lock) _in.TryGetValue(id, out inc);
        if (inc == null || inc.Server != null) return;

        var server = new FileReceiverServer { SingleSession = true, AutoRenameDuplicates = true };
        inc.Server = server;
        server.ProgressChanged += p =>
        {
            if (!inc.Clock.IsRunning) inc.Clock.Start();
            double secs = inc.Clock.Elapsed.TotalSeconds;
            double speed = secs > 0.2 ? p.BytesReceived / secs : 0;
            TimeSpan? remaining = speed > 1 && p.BytesReceived < p.TotalBytes
                ? TimeSpan.FromSeconds((p.TotalBytes - p.BytesReceived) / speed) : null;
            Progress?.Invoke(new TransferInfo(id, true, p.BytesReceived, p.TotalBytes, speed, remaining, false));
        };
        server.FileSaved += path => inc.SavedPath = path;
        server.SessionFinished += ok =>
        {
            inc.Finished = true;
            inc.Wait.Cancel();
            _ = Task.Run(() => CloseIncoming(id));
            IncomingFinished?.Invoke(id, ok,
                ok ? "Đã nhận và xác minh SHA-256." : "Nhận file thất bại hoặc bị hủy.", ok ? inc.SavedPath : null);
        };

        try
        {
            server.Start(IPAddress.Any, 0, saveDirectory);
        }
        catch (Exception ex)
        {
            CloseIncoming(id);
            IncomingFinished?.Invoke(id, false, "Không mở được cổng nhận file: " + ex.Message, null);
            await SignalAsync(PacketType.FileDecline, inc.Offer.Peer, id, "Người nhận không mở được cổng.");
            return;
        }

        var body = new JsonObject { ["Id"] = id, ["Port"] = server.LocalPort };
        await _net.SendAsync(new Packet
        {
            Type = PacketType.FileAccept, Sender = _state.Username!, Receiver = inc.Offer.Peer, Payload = body.ToJsonString()
        });

        _ = ExpireIncomingAsync(id, inc);
    }

    private async Task ExpireIncomingAsync(string id, Incoming inc)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(AcceptWaitSeconds), inc.Wait.Token); }
        catch (OperationCanceledException) { return; }

        // Chỉ đóng nếu chưa có ai kết nối (phiên đang chạy sẽ tự kết thúc và hủy Wait).
        if (inc.Finished) return;
        if (inc.Server != null && inc.Server.IsRunning && inc.Server.ActiveSession) return;
        CloseIncoming(id);
        IncomingFinished?.Invoke(id, false, "Hết thời gian chờ người gửi kết nối.", null);
    }

    public async Task DeclineAsync(string id, string reason = "Người nhận từ chối.")
    {
        Incoming? inc;
        lock (_lock) { _in.TryGetValue(id, out inc); _in.Remove(id); }
        if (inc == null) return;
        await SignalAsync(PacketType.FileDecline, inc.Offer.Peer, id, reason);
    }

    /// <summary>Người nhận huỷ giữa chừng: đóng cổng, người gửi sẽ thấy lỗi kết nối.</summary>
    public void CancelIncoming(string id) => CloseIncoming(id);

    private void CloseIncoming(string id)
    {
        Incoming? inc;
        lock (_lock) { _in.TryGetValue(id, out inc); _in.Remove(id); }
        if (inc == null) return;
        inc.Wait.Cancel();
        try { inc.Server?.Stop(); } catch { /* ignore */ }
    }

    // ============================================================ gói tin từ server

    private void OnPacket(Packet p)
    {
        switch (p.Type)
        {
            case PacketType.FileOffer: OnOffer(p); break;
            case PacketType.FileAccept: OnAccept(p); break;
            case PacketType.FileDecline: OnDecline(p); break;
            case PacketType.FileCancel: OnCancel(p); break;
        }
    }

    private static JsonObject? Body(Packet p)
    {
        try { return JsonNode.Parse(p.Payload) as JsonObject; } catch (JsonException) { return null; }
    }

    private void OnOffer(Packet p)
    {
        var b = Body(p);
        string? id = b?["Id"]?.GetValue<string>();
        string? name = b?["FileName"]?.GetValue<string>();
        long size = b?["Size"]?.GetValue<long>() ?? -1;
        if (id == null || name == null || size < 0) return;

        try { Protocol.ValidateFileName(name); }
        catch (InvalidDataException) { _ = SignalAsync(PacketType.FileDecline, p.Sender, id, "Tên file không an toàn."); return; }

        var offer = new FileOffer(id, p.Sender, name, size);
        lock (_lock) _in[id] = new Incoming { Offer = offer };
        OfferReceived?.Invoke(offer);
    }

    private void OnAccept(Packet p)
    {
        var b = Body(p);
        string? id = b?["Id"]?.GetValue<string>();
        string? host = b?["Host"]?.GetValue<string>();
        int port = b?["Port"]?.GetValue<int>() ?? 0;
        if (id == null || host == null || port <= 0) return;

        Outgoing? t;
        lock (_lock) _out.TryGetValue(id, out t);
        if (t == null || t.Sender != null || t.CancelRequested) return;
        StartSending(t, host, port);
    }

    private void OnDecline(Packet p)
    {
        var b = Body(p);
        string? id = b?["Id"]?.GetValue<string>();
        if (id == null) return;
        Outgoing? t;
        lock (_lock) { _out.TryGetValue(id, out t); _out.Remove(id); }
        if (t == null) return;
        t.Wait.Cancel();
        OutgoingChanged?.Invoke(id, OutgoingState.Declined, b?["Reason"]?.GetValue<string>() ?? "Bị từ chối.");
    }

    private void OnCancel(Packet p)
    {
        var b = Body(p);
        string? id = b?["Id"]?.GetValue<string>();
        if (id == null) return;
        Incoming? inc;
        lock (_lock) _in.TryGetValue(id, out inc);
        if (inc == null || inc.Server != null) return; // đã nhận thì để phiên TCP tự xử lý
        lock (_lock) _in.Remove(id);
        OfferWithdrawn?.Invoke(id);
    }

    private async Task SignalAsync(string type, string to, string id, string? reason = null)
    {
        var body = new JsonObject { ["Id"] = id };
        if (reason != null) body["Reason"] = reason;
        try
        {
            await _net.SendAsync(new Packet { Type = type, Sender = _state.Username ?? "", Receiver = to, Payload = body.ToJsonString() });
        }
        catch (IOException) { }
    }

    public void Dispose()
    {
        _net.PacketReceived -= OnPacket;
        List<Outgoing> outs; List<string> ins;
        lock (_lock) { outs = _out.Values.ToList(); ins = _in.Keys.ToList(); }
        foreach (var o in outs) { o.Wait.Cancel(); o.Sender?.Cancel(); }
        foreach (var id in ins) CloseIncoming(id);
    }
}
