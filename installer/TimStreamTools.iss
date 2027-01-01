#define AppName "Tim Stream Tools"
#define AppVersion "1.0.0"
#define AppExeName "Tim Stream Tools.exe"
#ifndef AppPayloadDirectory
#define AppPayloadDirectory "..\artifacts\Tim-Stream-Tools"
#endif
#ifndef PersonalBuild
  #if !FileExists(AddBackslash(AppPayloadDirectory) + "PUBLIC-BUILD.txt")
    #error Public installer requires a verified public payload. Use Build-PublicInstaller.ps1.
  #endif
#endif
; Подписи новых компонентов через |. Старые пункты при обновлении будут заблокированы.
#define NewWidgetCaptionsInThisRelease ""
#ifexist "MicrosoftEdgeWebview2Setup.exe"
#define HasWebView2Bootstrapper
#endif

[Setup]
#ifdef InstallerTest
AppId={{60184498-42DA-41D1-BE8D-F29DD4A2C7BA}
#else
AppId={{B6E03E93-E908-44A9-9DA1-629043ACCA86}
#endif
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Timuren
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
UsePreviousSetupType=yes
UsePreviousTasks=yes
PrivilegesRequired=lowest
OutputDir=..\installer-output
#ifdef InstallerTest
OutputBaseFilename=Tim Stream Tools Setup TEST
#else
#ifdef PersonalBuild
OutputBaseFilename=Tim Stream Tools Personal Setup {#AppVersion}
#else
OutputBaseFilename=Tim Stream Tools Setup {#AppVersion}
#endif
#endif
SetupIconFile=..\Assets\app-icon.ico
UninstallDisplayIcon={app}\{#AppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern dark windows11 includetitlebar hidebevels
WizardBackColor=#101115
WizardImageFile=assets\wizard-side.png
WizardSmallImageFile=assets\wizard-mark.png
WizardImageBackColor=#101115
WizardSmallImageBackColor=#101115
WizardImageStretch=yes
WizardSizePercent=115
DisableWelcomePage=no
ArchitecturesAllowed=x64compatible
CloseApplications=yes
RestartApplications=no
CloseApplicationsFilter=*.exe,*.dll
; Не блокируем запуск обновления через AppMutex: Restart Manager покажет
; запущенную Tim Stream Tools и предложит корректно закрыть её перед заменой файлов.
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription=Установщик Tim Stream Tools
VersionInfoCompany=Timuren
LicenseFile=
InfoBeforeFile=..\ПЕРЕД ЗАПУСКОМ.txt

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[LangOptions]
DialogFontName=Segoe UI
DialogFontSize=10

[Messages]
WelcomeLabel1=Tim Stream Tools
WelcomeLabel2=Настройте студию стрима под себя.%n%nВиджеты, музыка, нажатия клавиш и оформление камеры OBS — в одном приложении.%n%nВыберите нужные компоненты и соберите свою студию стрима.
FinishedHeadingLabel=Tim Stream Tools готов к работе
FinishedLabel=Установка завершена.%n%nОткройте программу, настройте оформление и добавьте ссылки виджетов в OBS.

[Types]
Name: "full"; Description: "Полная установка"
Name: "compact"; Description: "Только программа"
Name: "custom"; Description: "Выборочная установка"; Flags: iscustom

[Components]
Name: "core"; Description: "Программа Tim Stream Tools"; Types: full compact custom; Flags: fixed
Name: "widgets"; Description: "Начальные наборы виджетов"; Types: full
Name: "widgets\basic"; Description: "Огненная табличка"; Types: full
Name: "widgets\music"; Description: "Музыка: Spotify и Яндекс Музыка"; Types: full
Name: "widgets\input"; Description: "Индикатор нажатий: геймпад, педали и клавиатура"; Types: full
Name: "widgets\clock"; Description: "Часы, таймер и секундомер"; Types: full
Name: "widgets\dbd"; Description: "DBD: рулетки убийцы и выжившего"; Types: full
Name: "widgets\audience"; Description: "Задания, игры и колесо участников"; Types: full
Name: "tools"; Description: "Дополнительные функции"; Types: full
Name: "tools\camera"; Description: "Дизайнер камеры OBS"; Types: full
Name: "tools\obs"; Description: "Обновление источников и поиск потерянного HTML в OBS"; Types: full
Name: "extras"; Description: "Дополнительно"; Types: full
Name: "extras\obsdiagnostic"; Description: "Безопасный скрипт отчёта о состоянии OBS"; Types: full

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Ярлыки:"; Flags: unchecked
Name: "autostart"; Description: "Запускать Tim Stream Tools вместе с Windows"; GroupDescription: "Автозапуск:"; Flags: unchecked

[Dirs]
; Виджеты, настройки, LUT и резервные копии пользователя не удаляются при обновлении или удалении программы.
Name: "{app}\data"; Flags: uninsneveruninstall

[Files]
Source: "assets\wizard-accent.png"; Flags: dontcopy
#ifndef InstallerPreview
Source: "{#AppPayloadDirectory}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifdef HasWebView2Bootstrapper
Source: "MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall
#endif
Source: "extras\OBS-диагностика.ps1"; DestDir: "{app}\Дополнительно"; Components: extras\obsdiagnostic; Flags: ignoreversion
#endif

[Icons]
Name: "{group}\Tim Stream Tools"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\Tim Stream Tools"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon
Name: "{userstartup}\Tim Stream Tools"; Filename: "{app}\{#AppExeName}"; Tasks: autostart
Name: "{group}\Удалить Tim Stream Tools"; Filename: "{uninstallexe}"

[Run]
#ifdef HasWebView2Bootstrapper
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; StatusMsg: "Устанавливаем Microsoft Edge WebView2 Runtime..."; Flags: waituntilterminated; Check: not WebView2RuntimeInstalled
#endif
; После обновления новая версия запускается автоматически. При первой установке
; пользователь по-прежнему может снять галочку запуска на финальном экране.
Filename: "{app}\{#AppExeName}"; Flags: nowait; Check: IsExistingInstall
Filename: "{app}\{#AppExeName}"; Description: "Запустить Tim Stream Tools"; Flags: nowait postinstall skipifsilent; Check: IsFirstInstall

[Code]
var
  ExistingInstallDetected: Boolean;
  PreviousInstalledVersion: String;

procedure InitializeWizard;
var
  Accent: TBitmapImage;
begin
  ExtractTemporaryFile('wizard-accent.png');
  Accent := TBitmapImage.Create(WizardForm);
  Accent.Parent := WizardForm;
  Accent.SetBounds(ScaleX(16), WizardForm.NextButton.Top - ScaleY(14),
    WizardForm.ClientWidth - ScaleX(32), ScaleY(2));
  Accent.Anchors := [akLeft, akRight, akBottom];
  Accent.Stretch := True;
  Accent.PngImage.LoadFromFile(ExpandConstant('{tmp}\wizard-accent.png'));
  WizardForm.WelcomeLabel1.Font.Size := 22;
  WizardForm.WelcomeLabel1.Font.Style := [fsBold];
  WizardForm.FinishedHeadingLabel.Font.Size := 18;
  WizardForm.FinishedHeadingLabel.Font.Style := [fsBold];
end;

function GetInstalledVersion(var Version: String): Boolean;
var
  Key: String;
begin
#ifdef InstallerTest
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{60184498-42DA-41D1-BE8D-F29DD4A2C7BA}_is1';
#else
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B6E03E93-E908-44A9-9DA1-629043ACCA86}_is1';
#endif

  Version := '';
  Result := RegQueryStringValue(HKCU, Key, 'DisplayVersion', Version);
  if not Result then
  begin
    Result := RegQueryStringValue(HKLM32, Key, 'DisplayVersion', Version);
    if not Result then
      Result := RegQueryStringValue(HKLM64, Key, 'DisplayVersion', Version);
  end;

  if not Result then
    Result := RegKeyExists(HKCU, Key) or RegKeyExists(HKLM32, Key) or
      RegKeyExists(HKLM64, Key);
end;

function InitializeSetup: Boolean;
var
  MessageText: String;
begin
  Result := True;
#ifdef InstallerPreview
  ExistingInstallDetected := False;
#else
  ExistingInstallDetected := GetInstalledVersion(PreviousInstalledVersion);
  if ExistingInstallDetected then
  begin
    if PreviousInstalledVersion = '' then
      PreviousInstalledVersion := 'неизвестная';

    MessageText :=
      'Tim Stream Tools уже установлен. Установленная версия: ' + PreviousInstalledVersion + '.' + #13#10 + #13#10 +
      'Переустановить программу на версию {#AppVersion}?';
    Result := MsgBox(MessageText, mbConfirmation, MB_YESNO) = IDYES;
  end;
#endif
end;

#ifdef InstallerPreview
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  { Visual preview must never proceed to file installation. }
  Result := CurPageID <> wpReady;
end;
#endif

function IsExistingInstall: Boolean;
begin
  Result := ExistingInstallDetected;
end;

function IsFirstInstall: Boolean;
begin
  Result := not ExistingInstallDetected;
end;

function IsNewWidgetCaption(const Caption: String): Boolean;
var
  NewCaptions: String;
begin
  NewCaptions := '|{#NewWidgetCaptionsInThisRelease}|';
  Result := (NewCaptions <> '||') and
    (Pos('|' + Caption + '|', NewCaptions) > 0);
end;

procedure CurPageChanged(CurPageID: Integer);
var
  I: Integer;
begin
  if ExistingInstallDetected and (CurPageID = wpSelectComponents) then
  begin
    WizardForm.SelectComponentsLabel.Caption :=
      'Уже установленные виджеты отмечены и заблокированы. Выбрать можно только новые виджеты.';
    for I := 0 to WizardForm.ComponentsList.Items.Count - 1 do
      WizardForm.ComponentsList.ItemEnabled[I] :=
        IsNewWidgetCaption(WizardForm.ComponentsList.Items[I]);
  end;
end;

function BoolJson(Selected: Boolean): String;
begin
  if Selected then Result := 'true' else Result := 'false';
end;

function WebView2RuntimeInstalled: Boolean;
var
  Version: String;
  Key: String;
begin
  Key := 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8F0C-60C874484E34}';
  Result :=
    (RegQueryStringValue(HKCU, Key, 'pv', Version) and (Version <> '')) or
    (RegQueryStringValue(HKLM32, Key, 'pv', Version) and (Version <> '')) or
    (RegQueryStringValue(HKLM64, Key, 'pv', Version) and (Version <> ''));
end;

procedure SaveInstallOptions;
var
  DataDir: String;
  OptionsPath: String;
  Json: String;
begin
  DataDir := ExpandConstant('{app}\data');
  ForceDirectories(DataDir);
  OptionsPath := AddBackslash(DataDir) + 'install-options.json';

  { При обновлении сохраняем прежний набор функций и все пользовательские настройки. }
  if FileExists(OptionsPath) then Exit;

  Json := '{' + #13#10 +
    '  "BasicWidgets": ' + BoolJson(WizardIsComponentSelected('widgets\basic')) + ',' + #13#10 +
    '  "MusicWidget": ' + BoolJson(WizardIsComponentSelected('widgets\music')) + ',' + #13#10 +
    '  "InputWidgets": ' + BoolJson(WizardIsComponentSelected('widgets\input')) + ',' + #13#10 +
    '  "ClockWidget": ' + BoolJson(WizardIsComponentSelected('widgets\clock')) + ',' + #13#10 +
    '  "DbdRoulettes": ' + BoolJson(WizardIsComponentSelected('widgets\dbd')) + ',' + #13#10 +
    '  "AudienceRoulettes": ' + BoolJson(WizardIsComponentSelected('widgets\audience')) + ',' + #13#10 +
    '  "CameraTools": ' + BoolJson(WizardIsComponentSelected('tools\camera')) + ',' + #13#10 +
    '  "ObsTools": ' + BoolJson(WizardIsComponentSelected('tools\obs')) + #13#10 +
    '}' + #13#10;
  SaveStringToFile(OptionsPath, Json, False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then SaveInstallOptions;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { Пользовательские виджеты и настройки намеренно остаются в LocalAppData. }
end;
