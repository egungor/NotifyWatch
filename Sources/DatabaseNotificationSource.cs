using System.Text;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using NotifyWatch.Models;

namespace NotifyWatch.Sources;

/// <summary>
/// Yedek kaynak: Windows'un bildirim veritabanını (wpndatabase.db) okur.
/// Paket kimliği ya da gizlilik izni gerektirmez; Windows 10 1607+ sürümlerinde bulunur.
/// Veritabanı kilitliyse geçici bir kopyası üzerinden okur.
/// </summary>
internal sealed class DatabaseNotificationSource : INotificationSource
{
    private readonly string _dbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Notifications", "wpndatabase.db");

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "NotifyWatch");
    private long _lastId;
    private bool _useCopy;

    public string Name => _useCopy ? "Bildirim veritabanı (kopya)" : "Bildirim veritabanı";

    public Task<bool> InitializeAsync() => Task.Run(() =>
    {
        if (!File.Exists(_dbPath)) return false;
        try
        {
            ExecuteWithFallback(conn =>
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM Notification";
                cmd.ExecuteScalar();
                return 0;
            });
            return true;
        }
        catch
        {
            return false;
        }
    });

    public Task<IReadOnlyList<NotificationItem>> PollAsync() => Task.Run<IReadOnlyList<NotificationItem>>(() =>
        ExecuteWithFallback(ReadNew));

    private List<NotificationItem> ReadNew(SqliteConnection conn)
    {
        var result = new List<NotificationItem>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT n.Id, n.Payload, n.ArrivalTime, h.PrimaryId
            FROM Notification n
            LEFT JOIN NotificationHandler h ON h.RecordId = n.HandlerId
            WHERE n.Type = 'toast' AND n.Id > $last
            ORDER BY n.Id";
        cmd.Parameters.AddWithValue("$last", _lastId);

        using var r = cmd.ExecuteReader();
        long maxId = _lastId;
        while (r.Read())
        {
            long id = r.GetInt64(0);
            maxId = Math.Max(maxId, id);

            string xml = r.GetValue(1) switch
            {
                byte[] b => Encoding.UTF8.GetString(b),
                string s => s,
                _ => ""
            };
            xml = xml.TrimStart('﻿').Trim('\0');

            DateTime arrived = DateTime.Now;
            if (!r.IsDBNull(2))
            {
                try { arrived = DateTime.FromFileTime(r.GetInt64(2)); } catch { }
            }

            string aumid = r.IsDBNull(3) ? "" : r.GetString(3);
            var (title, body, site, launch) = ParseToast(xml);

            result.Add(new NotificationItem
            {
                Key = $"D:{id}",
                AppId = aumid,
                AppName = AppNameHelper.FromAumid(aumid),
                Title = title,
                Body = body,
                Site = site,
                Launch = launch,
                ArrivedAt = arrived,
                IsRead = false
            });
        }

        _lastId = maxId;
        return result;
    }

    /// <summary>
    /// Toast XML'inden başlık, metin ve site. Tarayıcı bildirimlerinde site, placement="attribution"
    /// satırındadır (Windows bunu "Microsoft Edge · site" olarak gösterir); metne karıştırılmaz.
    /// </summary>
    internal static (string Title, string Body, string Site, string Launch) ParseToast(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return ("(metin yok)", "", "", "");
        try
        {
            var doc = XDocument.Parse(xml);

            // Açılış bağlantısı: <toast activationType="protocol" launch="msteams:..."> ya da launch="https://..."
            string launch = "";
            var toast = doc.Root;
            var la = ((string?)toast?.Attribute("launch"))?.Trim() ?? "";
            var at = (string?)toast?.Attribute("activationType") ?? "";
            if (la.Length > 0 && (at.Equals("protocol", StringComparison.OrdinalIgnoreCase) ||
                                  la.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                  la.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                launch = la;

            var binding = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "binding");
            var scope = (XContainer?)binding ?? doc;
            var all = scope.Descendants().Where(e => e.Name.LocalName == "text").ToList();

            string site = "";
            var attribution = all.FirstOrDefault(e =>
                string.Equals((string?)e.Attribute("placement"), "attribution", StringComparison.OrdinalIgnoreCase));
            if (attribution != null)
            {
                var v = attribution.Value.Trim();
                site = Services.AppRuleEngine.AsSite(v) ?? v;
                all.Remove(attribution);
            }

            var texts = all.Select(e => e.Value.Trim()).Where(t => t.Length > 0).ToList();
            if (texts.Count == 0) return ("(metin yok)", "", site, launch);
            return (texts[0], string.Join(Environment.NewLine, texts.Skip(1)), site, launch);
        }
        catch
        {
            return ("(okunamayan bildirim)", "", "", "");
        }
    }

    private T ExecuteWithFallback<T>(Func<SqliteConnection, T> action)
    {
        if (!_useCopy)
        {
            try
            {
                using var conn = Open(_dbPath, readOnly: true);
                return action(conn);
            }
            catch (SqliteException)
            {
                // Kilitli/erişilemiyor → kopya moduna geç
                _useCopy = true;
            }
        }

        var copy = CopySnapshot();
        using var c = Open(copy, readOnly: false);
        return action(c);
    }

    private static SqliteConnection Open(string path, bool readOnly)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString();

        var conn = new SqliteConnection(cs);
        conn.Open();
        return conn;
    }

    private string CopySnapshot()
    {
        Directory.CreateDirectory(_tempDir);
        string target = Path.Combine(_tempDir, "wpn_snapshot.db");

        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var t = target + suffix;
            if (File.Exists(t)) File.Delete(t);
        }

        CopyShared(_dbPath, target);
        if (File.Exists(_dbPath + "-wal")) CopyShared(_dbPath + "-wal", target + "-wal");
        return target;
    }

    private static void CopyShared(string src, string dst)
    {
        using var input = new FileStream(src, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}
