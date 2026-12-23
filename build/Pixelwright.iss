; Installs for the current user, for all users or as a portable copy. Build with build/Build-Release.ps1.
; Both ids are also used in src/Pixelwright.Agent/Updater.cs.
; Defines: Version, Arch (x64 or arm64), Source (published files), Output, optionally Test (separate id and name,
; so the installer can be tested next to a real installation)
#ifdef Test
  #define AppName "Pixelwright Test"
  #define Id "{{D4C1F7B2-0E6A-4F0D-8B7C-3A9E52C61F48}"
#else
  #define AppName "Pixelwright"
  #define Id "{{B1D2A0C4-7E55-4C1B-9A63-5D0F2E8C7A19}"
#endif
#define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Copy(Id, 2) + "_is1"
[Setup]
AppId={#Id}
AppName={#AppName}
AppVersion={#Version}
AppVerName={#AppName} {#Version}
AppPublisher=Nicolux2006
AppPublisherURL=https://github.com/nicolux2006/Pixelwright
AppSupportURL=https://github.com/nicolux2006/Pixelwright
AppContact=contact@nicolux2006.at
VersionInfoVersion={#Version}
LicenseFile=..\LICENSE
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
; Only used to remove settings of the user who uninstalls.
UsedUserAreasWarning=no
Uninstallable=not IsPortable
MinVersion=10.0.19041
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=no
WizardStyle=modern dynamic
SetupIconFile=..\assets\generated\app.ico
UninstallDisplayIcon={app}\Pixelwright.exe
OutputDir={#Output}
OutputBaseFilename=Pixelwright-Setup-{#Arch}
#ifdef Fast
Compression=lzma2/fast
#else
Compression=lzma2/max
#endif
SolidCompression=yes
; Pixelwright is asked to exit below; the Restart Manager would only end it.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
en.ModeTitle=How do you want to use Pixelwright?
de.ModeTitle=Wie möchtest du Pixelwright verwenden?
en.ModeText=You can change this later by running this installer again.
de.ModeText=Das lässt sich später ändern, indem du dieses Setup noch einmal startest.
en.ModeUser=Install only for me (recommended). No administrator permission needed, updates install by themselves.
de.ModeUser=Nur für mich installieren (empfohlen). Braucht keine Administratorrechte, Updates installieren sich von selbst.
en.ModeAll=Install for all users of this computer. Needs administrator permission, also for each update.
de.ModeAll=Für alle Benutzer dieses Computers installieren. Braucht Administratorrechte, auch bei jedem Update.
en.ModePortable=Portable. Only copies the program into a folder, without start menu entry and uninstaller.
de.ModePortable=Portabel. Kopiert das Programm nur in einen Ordner, ohne Startmenü-Eintrag und Deinstallation.
en.OtherUser=Pixelwright is running for another user who is signed in. Please sign that user out and try again.
de.OtherUser=Pixelwright läuft noch bei einem anderen angemeldeten Benutzer. Bitte melde diesen Benutzer ab und versuche es noch einmal.
en.ForAllExists=Pixelwright is already installed for all users. Please uninstall it first in the Windows settings.
de.ForAllExists=Pixelwright ist bereits für alle Benutzer installiert. Bitte deinstalliere es zuerst in den Windows-Einstellungen.
en.StillRunning=Pixelwright is still running. Please exit it from its tray icon and try again.
de.StillRunning=Pixelwright läuft noch. Bitte beende es über das Symbol neben der Uhr und versuche es noch einmal.
en.DeleteSettings=Do you also want to delete your Pixelwright settings and statistics?
de.DeleteSettings=Möchtest du auch deine Pixelwright-Einstellungen und die Statistik löschen?

[InstallDelete]
Type: filesandordirs; Name: "{app}\Settings"; Check: IsOwnFolder

[Files]
Source: "{#Source}\Pixelwright.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Source}\Settings\*"; DestDir: "{app}\Settings"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\Pixelwright.exe"; Check: not IsPortable

[Run]
; Changing from "only for me" to "for all users": removes the old copy, keeps settings and autostart.
Filename: "{app}\Pixelwright.exe"; Parameters: "--replace ""{code:OldUninstaller}"""; Check: HasOldCopy; Flags: runhidden runasoriginaluser
; The first start opens the setup. During an update the updater starts the new version itself.
Filename: "{app}\Pixelwright.exe"; Check: MayStart; Flags: nowait runasoriginaluser

[UninstallDelete]
; Left by an update for all users.
Type: filesandordirs; Name: "{app}\update-backup"

[UninstallRun]
; Exits Pixelwright and removes the autostart entry.
Filename: "{app}\Pixelwright.exe"; Parameters: "--uninstall"; Flags: runhidden; RunOnceId: "Release"

[Code]
const
  ModeUser = 0;
  ModeAll = 1;
  ModePortable = 2;
var
  ModePage: TInputOptionWizardPage;
  Restarting, Ended: Boolean;

function IsPortable: Boolean;
begin
  if IsAdminInstallMode then Result := False
  else if WizardSilent then Result := ExpandConstant('{param:portable|0}') = '1'
  else Result := (ModePage <> nil) and (ModePage.SelectedValueIndex = ModePortable);
end;

function MayStart: Boolean;
begin
  Result := ExpandConstant('{param:nostart|0}') <> '1';
end;

{ A folder chosen by the user may contain something else called "Settings". }
function IsOwnFolder: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\Settings\Pixelwright.Settings.exe'));
end;

function InstalledForAll: Boolean;
begin
  Result := RegKeyExists(HKLM, '{#UninstallKey}');
end;

{ Uninstaller of a copy that was installed only for the current user. The first, not elevated Setup
  passes it on, because the administrator may be someone else. }
function OldUninstaller(Param: String): String;
begin
  Result := ExpandConstant('{param:replace|}');
  if (Result = '') and RegQueryStringValue(HKCU, '{#UninstallKey}', 'UninstallString', Result) then
    Result := RemoveQuotes(Result);
end;

function HasOldCopy: Boolean;
begin
  Result := IsAdminInstallMode and (OldUninstaller('') <> '');
end;

procedure InitializeWizard;
begin
  ModePage := CreateInputOptionPage(wpWelcome, CustomMessage('ModeTitle'), CustomMessage('ModeText'), '', True, False);
  ModePage.Add(CustomMessage('ModeUser'));
  ModePage.Add(CustomMessage('ModeAll'));
  ModePage.Add(CustomMessage('ModePortable'));
  if InstalledForAll then ModePage.SelectedValueIndex := ModeAll else ModePage.SelectedValueIndex := ModeUser;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if PageID = ModePage.ID then Result := IsAdminInstallMode
  { An update stays where the program is. }
  else if PageID = wpSelectDir then Result := not IsPortable and (WizardForm.PrevAppDir <> '');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: Integer;
  Params: String;
begin
  Result := True;
  { Silent: the command line decides, see IsPortable. }
  if (CurPageID <> ModePage.ID) or WizardSilent then exit;
  case ModePage.SelectedValueIndex of
    ModeAll:
      begin
        { Starts over with administrator rights. }
        Params := '/ALLUSERS /LANG=' + ActiveLanguage;
        if OldUninstaller('') <> '' then Params := Params + ' "/REPLACE=' + OldUninstaller('') + '"';
        if ShellExec('', ExpandConstant('{srcexe}'), Params, '', SW_SHOWNORMAL, ewNoWait, Code) then
        begin
          Restarting := True;
          WizardForm.Close;
        end;
        Result := False;
      end;
    ModePortable:
      WizardForm.DirEdit.Text := ExpandConstant('{src}\{#AppName}');
    ModeUser:
      if WizardForm.PrevAppDir <> '' then WizardForm.DirEdit.Text := WizardForm.PrevAppDir
      else WizardForm.DirEdit.Text := ExpandConstant('{autopf}\{#AppName}');
  end;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if Restarting then Confirm := False;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  Params: String;
begin
  Result := '';
  if not IsAdminInstallMode and not IsPortable and InstalledForAll then
  begin
    Result := CustomMessage('ForAllExists');
    exit;
  end;
  Params := '--quit';
  if IsAdminInstallMode then Params := '--quit --all-users';
  { The new program knows how to ask any older or portable copy to exit. }
  ExtractTemporaryFile('Pixelwright.exe');
  if not Exec(ExpandConstant('{tmp}\Pixelwright.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := 1;
  case Code of
    0: Sleep(1000); { The settings window closes itself right after. }
    2:
      { A management tool has nobody to ask. The updater looks for other users itself beforehand. }
      if WizardSilent and MayStart then
      begin
        Ended := True;
        if not Exec(ExpandConstant('{tmp}\Pixelwright.exe'), ExpandConstant('--end-sessions "{app}" "{tmp}\sessions.txt"'), '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
          Result := CustomMessage('OtherUser');
      end
      else Result := CustomMessage('OtherUser');
  else
    Result := CustomMessage('StillRunning');
  end;
end;

{ Also after a failed installation: then the old version is started again. }
procedure DeinitializeSetup;
var
  Code: Integer;
begin
  if Ended then
    Exec(ExpandConstant('{app}\Pixelwright.exe'), ExpandConstant('--start-sessions "{tmp}\sessions.txt"'), '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
#ifdef Test
  exit; { Would delete the settings of the real copy. }
#endif
  if CurUninstallStep <> usPostUninstall then exit;
  Data := ExpandConstant('{localappdata}\Pixelwright');
  if not DirExists(Data) then exit;
  DelTree(Data + '\update', True, True, True);
  if not UninstallSilent and (MsgBox(CustomMessage('DeleteSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    DelTree(Data, True, True, True);
end;
