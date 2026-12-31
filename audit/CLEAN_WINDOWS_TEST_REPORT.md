# Clean Windows Test Report

Date: 2026-12-30.

## Environment

No separate clean Windows 10/11 VM, Windows Sandbox, or second physical computer was available in this session. All tests ran on the development computer with isolated DataRoots (`work/quick-rapid-datadir`, `work/quick-waraqa-datadir`, `work/accept2-datadir`, `work/installer-test-final`) — this is **not** a clean-computer test.

## Reproducible test script (created)

`work/clean_windows_portability_test.ps1` runs on a clean Windows x64 machine (Windows 10 build 19041+ or Windows 11) with or without the installer:

1. Verifies no Python / OCR libraries are required (records `python` absence).
2. Runs `MOSS-OCR-Studio-1.0.0-Setup.exe /VERYSILENT /SUPPRESSESMSGBOXES /NORESTART` (or accepts `-PortableDir` for the ZIP).
3. Confirms installed files (`Moss.Native.exe`, `moss-ocr-studio.exe`, `pdfium.dll`, `winocr.ps1`, `README_AR.md`, `SHA256SUMS.txt`).
4. Launches the app with a fresh DataRoot, opens Help → System Check through UI Automation, verifies the report and manifest, saves a screenshot.
5. Runs Quick Setup with only "Fast general (light)" selected, accepts the approval dialog, waits for `quick-setup-receipt.json`.
6. Opens `work/corpus/ar-p1.png`, runs Extract Text in the WPF UI, saves output.
7. Exports TXT to an Arabic path with spaces and verifies content.
8. Restarts the app, verifies the default engine persisted, runs offline OCR (network disconnected by tester) and records the result.
9. Writes a log and screenshots for the report.

The script uses only Windows built-in PowerShell 5.1, UIAutomationClient and .NET — no developer tooling on the target PC.

## Required clean-computer acceptance — status

1. Application startup on clean PC — **BLOCKED**
2. System Check on clean PC — **BLOCKED** (works on dev PC only)
3. DataRoot creation — **BLOCKED** (verified on dev PC via installed build)
4. Quick Setup — **BLOCKED** (verified on dev PC, automated install of RapidOCR + Waraqa)
5. Downloading a lightweight Arabic OCR engine — **BLOCKED** (verified on dev PC)
6. Automatic runtime installation — **BLOCKED** (verified on dev PC)
7. Real Arabic OCR — **BLOCKED**
8. English OCR — **BLOCKED**
9. PDF OCR — **BLOCKED**
10. Multi-page processing — **BLOCKED**
11. Export — **BLOCKED**
12. Restart persistence — **BLOCKED**
13. Repair — **BLOCKED**
14. Offline inference after download — **BLOCKED**

## Status

**BLOCKED** — a genuinely clean Windows x64 environment is required. Portability on another computer is **not** declared successful. The installer itself was compiled and install/launch/uninstall validated on the development machine (`audit/PORTABILITY_REPORT.md`).
