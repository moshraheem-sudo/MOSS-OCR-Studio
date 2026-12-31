# Portability Report — Windows x64

Date: 2026-12-30.

## Architecture (preserved, unchanged)

- WPF .NET 8 desktop app (`Moss.Native.exe`).
- Rust MSVC x64 worker (`moss-ocr-studio.exe`) with `pdfium.dll`, `winocr.ps1`, ONNX Runtime shim where applicable.
- Optional OCR models and isolated runtimes install per-user under the DataRoot (`%LOCALAPPDATA%\MossOCRStudio` by default in the No Models Edition, via `no-models.flag`), never into Program Files. `MOSS_DATA_DIR` and Model Manager → Storage can override. No developer paths or fixed drive letters were introduced.
- No system Python, Rust, Visual Studio, or global OCR packages are needed on the target PC.

## Build verification (this pass, real)

| Component | Command | Result |
|---|---|---|
| WPF Research x64 | `dotnet build ... -c Research -p:Platform=x64 -m:1` | Build succeeded, 0 errors, 1 pre-existing warning |
| WPF Release x64 | `dotnet build ... -c Release -p:Platform=x64 -m:1` | Build succeeded, 0 errors, 5 pre-existing warnings |
| Rust MSVC worker | VS2022 BuildTools `vcvars64.bat` + `cargo build --release --locked --target x86_64-pc-windows-msvc -j 1` | Finished `release` in 2m16s, exit 0, 5 pre-existing warnings |

`link.exe` is available now — the earlier "link.exe not found" blocker is resolved.

## Distribution builds (this pass, real)

Output directory: `dist/final/`

| Artifact | Size | SHA-256 |
|---|---|---|
| `MOSS-OCR-Studio-1.0.0-Setup.exe` (Inno Setup 6.7.3, rebuilt 2026-12-31 after final Release publish) | 20,118,204 bytes | `d55ea0c248d2c85790757fb03ba99a5cf0993526dedbdb46b5a38bc17c5f8079` |
| `MOSS-OCR-Studio-1.0.0-Portable.zip` (rebuilt 2026-12-31, No Models Edition stage) | 20,601,878 bytes | `68154e027597ba312093de866b5449d43a32ef4424f82fd65dd7376046086f2b` |

Portable stage: `distribution/MOSS-OCR-Studio-1.0.0-Portable/` contains `Moss.Native.exe`, `moss-ocr-studio.exe`, `pdfium.dll`, `winocr.ps1`, WebView2 loader, PaddleVL assets, ocrgraft helper, LightOCR workers, resources (verify image), `README_AR.md`, `SHA256SUMS.txt`, `no-models.flag`. No OCR models or large runtimes are bundled; they are downloaded by Quick Setup / Model Manager. `SHA256SUMS.txt` passes `sha256sum -c`.

Installer behavior: x64 only, Windows 10 2004 (build 19041)+, per-user lowest privileges, Start-menu + optional desktop shortcut, checks WebView2 and offers official runtime install if missing, upgrades via stable AppId, uninstall removes only installed application files and keeps `%LOCALAPPDATA%\MossOCRStudio` user models/documents.

## Installer validation (this machine, real, final artifacts)

Script `work/final_dist_test.ps1`, result `audit/logs/final-dist-test.json`:

1. Setup EXE silent install to a temp directory: exit 0; `Moss.Native.exe`, `moss-ocr-studio.exe`, `pdfium.dll` present.
2. Launch installed `Moss.Native.exe` with isolated DataRoot: process alive after 14 s, window title "MOSS OCR Studio".
3. Silent uninstall: exit 0; application files removed; pre-existing user data preserved.
4. Portable ZIP extracted into a path containing spaces and Arabic characters: exe + worker present; launched successfully; DataRoot created.

Evidence: `audit/logs/final-dist-test.json`.

## Clean-machine test

No clean Windows 10/11 VM, Windows Sandbox, or separate computer was available. A reproducible test script was created: `work/clean_windows_portability_test.ps1`. See `audit/CLEAN_WINDOWS_TEST_REPORT.md`.

## Status

- Builds: **PASS**.
- Installer compiled and install/launch/uninstall validated on the development machine: **PASS**.
- Portable ZIP built and install/launch validated (same binaries as stage): **PASS**.
- Portable extract into Arabic/space path and launch: **PASS** (this machine).
- Clean second-computer acceptance: **BLOCKED** (no clean environment) — portability across machines is **not** declared PASS.
