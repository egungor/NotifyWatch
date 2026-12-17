using NotifyWatch.Services;
using NotifyWatch.UI;

namespace NotifyWatch;

internal static class Program
{
    private static DateTime _lastErrorDialog = DateTime.MinValue;

    [STAThread]
    private static void Main(string[] args)
    {
        InstallCrashHandlers();

        // Modern ayarlar penceresi ayrı süreçte çalışır (WebView2 çökerse ana uygulama etkilenmez)
        if (args.Length >= 2 && args[0] == "--settings-ui")
        {
            ApplicationConfiguration.Initialize();
            Environment.ExitCode = SettingsChild.Run(args[1], crashTest: args.Contains("--crash-test"),
                setTest: args.Contains("--set-test"));
            return;
        }

        // Tasarım doğrulama / öz test: örnek verilerle ekran görüntüleri üretip çık (CI kullanır)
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
        LogEnvironment();
        Application.Run(new TrayAppContext());
        Log.Info("Çıkış");
    }

    /// <summary>
    /// Yakalanmamış hataları kayda yazar. Arayüz iş parçacığındaki hatalar uygulamayı kapatmaz;
    /// kullanıcıya kısa bir mesaj ve kayıt dosyasının yeri gösterilir.
    /// </summary>
    private static void InstallCrashHandlers()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.Error("Yakalanmamış hata (arayüz)", e.Exception);
            ShowErrorDialog(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error($"Ölümcül hata (sonlanıyor: {e.IsTerminating})", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Gözlenmeyen görev hatası", e.Exception);
            e.SetObserved();
        };
    }

    private static void ShowErrorDialog(Exception ex)
    {
        // Aynı hata art arda gelirse kullanıcıyı mesaj yağmuruna tutma
        if ((DateTime.Now - _lastErrorDialog).TotalSeconds < 10) return;
        _lastErrorDialog = DateTime.Now;
        try
        {
            MessageBox.Show(
                "NotifyWatch beklenmedik bir hatayla karşılaştı ama çalışmaya devam ediyor.\n\n" +
                $"{ex.GetType().Name}: {ex.Message}\n\n" +
                $"Ayrıntılar kayıt dosyasında:\n{Log.FilePath}",
                "NotifyWatch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch { }
    }

    private static void LogEnvironment()
    {
        string webView = SettingsWindow.TryGetRuntimeVersion(out var v, out var err)
            ? v! + (SettingsWindow.BundledRuntimeFolder != null ? " (paket içi)" : " (sistem)")
            : $"yok ({err?.GetType().Name}: {err?.Message})";
        Log.Info($"Başlatıldı: NotifyWatch {TrayAppContext.Version}, Windows {Environment.OSVersion.Version}, " +
                 $"{(Environment.Is64BitProcess ? "x64" : "x86")}, .NET {Environment.Version}, WebView2: {webView}");
    }
}
