using System;
using System.Drawing;
using System.Windows.Forms;
using SecureChat.Client.Gui.Ui;

namespace SecureChat.Client.Gui
{
    internal static class Program
    {
        // Chạy: dotnet run --project SecureChat.Client.Gui -- [host] [port]   (mặc định 127.0.0.1:8888)
        [STAThread]
        private static void Main(string[] args)
        {
            ApplicationConfiguration.Initialize();

            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
            Theme.Set(Settings.LoadDark());

            string host = args.Length > 0 ? args[0] : "127.0.0.1";
            int port = 8888;
            if (args.Length > 1) int.TryParse(args[1], out port);

            // Đăng xuất -> quay lại màn hình đăng nhập (kết nối mới); đóng cửa sổ -> thoát.
            while (true)
            {
                using (var login = new LoginForm(host, port))
                {
                    if (login.ShowDialog() != DialogResult.OK) return;
                    host = login.Host; port = login.PortNumber;

                    using (var main = new MainForm(login.Net, login.Chat, login.Files, login.State))
                    {
                        Application.Run(main);
                        login.Net.DisposeAsync().AsTask().GetAwaiter().GetResult();
                        if (!main.LoggedOut) return;
                    }
                }
            }
        }
    }
}
