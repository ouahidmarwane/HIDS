@echo off
rem Compile la Logic de 3esas (src\Logic*.cs) avec les tests et les lance.
rem Sur Linux/Mono : mcs -out:tests.exe ../src/Logic.cs ../src/LogicRegles.cs EsasTests.cs && mono tests.exe
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist ..\bin mkdir ..\bin
"%CSC%" /nologo /codepage:65001 /target:exe /out:..\bin\tests_3esas.exe ..\src\Logic.cs ..\src\LogicRegles.cs EsasTests.cs
if errorlevel 1 (
  echo La compilation des tests a echoue.
  exit /b 1
)
..\bin\tests_3esas.exe
exit /b %errorlevel%
