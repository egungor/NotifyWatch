using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NotifyWatch.Services;

/// <summary>Edge/Chrome ile "uygulama olarak yüklenen" bir site (PWA) — kısayolu üzerinden.</summary>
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
        return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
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
    public static IntPtr FindWindow(WebApp app)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return true;
            var id = GetWindowAumid(h);
            if (id == null) return true;
            if ((app.Aumid.Length > 0 && id.Equals(app.Aumid, StringComparison.OrdinalIgnoreCase)) ||
                id.Contains(app.AppId, StringComparison.OrdinalIgnoreCase))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Pencereyi küçültülmüşse geri getirip öne alır.</summary>
    public static bool Focus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /*SW_RESTORE*/);
        return SetForegroundWindow(hwnd);
    }

    public static string? GetWindowAumid(IntPtr hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return null;
        try { return GetString(store, PKEY_AppUserModel_ID); }
        catch { return null; }
        finally { Marshal.ReleaseComObject(store); }
    }

    /// <summary>Yalnızca öz test için: bir pencereye AppUserModelID verir (tarayıcının yaptığı gibi).</summary>
    public static bool SetWindowAumid(IntPtr hwnd, string aumid)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return false;
        var pv = new PROPVARIANT { vt = 31 /*VT_LPWSTR*/, p = Marshal.StringToCoTaskMemUni(aumid) };
        try
        {
            var key = PKEY_AppUserModel_ID;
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
}
