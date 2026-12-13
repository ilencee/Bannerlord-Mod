param(
    [Parameter(Mandatory = $true)]
    [string] $BannerlordGameDir,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$moduleRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $moduleRoot 'TownComprehensiveServices.csproj'

Write-Host "Building TownComprehensiveServices -> $Configuration"
dotnet build $projectPath -c $Configuration -p:BannerlordGameDir="$BannerlordGameDir" --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$dllPath = Join-Path $moduleRoot "bin\Win64_Shipping_Client\TownComprehensiveServices.dll"
if (-not (Test-Path -LiteralPath $dllPath)) {
    throw "Build completed, but output DLL was not found: $dllPath"
}

Write-Host "Build succeeded:"
Write-Host $dllPath
