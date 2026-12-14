using NotifyWatch.Models;

namespace NotifyWatch.Sources;

/// <summary>Windows bildirimlerini okuyan kaynak.</summary>
internal interface INotificationSource : IDisposable
{
    string Name { get; }

    /// <summary>Kaynağı hazırlar. Kullanılamıyorsa false döner.</summary>
    Task<bool> InitializeAsync();

    /// <summary>
    /// Son çağrıdan bu yana gelen bildirimleri döndürür.
    /// İlk çağrı, o an Bildirim Merkezi'nde duranları döndürür (çağıran bunları "okunmuş" sayar).
    /// </summary>
    Task<IReadOnlyList<NotificationItem>> PollAsync();
}
