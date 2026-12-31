# Baseline Inventory and Regression Report

Date: 2026-12-30 (updated after Quick Setup and final model testing).

## Frozen engines — unchanged

Waraqa, RapidOCR, PaddleOCR PP-OCRv5 (ar/en), PaddleOCR-VL 1.8, Nuqta 0.8B, Nuqta 4B, OCRia-nano, Windows OCR.
No edits were made to model weights, pinned hashes/sizes, package versions, engine indices, runtime provisioning algorithms, download URLs, or inference routes.
- Tesseract and EasyOCR remain removed.
- Unlimited-OCR 2 remains frozen, experimental, and disabled (no download, no activation, no catalog entry).

## Files added (this pass)

- `native-wpf/Moss.Native/QuickSetup.cs` — Quick Setup result item/receipt model and summary text.
- `installer/MOSS_OCR_Studio_Portable.iss` — Inno Setup script for the No Models Edition stage.
- `distribution/MOSS-OCR-Studio-1.0.0-Portable/README_AR.md` — Arabic user guide (first run, requirements, Windows support, model download, troubleshooting).
- `distribution/MOSS-OCR-Studio-1.0.0-Portable/SHA256SUMS.txt` — checksums of all 114 stage files.
- `work/clean_windows_portability_test.ps1`, `work/wpf_engine_accept.ps1`, `work/quick_setup_test.ps1`, `work/quick_setup_rapid_test.ps1`, `work/quick_setup_waraqa_test.ps1`, `work/small_models_ui.ps1`, `work/export_arabic_test.ps1`, `work/rapid_ocr_ui.ps1`, `work/waraqa_ocr_ui.ps1`, `work/eval_ocr.py`, `work/build_rust_check.cmd` — test harnesses.
- Reports under `audit/` including new `FULL_MODEL_BY_MODEL_TEST_REPORT.md`.

## Files modified (this pass)

- `native-wpf/Moss.Native/ModelManagerView.cs` — added `_autoConfirm` confirmation gate, `_quickSetupToken`, shared `InstallEntryAsync` path extracted from the row Download handler (behavior identical for manual clicks); no change to per-model install/verify logic itself.
- `native-wpf/Moss.Native/ModelSetup.cs` — added `InstallEntryAsync` and `RunQuickSetupAsync` (sequential install/verify/default/receipt); automatic confirmations only while `_autoConfirm` is true; manual dialogs unchanged.
- `native-wpf/Moss.Native/SystemCheckView.cs` — approval now launches the automatic Quick Setup sequence; added **Save report…** button.
- `native-wpf/Moss.Native/SystemCheck.cs` — added `ToArabicReport()` (Arabic system report with per-model compatibility) appended to the displayed report.
- `native-wpf/Moss.Native/MainWindow.xaml.cs` — `StartQuickSetup`, `ShowModelManager`, `RunQuickSetupAsync`; Help → System Check passes the Quick Setup callback.
- `native-wpf/Moss.Native/ModelGuides.cs` — guides extended with capabilities, multipage processing, export capabilities, repair/recovery, offline use and screenshot note.

No source files were deleted. No frozen engine behavior was modified.

## Regression check (real, this pass)

- WPF Research x64 build: succeeded, 0 errors (1 pre-existing warning).
- WPF Release x64 build: succeeded, 0 errors (5 pre-existing warnings).
- Rust MSVC release build: succeeded (`Finished release in 2m16s`, 5 pre-existing warnings).
- Re-verified real UI OCR after changes: Windows OCR Arabic/English, Native PDF text, PaddleOCR PP-OCRv5 Arabic/English, Squiddle Tiny, RapidOCR, Waraqa, Auto, Compare — all produced real output (`audit/FULL_MODEL_BY_MODEL_TEST_REPORT.md`).
- File-open behavior: single dialog guard, cancel returns without error, missing-file message without retry (previously fixed; code unchanged this pass; test scripts still use `mixed-win.png`).
- Quick Setup receipt and default engine persistence confirmed after app restart (`ui-settings.json` `{"default_engine":2}` / `19` / `20`).

## Status

**PASS** — builds succeed, tested engines show no regressions, frozen architecture preserved. Untested engines remain **BLOCKED** (see matrix).
