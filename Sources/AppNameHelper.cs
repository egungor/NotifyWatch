namespace NotifyWatch.Sources;

/// <summary>AUMID'den okunabilir uygulama adı türetir.</summary>
internal static class AppNameHelper
{
    private static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "microsoft", "windows", "com", "app", "desktop", "squirrel"
    };

    public static string FromAumid(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "Bilinmeyen uygulama";
        string s = aumid.Trim();

        // Paketli uygulama: "Paket_yayıncıhash!UygulamaId"
        int bang = s.IndexOf('!');
        if (bang >= 0)
        {
            string pkg = s[..bang];
            string app = s[(bang + 1)..];
            int us = pkg.IndexOf('_');
            if (us > 0) pkg = pkg[..us];
            s = string.IsNullOrEmpty(app) || app.Equals("App", StringComparison.OrdinalIgnoreCase) ? pkg : app;
        }

        // Klasör yolu ya da exe adı: "{GUID}\Vendor\app.exe"
        if (s.Contains('\\') || s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try { s = Path.GetFileNameWithoutExtension(s); } catch { }
        }

        // Noktalı kimlikler: "Microsoft.Office.OUTLOOK.EXE.15" → "OUTLOOK"
        var parts = s.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !int.TryParse(p, out _) && !Noise.Contains(p))
            .ToList();
        if (parts.Count > 0) s = parts[^1];

        return string.IsNullOrWhiteSpace(s) ? aumid : s;
    }
}
