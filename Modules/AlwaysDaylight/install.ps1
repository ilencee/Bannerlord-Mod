param(
    [Parameter(Mandatory = $true)]
    [string] $BannerlordGameDir,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$moduleRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $moduleRoot 'src\AlwaysDaylight.csproj'
$gameModulesDir = Join-Path $BannerlordGameDir 'Modules'
$targetModuleDir = Join-Path $gameModulesDir 'AlwaysDaylight'

if (-not (Test-Path -LiteralPath $gameModulesDir)) {
    throw "Game Modules folder was not found: $gameModulesDir"
}

dotnet build $projectPath -c $Configuration -p:BannerlordGameDir="$BannerlordGameDir"
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$dllPath = Join-Path $moduleRoot 'bin\Win64_Shipping_Client\AlwaysDaylight.dll'
if (-not (Test-Path -LiteralPath $dllPath)) {
    throw "Build completed, but output DLL was not found: $dllPath"
}

# v1.0.1: backup-style install (no longer Remove-Item the whole folder).
# Backup goes to <source>\.install-backup\<stamp>, NOT under the game's Modules folder --
# a backup copy there would carry its own SubModule.xml and be scanned as a second module.
if (Test-Path -LiteralPath $targetModuleDir) {
    $stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    $backupRoot = Join-Path $moduleRoot '.install-backup'
    # Guard: if this script is run from inside the game module, the backup must not be
    # placed inside the folder being moved.
    $backupRootFull = [System.IO.Path]::GetFullPath($backupRoot)
    $targetFull = [System.IO.Path]::GetFullPath($targetModuleDir).TrimEnd([System.IO.Path]::DirectorySeparatorChar)
    $targetPrefix = $targetFull + [System.IO.Path]::DirectorySeparatorChar
    if ($backupRootFull.Equals($targetFull, [StringComparison]::OrdinalIgnoreCase) -or
        $backupRootFull.StartsWith($targetPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        $backupRoot = Join-Path $env:TEMP 'AlwaysDaylight-backup'
    }
    New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
    $backup = Join-Path $backupRoot $stamp
    Move-Item -LiteralPath $targetModuleDir -Destination $backup -Force
    Write-Host "Existing module backed up to: $backup"
}

New-Item -ItemType Directory -Force -Path $targetModuleDir | Out-Null
Copy-Item -LiteralPath (Join-Path $moduleRoot 'SubModule.xml') -Destination $targetModuleDir -Force
Copy-Item -LiteralPath (Join-Path $moduleRoot 'README.md') -Destination $targetModuleDir -Force
Copy-Item -LiteralPath (Join-Path $moduleRoot 'bin') -Destination $targetModuleDir -Recurse -Force

# v1.0.1 fix: the old script never copied GUI/ (Brushes + Prefabs), so a clean install
# had no prefab/brush for the battle clock and the time simply never appeared.
# update-after-close-game.bat always copied GUI; the two scripts disagreed.
$sourceGui = Join-Path $moduleRoot 'GUI'
if (Test-Path -LiteralPath $sourceGui) {
    Copy-Item -LiteralPath $sourceGui -Destination $targetModuleDir -Recurse -Force
    $prefabCount = (Get-ChildItem -LiteralPath (Join-Path $targetModuleDir 'GUI\Prefabs') -Filter '*.xml' -ErrorAction SilentlyContinue).Count
    Write-Host ("Copied GUI (Prefabs={0})" -f $prefabCount)
} else {
    Write-Warning "GUI folder not found in source; battle clock will have no prefab/brush."
}

Write-Host "Installed Light Time Lock (Id: AlwaysDaylight) to:"
Write-Host $targetModuleDir
Write-Host "In the launcher enable 'Light Time Lock' (Id AlwaysDaylight) and 'Bannerlord.Harmony'."
