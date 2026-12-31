@echo off
rem Copyright (c) 2026 Aporia Nous. See LICENSE.
rem Builds the app with the C# compiler that ships with Windows.
rem The DLL needs MinGW-w64 (gcc and windres).
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo App build FAILED: csc.exe not found.
  exit /b 1
)
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /win32manifest:app.manifest /resource:items_1.04.csv,items.csv /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:"..\SkyesSatchel.exe" SkyesSatchel.cs
if errorlevel 1 (
  echo App build FAILED.
  exit /b 1
)
where gcc >nul 2>nul
if errorlevel 1 (
  echo DLL build FAILED: gcc not found.
  exit /b 1
)
where windres >nul 2>nul
if errorlevel 1 (
  echo DLL build FAILED: windres not found.
  exit /b 1
)
windres skyes_satchel.rc -O coff -o skyes_satchel.res
if errorlevel 1 (
  echo DLL build FAILED: windres.
  exit /b 1
)
gcc -std=gnu11 -O2 -shared -s -static-libgcc -Wl,--dynamicbase,--nxcompat,--high-entropy-va -o "..\skyes_satchel.dll" skyes_satchel.c skyes_satchel.res
if errorlevel 1 (
  echo DLL build FAILED.
  if exist skyes_satchel.res del /q skyes_satchel.res
  exit /b 1
)
if exist skyes_satchel.res del /q skyes_satchel.res
echo Built ..\SkyesSatchel.exe and ..\skyes_satchel.dll
exit /b 0
