@echo off
rem ASCII-only on purpose: cmd.exe mis-decodes UTF-8 batch files.
rem Copies this module (source) to the game Modules folder.
rem Why: the game locks TownComprehensiveServices.dll while running, so the DLL can only be replaced
rem after the game fully exits. No PowerShell needed (execution policy blocks .ps1
rem on this machine), and no tasklist/find dependency: we just try the copy and
rem report failure, which is the most reliable lock check.

setlocal
set "SRC=%~dp0"
set "GAME=G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\TownComprehensiveServices"
set "DLLREL=bin\Win64_Shipping_Client\TownComprehensiveServices.dll"

echo Source: "%SRC%"
echo Target: "%GAME%"
echo.

rem Refuse to update while the game is running. Replacing files under a live
rem process is worse than a failed copy: the process keeps the OLD dll in memory
rem while prefab xml files on disk are already new/missing, which produces
rem "Found 0 files matching <prefab>" assertions when a screen loads.
tasklist /FO CSV /NH 2>nul | findstr /I /C:"Bannerlord" /C:"TaleWorlds" >nul
if not errorlevel 1 goto game_running

copy /Y "%SRC%%DLLREL%" "%GAME%\%DLLREL%" >nul 2>&1
if errorlevel 1 goto locked

if exist "%SRC%SubModule.xml" copy /Y "%SRC%SubModule.xml" "%GAME%\SubModule.xml" >nul 2>&1

if exist "%SRC%GUI\Prefabs\*.xml" (
  xcopy "%SRC%GUI\Prefabs\*.xml" "%GAME%\GUI\Prefabs\" /Y /Q >nul 2>&1
  xcopy "%SRC%GUI\Prefabs\*.xml" "%GAME%\bin\Win64_Shipping_Client\GUI\Prefabs\" /Y /Q >nul 2>&1
)
if exist "%SRC%GUI\PrefabExtensions\*.xml" (
  xcopy "%SRC%GUI\PrefabExtensions\*.xml" "%GAME%\GUI\PrefabExtensions\" /Y /Q >nul 2>&1
  xcopy "%SRC%GUI\PrefabExtensions\*.xml" "%GAME%\bin\Win64_Shipping_Client\GUI\PrefabExtensions\" /Y /Q >nul 2>&1
)

fc /b "%SRC%%DLLREL%" "%GAME%\%DLLREL%" >nul 2>&1
if errorlevel 1 goto verifyfail

echo [OK] Installed, DLL verified byte-for-byte identical.
echo.
echo Prefabs in game module:
dir /b "%GAME%\GUI\Prefabs\*.xml"
dir /b "%GAME%\GUI\PrefabExtensions\*.xml"
echo.
echo Start the game to apply.
echo.
pause
exit /b 0

:game_running
echo [X] The game is still running.
echo     Fully exit Mount ^& Blade II (and the launcher), then run this again.
echo     Updating while it runs makes the running process load the old DLL
echo     against new prefab files, which crashes with "Found 0 files matching".
echo.
pause
exit /b 1

:locked
echo [X] Cannot write TownComprehensiveServices.dll - the game is still running.
echo     Fully exit Mount ^& Blade II (including the launcher), then run this again.
echo.
pause
exit /b 1

:verifyfail
echo [X] Copy finished but the file content does not match. Tell the assistant.
echo.
pause
exit /b 1
