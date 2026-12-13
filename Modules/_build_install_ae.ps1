$ErrorActionPreference = 'Stop'
$game = 'G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
$root = $PSScriptRoot
& (Join-Path $root 'AutoEquip\install.ps1') -BannerlordGameDir $game
Write-Output "DONE"
