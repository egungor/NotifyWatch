using System.Text.RegularExpressions;
using NotifyWatch.Models;

namespace NotifyWatch.Services;

/// <summary>
/// Tarayıcı bildirimlerinde site tanıma ve kullanıcının adlandırma kuralları.
/// Örnek: Edge'de açık bir web posta istemcisinin bildirimleri Windows'a "Microsoft Edge" olarak gelir;
/// "posta.kurum.gov.tr → Mail" kuralıyla popup'ta, filtrede ve uygulama listesinde "Mail" olarak görünür.
/// </summary>
internal static class AppRuleEngine
{
    private static readonly string[] Browsers =
        { "edge", "chrome", "firefox", "opera", "brave", "vivaldi", "chromium", "yandex" };

    // "posta.kurum.gov.tr", "via mail.example.com", "10.0.0.5:8080", "intranet:8443", "https://…" gibi site satırları
    private static readonly Regex SiteLine = new(
        @"^(?:via\s+|şuradan:\s*)?(?:https?://)?(?<host>(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}|\d{1,3}(?:\.\d{1,3}){3}|[a-z0-9-]+(?=:\d))(?::\d{2,5})?(?:/\S*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsBrowser(string appNameOrId) =>
        Browsers.Any(b => appNameOrId.Contains(b, StringComparison.OrdinalIgnoreCase));

    /// <summary>Metin bir site satırı mı? Öyleyse yalnızca sunucu adını döndürür.</summary>
    public static string? AsSite(string text)
    {
        var m = SiteLine.Match(text.Trim());
        return m.Success ? m.Groups["host"].Value.ToLowerInvariant() : null;
    }

    /// <summary>
    /// Tarayıcıdan gelen bildirimde site satırını metinden ayırır (kaynaklar ayrıca XML'deki
    /// placement="attribution" satırını doğrudan Site'a koyar). Site metinde tekrar etmez.
    /// </summary>
    public static void ExtractSite(NotificationItem item)
    {
        if (!string.IsNullOrEmpty(item.Site)) return;
        string app = item.OriginalAppName.Length > 0 ? item.OriginalAppName : item.AppName;
        string id = item.OriginalAppId.Length > 0 ? item.OriginalAppId : item.AppId;
        if (!IsBrowser(app) && !IsBrowser(id)) return;

        var lines = item.Body.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var site = AsSite(lines[i]);
            if (site == null) continue;
            item.Site = site;
            lines.RemoveAt(i);
            item.Body = string.Join(Environment.NewLine, lines.Where(l => l.Trim().Length > 0));
            return;
        }
    }

    /// <summary>Kuralları uygular (önceden uygulanmışsa asıl uygulamadan yeniden hesaplar).</summary>
    public static void Apply(NotificationItem item, IReadOnlyList<AppRule> rules)
    {
        if (string.IsNullOrEmpty(item.OriginalAppName))
        {
            item.OriginalAppName = item.AppName;
            item.OriginalAppId = item.AppId;
        }
        ExtractSite(item);

        item.AppName = item.OriginalAppName;
        item.AppId = item.OriginalAppId;
        item.ColorIndex = -1;

        foreach (var rule in rules)
        {
            if (!Matches(rule, item)) continue;
            item.AppName = rule.Name.Trim();
            item.AppId = "kural:" + rule.Name.Trim();
            item.ColorIndex = rule.Color;
            return;
        }
    }

    public static bool Matches(AppRule rule, NotificationItem item)
    {
        if (string.IsNullOrWhiteSpace(rule.Match) || string.IsNullOrWhiteSpace(rule.Name)) return false;
        var terms = rule.Match.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0) return false;
        string[] fields = { item.OriginalAppName, item.OriginalAppId, item.Site, item.Title, item.Body };
        return terms.All(t => fields.Any(f => f.Contains(t, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Bir site için önerilen ad: "posta.kurum.gov.tr" → "Posta", "mail.example.com" → "Mail".</summary>
    public static string SuggestName(NotificationItem item)
    {
        if (!string.IsNullOrEmpty(item.Site))
        {
            var first = item.Site.Split('.', ':')[0];
            if (first is "www" or "web" or "app" && item.Site.Split('.').Length > 2) first = item.Site.Split('.')[1];
            if (first.Length > 0 && !char.IsDigit(first[0]))
                return char.ToUpper(first[0], new System.Globalization.CultureInfo("tr-TR")) + first[1..];
        }
        return item.AppName;
    }

    /// <summary>Bir bildirim için önerilen eşleşme metni: site varsa site, yoksa uygulama adı.</summary>
    public static string SuggestMatch(NotificationItem item) =>
        !string.IsNullOrEmpty(item.Site) ? item.Site : item.OriginalAppName.Length > 0 ? item.OriginalAppName : item.AppName;
}
