@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe

if not exist "%CSC%" (
    echo ERROR: Could not find .NET Framework 4.x csc.exe at %CSC%
    exit /b 1
)

echo Building KeyIsolator.exe (x64)...
"%CSC%" ^
    /nologo ^
    /target:winexe ^
    /platform:x64 ^
    /optimize+ ^
    /out:KeyIsolator.exe ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Drawing.dll ^
    /r:System.Windows.Forms.dll ^
    /r:System.Web.Extensions.dll ^
    Program.cs NativeMethods.cs KeyCatalog.cs Config.cs VoicemeeterBridge.cs KeyboardIsolator.cs MainForm.cs

if errorlevel 1 (
    echo BUILD FAILED.
    exit /b 1
)

echo.
echo Build succeeded: %~dp0KeyIsolator.exe
endlocal
