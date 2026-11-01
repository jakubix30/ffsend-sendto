@echo off
echo Kompilowanie ffsend-gui.exe...
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /win32icon:"ffsend.ico" /out:"C:\bin\ffsend-gui.exe" /r:System.Windows.Forms.dll,System.Drawing.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll ffsend-gui.cs
if %ERRORLEVEL% EQU 0 (
    if exist instances.txt copy /Y instances.txt C:\bin\instances.txt >nul
    echo [OK] ffsend-gui.exe skompilowany pomyslnie do C:\bin\ffsend-gui.exe!
) else (
    echo [BLAD] Blad kompilacji.
)
pause
