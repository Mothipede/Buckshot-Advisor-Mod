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

; The version, passed in by build-release.ps1; a dev build without it.
#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif

[Setup]
; Keeps the same id across versions, so a new setup updates the old install.
AppId={{89B9F238-C860-4533-80CF-C9DFE037C743}
AppName=Buckshot Advisor
AppVersion={#AppVersion}
AppPublisher=Møth
AppPublisherURL=https://github.com/alexmartheze/Buckshot-Advisor-Mod
AppSupportURL=https://github.com/alexmartheze/Buckshot-Advisor-Mod/issues
; Per-user folder, no folder or ready pages: setup just installs.
DefaultDirName={localappdata}\Programs\Buckshot Advisor
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
; No admin rights needed.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; The finished setup lands in artifacts/.
OutputDir=..\artifacts
OutputBaseFilename=BuckshotAdvisorSetup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=Buckshot Advisor
UninstallDisplayIcon={app}\BuckshotAdvisor.exe
; Closes the advisor if it's running, so its files can be replaced.
CloseApplications=force

[Files]
; Everything build-release.ps1 published.
Source: "..\artifacts\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[UninstallDelete]
; After "BuckshotAdvisor.exe uninstall" (which already deletes the data folder, see AdvisorData.cs):
; anything still there, so uninstalling leaves nothing behind. The data folder holds session.log,
; brain.txt, crash.log, game-folder.txt, overlay-corner.txt and overlay-muted.txt; the app folder only what the advisor or Windows added to it after setup.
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
  // BuckshotAdvisor install's exit code when the game isn't where it looked (InstallCommands.GameNotFound).
  GameNotFound = 2;

// Runs BuckshotAdvisor.exe with Params, hidden, and returns its exit code (-1 if it wouldn't start).
function RunAdvisor(const Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{app}\BuckshotAdvisor.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Result := Code;
end;

// Ends the advisor and its overlay if they are running.
procedure StopAdvisor();
var
  Code: Integer;
begin
  // A session left running (game open) would keep the files locked. Windows' own taskkill, by its
  // full path, never a taskkill.exe that happens to sit beside the setup (say in Downloads).
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM BuckshotAdvisor.Overlay.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM BuckshotAdvisor.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// Before copying the files: stop a running advisor.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopAdvisor();
  Result := '';
end;

// Links the advisor to the game; if Steam doesn't know where it is, asks for the folder until one works.
procedure InstallBridge();
var
  Folder: String;
  Code: Integer;
begin
  Code := RunAdvisor('install');
  if Code = 0 then Exit;
  // A silent install can't ask.
  if WizardSilent() then Exit;
  // Found the game but couldn't write to it (a file in use or read-only): picking a folder won't help.
  if Code <> GameNotFound then
  begin
    MsgBox('Setup found Buckshot Roulette but couldn''t link the advisor to it (a game file may be in use or read-only).' + #13#10#13#10 +
           'Close the game, then run "Buckshot Advisor setup" from the Start menu.', mbError, MB_OK);
    Exit;
  end;

  MsgBox('Setup couldn''t find Buckshot Roulette in your Steam libraries.' + #13#10#13#10 +
         'Pick the game''s folder next. (In Steam: right-click the game > Manage > Browse local files.)',
         mbInformation, MB_OK);
  // Ask for the folder until the advisor accepts one, or the player cancels.
  Folder := '';
  while BrowseForFolder('Select the Buckshot Roulette folder (the one with "' + GameExe + '")', Folder, False) do
  begin
    Code := RunAdvisor('install ' + AddQuotes(Folder));
    if Code = 0 then Exit;
    if Code <> GameNotFound then
    begin
      MsgBox('Setup found the game there but couldn''t link the advisor to it (a game file may be in use or read-only).' + #13#10#13#10 +
             'Close the game, then run "Buckshot Advisor setup" from the Start menu.', mbError, MB_OK);
      Exit;
    end;
    MsgBox('"' + GameExe + '" isn''t in that folder. Try again.', mbError, MB_OK);
  end;
  MsgBox('The advisor is installed but not linked to the game yet.' + #13#10 +
         'Run "Buckshot Advisor setup" from the Start menu when you''re ready.', mbInformation, MB_OK);
end;

// After the files are copied: link the game.
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then InstallBridge();
end;

// On uninstall: stop the advisor and take the mod out of the game first.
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
