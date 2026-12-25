using NotifyWatch.Models;
using NotifyWatch.Services;

namespace NotifyWatch.UI;

internal sealed class SettingsForm : Form
{
    private readonly AppSettings _s;

    private readonly ComboBox _source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly NumericUpDown _interval = new() { Minimum = 500, Maximum = 10000, Increment = 250, Width = 90 };
    private readonly ComboBox _filterMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly TextBox _apps = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 300, Height = 90, AcceptsReturn = true };
    private readonly TextBox _rules = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 300, Height = 70, AcceptsReturn = true };
    private readonly ComboBox _knownApps = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly CheckBox _blink = new() { Text = "Yeni bildirimde tray ikonunu yanıp söndür", AutoSize = true };
    private readonly CheckBox _sound = new() { Text = "Ses çal", AutoSize = true };
    private readonly CheckBox _balloon = new() { Text = "Tray balon bildirimi göster", AutoSize = true };
    private readonly CheckBox _popupOnNew = new() { Text = "Yeni bildirimde popup'ı kısa süre aç (sabitli değilken)", AutoSize = true };
    private readonly NumericUpDown _autoHide = new() { Minimum = 2, Maximum = 120, Width = 70 };
    private readonly CheckBox _pinned = new() { Text = "Popup'ı sabitle (her zaman açık, en üstte)", AutoSize = true };
    private readonly CheckBox _startup = new() { Text = "Windows ile birlikte başlat", AutoSize = true };
    private readonly ComboBox _click = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly ComboBox _style = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly TrackBar _opacity = new() { Minimum = 50, Maximum = 100, TickFrequency = 10, Width = 200 };
    private readonly Label _opacityValue = new() { AutoSize = true };
    private readonly NumericUpDown _maxItems = new() { Minimum = 20, Maximum = 5000, Increment = 50, Width = 90 };

    public bool SourceChanged { get; private set; }
    /// <summary>Kullanıcı "Kaydet"e bastı (pencere modsuz açıldığı için DialogResult yerine bu kullanılır).</summary>
    public bool Saved { get; private set; }
    public bool StartWithWindows => _startup.Checked;

    public SettingsForm(AppSettings settings, IReadOnlyDictionary<string, string> knownApps, bool webView2Missing = false,
        string? webViewError = null, Action? retryModern = null)
    {
        _s = settings;

        Text = "NotifyWatch – Ayarlar";
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.Sizable;
        Padding = new Padding(12);

        _source.Items.AddRange(new object[]
        {
            "Otomatik (önerilen)",
            "UserNotificationListener (Windows API)",
            "Bildirim veritabanı (wpndatabase.db)"
        });
        _filterMode.Items.AddRange(new object[]
        {
            "Tüm uygulamalar",
            "Yalnızca listedeki uygulamalar",
            "Listedekiler hariç tümü"
        });

        foreach (var kv in knownApps.OrderBy(k => k.Value, StringComparer.CurrentCultureIgnoreCase))
            _knownApps.Items.Add(new AppChoice(kv.Key, kv.Value));

        var addBtn = new Button { Text = "Listeye ekle", AutoSize = true };
        addBtn.Click += (_, _) =>
        {
            if (_knownApps.SelectedItem is AppChoice c)
            {
                var lines = _apps.Lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
                if (!lines.Contains(c.Name, StringComparer.OrdinalIgnoreCase)) lines.Add(c.Name);
                _apps.Lines = lines.ToArray();
            }
        };

        _opacity.ValueChanged += (_, _) => _opacityValue.Text = $"%{_opacity.Value}";

        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Row(string label, Control control)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 12, 3) });
            table.Controls.Add(control);
        }
        void Full(Control control)
        {
            table.Controls.Add(control);
            table.SetColumnSpan(control, 2);
        }
        FlowLayoutPanel Flow(params Control[] controls)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            f.Controls.AddRange(controls);
            return f;
        }
        Label Header(string text) => new()
        {
            Text = text,
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 9.5f),
            Margin = new Padding(0, 12, 0, 4)
        };

        if (webView2Missing || webViewError != null)
        {
            var notice = new FlowLayoutPanel
            {
                AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                BackColor = Color.FromArgb(255, 244, 229), Padding = new Padding(10, 8, 10, 8), Margin = new Padding(0, 0, 0, 6)
            };
            notice.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = Color.FromArgb(90, 50, 10),
                Text = webViewError == null
                    ? "Yeni görünümlü ayarlar penceresi için Microsoft Edge WebView2 Runtime gerekiyor ve bu bilgisayarda bulunamadı. " +
                      "Şimdilik klasik ayarlar penceresi açıldı."
                    : "Yeni görünümlü ayarlar penceresi bu bilgisayarda açılamadı; klasik pencere kullanılıyor. Sebep:\n" + webViewError
            });
            var logLink = new LinkLabel { AutoSize = true, Text = "Sorun giderme kaydını aç", Margin = new Padding(0, 6, 0, 0) };
            logLink.LinkClicked += (_, _) =>
            {
                try
                {
                    var args = File.Exists(Log.FilePath) ? $"/select,\"{Log.FilePath}\"" : $"\"{Log.Dir}\"";
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
                }
                catch { }
            };
            var link = new LinkLabel { AutoSize = true, Text = webViewError == null ? "WebView2 Runtime'ı indir (Microsoft)" : "WebView2 Runtime'ı güncelle / yeniden kur (Microsoft)", Margin = new Padding(0, 6, 0, 0) };
            link.LinkClicked += (_, _) =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
                }
                catch { }
            };
            notice.Controls.Add(link);
            if (webViewError != null) notice.Controls.Add(logLink);
            if (retryModern != null)
            {
                var retry = new LinkLabel
                {
                    AutoSize = true, Margin = new Padding(0, 6, 0, 0),
                    Text = "Yeni görünümlü pencereyi tekrar dene (WebView2'yi güncelledikten sonra)"
                };
                retry.LinkClicked += (_, _) => { Close(); retryModern(); };
                notice.Controls.Add(retry);
            }
            Full(notice);
        }

        Full(Header("Kaynak"));
        Row("Bildirim kaynağı:", _source);
        Row("Yoklama aralığı:", Flow(_interval, new Label { Text = "ms", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }));

        Full(Header("Uygulama filtresi"));
        Row("Filtre:", _filterMode);
        Row("Uygulamalar\n(her satıra bir ad\nveya AUMID parçası):", _apps);
        Row("Görülenler:", Flow(_knownApps, addBtn));

        Row("Adlandırma kuralları\n(her satıra:\niçerirse = ad | adres):", _rules);

        Full(Header("Uyarı"));
        Full(_blink);
        Full(_sound);
        Full(_balloon);
        Full(Flow(_popupOnNew));
        Row("Otomatik kapanma:", Flow(_autoHide, new Label { Text = "sn", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }));

        Full(Header("Popup"));
        _style.Items.AddRange(new object[] { "Minimal liste", "Kartlar", "Uygulama yığınları", "Zaman çizelgesi", "Simge ızgarası" });
        Row("Tasarım:", _style);
        _click.Items.AddRange(new object[] { "Uygulamayı aç ve okundu say", "Yalnızca okundu say" });
        Row("Bildirime tıklayınca:", _click);
        Full(_pinned);
        Row("Opaklık:", Flow(_opacity, _opacityValue));
        Row("Geçmiş limiti:", Flow(_maxItems, new Label { Text = "kayıt", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }));

        Full(Header("Genel"));
        Full(_startup);

        var ok = new Button { Text = "Kaydet", AutoSize = true };
        var cancel = new Button { Text = "İptal", AutoSize = true };
        ok.Click += (_, _) => { SaveToSettings(); Saved = true; Close(); };
        cancel.Click += (_, _) => Close();
        AcceptButton = ok;
        CancelButton = cancel;

        // Düğmeler her zaman görünür alt şeritte; ayarlar alanı ekrana sığmazsa kaydırılır
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Padding = new Padding(0, 10, 0, 0)
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        table.Dock = DockStyle.Top;
        var scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroller.Controls.Add(table);

        Controls.Add(scroller);
        Controls.Add(buttons);
        LoadFromSettings();

        // Boyut: içeriğe göre, ama çalışma alanını aşmadan
        var pref = table.GetPreferredSize(Size.Empty);
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        int chromeW = Width - ClientSize.Width, chromeH = Height - ClientSize.Height;
        int w = pref.Width + Padding.Horizontal + SystemInformation.VerticalScrollBarWidth + 8 + chromeW;
        int h = pref.Height + buttons.GetPreferredSize(Size.Empty).Height + Padding.Vertical + 8 + chromeH;
        Size = new Size(Math.Min(w, wa.Width - 40), Math.Min(h, wa.Height - 40));
        MinimumSize = new Size(Math.Min(w, 420), Math.Min(h, 320));
    }

    private void LoadFromSettings()
    {
        _source.SelectedIndex = (int)_s.Source;
        _interval.Value = Math.Clamp(_s.PollIntervalMs, 500, 10000);
        _filterMode.SelectedIndex = (int)_s.Filter;
        _apps.Lines = _s.FilterApps.ToArray();
        _rules.Lines = _s.AppRules.Select(r => r.Open.Length > 0 ? $"{r.Match} = {r.Name} | {r.Open}" : $"{r.Match} = {r.Name}").ToArray();
        _blink.Checked = _s.BlinkTrayIcon;
        _sound.Checked = _s.PlaySound;
        _balloon.Checked = _s.ShowBalloon;
        _popupOnNew.Checked = _s.ShowPopupOnNew;
        _autoHide.Value = Math.Clamp(_s.AutoHideSeconds, 2, 120);
        _pinned.Checked = _s.PopupPinned;
        _style.SelectedIndex = (int)_s.PopupStyle;
        _click.SelectedIndex = (int)_s.ClickAction;
        _opacity.Value = (int)Math.Round(Math.Clamp(_s.PopupOpacity, 0.5, 1.0) * 100);
        _opacityValue.Text = $"%{_opacity.Value}";
        _maxItems.Value = Math.Clamp(_s.MaxItems, 20, 5000);
        _startup.Checked = StartupManager.IsEnabled();
    }

    private void SaveToSettings()
    {
        var newSource = (SourceMode)_source.SelectedIndex;
        SourceChanged = newSource != _s.Source;
        _s.Source = newSource;
        _s.PollIntervalMs = (int)_interval.Value;
        _s.Filter = (FilterMode)_filterMode.SelectedIndex;
        _s.FilterApps = _apps.Lines.Select(l => l.Trim()).Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var oldColors = _s.AppRules.ToDictionary(r => r.Match, r => r.Color, StringComparer.OrdinalIgnoreCase);
        _s.AppRules = _rules.Lines
            .Select(l => l.Split('=', 2))
            .Where(p => p.Length == 2 && p[0].Trim().Length > 0 && p[1].Trim().Length > 0)
            .Select(p =>
            {
                var nameAndOpen = p[1].Split('|', 2);
                return new AppRule
                {
                    Match = p[0].Trim(), Name = nameAndOpen[0].Trim(),
                    Open = nameAndOpen.Length > 1 ? nameAndOpen[1].Trim() : "",
                    Color = oldColors.TryGetValue(p[0].Trim(), out var c) ? c : -1
                };
            })
            .Where(r => r.Name.Length > 0)
            .ToList();
        _s.BlinkTrayIcon = _blink.Checked;
        _s.PlaySound = _sound.Checked;
        _s.ShowBalloon = _balloon.Checked;
        _s.ShowPopupOnNew = _popupOnNew.Checked;
        _s.AutoHideSeconds = (int)_autoHide.Value;
        _s.PopupOpacity = _opacity.Value / 100.0;
        _s.PopupStyle = (PopupStyle)Math.Max(0, _style.SelectedIndex);
        _s.ClickAction = (ClickAction)Math.Max(0, _click.SelectedIndex);
        _s.MaxItems = (int)_maxItems.Value;
        // PopupPinned, PopupForm.Pinned üzerinden uygulanır (WantPinned ile)
    }

    public bool WantPinned => _pinned.Checked;

    private sealed record AppChoice(string Id, string Name)
    {
        public override string ToString() => Name == Id ? Name : $"{Name}   ({Id})";
    }
}
