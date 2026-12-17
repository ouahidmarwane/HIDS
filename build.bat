@echo off
rem Compile 3esas.exe avec le csc.exe de .NET Framework 4.8 (deja present sur Windows),
rem puis prepare le dossier dist\3esas a partager (zip ou cle USB).
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\csc.exe" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
set CSC=%FW%\csc.exe
set WPF=%FW%\WPF
if not exist bin mkdir bin

echo Compilation de 3esas.exe...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /warn:4 ^
  /out:bin\3esas.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Management.dll /r:System.Security.dll ^
  /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll ^
  /r:"%WPF%\WindowsBase.dll" /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" ^
  src\Logic.cs src\LogicRegles.cs src\App.cs src\CapteursPersistance.cs src\CapteursSysteme.cs src\Moteur.cs src\Interface.cs
if errorlevel 1 (
  echo ECHEC de la compilation.
  exit /b 1
)

echo Preparation de dist\3esas...
if exist dist\3esas rmdir /s /q dist\3esas
mkdir dist\3esas
copy /y bin\3esas.exe dist\3esas\ >nul
copy /y installer_3esas.bat dist\3esas\ >nul
copy /y installer.ps1 dist\3esas\ >nul
copy /y desinstaller.ps1 dist\3esas\ >nul
copy /y LISEZMOI.md dist\3esas\ >nul

if /i "%~1"=="signer" (
  echo Signature du paquet...
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0signer.ps1" -Dossier "%~dp0dist\3esas"
  if errorlevel 1 (
    echo ECHEC de la signature : dist\3esas n'est PAS signe.
    exit /b 1
  )
) else (
  echo Paquet NON signe. Pour signer : build.bat signer
)
echo OK : dist\3esas est pret a etre partage.
exit /b 0
