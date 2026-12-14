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

    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime ArrivedAt { get; set; }
    public bool IsRead { get; set; }

    public string FullText =>
        string.IsNullOrEmpty(Body) ? Title : string.IsNullOrEmpty(Title) ? Body : Title + Environment.NewLine + Body;

    public override string ToString() => $"{AppName}: {Title} {Body}".Trim();
}
