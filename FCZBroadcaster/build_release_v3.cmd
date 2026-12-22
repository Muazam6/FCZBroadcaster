@echo off
rem FCZBroadcaster 3.2.0 - builds the EXE installer (Inno Setup) and the Store MSIX
cd /d "%~dp0"
echo === FCZBroadcaster 3.2.0 release build %DATE% %TIME% === > release_v3_log.txt
echo [1/2] EXE installer >> release_v3_log.txt
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build_installer.ps1" >> release_v3_log.txt 2>&1
echo INSTALLER_EXIT=%ERRORLEVEL% >> release_v3_log.txt
echo [2/2] Store MSIX >> release_v3_log.txt
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0store-packaging\build_store_msix_no_vs.ps1" >> release_v3_log.txt 2>&1
echo MSIX_EXIT=%ERRORLEVEL% >> release_v3_log.txt
echo DONE >> release_v3_log.txt
