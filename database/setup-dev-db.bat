@echo off
rem Setup the local PostgreSQL development database. See docs for usage.
rem   setup-dev-db.bat                  Docker (default)
rem   setup-dev-db.bat -Mode local      Use PostgreSQL installed on this PC
rem   setup-dev-db.bat -Reset           Drop and recreate the development databases
rem   setup-dev-db.bat -SetEnv          Also save the connection strings to user environment variables
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup-dev-db.ps1" %*
set RC=%ERRORLEVEL%
echo %CMDCMDLINE% | find /i "/c" >nul && if "%~1"=="" pause
exit /b %RC%
