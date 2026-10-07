@echo off
title ffsend - Wysylanie pliku...

if "%~1"=="" goto no_file

"C:\bin\ffsend.exe" upload -f -d 10 -e 2d -c -y %*
if errorlevel 1 goto upload_error
goto end

:no_file
echo [BLAD] Nie wybrano zadnego pliku.
pause
goto end

:upload_error
echo.
echo ========================================================
echo   [BLAD] Wystapil problem podczas przesylania pliku.
echo ========================================================
pause
goto end

:end