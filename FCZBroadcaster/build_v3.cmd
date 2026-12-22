@echo off
rem FCZBroadcaster 3.2.0 - compile check (writes build_v3_log.txt)
cd /d "%~dp0"
taskkill /IM FCZBroadcaster.exe /F 1>NUL 2>NUL
dotnet build FCZBroadcaster.csproj -c Release -nologo -v minimal -clp:ErrorsOnly 1>build_v3_log.txt 2>&1
echo EXIT=%ERRORLEVEL%>>build_v3_log.txt
