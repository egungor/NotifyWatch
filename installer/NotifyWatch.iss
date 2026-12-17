; NotifyWatch kurulum betiği (Inno Setup 6)
; Derleme (CI yapar):
;   ISCC.exe /DAppVersion=1.4.0 /DAppSrc=<publish klasörü> /DWebViewSrc=<WebView2 Fixed klasörü> /DOutDir=<çıktı> installer\NotifyWatch.iss
;
; - Kullanıcı klasörüne kurar (%LOCALAPPDATA%\Programs\NotifyWatch), yönetici izni istemez.
; - Microsoft Edge WebView2'nin sabit sürümünü (Fixed Version) {app}\WebView2 altına koyar:
;   bilgisayardaki WebView2 eski ya da bozuk olsa, internet olmasa da ayarlar penceresi çalışır.
; - Windows 10'da sabit sürüm için gereken klasör izinlerini verir (Microsoft belgesi, Fixed Version 120+).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef AppSrc
  #define AppSrc "..\out\app"
#endif
#ifndef WebViewSrc
  #define WebViewSrc "..\out\webview2"
#endif
#ifndef OutDir
  #define OutDir "..\dist"
#endif

#define AppName "NotifyWatch"
#define AppExe "NotifyWatch.exe"

[Setup]
AppId={{6C3E2A51-9B7D-4C2E-8F4A-2D7B1E5A9C10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=egungor
AppPublisherURL=https://github.com/egungor/NotifyWatch
AppSupportURL=https://github.com/egungor/NotifyWatch/issues
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutDir}
OutputBaseFilename=NotifyWatch-{#AppVersion}-setup-win-x64
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/normal
SolidCompression=yes
LZMANumBlockThreads=4
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "startup"; Description: "Windows ile birlikte başlat"; GroupDescription: "Ek seçenekler:"
Name: "desktopicon"; Description: "Masaüstüne kısayol oluştur"; GroupDescription: "Ek seçenekler:"; Flags: unchecked

[Files]
Source: "{#AppSrc}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#WebViewSrc}\*"; DestDir: "{app}\WebView2"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Eski sabit sürüm dosyaları yenisiyle karışmasın
Type: filesandordirs; Name: "{app}\WebView2"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Uygulamadaki "Windows ile başlat" ayarıyla aynı kayıt
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
; Windows 10: sabit sürüm WebView2'nin görüntü süreci App Container içinde çalışır; klasöre okuma izni gerekir
Filename: "{sys}\icacls.exe"; Parameters: """{app}\WebView2"" /grant *S-1-15-2-2:(OI)(CI)(RX)"; Flags: runhidden waituntilterminated; StatusMsg: "WebView2 izinleri ayarlanıyor..."
Filename: "{sys}\icacls.exe"; Parameters: """{app}\WebView2"" /grant *S-1-15-2-1:(OI)(CI)(RX)"; Flags: runhidden waituntilterminated; StatusMsg: "WebView2 izinleri ayarlanıyor..."
Filename: "{app}\{#AppExe}"; Description: "NotifyWatch'ı şimdi başlat"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM {#AppExe} /F"; Flags: runhidden; RunOnceId: "KillNotifyWatch"

[UninstallDelete]
; WebView2 tarayıcı önbelleği (ayarlar ve geçmiş %APPDATA%\NotifyWatch altında kalır)
Type: filesandordirs; Name: "{localappdata}\NotifyWatch\WebView2"

[Code]
// Güncelleme sırasında çalışan NotifyWatch'ı (ve ayarlar sürecini) kapat
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#AppExe} /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1500);
  Result := '';
end;
