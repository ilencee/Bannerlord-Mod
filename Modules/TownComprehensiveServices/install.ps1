param(
    [Parameter(Mandatory = $true)]
    [string] $BannerlordGameDir,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$moduleRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $moduleRoot 'TownComprehensiveServices.csproj'
$gameModulesDir = Join-Path $BannerlordGameDir 'Modules'
$targetModuleDir = Join-Path $gameModulesDir 'TownComprehensiveServices'

if (-not (Test-Path -LiteralPath $gameModulesDir)) {
    throw "Game Modules folder was not found: $gameModulesDir"
}

# 1) 先构建
Write-Host "Building TownComprehensiveServices -> $Configuration"
dotnet build $projectPath -c $Configuration -p:BannerlordGameDir="$BannerlordGameDir" --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$binDir = Join-Path $moduleRoot 'bin\Win64_Shipping_Client'
$dllPath = Join-Path $binDir 'TownComprehensiveServices.dll'
if (-not (Test-Path -LiteralPath $dllPath)) {
    throw "Build completed, but output DLL was not found: $dllPath"
}

# 2) 安装到游戏 Modules（先备份已存在的同名目录）
if (Test-Path -LiteralPath $targetModuleDir) {
    $stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    $backup = "$targetModuleDir`_backup_$stamp"
    Move-Item -LiteralPath $targetModuleDir -Destination $backup -Force
    Write-Host "Existing module backed up to: $backup"
}

New-Item -ItemType Directory -Force -Path $targetModuleDir | Out-Null
Copy-Item -LiteralPath (Join-Path $moduleRoot 'SubModule.xml') -Destination $targetModuleDir -Force
# 修正：必须保留 bin/Win64_Shipping_Client 层级，否则游戏找不到 DLL。
$targetBinDir = Join-Path $targetModuleDir 'bin\Win64_Shipping_Client'
New-Item -ItemType Directory -Force -Path $targetBinDir | Out-Null
Get-ChildItem -LiteralPath $binDir | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $targetBinDir -Recurse -Force
}

# v0.4.1 修复：原脚本只复制 AmountInputScreen.xml 与 RecruitWindow.xml，
# 漏了 TaskBoardWindow.xml 和整套 GUI/PrefabExtensions（三处 UIExtenderEx 注入的内容），
# 用脚本装到干净环境会"任务面板打不开 + 交易/部队/大地图开关全不显示"。改为整目录同步。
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

Write-Host "Installed TownComprehensiveServices to:"
Write-Host $targetModuleDir
Write-Host "Note: GUI/Prefabs must contain AmountInputScreen/RecruitWindow/TaskBoardWindow, and GUI/PrefabExtensions the three injection xmls."
