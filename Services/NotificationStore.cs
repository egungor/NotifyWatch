using System.Text.Json;
using NotifyWatch.Models;

namespace NotifyWatch.Services;

/// <summary>
/// Yakalanan bildirimlerin geçmişi (en yeni en başta). Yalnızca UI iş parçacığından kullanılır.
/// </summary>
internal sealed class NotificationStore
{
    private readonly List<NotificationItem> _items = new();
    private readonly HashSet<string> _keys = new();
    private readonly HashSet<string> _signatures = new();

    public NotificationStore(int maxItems) => MaxItems = maxItems;

    public int MaxItems { get; set; }
    public IReadOnlyList<NotificationItem> Items => _items;
    public int UnreadCount => _items.Count(i => !i.IsRead);

    /// <summary>Görülen uygulamalar: AppId -> AppName (ayarlar ekranındaki öneri listesi için).</summary>
    public Dictionary<string, string> KnownApps { get; } = new(StringComparer.OrdinalIgnoreCase);

    public event EventHandler? Changed;

    private static string HistoryPath => Path.Combine(AppPaths.DataDir, "history.json");

    // Asıl uygulama adıyla: adlandırma kuralı sonradan değişse de imza aynı kalır
    private static string Signature(NotificationItem i) =>
        $"{(i.OriginalAppName.Length > 0 ? i.OriginalAppName : i.AppName)}|{i.Title}|{i.Body}|{i.ArrivedAt:yyyyMMddHHmmss}";

    public void RememberApp(string appId, string appName)
    {
        if (string.IsNullOrWhiteSpace(appId)) appId = appName;
        if (!string.IsNullOrWhiteSpace(appId)) KnownApps[appId] = appName;
    }

    /// <summary>Yeni bildirimleri ekler; aynı anahtar ya da aynı içerik/zaman ikinci kez eklenmez.</summary>
    public List<NotificationItem> AddRange(IEnumerable<NotificationItem> items)
    {
        var added = new List<NotificationItem>();
        foreach (var item in items.OrderBy(i => i.ArrivedAt))
        {
            if (_keys.Contains(item.Key)) continue;
            var sig = Signature(item);
            if (_signatures.Contains(sig)) continue;

            _keys.Add(item.Key);
            _signatures.Add(sig);
            _items.Insert(0, item);
            added.Add(item);
        }

        if (added.Count > 0)
        {
            Trim();
            OnChanged();
        }
        return added;
    }

    /// <summary>Öğeler yerinde değiştirildi (ör. adlandırma kuralları yeniden uygulandı): dinleyicileri uyar.</summary>
    public void NotifyChanged()
    {
        KnownApps.Clear();
        foreach (var i in _items) RememberApp(i.AppId, i.AppName);
        OnChanged();
    }

    public void MarkRead(NotificationItem item)
    {
        if (item.IsRead) return;
        item.IsRead = true;
        OnChanged();
    }

    public void MarkAllRead()
    {
        bool any = false;
        foreach (var i in _items.Where(i => !i.IsRead)) { i.IsRead = true; any = true; }
        if (any) OnChanged();
    }

    public void Remove(NotificationItem item)
    {
        if (_items.Remove(item))
        {
            _keys.Remove(item.Key);
            _signatures.Remove(Signature(item));
            OnChanged();
        }
    }

    /// <summary>Koşulu sağlayanları siler ve silinenleri döndürür (geri alma için).</summary>
    public List<NotificationItem> RemoveWhere(Func<NotificationItem, bool> predicate)
    {
        var toRemove = _items.Where(predicate).ToList();
        if (toRemove.Count == 0) return toRemove;
        foreach (var i in toRemove)
        {
            _items.Remove(i);
            _signatures.Remove(Signature(i));
            // Anahtar bilerek tutulur: kaynak aynı bildirimi yeniden raporlarsa geri gelmesin
        }
        OnChanged();
        return toRemove;
    }

    /// <summary>Silinen bildirimleri geri koyar (Geri al).</summary>
    public void Restore(IEnumerable<NotificationItem> items)
    {
        bool any = false;
        foreach (var i in items)
        {
            if (_items.Contains(i)) continue;
            _keys.Add(i.Key);
            _signatures.Add(Signature(i));
            _items.Add(i);
            any = true;
        }
        if (!any) return;
        _items.Sort((a, b) => b.ArrivedAt.CompareTo(a.ArrivedAt));
        Trim();
        OnChanged();
    }

    public List<NotificationItem> Clear() => RemoveWhere(_ => true);

    private void Trim()
    {
        while (_items.Count > MaxItems)
        {
            var last = _items[^1];
            _items.RemoveAt(_items.Count - 1);
            _signatures.Remove(Signature(last));
        }
    }

    public void LoadHistory()
    {
        try
        {
            if (!File.Exists(HistoryPath)) return;
            var list = JsonSerializer.Deserialize<List<NotificationItem>>(File.ReadAllText(HistoryPath));
            if (list == null) return;
            foreach (var i in list.OrderByDescending(i => i.ArrivedAt).Take(MaxItems))
            {
                _items.Add(i);
                _keys.Add(i.Key);
                _signatures.Add(Signature(i));
                RememberApp(i.AppId, i.AppName);
            }
            OnChanged();
        }
        catch
        {
            // Geçmiş okunamadı; boş başla
        }
    }

    public void SaveHistory()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(_items));
        }
        catch
        {
            // yoksay
        }
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
