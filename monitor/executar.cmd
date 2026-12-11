@echo off
setlocal
cd /d "%~dp0"

rem Mantem o log pequeno: se passar de ~5 MB, comeca de novo.
for %%F in (monitor.log) do if %%~zF GTR 5000000 del /q "%%F" >nul 2>&1

"C:\Program Files\nodejs\node.exe" --use-system-ca --env-file=.env monitor.mjs >> "%~dp0monitor.log" 2>&1
exit /b %ERRORLEVEL%
