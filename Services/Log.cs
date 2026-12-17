namespace NotifyWatch.Services;

/// <summary>
/// Basit dosya kaydı: %APPDATA%\NotifyWatch\logs\notifywatch.log (1 MB'ı geçince .old'a döner).
/// Başka bir bilgisayarda oluşan sorunları teşhis etmek için.
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();

    /// <summary>Alt süreçte satırların başına eklenir (ör. "[ayarlar süreci] ").</summary>
    public static string Prefix { get; set; } = "";

    public static string Dir => Path.Combine(AppPaths.DataDir, "logs");
    public static string FilePath => Path.Combine(Dir, "notifywatch.log");

    public static void Info(string message) => Write("BİLGİ", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("HATA", ex == null ? message : message + Environment.NewLine + ex);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {Prefix}{message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Kayıt yazılamazsa uygulama yine çalışmalı
        }
    }
}
