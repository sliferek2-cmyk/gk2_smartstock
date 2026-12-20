@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0"
echo GK2 Smart Stock 0.1.7 - kompilacja lokalna
rem Install from any subfolder of the game, e.g. mody\gk2_smartstock-main.
rem Explicit directory argument (drag and drop) remains supported.
if /i "%~1"=="/wybierz" goto manualinput
set "GAME=%~1"
if defined GAME goto validate
for %%I in ("%~dp0.") do set "GAME=%%~fI"
:findgame
if exist "%GAME%\GraveyardKeeper2.exe" if exist "%GAME%\GraveyardKeeper2_Data\Managed\Assembly-CSharp.dll" goto validate
for %%I in ("%GAME%\..") do set "PARENT=%%~fI"
if /i "%PARENT%"=="%GAME%" goto notfound
set "GAME=%PARENT%"
goto findgame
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
"%CSC%" /nologo /target:library /optimize+ /codepage:65001 /out:"%OUT%" /reference:"%CORE%\BepInEx.dll" /reference:"%CORE%\0Harmony.dll" /reference:"%MANAGED%\UnityEngine.CoreModule.dll" %EXTRA% "%~dp0Plugin.cs" "%~dp0SmartStock.cs" "%~dp0LocalStock.cs" "%~dp0LocalLogs.cs" "%~dp0LocalCoal.cs" "%~dp0RefillPolicy.cs" "%~dp0MarblePolicy.cs" "%~dp0FactoryMarble.cs" > "%~dp0build.log" 2>&1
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
:notfound
echo.
echo Nie znaleziono folderu gry nad katalogiem instalatora.
echo Zalecana instalacja: wypakuj ZIP do folderu mody w katalogu gry.
echo Przyklad: Graveyard Keeper 2\mody\gk2_smartstock-main
echo Mozesz zamknac instalator i przeniesc folder lub podac sciezke recznie.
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
