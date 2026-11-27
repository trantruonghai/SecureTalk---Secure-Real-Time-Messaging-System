using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SecureChat.Client.Gui.Ui
{
    /// <summary>
    /// Nhật ký file đã gửi/nhận, lưu trên máy (%AppData%\SecureChat\files_{user}.json) để mở lại đoạn chat
    /// vẫn thấy thẻ file cũ - kể cả khi đối phương đã offline hoặc app vừa khởi động lại.
    /// </summary>
    internal static class FileHistory
    {
        public sealed class Item
        {
            public string Id { get; set; } = "";
            public bool Mine { get; set; }
            public string Peer { get; set; } = "";
            public string FileName { get; set; } = "";
            public long Size { get; set; }
            public string Status { get; set; } = "";
            public bool Failed { get; set; }
            public bool Finished { get; set; }
            public string? SavedPath { get; set; }
            public DateTime Time { get; set; }
        }

        static readonly object Gate = new object();

        static string PathFor(string user)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SecureChat");
            Directory.CreateDirectory(dir);
            string safe = new string(user.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
            return Path.Combine(dir, "files_" + safe.ToLowerInvariant() + ".json");
        }

        static List<Item> ReadAll(string user)
        {
            try
            {
                string p = PathFor(user);
                if (!File.Exists(p)) return new List<Item>();
                return JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(p)) ?? new List<Item>();
            }
            catch (Exception) { return new List<Item>(); }
        }

        public static List<Item> Load(string user, string peer)
        {
            lock (Gate) return ReadAll(user).Where(i => string.Equals(i.Peer, peer, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public static void Save(string user, FileEntry fe)
        {
            if (!(fe.Failed || fe.Finished)) return;   // chỉ lưu thẻ đã có kết quả
            try
            {
                lock (Gate)
                {
                    var all = ReadAll(user);
                    all.RemoveAll(i => i.Id == fe.Id);
                    all.Add(new Item { Id = fe.Id, Mine = fe.Mine, Peer = fe.Peer, FileName = fe.FileName, Size = fe.Size, Status = fe.Status,
                                       Failed = fe.Failed, Finished = fe.Finished, SavedPath = fe.SavedPath, Time = fe.Time });
                    if (all.Count > 500) all = all.OrderByDescending(i => i.Time).Take(500).ToList();
                    File.WriteAllText(PathFor(user), JsonSerializer.Serialize(all));
                }
            }
            catch (Exception) { /* không lưu được nhật ký thì bỏ qua, không ảnh hưởng chat */ }
        }
    }
}
