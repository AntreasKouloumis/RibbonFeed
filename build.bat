@echo off
title Build RibbonFeed
cd /d "%~dp0"
rem "build.bat ci" only compiles: GitHub runs it that way to publish releases
set "CI_BUILD="
if /i "%~1"=="ci" set "CI_BUILD=1"
rem Builds RibbonFeed.exe with the C# compiler that ships with Windows (.NET Framework 4.8),
rem then starts it, which installs or updates the app.
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The C# compiler was not found. Turn on .NET Framework 4.8 in Windows Features.
  if defined CI_BUILD exit /b 1
  goto end
)
rem Ask a running ribbon to close the way its X does, so it gives its screen strip back;
rem force it only if it is still running two seconds later
if not defined CI_BUILD (
  taskkill /im RibbonFeed.exe >nul 2>&1
  timeout /t 2 /nobreak >nul
  taskkill /im RibbonFeed.exe /f >nul 2>&1
)
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:assets\RibbonFeed.ico /resource:assets\icon.png,icon.png /out:RibbonFeed.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.Core.dll src\RibbonFeed.cs
if errorlevel 1 (
  echo.
  echo The build failed, see the messages above.
  if defined CI_BUILD exit /b 1
  goto end
)
if defined CI_BUILD exit /b 0
start "" "%~dp0RibbonFeed.exe"
echo Built RibbonFeed.exe and opened the installer.
timeout /t 2 /nobreak >nul
exit /b
:end
echo.
pause
