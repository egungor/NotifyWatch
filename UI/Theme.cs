using Microsoft.Win32;
using NotifyWatch.Models;

namespace NotifyWatch.UI;

/// <summary>
/// Uygulamanın renk sistemi. Paletler stm32-desk-dashboard ayar penceresiyle aynıdır
/// (koyu/açık + 6 vurgu rengi), böylece popup, tray ikonu ve ayarlar aynı görünür.
/// </summary>
internal sealed class Palette
{
    public required bool IsDark { get; init; }
    public required Color Bg { get; init; }
    public required Color Panel { get; init; }
    public required Color Text { get; init; }
    public required Color Muted { get; init; }
    public required Color Line { get; init; }
    public required Color Field { get; init; }
    public required Color Hover { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentText { get; init; }
    public required Color AccentSoft { get; init; }
    public required Color Badge { get; init; }
}

internal static class Theme
{
    /// <summary>stm32-desk-dashboard'daki ACCENTS dizisi.</summary>
    public static readonly string[] AccentHex = { "#e8833f", "#4a8bdb", "#34a86a", "#9672de", "#e0628e", "#e0aa2a" };
    public static readonly string[] AccentNames = { "Turuncu", "Mavi", "Yeşil", "Mor", "Pembe", "Sarı" };

    public static event EventHandler? Changed;

    private static AppSettings? _settings;
    public static Palette Current { get; private set; } = Build(true, 0);
    /// <summary>Son okunan görev çubuğu teması (Refresh'te güncellenir).</summary>
    public static bool TaskbarLight { get; private set; }

    public static void Initialize(AppSettings settings)
    {
        _settings = settings;
        Refresh();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                Refresh();
        };
    }

    public static void Refresh()
    {
        var s = _settings;
        bool dark = s?.Theme switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => !SystemAppsUseLightTheme()
        };
        int accent = Math.Clamp(s?.Accent ?? 0, 0, AccentHex.Length - 1);
        TaskbarLight = TaskbarIsLight();
        Current = Build(dark, accent);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static bool SystemAppsUseLightTheme() => ReadPersonalize("AppsUseLightTheme");

    /// <summary>Görev çubuğu (tray) açık renkli mi? Tray ikonu buna göre koyu/açık çizilir.</summary>
    public static bool TaskbarIsLight() => ReadPersonalize("SystemUsesLightTheme");

    private static bool ReadPersonalize(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue(name) is int v && v != 0;
        }
        catch { return false; }
    }

    public static Color AccentFor(int index, bool dark)
    {
        var c = ColorTranslator.FromHtml(AccentHex[Math.Clamp(index, 0, AccentHex.Length - 1)]);
        // Koyu temada vurgu biraz açılır (#e8833f → ~#f0935a, referanstaki gibi)
        return dark ? Mix(c, Color.White, 0.12) : c;
    }

    private static Palette Build(bool dark, int accentIndex)
    {
        var accent = AccentFor(accentIndex, dark);
        return dark
            ? new Palette
            {
                IsDark = true,
                Bg = Hex("#15191f"), Panel = Hex("#1e242c"), Text = Hex("#e8ebf0"), Muted = Hex("#9aa4b2"),
                Line = Hex("#2d353f"), Field = Hex("#151a20"), Hover = Hex("#262d37"),
                Accent = accent, AccentText = Hex("#14202b"), AccentSoft = Mix(Hex("#1e242c"), accent, 0.16),
                Badge = Hex("#e5484d")
            }
            : new Palette
            {
                IsDark = false,
                Bg = Hex("#f4f5f7"), Panel = Hex("#ffffff"), Text = Hex("#1d2430"), Muted = Hex("#5c6675"),
                Line = Hex("#e1e4e9"), Field = Hex("#ffffff"), Hover = Hex("#eef0f3"),
                Accent = accent, AccentText = Hex("#14202b"), AccentSoft = Mix(Hex("#ffffff"), accent, 0.14),
                Badge = Hex("#e5484d")
            };
    }

    public static Color Hex(string s) => ColorTranslator.FromHtml(s);

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t),
        (int)Math.Round(a.G + (b.G - a.G) * t),
        (int)Math.Round(a.B + (b.B - a.B) * t));

    public static string ToHex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    /// <summary>Avatar renkleri (ayarlar sayfasındaki AVATARS ile aynı sıra).</summary>
    public static readonly string[] AvatarHex = { "#e8833f", "#4a8bdb", "#34a86a", "#9672de", "#e0628e", "#9a6410", "#2fa3a3", "#c4664a" };

    /// <summary>Uygulama adından kararlı bir avatar rengi.</summary>
    public static Color AvatarColor(string appName)
    {
        uint h = 2166136261;
        foreach (char ch in appName.ToLowerInvariant()) { h ^= ch; h *= 16777619; }
        return AvatarByIndex((int)(h % (uint)AvatarHex.Length));
    }

    /// <summary>Bildirimin avatar rengi: adlandırma kuralı renk verdiyse o, yoksa addan.</summary>
    public static Color AvatarColorFor(Models.NotificationItem item) =>
        item.ColorIndex >= 0 && item.ColorIndex < AvatarHex.Length ? AvatarByIndex(item.ColorIndex) : AvatarColor(item.AppName);

    private static Color AvatarByIndex(int i)
    {
        var c = Hex(AvatarHex[i]);
        return Current.IsDark ? Mix(c, Color.White, 0.08) : c;
    }
}
