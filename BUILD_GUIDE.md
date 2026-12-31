# MDocr v1.0 — Build Guide

## Prerequisites (Windows x64)
- .NET 8 SDK (`net8.0-windows`)
- Rust stable MSVC toolchain (`x86_64-pc-windows-msvc`)
- Visual Studio Build Tools 2022 with **Desktop development with C++** (MSVC x64/x86 build tools and a Windows 10/11 SDK)
- Inno Setup 6 (`ISCC.exe`) for building `MDocr-v1.0-Setup.exe`

`RUN_DEV.bat` initializes the Build Tools x64 developer environment before Cargo runs. For a manual build, run these commands in Command Prompt:

```bat
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\Common7\Tools\VsDevCmd.bat" -arch=x64 -host_arch=x64
rustup default stable-x86_64-pc-windows-msvc
cargo build --release --locked
```

## Incremental Development Build & Launch
```bat
RUN_DEV.bat
```
Runs Safe Mode RAM/disk checks (`SAFE_BUILD.ps1`), builds `Moss.Native` and `moss-ocr-studio.exe` if stale, and launches the app.

## Release Publish & Installer
```powershell
dotnet publish "native-wpf\Moss.Native\Moss.Native.csproj" -c Release -r win-x64 --self-contained false -o "distribution\win-x64-current"
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "installer\MOSS_OCR_Studio.iss"
```
Output: `dist/MDocr-v1.0-Setup.exe` (model-free and optional-runtime-free).
