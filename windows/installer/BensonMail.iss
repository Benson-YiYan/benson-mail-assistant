#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef PackageDir
  #error PackageDir is required
#endif
#ifndef MinimumDotnet
  #error MinimumDotnet must be read from the published runtimeconfig.json
#endif

[Setup]
AppId=BensonMail
AppName={cm:AppName}
AppVersion={#AppVersion}
VersionInfoVersion=1.0.0.0
VersionInfoProductVersion=1.0.0.0
VersionInfoProductTextVersion={#AppVersion}
AppPublisher=Benson
DefaultDirName={code:DefaultInstallDirectory}
AppendDefaultDirName=yes
DisableDirPage=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=BensonMail-Windows-x64-Setup-{#AppVersion}
SetupIconFile=..\assets\mail.ico
Uninstallable=no
CreateAppDir=yes
CloseApplications=no
RestartApplications=no
AppMutex=Local\BensonMail-{username}
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern dynamic windows11
WizardSizePercent=115,115
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
SetupLogging=yes
DisableWelcomePage=no
DisableReadyPage=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[LangOptions]
DialogFontName=Segoe UI
DialogFontSize=10

[CustomMessages]
english.AppName=Email Assistant
english.StorageTitle=Storage locations
english.ReportDirectory=Mail report location:
english.WorkspaceDirectory=MailAgent workspace location:
english.StorageHint=If you do not know what these are, or this is your first time using Email Assistant, keep the suggested defaults.
english.StorageInvalid=Select locations outside the application and its configuration directories.
english.UninstallName=Uninstall Email Assistant
english.ShortcutChoices=Choose shortcuts (each option is independent):
english.DesktopApp=Create a desktop shortcut for Email Assistant
english.DesktopUninstall=Create a desktop shortcut for the uninstaller
english.StartApp=Create a Start menu entry for Email Assistant
english.StartUninstall=Create a Start menu entry for the uninstaller
english.RunApp=Open Email Assistant
english.OpenName=Open Email Assistant
english.DeleteInstaller=Delete this installer after closing Setup
english.DedicatedFolder=Please use a dedicated folder named BensonMail. Browse can select its parent folder.
chinesesimp.AppName=邮件小秘书
chinesesimp.StorageTitle=资料保存位置
chinesesimp.ReportDirectory=邮件报告保存位置：
chinesesimp.WorkspaceDirectory=小秘书工作区位置：
chinesesimp.StorageHint=如果你不知道它们是什么，或者第一次使用邮件小秘书，请保留建议的默认位置。
chinesesimp.StorageInvalid=请选择程序目录和配置目录之外的位置。
chinesesimp.UninstallName=卸载邮件小秘书
chinesesimp.ShortcutChoices=选择快捷方式（四项可分别勾选）：
chinesesimp.DesktopApp=创建桌面快捷方式
chinesesimp.DesktopUninstall=创建卸载程序的桌面快捷方式
chinesesimp.StartApp=创建开始菜单项目
chinesesimp.StartUninstall=创建卸载程序的开始菜单项目
chinesesimp.RunApp=打开邮件小秘书
chinesesimp.OpenName=打开邮件小秘书
chinesesimp.DeleteInstaller=关闭安装程序后删除此安装程序
chinesesimp.DedicatedFolder=请使用名为 BensonMail 的专用文件夹。“浏览”可选择它所在的位置。
english.FolderInUse=The selected folder contains other files. Please choose an empty, dedicated BensonMail folder.
chinesesimp.FolderInUse=所选文件夹中已有其他文件，请选择空的 BensonMail 专用文件夹。
english.RuntimeConsent=The following required components are missing or too old:%n%1%n%nDownload and install ONLY these components from Microsoft? .NET may request Windows administrator permission. Existing shared runtimes will be kept, including when Email Assistant is uninstalled.%n%nNo application files or settings will be changed if you choose No.
chinesesimp.RuntimeConsent=检测到以下必要组件缺失或版本过旧：%n%1%n%n是否仅从微软官方下载并安装这些组件？安装 .NET 时可能需要 Windows 管理员授权。已安装的共享运行时会保留，卸载邮件小秘书时也不会删除。%n%n选择“否”不会修改软件文件或配置。
english.RuntimeDeclined=Required runtime installation was declined. No application files or settings were changed. Run Setup again to approve the missing components.
chinesesimp.RuntimeDeclined=已取消安装必要运行时，软件文件和配置均未修改。需要时请重新运行安装程序并确认安装缺失组件。
english.RuntimeFailed=Could not prepare the required runtimes. No application files were changed. Check the network and Windows security prompts, then retry.%n%1
chinesesimp.RuntimeFailed=必要运行时准备失败，软件文件未修改。请检查网络和 Windows 安全授权提示后重试。%n%1
english.RuntimeUntrustedMount=Windows blocked the WinUI 3 installer because a path contains an untrusted mount point (0x800701C0). This can involve redirected temporary or application folders. Try restarting Windows and running Setup from a local folder. If it fails again, send the installation log below for diagnosis; do not disable Windows security.
chinesesimp.RuntimeUntrustedMount=Windows 拒绝运行 WinUI 3 安装：路径包含不受信任的挂载点（0x800701C0）。可能涉及被重定向的临时目录或应用目录。请重启电脑，从本机文件夹重新运行安装程序；若仍失败，请提供下方安装日志排查，无需关闭 Windows 安全防护。
spanish.RuntimeUntrustedMount=Windows bloqueó la instalación de WinUI 3 porque una ruta contiene un punto de montaje no confiable (0x800701C0). Puede afectar a carpetas temporales o de aplicaciones redirigidas. Reinicia Windows y ejecuta el instalador desde una carpeta local. Si vuelve a fallar, envía el registro indicado abajo; no desactives la seguridad de Windows.
english.RuntimeLog=Installation log: %1
chinesesimp.RuntimeLog=安装日志：%1
spanish.RuntimeLog=Registro de instalación: %1
english.RuntimeOpenLog=Open the installation log now?
chinesesimp.RuntimeOpenLog=现在打开安装日志吗？
spanish.RuntimeOpenLog=¿Abrir el registro de instalación ahora?
english.RuntimeRestart=Microsoft requires a Windows restart to finish installing the runtime. No application files were changed. Restart Windows, then run this installer again.
chinesesimp.RuntimeRestart=微软运行时需要重启 Windows 才能完成安装。软件文件未修改。请重启电脑后重新运行此安装程序。
english.RuntimeProgressTitle=Preparing required components
chinesesimp.RuntimeProgressTitle=正在准备必要组件
english.RuntimeProgressDescription=Downloading and installing the Microsoft components you approved.
chinesesimp.RuntimeProgressDescription=正在下载并安装你已同意安装的微软组件。
english.RuntimeConnecting=Connecting to Microsoft…
chinesesimp.RuntimeConnecting=正在连接微软下载服务器…
english.RuntimeDownload=Downloading %1 of %2 (%3)
chinesesimp.RuntimeDownload=已下载 %1 / %2（%3）
english.RuntimeDownloadUnknown=Downloaded %1. The server did not provide the total size.
chinesesimp.RuntimeDownloadUnknown=已下载 %1，服务器未提供文件总大小。
english.RuntimeVerify=Verifying the downloaded file…
chinesesimp.RuntimeVerify=正在校验下载文件…
english.RuntimeElevate=Waiting for Windows administrator approval. Check the Windows security prompt.
chinesesimp.RuntimeElevate=等待 Windows 管理员授权，请查看系统授权提示。
english.RuntimeInstall=Installing the Microsoft component…
chinesesimp.RuntimeInstall=正在安装微软组件…
english.RuntimeCancelDownload=Cancel download
chinesesimp.RuntimeCancelDownload=取消下载
english.RuntimeCancelling=Cancelling the download…
chinesesimp.RuntimeCancelling=正在取消下载…
english.RuntimeCancelled=The download was cancelled. Run Setup again to retry.
chinesesimp.RuntimeCancelled=下载已取消。重新运行安装程序可以重试。
english.RuntimeHelperTimeout=The dependency helper did not start responding within 30 seconds.
chinesesimp.RuntimeHelperTimeout=依赖安装助手启动后 30 秒内未响应。
english.RuntimeHelperExited=The dependency helper exited without reporting a result. Windows exit code: %1
chinesesimp.RuntimeHelperExited=依赖安装助手已退出，未返回结果。Windows 退出码：%1

spanish.AppName=Asistente de correo electrónico
spanish.StorageTitle=Ubicaciones de almacenamiento
spanish.ReportDirectory=Ubicación de los informes:
spanish.WorkspaceDirectory=Ubicación del espacio de trabajo:
spanish.StorageHint=Si no sabes qué son o es tu primera vez usando Asistente de correo electrónico, conserva las ubicaciones sugeridas.
spanish.StorageInvalid=Selecciona ubicaciones fuera de las carpetas de la aplicación y de su configuración.
spanish.UninstallName=Desinstalar Asistente de correo electrónico
spanish.ShortcutChoices=Elige los accesos directos (cada opción es independiente):
spanish.DesktopApp=Crear un acceso directo al Asistente de correo electrónico en el escritorio
spanish.DesktopUninstall=Crear un acceso directo al desinstalador en el escritorio
spanish.StartApp=Crear una entrada del Asistente de correo electrónico en Inicio
spanish.StartUninstall=Crear una entrada del desinstalador en Inicio
spanish.RunApp=Abrir Asistente de correo electrónico
spanish.OpenName=Abrir Asistente de correo electrónico
spanish.DeleteInstaller=Eliminar este instalador al cerrar la instalación
spanish.DedicatedFolder=Usa una carpeta exclusiva llamada BensonMail. Examinar permite elegir su ubicación.
spanish.FolderInUse=La carpeta seleccionada contiene otros archivos. Elige una carpeta BensonMail vacía y exclusiva.
spanish.RuntimeConsent=Faltan los siguientes componentes necesarios o son demasiado antiguos:%n%1%n%n¿Descargar e instalar SOLO estos componentes desde Microsoft? .NET puede solicitar permisos de administrador de Windows. Se conservarán los componentes compartidos, incluso al desinstalar la aplicación.%n%nSi eliges No, no se cambiarán archivos ni ajustes.
spanish.RuntimeDeclined=Se canceló la instalación de los componentes necesarios. No se cambiaron archivos ni ajustes. Ejecuta el instalador de nuevo para autorizarla.
spanish.RuntimeFailed=No se pudieron preparar los componentes necesarios. No se cambiaron archivos. Revisa la conexión y los avisos de seguridad de Windows y vuelve a intentarlo.%n%1
spanish.RuntimeRestart=Microsoft requiere reiniciar Windows para terminar de instalar el componente. No se cambiaron archivos de la aplicación. Reinicia Windows y ejecuta este instalador de nuevo.
spanish.RuntimeProgressTitle=Preparando los componentes necesarios
spanish.RuntimeProgressDescription=Descargando e instalando los componentes de Microsoft que autorizaste.
spanish.RuntimeConnecting=Conectando con el servidor de descarga de Microsoft…
spanish.RuntimeDownload=Descargados %1 de %2 (%3)
spanish.RuntimeDownloadUnknown=Descargados %1. El servidor no indicó el tamaño total.
spanish.RuntimeVerify=Verificando el archivo descargado…
spanish.RuntimeElevate=Esperando permisos de administrador de Windows. Revisa el aviso de seguridad de Windows.
spanish.RuntimeInstall=Instalando el componente de Microsoft…
spanish.RuntimeCancelDownload=Cancelar descarga
spanish.RuntimeCancelling=Cancelando la descarga…
spanish.RuntimeCancelled=Se canceló la descarga. Ejecuta de nuevo el instalador para reintentar.
spanish.RuntimeHelperTimeout=El asistente de componentes no respondió en los primeros 30 segundos.
spanish.RuntimeHelperExited=El asistente de componentes salió sin informar del resultado. Código de salida de Windows: %1
english.LanguageChoices=Interface languages to install (available offline):
chinesesimp.LanguageChoices=选择要安装的界面语言（离线可用）：
spanish.LanguageChoices=Idiomas de la interfaz para instalar (disponibles sin conexión):
english.DownloadChinese=Install Simplified Chinese
english.DownloadEnglish=Install English
english.DownloadSpanish=Install Spanish
english.DownloadChinglish=Install Chinglish
chinesesimp.DownloadChinese=安装简体中文
chinesesimp.DownloadEnglish=安装英文
chinesesimp.DownloadSpanish=安装西班牙文
chinesesimp.DownloadChinglish=安装英格力士
spanish.DownloadChinese=Instalar chino simplificado
spanish.DownloadEnglish=Instalar inglés
spanish.DownloadSpanish=Instalar español
spanish.DownloadChinglish=Instalar Chinglish

english.UpdateCancelled=Update cancelled before installation.
chinesesimp.UpdateCancelled=已在安装开始前取消更新。
spanish.UpdateCancelled=Actualización cancelada antes de la instalación.
english.NoShortcutName=Unable to choose an available shortcut name.
chinesesimp.NoShortcutName=无法选择可用的快捷方式名称。
spanish.NoShortcutName=No se pudo elegir un nombre disponible para el acceso directo.
english.ShortcutPreserveFailed=The existing shortcut choices could not be preserved.
chinesesimp.ShortcutPreserveFailed=无法保留原有快捷方式选择。
spanish.ShortcutPreserveFailed=No se pudieron conservar las opciones de accesos directos existentes.
english.ShortcutRemoveFailed=Could not remove the previous Email Assistant shortcut:
chinesesimp.ShortcutRemoveFailed=无法移除旧版邮件小秘书快捷方式：
spanish.ShortcutRemoveFailed=No se pudo quitar el acceso directo anterior:
english.MigrationListFailed=Cannot read the legacy payload migration list.
chinesesimp.MigrationListFailed=无法读取旧版文件迁移清单。
spanish.MigrationListFailed=No se pudo leer la lista de migración de archivos anteriores.
english.ObsoleteRuntimeFailed=Cannot remove an obsolete runtime file:
chinesesimp.ObsoleteRuntimeFailed=无法移除旧版运行时文件：
spanish.ObsoleteRuntimeFailed=No se pudo quitar un archivo de componente obsoleto:
english.NewExecutableMissing=The new application executable is missing.
chinesesimp.NewExecutableMissing=新版本应用程序文件缺失。
spanish.NewExecutableMissing=Falta el ejecutable de la nueva versión de la aplicación.

[Tasks]
Name: "desktopapp"; Description: "{cm:DesktopApp}"; GroupDescription: "{cm:ShortcutChoices}"
Name: "desktopuninstall"; Description: "{cm:DesktopUninstall}"
Name: "startapp"; Description: "{cm:StartApp}"
Name: "startuninstall"; Description: "{cm:StartUninstall}"

Name: "downloadzh"; Description: "{cm:DownloadChinese}"; GroupDescription: "{cm:LanguageChoices}"; Flags: unchecked
Name: "downloaden"; Description: "{cm:DownloadEnglish}"; Flags: unchecked
Name: "downloades"; Description: "{cm:DownloadSpanish}"; Flags: unchecked
Name: "downloadchinglish"; Description: "{cm:DownloadChinglish}"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\BensonMail-*.exe"
Type: files; Name: "{app}\Uninstall-BensonMail-*.exe"

[Files]
Source: "prerequisites.ps1"; Flags: dontcopy
Source: "{#PackageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "installed.json"; DestDir: "{app}"; DestName: ".benson-installed.json"; Flags: ignoreversion
Source: "{#PackageDir}\_internal\BensonMailLanguagePacks\zh.json"; DestDir: "{app}\languages"; Flags: ignoreversion; Tasks: downloadzh
Source: "{#PackageDir}\_internal\BensonMailLanguagePacks\en.json"; DestDir: "{app}\languages"; Flags: ignoreversion; Tasks: downloaden
Source: "{#PackageDir}\_internal\BensonMailLanguagePacks\es.json"; DestDir: "{app}\languages"; Flags: ignoreversion; Tasks: downloades
Source: "{#PackageDir}\_internal\BensonMailLanguagePacks\chinglish.json"; DestDir: "{app}\languages"; Flags: ignoreversion; Tasks: downloadchinglish

[Icons]
Name: "{userdesktop}\{code:ShortcutName|desktopapp}"; Filename: "{app}\BensonMail-{#AppVersion}.exe"; WorkingDir: "{app}"; Tasks: desktopapp
Name: "{userdesktop}\{code:ShortcutName|desktopuninstall}"; Filename: "{app}\Uninstall-BensonMail-{#AppVersion}.exe"; WorkingDir: "{app}"; Tasks: desktopuninstall
Name: "{userprograms}\{cm:AppName}\{code:ShortcutName|startapp}"; Filename: "{app}\BensonMail-{#AppVersion}.exe"; WorkingDir: "{app}"; Tasks: startapp
Name: "{userprograms}\{cm:AppName}\{code:ShortcutName|startuninstall}"; Filename: "{app}\Uninstall-BensonMail-{#AppVersion}.exe"; WorkingDir: "{app}"; Tasks: startuninstall

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: string; ValueName: "DisplayName"; ValueData: "{cm:AppName}"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: string; ValueName: "DisplayVersion"; ValueData: "{#AppVersion}"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: string; ValueName: "Publisher"; ValueData: "Benson"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: string; ValueName: "InstallLocation"; ValueData: "{app}"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: string; ValueName: "DisplayIcon"; ValueData: "{app}\BensonMail-{#AppVersion}.exe"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: string; ValueName: "UninstallString"; ValueData: """{app}\Uninstall-BensonMail-{#AppVersion}.exe"""
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: dword; ValueName: "NoModify"; ValueData: "1"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail"; ValueType: dword; ValueName: "NoRepair"; ValueData: "1"

[Run]
Filename: "{app}\BensonMail-{#AppVersion}.exe"; Parameters: "{code:UpdateRelaunchArguments}"; Flags: nowait skipifnotsilent; Check: RelaunchUpdatedApplication
Filename: "{app}\BensonMail-{#AppVersion}.exe"; Description: "{cm:RunApp}"; Flags: nowait postinstall skipifsilent

Filename: "{app}\MailWorker.exe"; Parameters: "--delete-installer ""{srcexe}"" --setup-pid {code:SetupProcessId} --installer-sha256 {code:SetupFingerprint}"; Description: "{cm:DeleteInstaller}"; Flags: postinstall unchecked nowait skipifsilent runhidden

[Code]
var
  PreviousInstallDirectory: String;
  TaskDefaultsApplied: Boolean;
  LanguageDefaultsApplied: Boolean;
  HadLegacyPayload: Boolean;
  DependenciesReady: Boolean;
  DependenciesRestart: Boolean;
  StoragePage: TInputDirWizardPage;
  RuntimeProgressPage: TOutputProgressWizardPage;
  RuntimeCancelButton: TNewButton;
  RuntimeCancelPath: String;

procedure CancelRuntimeDownload(Sender: TObject);
begin
  if SaveStringToFile(RuntimeCancelPath, 'cancel', False) then
    RuntimeCancelButton.Enabled := False;
end;

procedure InitializeWizard;
begin
  StoragePage := CreateInputDirPage(wpSelectDir, CustomMessage('StorageTitle'),
    '', CustomMessage('StorageHint'), False, '');
  StoragePage.Add(CustomMessage('ReportDirectory'));
  StoragePage.Add(CustomMessage('WorkspaceDirectory'));
  StoragePage.Values[0] := ExpandConstant('{userdocs}\邮件');
  StoragePage.Values[1] := ExpandConstant('{userdocs}\MailAgent');
  RuntimeProgressPage := CreateOutputProgressPage(CustomMessage('RuntimeProgressTitle'),
    CustomMessage('RuntimeProgressDescription'));
  RuntimeCancelButton := TNewButton.Create(WizardForm);
  RuntimeCancelButton.Parent := RuntimeProgressPage.Surface;
  RuntimeCancelButton.Caption := CustomMessage('RuntimeCancelDownload');
  RuntimeCancelButton.Width := ScaleX(130);
  RuntimeCancelButton.Height := WizardForm.CancelButton.Height;
  RuntimeCancelButton.Top := RuntimeProgressPage.ProgressBar.Top + RuntimeProgressPage.ProgressBar.Height + ScaleY(14);
  RuntimeCancelButton.Left := RuntimeProgressPage.SurfaceWidth - RuntimeCancelButton.Width;
  RuntimeCancelButton.Anchors := [akTop, akRight];
  RuntimeCancelButton.OnClick := @CancelRuntimeDownload;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = StoragePage.ID) and
    (WizardSilent or (ExpandConstant('{param:UPDATE|0}') = '1') or
     FileExists(ExpandConstant('{localappdata}\BensonMail\config.json')));
end;

function InsideDirectory(const Candidate, Parent: String): Boolean;
begin
  Result := Pos(Lowercase(AddBackslash(ExpandFileName(Candidate))),
    Lowercase(AddBackslash(ExpandFileName(Parent)))) = 1;
end;

function StoragePathValid(const Value: String): Boolean;
begin
  Result := Trim(Value) = '';
  if Result then Exit;
  Result := ((Copy(Value, 2, 2) = ':\') or (Copy(Value, 1, 2) = '\\')) and
    not InsideDirectory(WizardDirValue, Value) and
    not InsideDirectory(Value, WizardDirValue) and
    not InsideDirectory(Value, ExpandConstant('{localappdata}\BensonMail')) and
    not InsideDirectory(ExpandConstant('{localappdata}\BensonMail'), Value) and
    not FileExists(Value);
end;

procedure SaveStorageChoices;
var
  Key: String;
begin
  if ShouldSkipPage(StoragePage.ID) then Exit;
  Key := 'Software\BensonMail\InstallLocations';
  if Trim(StoragePage.Values[0]) <> '' then
    RegWriteStringValue(HKCU, Key, 'ReportDirectory', ExpandFileName(Trim(StoragePage.Values[0])));
  if Trim(StoragePage.Values[1]) <> '' then
    RegWriteStringValue(HKCU, Key, 'WorkspaceDirectory', ExpandFileName(Trim(StoragePage.Values[1])));
end;

function GetCurrentProcessId: LongWord;
  external 'GetCurrentProcessId@kernel32.dll stdcall';

function SetupProcessId(Param: String): String;
begin
  Result := IntToStr(GetCurrentProcessId);
end;

function SetupFingerprint(Param: String): String;
begin
  Result := GetSHA256OfFile(ExpandConstant('{srcexe}'));
end;

function IsOurExecutable(const Name: String): Boolean;
var
  Stem, Version: String;
  I: Integer;
begin
  Stem := Lowercase(Name);
  Result := (Stem = 'bensonmail.exe') or (Stem = 'uninstall.exe');
  if Result then Exit;
  if Copy(Stem, 1, 11) = 'bensonmail-' then
    Version := Copy(Stem, 12, Length(Stem))
  else if Copy(Stem, 1, 21) = 'uninstall-bensonmail-' then
    Version := Copy(Stem, 22, Length(Stem))
  else Exit;
  if (Length(Version) <> 16) or (Copy(Version, 13, 4) <> '.exe') then Exit;
  for I := 1 to 12 do
    if (Version[I] < '0') or (Version[I] > '9') then Exit;
  Result := True;
end;

function InstallDirectoryErrorFor(const Requested: String): String;
var
  Directory: String;
  Entry: TFindRec;
begin
  Result := '';
  Directory := RemoveBackslashUnlessRoot(Requested);
  { Existing owned installations may have a versioned portable or custom folder name. }
  if DirExists(AddBackslash(Directory) + '_internal') and FileExists(AddBackslash(Directory) + 'MailWorker.exe') then
  begin
    if FileExists(AddBackslash(Directory) + '.benson-installed.json') then Exit;
    if FindFirst(AddBackslash(Directory) + 'BensonMail-*.exe', Entry) then
    begin
      try
        repeat
          if IsOurExecutable(Entry.Name) then Exit;
        until not FindNext(Entry);
      finally FindClose(Entry); end;
    end;
  end;
  if CompareText(ExtractFileName(Directory), 'BensonMail') <> 0 then
  begin
    Result := CustomMessage('DedicatedFolder');
    Exit;
  end;
  if FileExists(AddBackslash(Directory) + '.benson-installed.json') then Exit;
  if DirExists(AddBackslash(Directory) + '_internal') then Exit;
  if FindFirst(AddBackslash(Directory) + '*', Entry) then
  begin
    try
      repeat
        if (Entry.Name <> '.') and (Entry.Name <> '..') then
        begin
          Result := CustomMessage('FolderInUse');
          Exit;
        end;
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  end;
end;

function DefaultInstallDirectory(Param: String): String;
begin
  if (PreviousInstallDirectory <> '') and FileExists(AddBackslash(PreviousInstallDirectory) + '.benson-installed.json') then
    Result := PreviousInstallDirectory
  else Result := ExpandConstant('{localappdata}\Programs\BensonMail');
end;

function OpenProcess(Access: LongWord; InheritHandle: Boolean; ProcessId: LongWord): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function QueryFullProcessImageName(ProcessHandle: THandle; Flags: LongWord; ExeName: String; var Size: LongWord): Boolean;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function GetExitCodeProcess(Handle: THandle; var ExitCode: Integer): Boolean;
  external 'GetExitCodeProcess@kernel32.dll stdcall';
function GetTickCount64: Int64;
  external 'GetTickCount64@kernel32.dll stdcall';

function WriteUpdateState(const State, Detail: String): Boolean;
var
  Filename: String;
begin
  Filename := ExpandConstant('{param:UPDATESTATUS|}');
  Result := True;
  if Filename = '' then Exit;
  Result := SaveStringToFile(Filename + '.tmp', UTF8Encode(State + #10 + Detail), False);
  if not Result then Exit;
  DeleteFile(Filename);
  Result := RenameFile(Filename + '.tmp', Filename);
end;

function UpdateCancelled: Boolean;
var
  Filename: String;
begin
  Filename := ExpandConstant('{param:UPDATESTATUS|}');
  Result := (Filename <> '') and FileExists(Filename + '.cancel');
  if Result then WriteUpdateState('cancelled', 'Cancelled before installation / 安装前已取消。');
end;

function UpdateFailure(const Reason: String): Boolean;
begin
  WriteUpdateState('failed', Reason);
  SuppressibleMsgBox('Email Assistant update could not start / 邮件小秘书更新未能启动：' + #13#10 + Reason,
    mbError, MB_OK, IDOK);
  Result := False;
end;

function FormatRuntimeBytes(Bytes: Integer): String;
var
  Tenths: Integer;
begin
  if Bytes < 1048576 then
    Result := IntToStr(Bytes div 1024) + ' KiB'
  else
  begin
    Tenths := Bytes * 10 div 1048576;
    Result := IntToStr(Tenths div 10) + '.' + IntToStr(Tenths mod 10) + ' MiB';
  end;
end;

procedure ShowRuntimeProgress(const Phase, Component: String; Received, Total: Integer);
var
  Caption, Text: String;
  Percent: Int64;
begin
  Caption := '';
  if Component = 'dotnet' then Caption := '.NET 8 Runtime (x64)';
  if Component = 'winui' then Caption := 'WinUI 3 / Windows App Runtime 1.8 (x64)';
  RuntimeCancelButton.Enabled := not FileExists(RuntimeCancelPath) and
    ((Phase = 'prepare') or (Phase = 'connect') or (Phase = 'download') or (Phase = 'verify'));
  Text := CustomMessage('RuntimeConnecting');
  if Phase = 'download' then
  begin
    if Total > 0 then
    begin
      Percent := Received;
      Percent := Percent * 100 div Total;
      Text := FmtMessage(CustomMessage('RuntimeDownload'), [FormatRuntimeBytes(Received),
        FormatRuntimeBytes(Total), IntToStr(Percent) + '%']);
    end
    else Text := FmtMessage(CustomMessage('RuntimeDownloadUnknown'), [FormatRuntimeBytes(Received)]);
  end;
  if Phase = 'verify' then Text := CustomMessage('RuntimeVerify');
  if Phase = 'elevate' then Text := CustomMessage('RuntimeElevate');
  if Phase = 'install' then Text := CustomMessage('RuntimeInstall');
  if FileExists(RuntimeCancelPath) then Text := CustomMessage('RuntimeCancelling');
  RuntimeProgressPage.SetText(Caption, Text);
  RuntimeProgressPage.SetProgress(Received, Total);
end;

function WaitForPrerequisiteHelper(const ResultPath, ProgressPath: String; var ExitCode: Integer): Boolean;
var
  Sample: AnsiString;
  Fields: TStringList;
  Phase, Component: String;
  Received, Total, HelperId: Integer;
  Handle: THandle;
  StartedAt: Int64;
begin
  Result := False;
  StartedAt := GetTickCount64;
  Handle := 0;
  Phase := 'prepare'; Component := ''; Received := 0; Total := 0;
  Fields := TStringList.Create;
  try
    Fields.Delimiter := '|';
    Fields.StrictDelimiter := True;
    while not FileExists(ResultPath) do
    begin
      if LoadStringFromFile(ProgressPath, Sample) and (Copy(Sample, Length(Sample), 1) = #10) then
      begin
        Fields.DelimitedText := Trim(String(Sample));
        if Fields.Count = 5 then
        begin
          HelperId := StrToIntDef(Fields[0], 0);
          if (Handle = 0) and (HelperId > 0) then
            Handle := OpenProcess($00101000, False, HelperId); { SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION }
          Phase := Fields[1]; Component := Fields[2];
          Total := StrToIntDef(Fields[4], 0);
          Received := StrToIntDef(Fields[3], 0);
          if (Total < 0) or (Total > 209715200) then Total := 0;
          if (Received < 0) or (Received > 209715200) then Received := 0;
          if (Total > 0) and (Received > Total) then Received := Total;
        end;
      end;
      if UpdateCancelled and not FileExists(RuntimeCancelPath) then CancelRuntimeDownload(nil);
      ShowRuntimeProgress(Phase, Component, Received, Total);
      if (Handle <> 0) and (WaitForSingleObject(Handle, 0) = 0) then
      begin
        GetExitCodeProcess(Handle, ExitCode);
        Break;
      end;
      if (Handle = 0) and (GetTickCount64 - StartedAt >= 30000) then
      begin
        CancelRuntimeDownload(nil);
        ExitCode := -2;
        Break;
      end;
      Sleep(100);
    end;
    Result := FileExists(ResultPath);
  finally
    if Handle <> 0 then CloseHandle(Handle);
    Fields.Free;
  end;
end;

function RunPrerequisiteHelper(const Operation, Components: String; var Detail, Status: String): Boolean;
var
  ResultPath, ProgressPath, Parameters, PowerShell, Reason, LogPath: String;
  LogExitCode: Integer;
  ExitCode: Integer;
begin
  ExitCode := -1;
  Status := '';
  ResultPath := ExpandConstant('{tmp}\benson-prerequisites.ini');
  if Operation = 'Install' then ResultPath := ChangeFileExt(RuntimeCancelPath, '.ini');
  DeleteFile(ResultPath);
  if not FileExists(ExpandConstant('{tmp}\prerequisites.ps1')) then ExtractTemporaryFile('prerequisites.ps1');
  Parameters := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\prerequisites.ps1') + '" -Mode ' + Operation +
    ' -MinimumDotnet "{#MinimumDotnet}" -MinimumWinUI "8000.994.2142.0" -ResultFile "' + ResultPath + '"';
  if Components <> '' then Parameters := Parameters + ' -Components "' + Components + '"';
  PowerShell := ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe');
  if Operation = 'Install' then
  begin
    ProgressPath := ChangeFileExt(RuntimeCancelPath, '.progress');
    Parameters := Parameters + ' -ProgressFile "' + ProgressPath + '" -CancelFile "' + RuntimeCancelPath + '"';
    { Waiting inside Exec disables the wizard window until the child exits. }
    Result := Exec(PowerShell, Parameters, ExpandConstant('{tmp}'), SW_HIDE, ewNoWait, ExitCode);
    if Result then Result := WaitForPrerequisiteHelper(ResultPath, ProgressPath, ExitCode);
  end
  else Result := Exec(PowerShell, Parameters, ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, ExitCode);
  Status := GetIniString('Prerequisites', 'Status', '', ResultPath);
  if ExitCode = -2 then Detail := CustomMessage('RuntimeHelperTimeout')
  else Detail := FmtMessage(CustomMessage('RuntimeHelperExited'), [IntToStr(ExitCode)]);
  Detail := GetIniString('Prerequisites', 'Error', Detail, ResultPath);
  Result := Result and ((Operation = 'Install') or (ExitCode = 0)) and
    ((Status = 'detected') or (Status = 'ready') or (Status = 'reboot'));
  if not Result then
  begin
    Reason := GetIniString('Prerequisites', 'Reason', '', ResultPath);
    if Reason = 'untrusted_mount_point' then
      Detail := CustomMessage('RuntimeUntrustedMount') + #13#10 + Detail;
    LogPath := GetIniString('Prerequisites', 'LogPath', '', ResultPath);
    if (Status <> 'cancelled') and (LogPath <> '') and FileExists(LogPath) then
    begin
      Detail := Detail + #13#10 + FmtMessage(CustomMessage('RuntimeLog'), [LogPath]);
      if not WizardSilent then
        if SuppressibleMsgBox(Detail + #13#10 + #13#10 + CustomMessage('RuntimeOpenLog'),
          mbError, MB_YESNO, IDNO) = IDYES then
          ShellExec('', ExpandConstant('{sys}\notepad.exe'), '"' + LogPath + '"', '',
            SW_SHOWNORMAL, ewNoWait, LogExitCode);
    end;
  end;
end;

function EnsurePrerequisites: String;
var
  Detail, Status, Missing, Components, ResultPath: String;
  Approved, WasVisible: Boolean;
begin
  Result := '';
  if DependenciesReady then Exit;
  if not RunPrerequisiteHelper('Detect', '', Detail, Status) then
  begin Result := FmtMessage(CustomMessage('RuntimeFailed'), [Detail]); Exit; end;
  ResultPath := ExpandConstant('{tmp}\benson-prerequisites.ini');
  Missing := ''; Components := '';
  if GetIniString('Prerequisites', 'DotNet', '0', ResultPath) <> '1' then
  begin Missing := '  - .NET 8 runtime (x64)'; Components := 'dotnet'; end;
  if GetIniString('Prerequisites', 'WinUI', '0', ResultPath) <> '1' then
  begin
    if Missing <> '' then begin Missing := Missing + #13#10; Components := Components + ','; end;
    Missing := Missing + '  - WinUI 3 / Windows App Runtime 1.8 (x64)';
    Components := Components + 'winui';
  end;
  if Components = '' then begin DependenciesReady := True; Exit; end;
  WriteUpdateState('prerequisites', Missing);
  { Silent/suppressed installs default to No. Only this explicit switch can preapprove runtime downloads. }
  Approved := ExpandConstant('{param:INSTALLDEPENDENCIES|0}') = '1';
  if not Approved then
    Approved := SuppressibleMsgBox(FmtMessage(CustomMessage('RuntimeConsent'), [Missing]),
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
  if not Approved or UpdateCancelled then
  begin Result := CustomMessage('RuntimeDeclined'); Exit; end;
  RuntimeCancelPath := ExpandConstant('{tmp}\benson-prerequisites-' + IntToStr(GetTickCount64) + '.cancel');
  WasVisible := WizardForm.Visible;
  WizardForm.Show;
  RuntimeProgressPage.Show;
  try
    ShowRuntimeProgress('prepare', '', 0, 0);
    Approved := RunPrerequisiteHelper('Install', Components, Detail, Status);
  finally
    RuntimeProgressPage.Hide;
    if not WasVisible then WizardForm.Hide;
  end;
  if (Status = 'cancelled') or (FileExists(RuntimeCancelPath) and Approved) then
  begin Result := CustomMessage('RuntimeCancelled'); Exit; end;
  if not Approved then
  begin Result := FmtMessage(CustomMessage('RuntimeFailed'), [Detail]); Exit; end;
  if Status = 'reboot' then
  begin DependenciesRestart := True; Result := CustomMessage('RuntimeRestart'); Exit; end;
  if Status <> 'ready' then
  begin Result := FmtMessage(CustomMessage('RuntimeFailed'), [Detail]); Exit; end;
  DependenciesReady := True;
end;

function InitializeSetup: Boolean;
var
  ParentId, WaitResult, Size, Attempt: LongWord;
  Handle: THandle;
  ParentPath, RequestedDirectory, DirectoryError: String;
begin
  RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\BensonMail',
    'InstallLocation', PreviousInstallDirectory);
  Result := True;
  if ExpandConstant('{param:UPDATE|0}') <> '1' then Exit;
  Result := False;
  if UpdateCancelled then Exit;
  ParentId := StrToIntDef(ExpandConstant('{param:UPDATEPID|0}'), 0);
  if (ParentId = 0) or (ParentId = GetCurrentProcessId) then
  begin Result := UpdateFailure('Invalid application PID / 应用进程编号无效。'); Exit; end;
  RequestedDirectory := RemoveBackslashUnlessRoot(ExpandConstant('{param:DIR|}'));
  DirectoryError := InstallDirectoryErrorFor(RequestedDirectory);
  if DirectoryError <> '' then begin Result := UpdateFailure(DirectoryError); Exit; end;
  Handle := OpenProcess($00101000, False, ParentId);
  if Handle = 0 then
  begin
    if DLLGetLastError = 87 then
    begin
      Result := WriteUpdateState('ready', '{#AppVersion}');
      if not Result then Result := UpdateFailure('Cannot write update acknowledgment / 无法写入更新确认文件。');
    end
    else Result := UpdateFailure('Cannot inspect application PID. Windows error / 无法查询应用进程，Windows 错误：' + IntToStr(DLLGetLastError));
    Exit;
  end;
  try
    Size := 32768;
    SetLength(ParentPath, Size);
    if not QueryFullProcessImageName(Handle, 0, ParentPath, Size) then
    begin Result := UpdateFailure('Cannot verify application executable / 无法验证应用程序路径。'); Exit; end;
    SetLength(ParentPath, Size);
    if not IsOurExecutable(ExtractFileName(ParentPath)) then
    begin Result := UpdateFailure('Application executable name does not match / 应用程序名称不匹配。'); Exit; end;
    if CompareText(RemoveBackslashUnlessRoot(ExtractFileDir(ParentPath)), RequestedDirectory) <> 0 then
    begin Result := UpdateFailure('Application directory does not match update target / 正在运行的应用与更新目标目录不匹配。'); Exit; end;
    if (ExpandConstant('{param:UPDATEFIXTUREACKDELAY|0}') = '1000') and
      FileExists(AddBackslash(ExtractFileDir(RequestedDirectory)) + '.benson-uninstall-fixture') then Sleep(1000);
    if UpdateCancelled then Exit;
    if not WriteUpdateState('ready', '{#AppVersion}') then
    begin Result := UpdateFailure('Cannot write update acknowledgment / 无法写入更新确认文件。'); Exit; end;
    Log('Update handoff acknowledged; waiting for matching application PID ' + IntToStr(ParentId));
    WaitResult := 258;
    for Attempt := 1 to 450 do
    begin
      if UpdateCancelled then Exit;
      WaitResult := WaitForSingleObject(Handle, 100);
      if WaitResult <> 258 then Break;
    end;
    if UpdateCancelled then Exit;
    if WaitResult = 0 then Log('Update parent exited; installation can continue');
    Result := WaitResult = 0;
    if not Result then Result := UpdateFailure('Application did not finish closing within 45 seconds / 应用在45秒内未退出，请关闭后重试。');
  finally CloseHandle(Handle); end;
end;

function InstalledVersionMatches: Boolean;
var
  Lines: TArrayOfString;
begin
  Result := LoadStringsFromFile(ExpandConstant('{app}\build-version.txt'), Lines);
  if Result then Result := GetArrayLength(Lines) > 0;
  if Result then Result := Trim(Lines[0]) = '{#AppVersion}';
end;

function UpdateRelaunchArguments(Param: String): String;
var
  Filename, Parent: String;
begin
  Result := '';
  Filename := ExpandConstant('{param:UPDATEFIXTURERESULT|}');
  Parent := ExtractFileDir(RemoveBackslashUnlessRoot(ExpandConstant('{app}')));
  if (Filename <> '') and FileExists(AddBackslash(Parent) + '.benson-uninstall-fixture') and
      (CompareText(Filename, AddBackslash(Parent) + 'relaunch-result.json') = 0) then
    Result := '--update-relaunch-fixture "' + Filename + '"';
end;

function RelaunchUpdatedApplication: Boolean;
begin
  Result := (ExpandConstant('{param:UPDATE|0}') = '1') and
    (ExpandConstant('{param:UPDATENORELAUNCH|0}') <> '1') and InstalledVersionMatches;
end;

function IsOurShortcut(const Filename: String): Boolean;
var
  Shell, Link, Folder, Item: Variant;
  Target, Directory: String;
begin
  Result := False;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(Filename);
    Target := Link.TargetPath;
    if Target = '' then
    begin
      { WScript can return an empty target for newer Shell link formats. }
      Shell := CreateOleObject('Shell.Application');
      Folder := Shell.NameSpace(ExtractFileDir(Filename));
      Item := Folder.ParseName(ExtractFileName(Filename));
      Link := Item.GetLink;
      Target := Link.Path;
    end;
    Directory := RemoveBackslashUnlessRoot(ExtractFileDir(Target));
    Log('Shortcut ownership: ' + Filename + ' -> ' + Target + '; app=' + ExpandConstant('{app}') + '; previous=' + PreviousInstallDirectory);
    Result := IsOurExecutable(ExtractFileName(Target)) and
      ((CompareText(Directory, RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) = 0) or
       ((PreviousInstallDirectory <> '') and
        (CompareText(Directory, RemoveBackslashUnlessRoot(PreviousInstallDirectory)) = 0)));
    Log('Shortcut owned=' + IntToStr(Ord(Result)));
  except
    Log('Preserving an unreadable shortcut: ' + Filename + '; ' + GetExceptionMessage);
  end;
end;

procedure FindPreviousTasks(const Directory: String; IsDesktop: Boolean; var AppTask, UninstallTask: Boolean);
var
  Entry: TFindRec;
  Filename, Target: String;
  Shell, Link, Folder, Item: Variant;
begin
  if FindFirst(AddBackslash(Directory) + '*.lnk', Entry) then
  begin
    try
      repeat
        Filename := AddBackslash(Directory) + Entry.Name;
        if IsOurShortcut(Filename) then
        begin
          Shell := CreateOleObject('WScript.Shell');
          Link := Shell.CreateShortcut(Filename);
          Target := Link.TargetPath;
          if Target = '' then
          begin
            Shell := CreateOleObject('Shell.Application');
            Folder := Shell.NameSpace(Directory);
            Item := Folder.ParseName(Entry.Name);
            Link := Item.GetLink;
            Target := Link.Path;
          end;
          if Pos('uninstall', Lowercase(ExtractFileName(Target))) = 1 then UninstallTask := True
          else AppTask := True;
        end;
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  end;
end;

procedure ApplyPreviousTaskDefaults;
var
  DesktopApp, DesktopUninstall, StartApp, StartUninstall: Boolean;
  Tasks: String;
begin
  if TaskDefaultsApplied then Exit;
  TaskDefaultsApplied := True;
  if (ExpandConstant('{param:UPDATE|0}') <> '1') and
    not FileExists(AddBackslash(WizardDirValue) + '.benson-installed.json') then Exit;
  if ExpandConstant('{param:TASKS|__unspecified__}') <> '__unspecified__' then Exit;
  DesktopApp := False; DesktopUninstall := False; StartApp := False; StartUninstall := False;
  FindPreviousTasks(ExpandConstant('{userdesktop}'), True, DesktopApp, DesktopUninstall);
  FindPreviousTasks(ExpandConstant('{userprograms}'), False, StartApp, StartUninstall);
  FindPreviousTasks(ExpandConstant('{userprograms}\邮件小秘书'), False, StartApp, StartUninstall);
  FindPreviousTasks(ExpandConstant('{userprograms}\Email Assistant'), False, StartApp, StartUninstall);
  FindPreviousTasks(ExpandConstant('{userprograms}\Asistente de correo electrónico'), False, StartApp, StartUninstall);
  Tasks := '';
  if not DesktopApp then Tasks := Tasks + '!';
  Tasks := Tasks + 'desktopapp,';
  if not DesktopUninstall then Tasks := Tasks + '!';
  Tasks := Tasks + 'desktopuninstall,';
  if not StartApp then Tasks := Tasks + '!';
  Tasks := Tasks + 'startapp,';
  if not StartUninstall then Tasks := Tasks + '!';
  Tasks := Tasks + 'startuninstall';
  { Apply after Inno has populated defaults, explicitly deselecting absent shortcuts. }
  WizardSelectTasks(Tasks);
  if (WizardIsTaskSelected('desktopapp') <> DesktopApp) or
    (WizardIsTaskSelected('desktopuninstall') <> DesktopUninstall) or
    (WizardIsTaskSelected('startapp') <> StartApp) or
    (WizardIsTaskSelected('startuninstall') <> StartUninstall) then
      RaiseException(CustomMessage('ShortcutPreserveFailed'));
  Log('Restored shortcut choices: ' + Tasks);
end;

procedure ApplyLanguageDefaults;
var
  Code: String;
begin
  if LanguageDefaultsApplied then Exit;
  LanguageDefaultsApplied := True;
  if ExpandConstant('{param:TASKS|__unspecified__}') <> '__unspecified__' then Exit;
  Code := 'en';
  if ActiveLanguage = 'chinesesimp' then Code := 'zh';
  if ActiveLanguage = 'spanish' then Code := 'es';

  { Updates refresh every language already installed so old UI text does not linger. }
  if FileExists(AddBackslash(WizardDirValue) + '.benson-installed.json') then
  begin
    if FileExists(AddBackslash(WizardDirValue) + 'languages\zh.json') then
      WizardSelectTasks('downloadzh');
    if FileExists(AddBackslash(WizardDirValue) + 'languages\en.json') then
      WizardSelectTasks('downloaden');
    if FileExists(AddBackslash(WizardDirValue) + 'languages\es.json') then
      WizardSelectTasks('downloades');
    if FileExists(AddBackslash(WizardDirValue) + 'languages\chinglish.json') then
      WizardSelectTasks('downloadchinglish');
  end;

  { Always include the language selected in this setup, including a first install. }
  WizardSelectTasks('download' + Code);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then
  begin
    ApplyPreviousTaskDefaults;
    ApplyLanguageDefaults;
  end;
end;

procedure RemoveOldShortcuts(const Directory: String);
var
  Entry: TFindRec;
  Filename: String;
begin
  if FindFirst(AddBackslash(Directory) + '*.lnk', Entry) then
  begin
    try
      repeat
        Filename := AddBackslash(Directory) + Entry.Name;
        if IsOurShortcut(Filename) then
          if not DeleteFile(Filename) then
            RaiseException(CustomMessage('ShortcutRemoveFailed') + ' ' + Filename);
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  end;
end;

function FileAttributes(const Filename: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function SafeMigrationPath(const Relative: String): Boolean;
var
  Candidate, Root: String;
  Attributes: LongWord;
begin
  Result := False;
  if (Relative = '') or (Pos('..', Relative) <> 0) or (Pos(':', Relative) <> 0) or
    (Relative[1] = '\') or (Pos('{', Relative) <> 0) then Exit;
  Root := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  Candidate := Root + '\' + Relative;
  { Never follow junctions or symlinks in a legacy dependency path. }
  while Length(Candidate) >= Length(Root) do
  begin
    Attributes := FileAttributes(Candidate);
    if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then Exit;
    if CompareText(Candidate, Root) = 0 then Break;
    Candidate := ExtractFileDir(Candidate);
  end;
  Result := True;
end;

procedure RemoveObsoletePayload;
var
  Lines: TArrayOfString;
  I: Integer;
  Digest, Relative, Filename, Parent, Root: String;
begin
  if not HadLegacyPayload then Exit;
  if not LoadStringsFromFile(ExpandConstant('{app}\.benson-obsolete-files.tsv'), Lines) then
    RaiseException(CustomMessage('MigrationListFailed'));
  Root := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    if Length(Lines[I]) > 65 then
    begin
      Digest := Copy(Lines[I], 1, 64);
      Relative := Copy(Lines[I], 66, MaxInt);
      StringChangeEx(Relative, '/', '\', True);
      if (Lines[I][65] = #9) and SafeMigrationPath(Relative) then
      begin
        Filename := Root + '\' + Relative;
        if FileExists(Filename) then
        begin
          if CompareText(GetSHA256OfFile(Filename), Digest) = 0 then
          begin
            if not DeleteFile(Filename) then
            begin
              WriteUpdateState('failed', CustomMessage('ObsoleteRuntimeFailed') + ' ' + Relative);
              RaiseException(CustomMessage('ObsoleteRuntimeFailed') + ' ' + Relative);
            end;
            Log('Removed obsolete owned payload: ' + Relative);
            Parent := ExtractFileDir(Filename);
            { Remove only empty directories; unrelated files are always retained. }
            while (Length(Parent) > Length(Root)) and RemoveDir(Parent) do
              Parent := ExtractFileDir(Parent);
          end
          else Log('Preserved modified legacy file: ' + Relative);
        end;
      end;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    ApplyLanguageDefaults;
    HadLegacyPayload := FileExists(ExpandConstant('{app}\MailWorker.exe')) and
      DirExists(ExpandConstant('{app}\_internal'));
    if ExpandConstant('{param:UPDATE|0}') = '1' then
      WriteUpdateState('installing', '{#AppVersion}');
    { Clear this application's old choices, including names in the other UI language. }
    RemoveOldShortcuts(ExpandConstant('{userdesktop}'));
    RemoveOldShortcuts(ExpandConstant('{userprograms}'));
    RemoveOldShortcuts(ExpandConstant('{userprograms}\邮件小秘书'));
    RemoveOldShortcuts(ExpandConstant('{userprograms}\Email Assistant'));
    RemoveOldShortcuts(ExpandConstant('{userprograms}\Asistente de correo electrónico'));
    RemoveDir(ExpandConstant('{userprograms}\邮件小秘书'));
    RemoveDir(ExpandConstant('{userprograms}\Email Assistant'));
    RemoveDir(ExpandConstant('{userprograms}\Asistente de correo electrónico'));
  end;
  if CurStep = ssPostInstall then
  begin
    SaveStorageChoices;
    RemoveObsoletePayload;
    if ActiveLanguage = 'chinesesimp' then
      SaveStringToFile(ExpandConstant('{app}\installed-language.txt'), 'zh', False)
    else if ActiveLanguage = 'spanish' then
      SaveStringToFile(ExpandConstant('{app}\installed-language.txt'), 'es', False)
    else
      SaveStringToFile(ExpandConstant('{app}\installed-language.txt'), 'en', False);
  end;
  if (CurStep = ssPostInstall) and (ExpandConstant('{param:UPDATE|0}') = '1') then
  begin
    if not FileExists(ExpandConstant('{app}\BensonMail-{#AppVersion}.exe')) or not InstalledVersionMatches then
    begin
      WriteUpdateState('failed', CustomMessage('NewExecutableMissing'));
      RaiseException(CustomMessage('NewExecutableMissing'));
    end;
    WriteUpdateState('installed', '{#AppVersion}');
    Log('Update installation completed: {#AppVersion}');
  end;
end;

function ShortcutName(Param: String): String;
var
  Directory, LabelText, Candidate: String;
  Number: Integer;
begin
  if (Param = 'desktopapp') or (Param = 'desktopuninstall') then
    Directory := ExpandConstant('{userdesktop}')
  else
    Directory := ExpandConstant('{userprograms}\{cm:AppName}');
  if (Param = 'desktopuninstall') or (Param = 'startuninstall') then
    LabelText := CustomMessage('UninstallName')
  else if Param = 'startapp' then
    LabelText := CustomMessage('OpenName')
  else
    LabelText := CustomMessage('AppName');
  Number := 1;
  repeat
    Candidate := AddBackslash(Directory) + LabelText;
    if Number > 1 then Candidate := Candidate + ' (' + IntToStr(Number) + ')';
    Result := ExtractFileName(Candidate);
    { Never overwrite another application's shortcut, even when its name matches. }
    if not FileExists(Candidate + '.lnk') then Exit;
    if IsOurShortcut(Candidate + '.lnk') then Exit;
    Number := Number + 1;
  until Number > 999;
  RaiseException(CustomMessage('NoShortcutName'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  ApplyPreviousTaskDefaults;
  if UpdateCancelled then Result := CustomMessage('UpdateCancelled')
  else Result := InstallDirectoryErrorFor(WizardDirValue);
  if Result = '' then Result := EnsurePrerequisites;
  if Result <> '' then WriteUpdateState('failed', Result);
  NeedsRestart := DependenciesRestart;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ErrorText: String;
begin
  Result := True;
  if (CurPageID = StoragePage.ID) and
    ((not StoragePathValid(StoragePage.Values[0])) or (not StoragePathValid(StoragePage.Values[1])) or
     ((Trim(StoragePage.Values[0]) <> '') and (Trim(StoragePage.Values[1]) <> '') and
      (InsideDirectory(StoragePage.Values[0], StoragePage.Values[1]) or InsideDirectory(StoragePage.Values[1], StoragePage.Values[0])))) then
  begin
    MsgBox(CustomMessage('StorageInvalid'), mbError, MB_OK);
    Result := False;
    Exit;
  end;
  if CurPageID = wpSelectDir then
  begin
    ErrorText := InstallDirectoryErrorFor(WizardDirValue);
    if ErrorText <> '' then
    begin
      MsgBox(ErrorText, mbError, MB_OK);
      Result := False;
    end;
  end;
end;
