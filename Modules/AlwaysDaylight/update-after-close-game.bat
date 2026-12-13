@echo off
setlocal
set "MODDIR=%~dp0"
set "GAMEDIR=G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
set "DST=%GAMEDIR%\Modules\AlwaysDaylight"

echo ============================================================
echo  AlwaysDaylight - install DLL + clock UI
echo ============================================================
echo.
echo Make sure the GAME and LAUNCHER are fully closed before continuing.
echo.
pause

if not exist "%MODDIR%bin\Win64_Shipping_Client\AlwaysDaylight.dll" (
    echo [ERROR] Compiled DLL not found.
    goto :end
)

if not exist "%GAMEDIR%\Modules\AlwaysDaylight" (
    echo [ERROR] Installed mod folder not found: %DST%
    goto :end
)

copy /Y "%MODDIR%bin\Win64_Shipping_Client\AlwaysDaylight.dll" "%DST%\bin\Win64_Shipping_Client\AlwaysDaylight.dll"
if errorlevel 1 (
    echo [ERROR] DLL copy failed - game or launcher still running.
    goto :end
)

copy /Y "%MODDIR%SubModule.xml" "%DST%\SubModule.xml" >nul 2>&1
copy /Y "%MODDIR%bin\Win64_Shipping_Client\AlwaysDaylight.pdb" "%DST%\bin\Win64_Shipping_Client\AlwaysDaylight.pdb" >nul 2>&1
copy /Y "%MODDIR%README.md" "%DST%\README.md" >nul 2>&1

xcopy /E /I /Y "%MODDIR%GUI" "%DST%\GUI" >nul
if errorlevel 1 (
    echo [WARN] GUI folder copy failed - clock may not appear.
)

echo.
echo [OK] AlwaysDaylight.dll and GUI assets updated.
echo      Settings: in-game Options -^> Mod Options -^> Always Daylight
echo      Log: Documents\Mount and Blade II Bannerlord\Configs\ModLogs\AlwaysDaylight.log
echo.

:end
pause
