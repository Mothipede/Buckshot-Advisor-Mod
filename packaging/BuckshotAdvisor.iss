; Inno Setup script for BuckshotAdvisorSetup.exe (Inno Setup 6).
; Built by packaging/build-release.ps1, which publishes the app to artifacts/app first:
;   iscc /DAppVersion=1.2.3 packaging/BuckshotAdvisor.iss
;
; What the setup does for the player:
;   1. copies the self-contained app (no .NET install needed) to %LocalAppData%\Programs\Buckshot Advisor
;      (per-user, so no admin prompt),
;   2. runs "BuckshotAdvisor.exe install", which finds the game through Steam and adds the bridge
;      and the launcher to override.cfg; if the game isn't found it asks for the folder,
;   3. on uninstall (Settings > Apps) runs "BuckshotAdvisor.exe uninstall" first, which takes the
;      mod's files and its override.cfg lines out of the game folder and deletes the advisor's data folder
;      (%LocalAppData%\BuckshotAdvisor), then deletes the app folder and, again, the data folder.

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif

[Setup]
AppId={{89B9F238-C860-4533-80CF-C9DFE037C743}
AppName=Buckshot Advisor
AppVersion={#AppVersion}
AppPublisher=Møth
AppPublisherURL=https://github.com/alexmartheze/Buckshot-Advisor-Mod
AppSupportURL=https://github.com/alexmartheze/Buckshot-Advisor-Mod/issues
DefaultDirName={localappdata}\Programs\Buckshot Advisor
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=BuckshotAdvisorSetup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=Buckshot Advisor
UninstallDisplayIcon={app}\BuckshotAdvisor.exe
CloseApplications=force

[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[UninstallDelete]
; After "BuckshotAdvisor.exe uninstall" (which already deletes the data folder, see AdvisorData.cs):
; anything still there, so uninstalling leaves nothing behind. The data folder holds session.log,
; game-folder.txt, overlay-corner.txt and overlay-muted.txt; the app folder only what the advisor or Windows added to it after setup.
Type: filesandordirs; Name: "{localappdata}\BuckshotAdvisor"
Type: filesandordirs; Name: "{app}"

[Icons]
; Double-clicking the exe runs setup again: update, point it at another game folder, or uninstall.
Name: "{autoprograms}\Buckshot Advisor setup"; Filename: "{app}\BuckshotAdvisor.exe"

[Messages]
FinishedLabel=Buckshot Advisor is installed. Start Buckshot Roulette from Steam as usual: the advisor's overlay appears with it and closes when you quit the game.%n%nHotkeys: Ctrl+Alt+O show/hide, Ctrl+Alt+P move, Ctrl+Alt+Q close the advisor.

[Code]
const
  GameExe = 'Buckshot Roulette.exe';

function RunAdvisor(const Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{app}\BuckshotAdvisor.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Result := Code;
end;

procedure StopAdvisor();
var
  Code: Integer;
begin
  // A session left running (game open) would keep the files locked.
  Exec('taskkill.exe', '/F /IM BuckshotAdvisor.Overlay.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec('taskkill.exe', '/F /IM BuckshotAdvisor.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopAdvisor();
  Result := '';
end;

procedure InstallBridge();
var
  Folder: String;
begin
  if RunAdvisor('install') = 0 then Exit;
  if WizardSilent() then Exit;

  MsgBox('Setup couldn''t find Buckshot Roulette in your Steam libraries.' + #13#10#13#10 +
         'Pick the game''s folder next. (In Steam: right-click the game > Manage > Browse local files.)',
         mbInformation, MB_OK);
  Folder := '';
  while BrowseForFolder('Select the Buckshot Roulette folder (the one with "' + GameExe + '")', Folder, False) do
  begin
    if RunAdvisor('install ' + AddQuotes(Folder)) = 0 then Exit;
    MsgBox('"' + GameExe + '" isn''t in that folder (or it couldn''t be written to). Try again.', mbError, MB_OK);
  end;
  MsgBox('The advisor is installed but not linked to the game yet.' + #13#10 +
         'Run "Buckshot Advisor setup" from the Start menu when you''re ready.', mbInformation, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then InstallBridge();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    StopAdvisor();
    // Restores override.cfg and removes the scripts before the app's files are deleted.
    Exec(ExpandConstant('{app}\BuckshotAdvisor.exe'), 'uninstall', '', SW_HIDE, ewWaitUntilTerminated, Code);
  end;
end;
