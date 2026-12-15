; Build with tools/build/Publish-Installer.ps1. Keep the product ID stable across updates.
#define ProductId "Margin.Translator.Win64"
[Setup]
AppId={#ProductId}
AppName=Margin
AppVersion={#ReleaseVersion}
AppPublisher=Arshia Moghari
VersionInfoCompany=Arshia Moghari
VersionInfoDescription=Margin Setup
VersionInfoProductName=Margin
VersionInfoVersion={#ReleaseVersion}.0
VersionInfoProductVersion={#ReleaseVersion}.0
AppCopyright=Copyright (c) 2026 Arshia Moghari
SetupArchitecture=x64
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Margin
DisableDirPage=no
UsePreviousAppDir=yes
AlwaysShowDirOnReadyPage=yes
DirExistsWarning=no
DisableProgramGroupPage=yes
DisableWelcomePage=no
SetupIconFile=..\Assets\Margin.ico
WizardStyle=modern dynamic windows11
WizardImageFile=..\Assets\Tile.png
WizardSmallImageFile=..\Assets\Icon.png
WizardImageBackColor=#163D3C
WizardImageStretch=no
WizardBackColor=#F6FAF8
WizardBackColorDynamicDark=#192320
InfoBeforeFile=Before.txt
UninstallDisplayIcon={app}\Margin.exe
OutputBaseFilename=Margin-{#ReleaseVersion}-Setup-win-x64
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
SetupMutex=Margin.Translator.Setup
UsePreviousTasks=yes

[Messages]
WelcomeLabel1=Welcome to Margin
WelcomeLabel2=Translate text on your screen and follow speech with live captions.%n%nThis will install Margin {#ReleaseVersion} for your Windows account. Your existing settings and API keys will stay in place.
SelectDirBrowseLabel=Choose a new or empty folder you can write to, or click Next to use the suggested folder.
FinishedLabel=Margin is ready. Open it from the Start menu to choose your languages and translation service.

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Margin"; Filename: "{app}\Margin.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Margin"; Filename: "{app}\Margin.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Margin.exe"; Description: "Open Margin"; Flags: nowait postinstall skipifsilent unchecked

[Code]
function HasRuntime(const Name: String): Boolean;
var
  MS, LS: Cardinal;
begin
  Result := GetVersionNumbers(ExpandConstant('{sys}\') + Name, MS, LS) and
    (MS >= ((14 shl 16) + 43));
end;

function FolderHasContent(const Dir: String): Boolean;
var
  Item: TFindRec;
begin
  Result := False;
  if FindFirst(Dir + '\*', Item) then
  try
    repeat
      if (Item.Name <> '.') and (Item.Name <> '..') then
      begin
        Result := True;
        exit;
      end;
    until not FindNext(Item);
  finally
    FindClose(Item);
  end;
end;

function PreviousFolder(var Previous: String): Boolean;
begin
  Result := RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#ProductId}_is1',
    'InstallLocation', Previous) and (Previous <> '');
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Previous: String;
begin
  if (CurPageID = wpSelectDir) and PreviousFolder(Previous) then
  begin
    WizardForm.DirEdit.ReadOnly := True;
    WizardForm.DirBrowseButton.Enabled := False;
    WizardForm.SelectDirBrowseLabel.Caption :=
      'Updates use the current folder. To change it, uninstall Margin first, then run Setup again.';
  end;
end;

function FolderError(const Dest: String): String;
var
  Previous: String;
begin
  Result := '';
  if PreviousFolder(Previous) then
  begin
    if CompareText(RemoveBackslashUnlessRoot(Previous), RemoveBackslashUnlessRoot(Dest)) <> 0 then
      Result := 'Update Margin in its original folder or uninstall it first.';
  end
  else if DirExists(Dest) and FolderHasContent(Dest) then
    Result := 'This folder already contains files. Choose a new or empty folder for Margin.';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Problem: String;
begin
  Result := True;
  if (CurPageID <> wpSelectDir) or WizardSilent then exit;
  Problem := FolderError(WizardDirValue);
  if Problem <> '' then
  begin
    MsgBox(Problem, mbError, MB_OK);
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Dest: String;
  Installed, Incoming: Int64;
begin
  Result := '';
  Dest := ExpandConstant('{app}');
  if not (HasRuntime('msvcp140.dll') and HasRuntime('vcruntime140.dll') and
          HasRuntime('vcruntime140_1.dll')) then
  begin
    Result := 'Install the Microsoft Visual C++ x64 Redistributable (14.43 or newer), then run Setup again.' + #13#10 +
      'https://aka.ms/vc14/vc_redist.x64.exe';
    exit;
  end;
  Result := FolderError(Dest);
  if Result <> '' then exit;
  if GetPackedVersion(Dest + '\Margin.exe', Installed) and
     StrToVersion('{#ReleaseVersion}.0', Incoming) and
     (ComparePackedVersion(Installed, Incoming) > 0) then
    Result := 'A newer Margin is installed. Uninstall it before installing an older version.';
end;
