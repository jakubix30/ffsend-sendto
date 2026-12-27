@echo off
setlocal
echo [1/2] Kompilowanie ffsend-gui.exe...
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /win32icon:"ffsend.ico" /out:"ffsend-gui.exe" /r:System.Windows.Forms.dll,System.Drawing.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll ffsend-gui.cs
if %ERRORLEVEL% NEQ 0 (
    echo [BLAD] Blad kompilacji ffsend-gui.exe!
    pause
    exit /b 1
)
echo [OK] ffsend-gui.exe skompilowany pomyslnie!

echo [2/2] Sprawdzanie Inno Setup (ISCC.exe)...
set "ISCC="
if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" set "ISCC=C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "C:\Program Files\Inno Setup 6\ISCC.exe" set "ISCC=C:\Program Files\Inno Setup 6\ISCC.exe"
if not defined ISCC (
    where iscc.exe >nul 2>&1 && set "ISCC=iscc.exe"
)

if defined ISCC (
    echo Budowanie instalatora Inno Setup...
    "%ISCC%" "installer\ffsend-sendto.iss"
    if %ERRORLEVEL% EQU 0 (
        echo [OK] Instalator utworzony w folderze installer\dist\
    ) else (
        echo [BLAD] Blad kompilacji instalatora Inno Setup!
    )
) else (
    echo [INFO] Nie znaleziono Inno Setup 6. Aby zbudowac instalator .exe, zainstaluj:
    echo        winget install JRSoftware.InnoSetup
    echo        a nastepnie uruchom build.bat ponownie.
)
pause
