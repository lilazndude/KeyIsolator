@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe

if not exist "%CSC%" (
    echo ERROR: Could not find .NET Framework 4.x csc.exe at %CSC%
    exit /b 1
)

where rustc >nul 2>nul
if %errorlevel%==0 (
    echo Building native KeyIsolatorHook64.dll with rustc...
    rustc --crate-type=cdylib -C opt-level=s -C panic=abort -C strip=symbols -C link-arg=-nostdlib -C link-arg=-Wl,-e,_DllMainCRTStartup -o KeyIsolatorHook64.dll hook_dll\keyisolator_hook.rs
    if errorlevel 1 (
        echo HOOK DLL BUILD FAILED.
        exit /b 1
    )
) else (
    if not exist KeyIsolatorHook64.dll (
        echo WARNING: rustc not found and KeyIsolatorHook64.dll missing. Building without embedded hook DLL.
    )
)

set RES_FLAG=
if exist KeyIsolatorHook64.dll (
    set RES_FLAG=/resource:KeyIsolatorHook64.dll,KeyIsolatorHook64.dll
)

echo Building KeyIsolator.exe (x64, single-file with embedded hook DLL)...
"%CSC%" ^
    /nologo ^
    /target:winexe ^
    /platform:x64 ^
    /optimize+ ^
    /out:KeyIsolator.exe ^
    %RES_FLAG% ^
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
