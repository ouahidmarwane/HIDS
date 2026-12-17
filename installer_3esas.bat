@echo off
rem 3esas - installation. Clic droit sur ce fichier > Executer en tant qu'administrateur.
rem Lance installer.ps1 dans cette fenetre (visible), qui affiche les empreintes SHA-256 et demande O/N.
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer.ps1"
echo.
pause
