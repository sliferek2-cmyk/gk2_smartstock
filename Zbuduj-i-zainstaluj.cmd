@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0"
echo GK2 Smart Stock 0.1.4 - kompilacja lokalna
set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if /i "%~1"=="/wybierz" goto choosemanual
set "GAME=%~1"
if not defined GAME set "GAME=%GK2_SMARTSTOCK_SELECTED_GAME%"
if not defined GAME goto choosefolder
:validate
set "GAME=%GAME:"=%"
echo Folder gry: "%GAME%"
if not exist "%GAME%\GraveyardKeeper2.exe" goto wrongpath
set "MANAGED=%GAME%\GraveyardKeeper2_Data\Managed"
set "CORE=%GAME%\BepInEx\core"
if not exist "%MANAGED%\Assembly-CSharp.dll" goto wrongpath
if not exist "%CORE%\BepInEx.dll" goto noloader
if not exist "%CORE%\0Harmony.dll" goto noloader
if not exist "%MANAGED%\UnityEngine.CoreModule.dll" goto wrongpath
if exist "%PS%" if exist "%~dp0Wybierz-folder-gry.ps1" "%PS%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0Wybierz-folder-gry.ps1" -Remember
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocompiler
set "OUT=%~dp0GK2.SmartStock.dll"
set "EXTRA="
if exist "%MANAGED%\mscorlib.dll" if exist "%MANAGED%\System.dll" if exist "%MANAGED%\System.Core.dll" set EXTRA=/noconfig /nostdlib+ /reference:"%MANAGED%\mscorlib.dll" /reference:"%MANAGED%\System.dll" /reference:"%MANAGED%\System.Core.dll"
if exist "%MANAGED%\UnityEngine.dll" set EXTRA=%EXTRA% /reference:"%MANAGED%\UnityEngine.dll"
if exist "%MANAGED%\netstandard.dll" set EXTRA=%EXTRA% /reference:"%MANAGED%\netstandard.dll"
if exist "%MANAGED%\Facades\netstandard.dll" if not exist "%MANAGED%\netstandard.dll" set EXTRA=%EXTRA% /reference:"%MANAGED%\Facades\netstandard.dll"
echo Kompiluje z bibliotekami znajdujacymi sie w Twojej grze...
"%CSC%" /nologo /target:library /optimize+ /codepage:65001 /out:"%OUT%" /reference:"%CORE%\BepInEx.dll" /reference:"%CORE%\0Harmony.dll" /reference:"%MANAGED%\UnityEngine.CoreModule.dll" %EXTRA% "%~dp0Plugin.cs" "%~dp0SmartStock.cs" "%~dp0LocalStock.cs" "%~dp0LocalLogs.cs" > "%~dp0build.log" 2>&1
if errorlevel 1 goto failed
set "DEST=%GAME%\BepInEx\plugins\GK2.SmartStock"
if not exist "%DEST%" mkdir "%DEST%"
if errorlevel 1 goto failed
copy /y "%OUT%" "%DEST%\GK2.SmartStock.dll" >nul
if errorlevel 1 goto failed
echo.
echo Zbudowano i skopiowano: "%DEST%\GK2.SmartStock.dll"
echo Uruchom gre i sprawdz BepInEx\LogOutput.log. Mod jest prototypem.
goto finish
:choosemanual
set "GK2_SMARTSTOCK_FORCE_PICK=1"
:choosefolder
if not exist "%PS%" goto manualinput
if not exist "%~dp0Wybierz-folder-gry.ps1" goto manualinput
"%PS%" -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0Wybierz-folder-gry.ps1"
if errorlevel 1 exit /b 1
exit /b 0
:manualinput
set "GAME="
set /p "GAME=Podaj pelna sciezke do folderu gry (bez pliku exe): "
if not defined GAME goto errorend
goto validate
:wrongpath
echo BLAD: nie znaleziono plikow gry w podanym folderze.
goto errorend
:noloader
echo BLAD: nie znaleziono bibliotek BepInEx 5 i Harmony. Sprawdz instalacje loadera.
goto errorend
:nocompiler
echo BLAD: nie znaleziono kompilatora C# .NET Framework 4.x.
goto errorend
:failed
echo BLAD: kompilacja lub kopiowanie nie powiodlo sie. Nie instaluj starego DLL.
if exist "%~dp0build.log" type "%~dp0build.log"
echo Przeslij build.log do analizy.
:errorend
pause
exit /b 1
:finish
pause
exit /b 0
