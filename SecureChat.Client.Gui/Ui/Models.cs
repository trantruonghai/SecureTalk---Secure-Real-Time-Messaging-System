using System;
using System.Collections.Generic;

namespace SecureChat.Client.Gui.Ui
{
    public abstract class ChatEntry
    {
        // bộ nhớ đệm bố cục do MessageView điền
        internal int Top, Height, ContentY, ContentH;
        internal string? DayLabel;       // != null -> vẽ vạch ngày phía trên
        internal bool Grouped;            // cùng người gửi, gửi liền nhau
    }

    public sealed class TextEntry : ChatEntry
    {
        public string Sender = "";
        public string Text = "";
        public DateTime Time;           // giờ địa phương
        public bool Mine;
        public bool Ok = true;          // false = không giải mã được
        public int Delivery;            // chỉ cho tin của mình: 0 = đang gửi, 1 = ✓ đã lên server, 2 = ✓✓ đã chuyển tới máy đối phương
        internal int CachedWidth = -1; internal int TextW, TextH, BubbleW;
        internal bool ShowSender;
    }

    public sealed class NoteEntry : ChatEntry
    {
        public string Text = "";
        public bool Error;
    }

    public sealed class CardButton
    {
        public string Action = "";
        public string Label = "";
        public bool Primary;
        public CardButton(string action, string label, bool primary = false) { Action = action; Label = label; Primary = primary; }
    }

    /// <summary>Thẻ gửi/nhận file trong dòng chat. Trạng thái do MainForm cập nhật, MessageView chỉ vẽ.</summary>
    public sealed class FileEntry : ChatEntry
    {
        public string Id = "";
        public bool Mine;               // true = mình gửi
        public string Peer = "";
        public string FileName = "";
        public long Size;
        public string Status = "";
        public double Progress = -1;    // 0..1, âm = không hiện thanh
        public bool Failed, Finished;
        public string? SavedPath;
        public DateTime Time;
        public List<CardButton> Buttons = new List<CardButton>();
    }
}
