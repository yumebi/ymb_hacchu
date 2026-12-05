using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace YmbHacchu.WinForms;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string title);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);

    [STAThread]
    private static void Main()
    {
        // 二重起動を防ぐ。2つ開くと、それぞれが data.json を丸ごと保存するため、後から保存した方の内容で
        // 先の変更が失われる。2つ目を起動したら、すでに開いているウインドウを前面に出す。
        // 試験のため、データフォルダを変えた起動は、別のものとして扱う。
        var dir = Environment.GetEnvironmentVariable("YMB_HACCHU_DATA_DIR") ?? "";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dir)))[..16];
        using var mutex = new Mutex(true, $@"Local\YmbHacchu-{key}", out var first);
        if (!first)
        {
            var window = FindWindow(null, "YMB 発注くん");
            if (window != IntPtr.Zero)
            {
                if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
                SetForegroundWindow(window);
            }
            return;
        }

        ApplicationConfiguration.Initialize();

        // 起動中は、読み込み中の窓を出す(画面ができたら、MainForm が閉じる)。色の切り替えは、画面の中で行う。
        MainForm.LoadTheme();
        Splash.Start(MainForm.Theme == "dark");
        try
        {
            Application.Run(new MainForm());
        }
        finally
        {
            Splash.Stop();
        }
    }
}
