using System.Text.Json;
using System.Text.Json.Serialization;
using NotifyWatch.Services;

namespace NotifyWatch.Models;

public enum SourceMode
{
    /// <summary>Önce UserNotificationListener, olmazsa bildirim veritabanı.</summary>
    Auto,
    Listener,
    Database
}

/// <summary>
/// Adlandırma kuralı: bildirim Match'teki metni içeriyorsa (uygulama adı, kimliği, site, başlık ya da metinde)
/// Name adlı ayrı bir uygulama gibi gösterilir. Match içinde "&" ile birden çok koşul yazılabilir (hepsi aranır).
/// </summary>
public sealed class AppRule
{
    public string Match { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Avatar rengi (Theme.AvatarHex sırası); -1 = otomatik.</summary>
    public int Color { get; set; } = -1;
    /// <summary>Bildirime tıklanınca açılacak adres (isteğe bağlı), ör. "http://posta.kurum.gov.tr".</summary>
    public string Open { get; set; } = "";
}

/// <summary>Popup'ta bildirime tıklanınca ne olsun.</summary>
public enum ClickAction
{
    /// <summary>İlgili uygulamayı / sayfayı aç ve okundu say.</summary>
    OpenApp,
    /// <summary>Yalnızca okundu say.</summary>
    MarkRead
}

/// <summary>Popup tasarımı (Ayarlar → Popup).</summary>
public enum PopupStyle
{
    /// <summary>Tek satırlık sade liste.</summary>
    Minimal,
    /// <summary>Her bildirim ayrı bir kart; altta yüzen eylem çubuğu.</summary>
    Cards,
    /// <summary>Uygulamaya göre üst üste yığılmış gruplar.</summary>
    Stacks,
    /// <summary>Dikey zaman çizelgesi.</summary>
    Timeline,
    /// <summary>Uygulama simgeleri ızgarası + seçili uygulamanın bildirimleri.</summary>
    Grid
}

public enum ThemeMode
{
    System,
    Dark,
    Light
}

public enum FilterMode
{
    All,
    OnlyListed,
    ExceptListed
}

public sealed class AppSettings
{
    public SourceMode Source { get; set; } = SourceMode.Auto;
    public int PollIntervalMs { get; set; } = 1500;

    public FilterMode Filter { get; set; } = FilterMode.All;
    /// <summary>AppId veya uygulama adında geçen metin (büyük/küçük harf duyarsız).</summary>
    public List<string> FilterApps { get; set; } = new();

    /// <summary>Adlandırma kuralları, yukarıdan aşağı ilk eşleşen uygulanır.</summary>
    public List<AppRule> AppRules { get; set; } = new();

    public bool BlinkTrayIcon { get; set; } = true;
    public bool PlaySound { get; set; } = false;
    public bool ShowBalloon { get; set; } = false;
    public bool ShowPopupOnNew { get; set; } = true;
    public int AutoHideSeconds { get; set; } = 8;

    public bool PopupPinned { get; set; } = false;
    public bool PopupCollapsed { get; set; } = false;
    public int? PopupX { get; set; }
    public int? PopupY { get; set; }
    public int PopupWidth { get; set; } = 400;
    public int PopupHeight { get; set; } = 440;
    public double PopupOpacity { get; set; } = 0.97;
    public PopupStyle PopupStyle { get; set; } = PopupStyle.Minimal;
    public ClickAction ClickAction { get; set; } = ClickAction.OpenApp;

    public ThemeMode Theme { get; set; } = ThemeMode.System;
    /// <summary>Theme.AccentHex dizisindeki sıra (0 = turuncu).</summary>
    public int Accent { get; set; } = 0;

    public int MaxItems { get; set; } = 300;

    /// <summary>
    /// Modern (WebView2) ayarlar penceresi bu bilgisayarda bir kez başarısız olduysa true:
    /// ayarlar doğrudan klasik pencerede açılır. Klasik penceredeki "tekrar dene" bağlantısı sıfırlar.
    /// </summary>
    public bool ClassicSettings { get; set; }
    public string? ClassicSettingsReason { get; set; }
    /// <summary>Başarısız olan WebView2 sürümü; kullanılacak sürüm değişirse (ör. kurulumla gelen) yeniden denenir.</summary>
    public string? ClassicSettingsRuntime { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");

    public bool IsAllowed(NotificationItem n)
    {
        if (Filter == FilterMode.All) return true;

        bool listed = FilterApps.Any(p =>
        {
            var pattern = p?.Trim();
            if (string.IsNullOrEmpty(pattern)) return false;
            return n.AppId.Contains(pattern, StringComparison.OrdinalIgnoreCase)
                || n.AppName.Contains(pattern, StringComparison.OrdinalIgnoreCase);
        });

        return Filter == FilterMode.OnlyListed ? listed : !listed;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (s != null)
                {
                    s.PollIntervalMs = Math.Clamp(s.PollIntervalMs, 500, 10000);
                    s.PopupOpacity = Math.Clamp(s.PopupOpacity, 0.5, 1.0);
                    s.MaxItems = Math.Clamp(s.MaxItems, 20, 5000);
                    return s;
                }
            }
        }
        catch
        {
            // Bozuk ayar dosyası: varsayılanlarla devam
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Ayar kaydedilemedi; uygulama çalışmaya devam eder
        }
    }
}
