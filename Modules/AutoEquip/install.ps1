param(
    [Parameter(Mandatory = $true)][string] $BannerlordGameDir,
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$moduleRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $moduleRoot 'AutoEquip.csproj'
$gameModulesDir = Join-Path $BannerlordGameDir 'Modules'
$targetModuleDir = Join-Path $gameModulesDir 'AutoEquip'
if (-not (Test-Path -LiteralPath $gameModulesDir)) { throw "Game Modules folder not found: $gameModulesDir" }

Write-Host "Building AutoEquip -> $Configuration"
dotnet build $projectPath -c $Configuration -p:BannerlordGameDir="$BannerlordGameDir" --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }

$binDir = Join-Path $moduleRoot 'bin\Win64_Shipping_Client'
$dllPath = Join-Path $binDir 'AutoEquip.dll'
if (-not (Test-Path -LiteralPath $dllPath)) { throw "Output DLL not found: $dllPath" }

if (Test-Path -LiteralPath $targetModuleDir) {
    Remove-Item -LiteralPath $targetModuleDir -Recurse -Force
    Write-Host "Removed old install (no backup to avoid duplicate module folders)"
}
New-Item -ItemType Directory -Force -Path $targetModuleDir | Out-Null
Copy-Item -LiteralPath (Join-Path $moduleRoot 'SubModule.xml') -Destination $targetModuleDir -Force
$targetBinDir = Join-Path $targetModuleDir 'bin\Win64_Shipping_Client'
New-Item -ItemType Directory -Force -Path $targetBinDir | Out-Null
Get-ChildItem -LiteralPath $binDir | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $targetBinDir -Recurse -Force
}

# PrefabExtension 注入 XML
$srcGui = Join-Path $moduleRoot 'GUI\PrefabExtensions'
if (Test-Path -LiteralPath $srcGui) {
    $dstGui = Join-Path $targetModuleDir 'GUI\PrefabExtensions'
    New-Item -ItemType Directory -Force -Path $dstGui | Out-Null
    Get-ChildItem -LiteralPath $srcGui -Filter '*.xml' | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $dstGui -Force
    }
    Write-Host ("Copied GUI/PrefabExtensions ({0} xml)" -f (Get-ChildItem -LiteralPath $dstGui -Filter '*.xml').Count)
}
Write-Host "Installed AutoEquip to:"
Write-Host $targetModuleDir
