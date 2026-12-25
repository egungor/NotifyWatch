using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NotifyWatch.Services;

/// <summary>Edge/Chrome ile "uygulama olarak yüklenen" bir site (PWA) — kısayolu üzerinden.</summary>
/// <param name="ShortcutPath">Kurala yazılacak hedef: .lnk yolu ya da "app:&lt;tarayıcı&gt;:&lt;app-id&gt;" (kısayol yoksa).</param>
internal sealed record WebApp(string Name, string ShortcutPath, string AppId, string Aumid);

/// <summary>
/// Tarayıcıdan masaüstü uygulaması olarak yüklenmiş siteleri bulur, açık penceresini öne getirir.
/// Edge/Chrome bu uygulamaların bildirimlerini tarayıcının adıyla gönderir; NotifyWatch Edge'i
/// açarsa boş pencere, adresi açarsa yeni sekme gelir. Kısayol (msedge_proxy.exe --app-id=…) ve
/// kısayolun AppUserModelID'si ise uygulamanın kendi penceresiyle eşleşir.
/// </summary>
internal static class WebApps
{
    private static readonly Regex AppIdRx = new(@"--app-id=([a-p]{32})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CrxRx = new(@"_crx_([a-p]{32})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Başlat menüsü ve masaüstündeki tarayıcı uygulaması kısayollarını listeler.</summary>
    public static List<WebApp> Scan()
    {
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        };
        var result = new List<WebApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }); }
            catch { continue; }
            foreach (var f in files)
            {
                var app = ReadShortcut(f);
                if (app != null && seen.Add(app.AppId)) result.Add(app);
            }
        }
        int fromLinks = result.Count;

        // Açık uygulama pencereleri (kısayolu bulunamasa da seçilebilsin)
        foreach (var (hwnd, aumid) in AppWindows())
        {
            var id = CrxRx.Match(aumid).Groups[1].Value.ToLowerInvariant();
            if (!seen.Add(id)) continue;
            var title = GetTitle(hwnd);
            var browser = aumid.StartsWith("Chrome", StringComparison.OrdinalIgnoreCase) ? "chrome" : "msedge";
            result.Add(new WebApp((title.Length > 0 ? title : id) + " (açık pencere)", $"app:{browser}:{id}", id, aumid));
        }

        Log.Info($"Masaüstü uygulamaları: {fromLinks} kısayol, {result.Count - fromLinks} açık pencere" +
                 (result.Count > 0 ? " — " + string.Join(", ", result.Select(a => a.Name)) : $" (aranan: {string.Join("; ", dirs.Where(d => !string.IsNullOrEmpty(d)))})"));
        return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Tarayıcı uygulaması olan açık pencereler (AppUserModelID'de "_crx_&lt;id&gt;").</summary>
    private static List<(IntPtr, string)> AppWindows()
    {
        var list = new List<(IntPtr, string)>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;
            var (id, relaunch) = GetWindowIds(h);
            if (id != null && CrxRx.IsMatch(id)) list.Add((h, id));
            else if (relaunch != null && AppIdRx.Match(relaunch) is { Success: true } m)
                list.Add((h, (id ?? "MSEdge") + "._crx_" + m.Groups[1].Value));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static string GetTitle(IntPtr h)
    {
        var sb = new System.Text.StringBuilder(256);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    /// <summary>"app:msedge:&lt;id&gt;" hedefi → (tarayıcı, id).</summary>
    public static WebApp? FromTarget(string target)
    {
        var p = target.Split(':');
        if (p.Length != 3 || !p[0].Equals("app", StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(p[2], "^[a-p]{32}$", RegexOptions.IgnoreCase))
            return null;
        return new WebApp(p[2], target, p[2].ToLowerInvariant(), "");
    }

    /// <summary>Kısayolu olmayan uygulamayı tarayıcının proxy'siyle başlatır (msedge_proxy.exe --app-id=…).</summary>
    public static bool LaunchById(string target, out string detail)
    {
        var p = target.Split(':');
        bool chrome = p[1].Equals("chrome", StringComparison.OrdinalIgnoreCase);
        var candidates = chrome
            ? new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }
                .Select(f => Path.Combine(Environment.GetFolderPath(f), @"Google\Chrome\Application\chrome_proxy.exe"))
            : new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData }
                .Select(f => Path.Combine(Environment.GetFolderPath(f), @"Microsoft\Edge\Application\msedge_proxy.exe"));
        var exe = candidates.FirstOrDefault(File.Exists);
        if (exe == null) { detail = "tarayıcı bulunamadı"; return false; }
        var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
        psi.ArgumentList.Add("--app-id=" + p[2].ToLowerInvariant());
        System.Diagnostics.Process.Start(psi);
        detail = $"{Path.GetFileName(exe)} --app-id={p[2]}";
        return true;
    }

    /// <summary>Kısayol bir tarayıcı uygulamasıysa (argümanlarda --app-id) bilgilerini döner.</summary>
    public static WebApp? ReadShortcut(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0 /*GPS_DEFAULT*/, ref iid, out var store) != 0 || store == null)
                return null;
            try
            {
                var args = GetString(store, PKEY_Link_Arguments) ?? "";
                var m = AppIdRx.Match(args);
                if (!m.Success) m = AppIdRx.Match(RawText(path)); // özellik okunamazsa dosyanın kendisinden
                if (!m.Success) return null;
                var aumid = GetString(store, PKEY_AppUserModel_ID) ?? "";
                return new WebApp(Path.GetFileNameWithoutExtension(path), path, m.Groups[1].Value.ToLowerInvariant(), aumid);
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch (Exception ex)
        {
            Log.Info($"Kısayol okunamadı ({path}): {ex.Message}");
            return null;
        }
    }

    /// <summary>Uygulamanın açık penceresini bulur.</summary>
    /// <summary>.lnk dosyasının metin içeriği (UTF-16 ve ANSI); argümanlar dosyada düz metin durur.</summary>
    private static string RawText(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (fi.Length > 1_000_000) return "";
            var b = File.ReadAllBytes(path);
            var sb = new System.Text.StringBuilder();
            sb.Append(System.Text.Encoding.Unicode.GetString(b));
            if (b.Length > 1) sb.Append(System.Text.Encoding.Unicode.GetString(b, 1, b.Length - 1));
            sb.Append(System.Text.Encoding.Latin1.GetString(b));
            return sb.ToString();
        }
        catch { return ""; }
    }

    /// <summary>
    /// Uygulamanın açık penceresini bulur: pencerenin AppUserModelID'si kısayolunkiyle aynıysa ya da
    /// app-id'yi içeriyorsa, veya pencerenin "yeniden başlatma komutu" (Chromium uygulama pencerelerine
    /// görev çubuğuna sabitleme için yazar) --app-id=&lt;id&gt; içeriyorsa.
    /// </summary>
    public static IntPtr FindWindow(WebApp app)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return true;
            var (id, relaunch) = GetWindowIds(h);
            if ((id != null && ((app.Aumid.Length > 0 && id.Equals(app.Aumid, StringComparison.OrdinalIgnoreCase)) ||
                                id.Contains(app.AppId, StringComparison.OrdinalIgnoreCase))) ||
                (relaunch != null && relaunch.Contains(app.AppId, StringComparison.OrdinalIgnoreCase)))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        if (found == IntPtr.Zero) LogBrowserWindows(app);
        return found;
    }

    private static readonly string[] BrowserProcs = { "msedge", "chrome" };

    /// <summary>
    /// Kimlik eşleşmezse yedek yol: tarayıcı sürecinin, başlığı "… - Microsoft Edge" / "… - Google Chrome"
    /// ile bitmeyen (yani normal tarayıcı penceresi olmayan) üst pencereleri uygulama pencereleridir.
    /// Başlığında ipuçlarından biri (kısayol adı, kural adı, site) geçen seçilir; hiçbiri geçmiyorsa ve
    /// tek bir uygulama penceresi varsa o seçilir.
    /// </summary>
    public static IntPtr FindWindowByTitle(IEnumerable<string> hints, IReadOnlyCollection<string>? processNames = null)
    {
        var procs = processNames ?? BrowserProcs;
        var keys = hints.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim())
                        .Where(h => h.Length >= 2).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        var candidates = new List<(IntPtr H, string Title)>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;
            var title = Normalize(GetTitle(h));
            if (title.Length == 0) return true;
            GetWindowThreadProcessId(h, out var pid);
            string proc;
            try { proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { return true; }
            if (!procs.Any(p => proc.Equals(p, StringComparison.OrdinalIgnoreCase))) return true;
            if (title.EndsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase) ||
                title.EndsWith("Google Chrome", StringComparison.OrdinalIgnoreCase) ||
                title.EndsWith("Chromium", StringComparison.OrdinalIgnoreCase)) return true;
            candidates.Add((h, title));
            return true;
        }, IntPtr.Zero);

        foreach (var k in keys)
        {
            var hit = candidates.FirstOrDefault(c => c.Title.Contains(k, StringComparison.CurrentCultureIgnoreCase));
            if (hit.H != IntPtr.Zero)
            {
                Log.Info($"Uygulama penceresi başlıktan bulundu: \"{hit.Title}\" (ipucu: {k})");
                return hit.H;
            }
        }
        if (candidates.Count == 1)
        {
            Log.Info($"Uygulama penceresi tek aday olarak seçildi: \"{candidates[0].Title}\"");
            return candidates[0].H;
        }
        Log.Info($"Başlıktan da bulunamadı. İpuçları: {string.Join(", ", keys)}; uygulama penceresi adayları: " +
                 (candidates.Count > 0 ? string.Join(" | ", candidates.Select(c => "\"" + c.Title + "\"")) : "yok"));
        return IntPtr.Zero;
    }

    /// <summary>Başlıktaki görünmez karakterleri atar (Edge "Microsoft\u200b Edge" yazar).</summary>
    private static string Normalize(string s) =>
        new string(s.Where(c => c != '\u200b' && c != '\u200c' && c != '\u200d' && c != '\u200e' && c != '\u200f' && c != '\ufeff').ToArray())
            .Replace("  ", " ").Trim();

    /// <summary>Tanı için: tarayıcı süreçlerinin görünür pencerelerini ve kimliklerini kayda yazar.</summary>
    private static void LogBrowserWindows(WebApp app)
    {
        try
        {
            var lines = new List<string>();
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;
                GetWindowThreadProcessId(h, out var pid);
                string proc;
                try { proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { return true; }
                if (!proc.Contains("msedge", StringComparison.OrdinalIgnoreCase) && !proc.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return true;
                var (id, relaunch) = GetWindowIds(h);
                var t = GetTitle(h);
                lines.Add($"  [{proc}] \"{(t.Length > 60 ? t[..60] : t)}\" aumid={id ?? "-"} relaunch={relaunch ?? "-"}");
                return lines.Count < 15;
            }, IntPtr.Zero);
            Log.Info($"Uygulama penceresi bulunamadı (app-id={app.AppId}, kısayol aumid={(app.Aumid.Length > 0 ? app.Aumid : "-")}). Tarayıcı pencereleri:" +
                     (lines.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, lines) : " yok"));
        }
        catch { }
    }

    /// <summary>
    /// Pencereyi küçültülmüşse geri getirip öne alır. Windows arka plandaki süreçlerin öne almasını
    /// engelleyebildiği için önce normal yol, olmazsa giriş kuyruğunu bağlama + Alt tuşu yolu denenir.
    /// </summary>
    public static bool Focus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /*SW_RESTORE*/);
        else ShowWindow(hwnd, 5 /*SW_SHOW*/);
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return true;

        uint me = GetCurrentThreadId();
        uint fg = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        bool attached = fg != 0 && fg != me && AttachThreadInput(me, fg, true);
        try
        {
            // Alt tuşuna basıp bırakmak "son giriş bu süreçten" sayılmasını sağlar
            keybd_event(0x12 /*VK_MENU*/, 0, 0, UIntPtr.Zero);
            keybd_event(0x12, 0, 2 /*KEYEVENTF_KEYUP*/, UIntPtr.Zero);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally { if (attached) AttachThreadInput(me, fg, false); }

        bool ok = GetForegroundWindow() == hwnd;
        if (!ok)
        {
            // Son çare: görev çubuğunda yanıp sönsün; en azından yeni pencere açılmasın
            FlashWindow(hwnd, true);
            Log.Info("Pencere bulundu ama Windows öne getirmeye izin vermedi; görev çubuğunda işaretlendi.");
        }
        return true; // pencere var: yeni pencere açma
    }

    private static (string? Aumid, string? Relaunch) GetWindowIds(IntPtr hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return (null, null);
        try { return (GetString(store, PKEY_AppUserModel_ID), GetString(store, PKEY_AppUserModel_RelaunchCommand)); }
        catch { return (null, null); }
        finally { Marshal.ReleaseComObject(store); }
    }

    public static string? GetWindowAumid(IntPtr hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return null;
        try { return GetString(store, PKEY_AppUserModel_ID); }
        catch { return null; }
        finally { Marshal.ReleaseComObject(store); }
    }

    /// <summary>Yalnızca öz test için.</summary>
    public static bool SetWindowRelaunch(IntPtr hwnd, string cmd) => SetWindowProp(hwnd, PKEY_AppUserModel_RelaunchCommand, cmd);

    /// <summary>Yalnızca öz test için: bir pencereye AppUserModelID verir (tarayıcının yaptığı gibi).</summary>
    public static bool SetWindowAumid(IntPtr hwnd, string aumid) => SetWindowProp(hwnd, PKEY_AppUserModel_ID, aumid);

    private static bool SetWindowProp(IntPtr hwnd, PROPERTYKEY key0, string aumid)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return false;
        var pv = new PROPVARIANT { vt = 31 /*VT_LPWSTR*/, p = Marshal.StringToCoTaskMemUni(aumid) };
        try
        {
            var key = key0;
            return store.SetValue(ref key, ref pv) == 0 && store.Commit() == 0;
        }
        finally
        {
            PropVariantClear(ref pv);
            Marshal.ReleaseComObject(store);
        }
    }

    private static string? GetString(IPropertyStore store, PROPERTYKEY key)
    {
        if (store.GetValue(ref key, out var pv) != 0) return null;
        try { return pv.vt == 31 && pv.p != IntPtr.Zero ? Marshal.PtrToStringUni(pv.p) : null; }
        finally { PropVariantClear(ref pv); }
    }

    // ---- interop ----
    private static readonly PROPERTYKEY PKEY_AppUserModel_ID = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
    private static readonly PROPERTYKEY PKEY_AppUserModel_RelaunchCommand = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 2);
    private static readonly PROPERTYKEY PKEY_Link_Arguments = new(new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"), 100);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid; public uint pid;
        public PROPERTYKEY(Guid g, uint p) { fmtid = g; pid = p; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt, r1, r2, r3;
        public IntPtr p, p2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int Commit();
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr pbc, int flags, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pv);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] private static extern bool FlashWindow(IntPtr h, bool invert);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
}
