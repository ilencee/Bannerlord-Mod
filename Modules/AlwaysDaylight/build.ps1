param(
    [Parameter(Mandatory = $true)]
    [string] $BannerlordGameDir,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$moduleRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $moduleRoot 'src\AlwaysDaylight.csproj'

dotnet build $projectPath -c $Configuration -p:BannerlordGameDir="$BannerlordGameDir"
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$dllPath = Join-Path $moduleRoot 'bin\Win64_Shipping_Client\AlwaysDaylight.dll'
if (-not (Test-Path -LiteralPath $dllPath)) {
    throw "Build completed, but output DLL was not found: $dllPath"
}

Write-Host "Built AlwaysDaylight successfully:"
Write-Host $dllPath
