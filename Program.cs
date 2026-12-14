using NotifyWatch.Services;

namespace NotifyWatch;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Tasarım doğrulama: örnek verilerle ekran görüntüleri üretip çık (CI kullanır)
        if (args.Length >= 2 && args[0] == "--screenshots")
        {
            ApplicationConfiguration.Initialize();
            ScreenshotMode.Run(args[1]);
            return;
        }

        using var mutex = new Mutex(true, @"Local\NotifyWatch_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("NotifyWatch zaten çalışıyor. Simgesi sistem tepsisinde (saatin yanında).",
                "NotifyWatch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayAppContext());
    }
}
