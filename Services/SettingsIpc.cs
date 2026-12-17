using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using NotifyWatch.Models;
using NotifyWatch.UI;

namespace NotifyWatch.Services;

/// <summary>
/// Ana süreç tarafı: modern ayarlar penceresini (WebView2) AYRI BİR SÜREÇTE çalıştırır.
/// WebView2 çalışma zamanı yerel kodda çökerse (ör. 0x80000003, EmbeddedBrowserWebView.dll)
/// yalnızca bu alt süreç ölür; NotifyWatch çalışmaya devam eder ve klasik pencereye geçer.
///
/// Haberleşme: isimli boru (named pipe) üzerinden satır başına bir JSON mesajı.
///   ana → alt : state | activate | close
///   alt → ana : ready | failed | closed | set | startup | pause | filterApps | action | page
/// </summary>
internal sealed class SettingsProcess : IDisposable
{
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    private readonly ISettingsHost _host;
    private NamedPipeServerStream? _pipe;
    private StreamWriter? _writer;
    private Process? _proc;
    private bool _closedNormally;
    private bool _failed;

    /// <summary>Pencere açılamadı ya da süreç çöktü. Argüman: kullanıcıya gösterilecek sebep.</summary>
    public event EventHandler<string>? Failed;
    /// <summary>Ayarlar sayfası yüklendi ve kullanıma hazır.</summary>
    public event EventHandler? Ready;
    /// <summary>Alt süreç sona erdi (normal ya da değil).</summary>
    public event EventHandler? Exited;

    public bool IsRunning => _proc is { HasExited: false };

    public SettingsProcess(ISettingsHost host) => _host = host;

    /// <summary>Alt süreci başlatır ve kapanana kadar mesajları işler (UI iş parçacığından çağrılmalı).</summary>
    public async Task RunAsync(string? extraArgs = null)
    {
        string pipeName = "NotifyWatch.Settings." + Guid.NewGuid().ToString("N");
        try
        {
            _pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var psi = new ProcessStartInfo(exe, $"--settings-ui {pipeName}" + (extraArgs != null ? " " + extraArgs : ""))
            {
                UseShellExecute = false
            };
            _proc = Process.Start(psi) ?? throw new InvalidOperationException("Süreç başlatılamadı");
            Log.Info($"Ayarlar süreci başlatıldı (pid {_proc.Id})");
            try { AllowSetForegroundWindow(_proc.Id); } catch { }
        }
        catch (Exception ex)
        {
            Fail($"Ayarlar penceresi başlatılamadı: {ex.Message}", ex);
            Exited?.Invoke(this, EventArgs.Empty);
            return;
        }

        // Bağlantıyı bekle; bu sırada süreç çökerse beklemeyi bırak
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
        {
            var connect = _pipe.WaitForConnectionAsync(cts.Token);
            var exited = _proc.WaitForExitAsync();
            await Task.WhenAny(connect, exited);
            if (!connect.IsCompletedSuccessfully)
            {
                cts.Cancel();
                try { await connect; } catch { }
                await FinishAsync();
                return;
            }
        }

        var enc = new UTF8Encoding(false);
        _writer = new StreamWriter(_pipe, enc) { AutoFlush = true, NewLine = "\n" };
        var reader = new StreamReader(_pipe, enc);
        SendState();

        while (true)
        {
            string? line;
            try { line = await reader.ReadLineAsync(); }
            catch (IOException) { line = null; }
            catch (ObjectDisposedException) { line = null; }
            if (line == null) break;
            Handle(line);
        }

        await FinishAsync();
    }

    private async Task FinishAsync()
    {
        int code = 0;
        if (_proc != null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException) { }
            code = _proc.HasExited ? _proc.ExitCode : -1;
        }

        if (!_closedNormally && !_failed)
        {
            string reason = code switch
            {
                unchecked((int)0x80000003) => "WebView2 bileşeni çöktü (kod 0x80000003). Bu genellikle eski ya da bozuk bir WebView2 sürümünden kaynaklanır.",
                -1 => "Ayarlar penceresi yanıt vermedi.",
                _ => $"Ayarlar penceresi beklenmedik şekilde kapandı (çıkış kodu 0x{code:X8})."
            };
            Fail(reason);
        }
        else
        {
            Log.Info($"Ayarlar süreci kapandı (çıkış kodu {code})");
        }

        Dispose();
        Exited?.Invoke(this, EventArgs.Empty);
    }

    private void Handle(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "ready":
                    Log.Info("Ayarlar penceresi hazır");
                    Ready?.Invoke(this, EventArgs.Empty);
                    break;
                case "failed":
                    Fail(root.TryGetProperty("error", out var e) ? e.GetString() ?? "bilinmeyen hata" : "bilinmeyen hata");
                    break;
                case "closed":
                    _closedNormally = true;
                    break;
                case "set":
                    _host.ApplySetting(root.GetProperty("key").GetString() ?? "", root.GetProperty("value").Clone());
                    break;
                case "startup":
                    _host.SetStartup(root.GetProperty("value").GetBoolean());
                    SendState();
                    break;
                case "pause":
                    _host.SetPaused(root.GetProperty("value").GetBoolean());
                    break;
                case "filterApps":
                    _host.SetFilterApps(root.GetProperty("value").EnumerateArray()
                        .Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList());
                    break;
                case "appRules":
                    _host.SetAppRules(SettingsWindow.ParseRules(root.GetProperty("value")));
                    break;
                case "action":
                    _host.RunAction(root.GetProperty("name").GetString() ?? "");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Ayarlar sürecinden gelen mesaj işlenemedi", ex);
        }
    }

    public void SendState()
    {
        var state = _host.BuildSettingsState();
        state["type"] = "state";
        Send(JsonSerializer.Serialize(state, SettingsWindow.JsonOptions));
    }

    public void Activate()
    {
        if (_proc != null) { try { AllowSetForegroundWindow(_proc.Id); } catch { } }
        Send("{\"type\":\"activate\"}");
    }

    public void Close() => Send("{\"type\":\"close\"}");

    private void Send(string json)
    {
        if (_writer == null) return;
        try { _writer.WriteLine(json); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private void Fail(string reason, Exception? ex = null)
    {
        if (_failed) return;
        _failed = true;
        Log.Error("Modern ayarlar penceresi kullanılamadı: " + reason, ex);
        Failed?.Invoke(this, reason);
    }

    public void Dispose()
    {
        try { _writer?.Dispose(); } catch { }
        try { _pipe?.Dispose(); } catch { }
        _writer = null;
        _pipe = null;
    }
}

/// <summary>
/// Alt süreç tarafı ("NotifyWatch.exe --settings-ui &lt;boru&gt;"): yalnızca ayarlar penceresini gösterir,
/// tüm değişiklikleri ana sürece iletir.
/// </summary>
internal static class SettingsChild
{
    public static int Run(string pipeName, bool crashTest, bool setTest = false)
    {
        Log.Prefix = "[ayarlar süreci] ";
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { pipe.Connect(10000); }
        catch (Exception ex) { Log.Error("Ana sürece bağlanılamadı", ex); return 3; }

        var enc = new UTF8Encoding(false);
        var reader = new StreamReader(pipe, enc);
        var writer = new StreamWriter(pipe, enc) { AutoFlush = true, NewLine = "\n" };
        var host = new ProxyHost(writer);

        var first = reader.ReadLine();
        if (first == null) return 3;
        host.UpdateState(first);
        Theme.Initialize(host.Settings);

        if (crashTest)
            Environment.FailFast("Öz test: ayarlar süreci bilerek çökertildi");

        int exitCode = 0;
        var window = new SettingsWindow(host);
        window.InitializationFailed += (_, ex) =>
        {
            exitCode = 2;
            host.Send(new { type = "failed", error = $"{ex.GetType().Name}: {ex.Message}" });
        };
        window.FormClosed += (_, _) => { if (exitCode == 0) host.Send(new { type = "closed" }); };
        window.Shown += async (_, _) =>
        {
            var ready = await window.Ready;
            if (ready) host.Send(new { type = "ready" });
            // Öz test: sayfadan gelmiş gibi bir ayar değişikliği gönder
            if (ready && setTest) host.ApplySetting("PlaySound", JsonDocument.Parse("true").RootElement.Clone());
        };
        window.Shown += async (_, _) => await ReadLoopAsync(reader, host, window);

        Application.Run(window);
        return exitCode;
    }

    private static async Task ReadLoopAsync(StreamReader reader, ProxyHost host, SettingsWindow window)
    {
        while (true)
        {
            string? line;
            try { line = await reader.ReadLineAsync(); }
            catch { line = null; }
            if (line == null) break; // ana süreç gitti

            try
            {
                using var doc = JsonDocument.Parse(line);
                switch (doc.RootElement.GetProperty("type").GetString())
                {
                    case "state":
                        bool themeChanged = host.UpdateState(line);
                        if (themeChanged) Theme.Refresh(); // Theme.Changed → pencere kendini günceller
                        else window.PushState();
                        break;
                    case "activate":
                        if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
                        window.Activate();
                        break;
                    case "close":
                        window.Close();
                        return;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Ana süreçten gelen mesaj işlenemedi", ex);
            }
        }
        if (!window.IsDisposed) window.Close();
    }

    /// <summary>Ayarlar penceresine durum sağlayan ve değişiklikleri ana sürece ileten vekil.</summary>
    private sealed class ProxyHost : ISettingsHost
    {
        private readonly StreamWriter _writer;
        private Dictionary<string, object?> _state = new();

        public AppSettings Settings { get; } = new();

        public ProxyHost(StreamWriter writer) => _writer = writer;

        /// <summary>Yeni durumu saklar; tema/vurgu değiştiyse true döner.</summary>
        public bool UpdateState(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var dict = new Dictionary<string, object?>();
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Name is "type" or "page") continue;
                dict[p.Name] = p.Value.Clone();
            }
            _state = dict;

            bool changed = false;
            if (doc.RootElement.TryGetProperty("s", out var s))
            {
                var incoming = JsonSerializer.Deserialize<AppSettings>(s.GetRawText(), SettingsWindow.JsonOptions);
                if (incoming != null)
                {
                    changed = incoming.Theme != Settings.Theme || incoming.Accent != Settings.Accent;
                    Settings.Theme = incoming.Theme;
                    Settings.Accent = incoming.Accent;
                }
            }
            return changed;
        }

        public Dictionary<string, object?> BuildSettingsState() => new(_state);

        public void Send(object message)
        {
            try { _writer.WriteLine(JsonSerializer.Serialize(message, SettingsWindow.JsonOptions)); }
            catch { }
        }

        public void ApplySetting(string key, JsonElement value) => Send(new { type = "set", key, value });
        public void SetStartup(bool enabled) => Send(new { type = "startup", value = enabled });
        public void SetPaused(bool paused) => Send(new { type = "pause", value = paused });
        public void SetFilterApps(List<string> apps) => Send(new { type = "filterApps", value = apps });
        public void SetAppRules(List<AppRule> rules) => Send(new { type = "appRules", value = rules });
        public void RunAction(string name) => Send(new { type = "action", name });
    }
}
