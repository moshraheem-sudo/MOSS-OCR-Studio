@echo off
rem Development launch: incrementally publish the WPF app from current source
rem (work\dev-launch) and open it. All paths are relative to this file.
rem Build/launch logic and Rust-worker staging: MOSS_OCR_Studio.py.
rem Errors stay on screen. For a verified release use RUN_SAFE_BUILD.bat.
setlocal
cd /d "%~dp0"
rem Use the installed x64 MSVC + Windows SDK environment for Cargo (via vswhere if available).
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
set "VSINSTALL="
if exist "%VSWHERE%" (
  for /f "usebackq tokens=*" %%I in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSINSTALL=%%I"
)
if not defined VSINSTALL set "VSINSTALL=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools"
set "VSDEVCMD=%VSINSTALL%\Common7\Tools\VsDevCmd.bat"
if not exist "%VSDEVCMD%" (
  echo ERROR: Visual Studio Build Tools with the C++ workload was not found.
  echo Install Build Tools 2022 with the MSVC x64/x86 tools and Windows SDK.
  pause
  exit /b 2
)
call "%VSDEVCMD%" -arch=x64 -host_arch=x64
if errorlevel 1 (
  echo ERROR: Could not initialize the x64 MSVC build environment.
  pause
  exit /b 2
)
where link.exe >nul 2>nul
if errorlevel 1 (
  echo ERROR: link.exe is not available in the MSVC environment.
  pause
  exit /b 2
)
rem Let MOSS_OCR_Studio.py resolve CARGO_HOME automatically:
rem   explicit CARGO_HOME -> project .cache\cargo -> %%USERPROFILE%%\.cargo
rem Pass --online to allow Cargo/NuGet restore; pass --build-only to skip launching.
if not exist "%~dp0MOSS_OCR_Studio.py" (
  echo ERROR: MOSS_OCR_Studio.py not found next to RUN_DEV.bat ^(%~dp0^).
  pause
  exit /b 2
)
echo MOSS OCR Studio - incremental development build and launch...
py -3 --version >nul 2>nul
if not errorlevel 1 goto :havepy
python --version >nul 2>nul
if errorlevel 1 (
  echo ERROR: Python 3.10 or newer was not found ^(tried the py launcher and python^).
  echo Install Python 3.10+ or add it to PATH, then re-run RUN_DEV.bat.
  pause
  exit /b 2
)
python "%~dp0MOSS_OCR_Studio.py" %*
goto :done
:havepy
py -3 "%~dp0MOSS_OCR_Studio.py" %*
:done
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" (
  echo Development build/launch failed with exit code %RC%. See the error above.
  pause
)
exit /b %RC%
