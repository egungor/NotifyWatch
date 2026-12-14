using Windows.Foundation.Metadata;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using NotifyWatch.Models;

namespace NotifyWatch.Sources;

/// <summary>
/// Resmi API: UserNotificationListener. Masaüstü (Win32) uygulamalarda NotificationChanged olayı
/// desteklenmediği için GetNotificationsAsync ile periyodik yoklama yapılır.
/// Kullanıcının "Bildirim erişimi" gizlilik iznini vermesi gerekir.
/// </summary>
internal sealed class ListenerNotificationSource : INotificationSource
{
    private UserNotificationListener? _listener;
    private HashSet<uint> _seen = new();

    public string Name => "UserNotificationListener (Windows API)";

    public async Task<bool> InitializeAsync()
    {
        try
        {
            if (!ApiInformation.IsTypePresent("Windows.UI.Notifications.Management.UserNotificationListener"))
                return false;

            _listener = UserNotificationListener.Current;
            var status = await _listener.RequestAccessAsync();
            if (status != UserNotificationListenerAccessStatus.Allowed)
                return false;

            // Erişimin gerçekten çalıştığını doğrula (paketlenmemiş uygulamalarda burada hata alınabilir)
            await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            return true;
        }
        catch
        {
            _listener = null;
            return false;
        }
    }

    public async Task<IReadOnlyList<NotificationItem>> PollAsync()
    {
        if (_listener is null) return Array.Empty<NotificationItem>();

        var notifications = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        var result = new List<NotificationItem>();
        var current = new HashSet<uint>();

        foreach (var n in notifications)
        {
            current.Add(n.Id);
            if (_seen.Contains(n.Id)) continue;

            var item = Convert(n);
            if (item != null) result.Add(item);
        }

        _seen = current;
        return result;
    }

    private static NotificationItem? Convert(UserNotification n)
    {
        string appName = "";
        string appId = "";
        try { appName = n.AppInfo.DisplayInfo.DisplayName; } catch { }
        try { appId = n.AppInfo.AppUserModelId; } catch { }
        if (string.IsNullOrWhiteSpace(appName)) appName = AppNameHelper.FromAumid(appId);
        if (string.IsNullOrWhiteSpace(appId)) appId = appName;

        var texts = new List<string>();
        try
        {
            var binding = n.Notification.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (binding != null)
            {
                foreach (var t in binding.GetTextElements())
                {
                    var s = t.Text?.Trim();
                    if (!string.IsNullOrEmpty(s)) texts.Add(s);
                }
            }
        }
        catch { }

        if (texts.Count == 0) texts.Add("(metin yok)");

        DateTime arrived;
        try { arrived = n.CreationTime.LocalDateTime; } catch { arrived = DateTime.Now; }

        return new NotificationItem
        {
            Key = $"L:{n.Id}:{arrived.Ticks}",
            AppId = appId,
            AppName = appName,
            Title = texts[0],
            Body = string.Join(Environment.NewLine, texts.Skip(1)),
            ArrivedAt = arrived,
            IsRead = false
        };
    }

    public void Dispose() => _listener = null;
}
