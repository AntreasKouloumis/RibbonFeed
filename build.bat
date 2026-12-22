@echo off
title Build RibbonFeed
cd /d "%~dp0"
rem "build.bat ci" only compiles: GitHub runs it that way to publish releases
set "CI_BUILD="
set "STALE="
if /i "%~1"=="ci" set "CI_BUILD=1"
rem Builds RibbonFeed.exe with the C# compiler that ships with Windows (.NET Framework 4.8), unless it is newer than
rem every file it is made from. Then starts it: it offers an update only when it differs from the installed one,
rem and closes the running RibbonFeed itself when you accept.
if defined CI_BUILD goto build
if not exist RibbonFeed.exe goto build
for %%f in (src\RibbonFeed.cs assets\RibbonFeed.ico assets\icon.png build.bat) do call :check "%%f"
if not defined STALE goto run
:build
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The C# compiler was not found. Turn on .NET Framework 4.8 in Windows Features.
  goto end
)
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:assets\RibbonFeed.ico /resource:assets\icon.png,icon.png /out:RibbonFeed.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.Core.dll src\RibbonFeed.cs
if errorlevel 1 (
  echo.
  echo The build failed, see the messages above.
  goto end
)
if defined CI_BUILD exit /b 0
:run
start "" "%~dp0RibbonFeed.exe"
exit /b 0
:check
rem xcopy /D counts a file only when it is newer than the exe; /L copies nothing
for /f %%n in ('xcopy /D /L /Y %1 RibbonFeed.exe') do set "COUNT=%%n"
if not "%COUNT%"=="0" set "STALE=1"
exit /b 0
:end
rem From inside a bracketed block, exit /b 1 can reach the caller as 0, so a failure always ends here
if defined CI_BUILD exit /b 1
echo.
pause
exit /b 1
