# Builds what players download, into artifacts/:
#   artifacts/BuckshotAdvisorSetup.exe       the installer (needs Inno Setup 6's iscc.exe)
#   artifacts/BuckshotAdvisor-portable.zip   the same app as a zip: unzip, double-click BuckshotAdvisor.exe
# Both are self-contained: players don't need .NET installed.
#
# Usage (Windows, from the repository root):  pwsh packaging/build-release.ps1 [-Version 1.2.3] [-NoUpdateCheck]
# Without -Version it builds the version in BuckshotAdvisor/Directory.Build.props, marked "-dev" for
# the installer. The app itself always gets the plain number, so the panel's version tag shows.
# -NoUpdateCheck leaves out the check for a newer release, so the app never goes online (for Nexus Mods).
param([string]$Version = "", [switch]$NoUpdateCheck)
# Stop at the first error.
$ErrorActionPreference = "Stop"

# The repository root (this script lives in packaging/).
$root = Split-Path $PSScriptRoot -Parent
# No version given: take it from Directory.Build.props, marked -dev.
if (-not $Version) {
    $props = [xml](Get-Content (Join-Path $root "BuckshotAdvisor/Directory.Build.props") -Raw)
    $Version = "$($props.Project.PropertyGroup.Version)".Trim() + "-dev"
}
# Start from an empty artifacts/ folder; every exe goes into artifacts/app.
$out = Join-Path $root "artifacts"
$app = Join-Path $out "app"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

# Overlay and launcher first, then the advisor, so the advisor's own runtimeconfig/deps files are the ones kept.
# ReadyToRun compiles the app's own code ahead of time, as .NET's own files already are, so the three
# exes the game starts one after another (launcher, advisor, overlay) don't compile it at start-up
# first. Code that runs hot (the search) is still recompiled fully optimised while it runs, so the
# advice is as fast as before.
$common = @("-c", "Release", "-r", "win-x64", "--self-contained", "-o", $app, "-p:DebugType=none", "-p:PublishReadyToRun=true", "-p:Version=$($Version -replace '-.*$','')")
if ($NoUpdateCheck) { $common += "-p:NoUpdateCheck=true" }
dotnet publish (Join-Path $root "BuckshotAdvisor/Overlay/BuckshotAdvisor.Overlay.csproj") @common
if ($LASTEXITCODE) { throw "publishing the overlay failed" }
dotnet publish (Join-Path $root "BuckshotAdvisor/Launcher/BuckshotAdvisor.Launcher.csproj") @common
if ($LASTEXITCODE) { throw "publishing the launcher failed" }
dotnet publish (Join-Path $root "BuckshotAdvisor/BuckshotAdvisor.csproj") @common
if ($LASTEXITCODE) { throw "publishing the advisor failed" }

# The GPL travels with the app, so both downloads carry it.
Copy-Item (Join-Path $root "LICENSE") (Join-Path $app "LICENSE.txt")

# The portable zip: everything in app/.
Compress-Archive -Path (Join-Path $app "*") -DestinationPath (Join-Path $out "BuckshotAdvisor-portable.zip")

# Find Inno Setup's compiler: on the PATH, or in its usual install folders.
$iscc = (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) { $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
if (-not (Test-Path $iscc)) { $iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" }
if (Test-Path $iscc) {
    & $iscc "/DAppVersion=$Version" (Join-Path $PSScriptRoot "BuckshotAdvisor.iss")
    if ($LASTEXITCODE) { throw "building the installer failed" }
} else {
    Write-Warning "Inno Setup 6 isn't installed, so only the portable zip was built (winget install JRSoftware.InnoSetup)."
}
Get-ChildItem $out -File | Format-Table Name, Length
