namespace NotifyWatch.Models;

/// <summary>İzlenen tek bir Windows bildirimi.</summary>
public sealed class NotificationItem
{
    /// <summary>Kaynağa özgü benzersiz anahtar (ör. "L:123:..." veya "D:456").</summary>
    public string Key { get; set; } = "";

    /// <summary>Uygulamanın AUMID'i (AppUserModelId) ya da elde edilebilen en iyi kimlik.</summary>
    public string AppId { get; set; } = "";

    /// <summary>Kullanıcıya gösterilen uygulama adı.</summary>
    public string AppName { get; set; } = "";

    /// <summary>Bildirimi gönderen asıl uygulama (adlandırma kuralı uygulanmadan önceki ad / kimlik).</summary>
    public string OriginalAppName { get; set; } = "";
    public string OriginalAppId { get; set; } = "";

    /// <summary>Tarayıcı bildirimlerinde bildirimi gönderen site (ör. "posta.kurum.gov.tr"); yoksa boş.</summary>
    public string Site { get; set; } = "";

    /// <summary>Bildirimin kendi açılış bağlantısı (toast XML'inde activationType="protocol" ya da http(s) launch); yoksa boş.</summary>
    public string Launch { get; set; } = "";

    /// <summary>Adlandırma kuralının verdiği avatar rengi (Theme.AvatarHex sırası); -1 = addan otomatik.</summary>
    public int ColorIndex { get; set; } = -1;

    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime ArrivedAt { get; set; }
    public bool IsRead { get; set; }

    public string FullText =>
        string.IsNullOrEmpty(Body) ? Title : string.IsNullOrEmpty(Title) ? Body : Title + Environment.NewLine + Body;

    public override string ToString() => $"{AppName}: {Title} {Body}".Trim();
}
