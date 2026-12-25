using System.Diagnostics;
using NotifyWatch.Models;

namespace NotifyWatch.Services;

internal enum LaunchKind
{
    None,
    /// <summary>Bağlantı açılır (tarayıcı ya da bağlantıyı tanıyan uygulama).</summary>
    Url,
    /// <summary>Uygulama AUMID'iyle başlatılır (shell:AppsFolder); açıksa genelde öne gelir.</summary>
    App,
    /// <summary>Tarayıcıdan yüklenen masaüstü uygulaması (.lnk): açık penceresi öne getirilir, yoksa kısayol başlatılır.</summary>
    Shortcut
}

/// <summary>
/// Popup'ta bildirime tıklanınca ilgili uygulamayı / sayfayı açar. Öncelik:
///  1. Eşleşen adlandırma kuralındaki "açılacak adres" (ör. web posta istemcisinin adresi)
///  2. Bildirimin kendi açılış bağlantısı (toast'taki protocol/http launch; yalnızca güvenli şemalar)
///  3. Tarayıcı bildiriminde siteyi açmak (https://site)
///  4. Uygulamayı AUMID'iyle başlatmak (explorer.exe shell:AppsFolder\&lt;AUMID&gt;)
/// </summary>
internal static class AppLauncher
{
    /// <summary>
    /// Başka uygulamaların bildirimlerinden gelen bağlantılar için izin verilen şemalar.
    /// file:, ms-msdt:, search-ms: gibi kötüye kullanılabilen şemalar bilerek dışarıda.
    /// </summary>
    private static readonly HashSet<string> SafeSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http", "https", "mailto", "msteams", "ms-teams", "ms-outlook", "outlook", "outlookmail", "outlookcal",
        "slack", "whatsapp", "zoommtg", "zoomus", "tg", "discord", "spotify", "skype", "sip", "tel", "webcal"
    };

    public static (LaunchKind Kind, string Target) Resolve(NotificationItem item, IReadOnlyList<AppRule> rules)
    {
        // 1) Kuralın adresi (kullanıcı yazdı; şemasız ise https varsayılır)
        foreach (var rule in rules)
        {
            if (!AppRuleEngine.Matches(rule, item)) continue;
            var lnk = (rule.Open ?? "").Trim().Trim('"');
            if (lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || WebApps.FromTarget(lnk) != null)
                return (LaunchKind.Shortcut, lnk);
            if (TryUserUrl(rule.Open, out var ruleUrl)) return (LaunchKind.Url, ruleUrl);
            break; // ilk eşleşen kural geçerli (adlandırmayla tutarlı)
        }

        // 2) Bildirimin kendi bağlantısı
        if (TrySafeUrl(item.Launch, out var launch)) return (LaunchKind.Url, launch);

        // 3) Tarayıcıdan gelen site bildirimi
        string origApp = item.OriginalAppName.Length > 0 ? item.OriginalAppName : item.AppName;
        string origId = item.OriginalAppId.Length > 0 ? item.OriginalAppId : item.AppId;
        if (item.Site.Length > 0 && (AppRuleEngine.IsBrowser(origApp) || AppRuleEngine.IsBrowser(origId)))
            return (LaunchKind.Url, "https://" + item.Site);

        // 4) Uygulamanın kendisi
        if (IsValidAumid(origId)) return (LaunchKind.App, origId);
        return (LaunchKind.None, "");
    }

    /// <summary>Çözümlenen hedefi açar. Başarısızsa false ve sebep.</summary>
    public static bool Open(NotificationItem item, IReadOnlyList<AppRule> rules, out string detail)
    {
        var (kind, target) = Resolve(item, rules);
        try
        {
            switch (kind)
            {
                case LaunchKind.Url:
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    detail = "bağlantı: " + target;
                    return true;
                case LaunchKind.Shortcut:
                    var hints = Hints(item);
                    if (WebApps.FromTarget(target) is { } byId)
                    {
                        var hw = WebApps.FindWindow(byId);
                        if (hw == IntPtr.Zero) hw = WebApps.FindWindowByTitle(hints);
                        if (WebApps.Focus(hw)) { detail = "açık pencere öne getirildi: " + byId.AppId; return true; }
                        return WebApps.LaunchById(target, out detail);
                    }
                    var app = WebApps.ReadShortcut(target);
                    var h = app != null ? WebApps.FindWindow(app) : IntPtr.Zero;
                    if (h == IntPtr.Zero)
                        h = WebApps.FindWindowByTitle((app != null ? new[] { app.Name } : Array.Empty<string>())
                            .Concat(new[] { Path.GetFileNameWithoutExtension(target) }).Concat(hints));
                    if (WebApps.Focus(h))
                    {
                        detail = $"açık pencere öne getirildi: {app?.Name ?? target}";
                        return true;
                    }
                    if (!File.Exists(target)) { detail = "kısayol bulunamadı: " + target; return false; }
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    detail = "kısayol başlatıldı: " + target;
                    return true;
                case LaunchKind.App:
                    var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                    psi.ArgumentList.Add(@"shell:AppsFolder\" + target);
                    Process.Start(psi);
                    detail = "uygulama: " + target;
                    return true;
                default:
                    detail = "açılacak uygulama bulunamadı";
                    return false;
            }
        }
        catch (Exception ex)
        {
            detail = $"{kind} {target}: {ex.Message}";
            return false;
        }
    }

    /// <summary>Pencere başlığında aranacak ipuçları: görünen ad, site, sitenin ilk parçası.</summary>
    private static IEnumerable<string> Hints(NotificationItem item)
    {
        yield return item.AppName;
        if (item.Site.Length > 0)
        {
            yield return item.Site;
            var first = item.Site.Split('.', ':')[0];
            if (first.Length >= 3 && !first.Equals("www", StringComparison.OrdinalIgnoreCase)) yield return first;
        }
    }

    private static bool TrySafeUrl(string? s, out string url)
    {
        url = "";
        if (string.IsNullOrWhiteSpace(s) || s.Length > 2048) return false;
        s = s.Trim();
        if (s.IndexOfAny(new[] { '"', '\r', '\n', '\0' }) >= 0) return false;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || !SafeSchemes.Contains(uri.Scheme)) return false;
        url = s;
        return true;
    }

    private static bool TryUserUrl(string? s, out string url)
    {
        url = "";
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        if (!s.Contains("://") && !s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
        return TrySafeUrl(s, out url);
    }

    private static bool IsValidAumid(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid) || aumid.Length > 300) return false;
        if (aumid.StartsWith("kural:", StringComparison.OrdinalIgnoreCase)) return false;
        if (aumid.Contains("NotifyWatch", StringComparison.OrdinalIgnoreCase)) return false;
        return aumid.All(c => !char.IsControl(c) && c != '"' && c != '<' && c != '>' && c != '|');
    }
}
