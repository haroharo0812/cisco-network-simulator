@echo off
cd /d "%~dp0"
set EXE=src\CiscoSim.App\bin\Release\net10.0-windows\CiscoNetworkSimulator.exe
if not exist "%EXE%" (
  echo Building...
  dotnet build src\CiscoSim.App -c Release -nologo -v q
  if errorlevel 1 ( pause & exit /b 1 )
)
start "" "%EXE%"
