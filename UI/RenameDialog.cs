using NotifyWatch.Models;
using NotifyWatch.Services;

namespace NotifyWatch.UI;

/// <summary>
/// Popup'taki "Farklı adla göster…" penceresi: seçili bildirimden bir adlandırma kuralı oluşturur.
/// Örn. Edge'deki web posta istemcisi: "posta.kurum.gov.tr" içeren bildirimler → "Mail".
/// </summary>
internal sealed class RenameDialog : Form
{
    private readonly TextBox _match = new() { Width = 300 };
    private readonly TextBox _name = new() { Width = 300 };
    private readonly ComboBox _open = new() { Width = 300, DropDownStyle = ComboBoxStyle.DropDown };
    private List<WebApp> _webApps = new();
    private readonly CheckBox _onlyThis = new() { AutoSize = true, Text = "Yalnızca bu uygulamanın bildirimlerini izle" };
    private readonly FlowLayoutPanel _swatches = new() { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };
    private int _color = -1;

    public AppRule Rule => new() { Match = _match.Text.Trim(), Name = _name.Text.Trim(), Color = _color, Open = _open.Text.Trim() };
    public bool OnlyThis => _onlyThis.Checked;

    public RenameDialog(NotificationItem item)
    {
        Text = "Farklı adla göster";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9.5f);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        _match.Text = AppRuleEngine.SuggestMatch(item);
        _name.Text = AppRuleEngine.SuggestName(item);
        try { _webApps = WebApps.Scan(); } catch { }
        foreach (var w in _webApps) _open.Items.Add("Masaüstü uygulaması: " + w.Name);
        if (_webApps.Count == 0) _open.Items.Add("(masaüstü uygulaması bulunamadı — uygulamayı açıp yeniden deneyin)");
        _open.SelectionChangeCommitted += (_, _) =>
        {
            int k = _open.SelectedIndex;
            if (k >= 0 && k < _webApps.Count) BeginInvoke(() => _open.Text = _webApps[k].ShortcutPath);
        };
        var suggested = AppRuleEngine.SuggestName(item);
        var guess = _webApps.FirstOrDefault(w => w.Name.Contains(suggested, StringComparison.CurrentCultureIgnoreCase)
                                              || (item.Site.Length > 0 && w.Name.Contains(item.Site, StringComparison.OrdinalIgnoreCase)));
        if (guess != null && AppRuleEngine.IsBrowser(item.OriginalAppName.Length > 0 ? item.OriginalAppName : item.AppName))
            _open.Text = guess.ShortcutPath;
        else if (item.Site.Length > 0) _open.Text = "https://" + item.Site;

        var source = item.OriginalAppName.Length > 0 ? item.OriginalAppName : item.AppName;
        var info = new Label
        {
            AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 10),
            Text = item.Site.Length > 0
                ? $"Bu bildirim {source} üzerinden {item.Site} sitesinden geliyor. Bu siteden gelenler ayrı bir uygulama gibi listelenir."
                : $"Bu bildirim {source} uygulamasından geliyor. Eşleşenler ayrı bir uygulama gibi listelenir."
        };

        for (int i = -1; i < Theme.AvatarHex.Length; i++)
        {
            int idx = i;
            var b = new Button
            {
                Width = 26, Height = 26, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 6, 0),
                Text = idx < 0 ? "A" : "", Font = new Font("Segoe UI", 8f, FontStyle.Bold), Tag = idx,
                BackColor = idx < 0 ? SystemColors.Control : ColorTranslator.FromHtml(Theme.AvatarHex[idx]),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 2;
            b.FlatAppearance.BorderColor = idx == _color ? Color.Black : b.BackColor;
            new ToolTip().SetToolTip(b, idx < 0 ? "Otomatik renk" : "Avatar rengi");
            b.Click += (_, _) => { _color = idx; RefreshSwatches(); };
            _swatches.Controls.Add(b);
        }

        var ok = new Button { Text = "Kaydet", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "İptal", AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, e) =>
        {
            if (_match.Text.Trim().Length == 0 || _name.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "Eşleşme metni ve görünecek ad boş olamaz.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.None;
            }
        };

        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        table.Controls.Add(info);
        table.Controls.Add(new Label { AutoSize = true, Text = "Şunu içeren bildirimler", Margin = new Padding(0, 4, 0, 2) });
        table.Controls.Add(_match);
        table.Controls.Add(new Label
        {
            AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 8),
            Text = "Uygulama adında, sitede, başlıkta ya da metinde aranır. Birden çok koşul için & kullanın."
        });
        table.Controls.Add(new Label { AutoSize = true, Text = "Şu adla gösterilsin", Margin = new Padding(0, 4, 0, 2) });
        table.Controls.Add(_name);
        table.Controls.Add(new Label { AutoSize = true, Text = "Bildirime tıklayınca açılacak adres (isteğe bağlı)", Margin = new Padding(0, 10, 0, 2) });
        table.Controls.Add(_open);
        table.Controls.Add(new Label
        {
            AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 0),
            Text = "Siteyi Edge'den masaüstü uygulaması olarak yüklediyseniz listeden seçin:\naçıksa penceresi öne gelir, yeni sekme açılmaz."
        });
        table.Controls.Add(new Label { AutoSize = true, Text = "Avatar rengi", Margin = new Padding(0, 10, 0, 2) });
        table.Controls.Add(_swatches);
        _onlyThis.Margin = new Padding(0, 12, 0, 0);
        table.Controls.Add(_onlyThis);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        table.Controls.Add(buttons);
        Controls.Add(table);
        RefreshSwatches();
    }

    private void RefreshSwatches()
    {
        foreach (Button b in _swatches.Controls)
            b.FlatAppearance.BorderColor = (int)b.Tag! == _color ? SystemColors.ControlText : b.BackColor;
    }
}
