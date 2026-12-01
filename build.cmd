@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 /codepage:65001 /win32manifest:app.manifest /win32icon:NoLock.ico /resource:NoLock.ico,NoLock.ico /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:NoLock.exe NoLock.cs
if errorlevel 1 exit /b 1
echo Build succeeded: %CD%\NoLock.exe
