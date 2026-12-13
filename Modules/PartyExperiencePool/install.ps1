param(
    [Parameter(Mandatory = $true)]
    [string] $BannerlordGameDir,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$moduleRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $moduleRoot 'PartyExperiencePool.csproj'
$gameModulesDir = Join-Path $BannerlordGameDir 'Modules'
$targetModuleDir = Join-Path $gameModulesDir 'PartyExperiencePool'

if (-not (Test-Path -LiteralPath $gameModulesDir)) {
    throw "Game Modules folder was not found: $gameModulesDir"
}

# 1) 先构建
Write-Host "Building PartyExperiencePool -> $Configuration"
dotnet build $projectPath -c $Configuration -p:BannerlordGameDir="$BannerlordGameDir" --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$binDir = Join-Path $moduleRoot 'bin\Win64_Shipping_Client'
$dllPath = Join-Path $binDir 'PartyExperiencePool.dll'
if (-not (Test-Path -LiteralPath $dllPath)) {
    throw "Build completed, but output DLL was not found: $dllPath"
}

# 2) 安装到游戏 Modules（直接覆盖，不生成备份目录）
if (Test-Path -LiteralPath $targetModuleDir) {
    Remove-Item -LiteralPath $targetModuleDir -Recurse -Force
    Write-Host "Removed old install (no backup)"
}

New-Item -ItemType Directory -Force -Path $targetModuleDir | Out-Null
Copy-Item -LiteralPath (Join-Path $moduleRoot 'SubModule.xml') -Destination $targetModuleDir -Force
# 保留 bin/Win64_Shipping_Client 层级
$targetBinDir = Join-Path $targetModuleDir 'bin\Win64_Shipping_Client'
New-Item -ItemType Directory -Force -Path $targetBinDir | Out-Null
Get-ChildItem -LiteralPath $binDir | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $targetBinDir -Recurse -Force
}

# 3) 同步 PrefabExtension 注入 XML
$sourceGuiDir = Join-Path $moduleRoot 'GUI'
if (Test-Path -LiteralPath $sourceGuiDir) {
    foreach ($sub in @('Prefabs', 'PrefabExtensions')) {
        $srcSub = Join-Path $sourceGuiDir $sub
        if (-not (Test-Path -LiteralPath $srcSub)) { continue }
        $dstSub = Join-Path $targetModuleDir "GUI\$sub"
        New-Item -ItemType Directory -Force -Path $dstSub | Out-Null
        Get-ChildItem -LiteralPath $srcSub -Filter '*.xml' | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $dstSub -Force
        }
        Write-Host ("Copied GUI/{0} ({1} xml)" -f $sub, (Get-ChildItem -LiteralPath $dstSub -Filter '*.xml').Count)
    }
}

Write-Host "Installed PartyExperiencePool to:"
Write-Host $targetModuleDir
