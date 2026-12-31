# System Compatibility Report

## What exists

- `SystemCheck.cs` — real detection of OS/build, x64, .NET, WebView2, VC++ runtime, native worker/pdfium, DataRoot write access, CPU (manufacturer/model/cores/AVX2), RAM, NVIDIA GPU model/driver/VRAM and CUDA driver presence, DataRoot drive space, Windows OCR language packs, embedded runtimes, and network reachability.
- `SystemCheckResult.ToArabicReport()` — detailed Arabic system report including per-model compatibility results.
- `ModelRequirements.cs` — machine-readable model manifest (`model-requirements.json`) and compatibility evaluator with levels: Fully compatible, Compatible (CPU), Compatible (NVIDIA GPU), Compatible with limitations, Insufficient RAM, Insufficient VRAM, Insufficient disk, Missing OS component, Incompatible runtime, Not supported.
- `SystemCheckView.cs` — permanent **System Check** workspace (Help → System Check…): English report + Arabic report, per-model compatibility, Quick Setup list, **Copy report**, **Save report…** (writes Arabic + English report to a UTF-8 text file), **Open Model Manager**, **Install selected fast models…**.
- Compatibility is model-specific (no GPU engine is recommended solely because an NVIDIA card exists; llama.cpp models note the optional runtime; language-pack engines require the matching Windows pack).

## Verification on the development computer (real, 2026-12-30)

Opened `Help → System Check…` in the Research WPF build through UI Automation:
- OS: Windows 10 Pro (registry name) build 26300, x64, Compatible.
- .NET 8.0.15, WebView2 present, VC++ runtime present, worker and pdfium.dll present, DataRoot writable.
- CPU: AMD Ryzen 7 7700X, 8 physical / 16 logical cores, AVX2 supported.
- RAM: 31.2 GB total / 15.3 GB free; adaptive reserve 3.11 GB.
- GPU: NVIDIA GeForce RTX 4070, driver 610.88, ~12.0 GB VRAM, CUDA driver present.
- Storage: C:\ 171–181 GB free of 930.7 GB.
- Windows OCR languages: ar-SA, en-US.
- Network: Hugging Face reachable, GitHub reachable.
- Model compatibility list produced for all 14 catalog models; manifest written to `<DataRoot>/model-requirements.json`.

Evidence: `audit/logs/systemcheck-report-raw.txt` (UI capture including Arabic report and per-model list), `audit/logs/systemcheck-report.txt`, `audit/model-requirements.json`, `audit/logs/verify_systemcheck.ps1`.

## Quick Setup behavior validated with this data

- Recommendations filtered by detected hardware and sorted by tier/size; all 6 fast candidates shown with sizes and running total; deselect works (only one model selected in each test).
- After approval Quick Setup downloaded and verified RapidOCR and Waraqa automatically; see `audit/QUICK_SETUP_TEST_REPORT.md`.

## Limits

- Tested on one computer only. Low-RAM, no-GPU, small-disk, missing-language-pack, and ARM64 classes are **NOT TESTED** (no such environment available). The evaluator code handles these levels.
- Windows reports "Windows 10 Pro" in the registry ProductName on some Windows 11 builds; the build number is shown separately.
- The "Save report…" button is implemented and compiled; only Copy/report display was exercised via UIA this pass.

## Status

- System Check feature: **PASS** (application-level, on this computer).
- Compatibility on other hardware classes: **NOT TESTED**.
