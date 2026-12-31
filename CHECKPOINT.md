# MOSS OCR Studio — Checkpoint

(MOSS OCR Studio / MDocr v1.0. This file records verified facts and unfinished work. Historical detail from earlier sessions is summarized below; the full narrative is preserved in the conversation history and `work/checkpoint_20261218.md`.)

## Fast general (light) / RapidOCR automatic runtime provisioning (verified 2026-12-28)
- New `native-wpf/Moss.Native/RapidOcrRuntimeProvisioner.cs` installs the RapidOCR runtime from the Model Manager Download button; `ModelSetup.InstallLightEngine` now serves both light engines (Waraqa and RapidOCR). Waraqa provisioner unchanged.
- RapidOCR 3.10.1 (RTL extra), ONNX Runtime, run by `integration/rapidocr-ar/worker.py`; CPython 3.12.16 under `runtimes/rapidocr-ar-py312`; 24 pinned wheels. Ready only after real inference.
- Isolated harness `work/RapidOcrProvisioningTest`: 36 PASS, 0 FAIL (fresh) + 13 PASS (restart). Real WPF UI verified (fresh install, cancel, retry, restart persistence).
- Not verified: Step 4/5 labels not captured in polling log; slow-network/DNS paths not repeated for RapidOCR.

## Arabic Books (light) runtime provisioning fix (verified 2026-12-28)
- Added `LightRuntimeProvisioner.cs`; embedded CPython 3.12.16 + 28 wheels + waraqa 0.1.0 under `runtimes/waraqa-py312`. Ready only after real Arabic OCR test (مرحبا بالعالم - اختبار التعرف, ~2 s, peak 590 MB).
- Isolated harness: 36 PASS, 0 FAIL (fresh) + restart persistence/reuse.
- Builds: WPF Research 0 errors; Rust MSVC 0 errors. Rust source unchanged.

## EasyOCR and Tesseract removal (verified 2026-12-28)
- No EasyOCR/Tesseract code, engine IDs, workers, or downloads remain in `native-wpf/Moss.Native` or `src-tauri/src`. Engine indices 7-12 reserved; saved selections migrate to Auto. Removed entries from manifests/docs. `OcrGraftEngine.cs` remains an independent optional searchable-PDF tool, not an OCR engine.
- Builds: WPF Research 0 errors; Rust MSVC 0 errors. JSON manifests parse OK. UIA Model Manager lists only retained engines.

## Unified MainWindow workspace host (verified 2026-12-18)
- `IWorkspaceView.cs`, `ModelManagerView.cs`, `RuntimeManagerView.cs`, `SearchablePdfView.cs`, `PaddleVlWorkspaceView.cs`, `SettingsView.cs`. Back restores main workspace with OCR result preserved. Branding unified to MOSS OCR Studio. RTL/LTR saved as `ui_direction`.
- Visual verification screenshots in `work/ui-shots/` (real WPF window). Portable ZIP built and extraction-tested. Setup EXE script ready, not compiled.

## Safe-mode recovery notes (2026-12-12)
- Crash root cause: vwififlt.sys corrupt list entry (0x139). Safe Mode gates enforced. Offline build/test scripts prepared. Corpus extended to 25 pages. PaddleOCR Model Manager install fix (det.yml 903 bytes, inspect/verify, paddle_verify). Stale-worker root cause fixed in launcher (worker_freshness). Not declared operational pending offline run.

## Arabic Multi-Column Reading Order and Export Finalization (2026-12-29)

### Code changes
- New isolated module `integration/paddle-vl/upstream/table_quality.py` (copied to `work/paddle-vl-multipage/PaddleVL/`): parses HTML tables into rows/cells, flattens table HTML to plain text preserving cell/row order, reports structure summary, separates text vs table. Used to measure table text CER separately from table structure accuracy.
- New isolated module `integration/paddle-vl/upstream/footer_quality.py`: classifies regions as page_number/header/footer/footnote/caption/reference/content; detects Arabic page numbers, footnote markers, journal metadata, dates, Arabic/Western numerals; supports optional exclusion of repeated headers/footers without silent removal; preserves original text and boxes.
- `layout_quality.py`: guarded import of `footer_quality.classify_furniture`; `_move_footnotes_to_end` now also treats Arabic "حاشية" footers and classified footnote/footer regions as footnotes (moved to end, preserved).
- Synced updated `layout_quality.py`, `table_quality.py`, `footer_quality.py` to `work/paddle-vl-multipage/PaddleVL/`.

### Tests
- Added `work/tests/test_table_quality.py` (7 tests) and `work/tests/test_footer_quality.py` (12 tests).
- Existing `work/tests/test_reading_order.py` (10 tests) unchanged.
- Total: 29 unit tests, all PASS.

### Measured results (PaddleOCR-VL via llama.cpp on port 56555)
- Single-column: not re-run this pass; prior 0.0% CER.
- English 2-column: not re-run; prior 4.24% CER (target met).
- English 3-column: column-split mode produces correct reading order; flattened CER 2.54% (target <7% met).
- Arabic 2-column: body CER 4.0% (target met); full-page CER 25.19% (NOT met). Heading "عنوان البحث العلمي" and footer "حاشية: ١. تبقى الحاشية في أسفل الصفحة." are consistently misread by the VLM in both full-page and cropped modes; this is a model-level recognition limitation, not addressable by reading-order code. Body paragraphs (both columns) are correct.
- 21-page PDF regression: not re-run this pass.

### Export
- WPF export code in `PaddleVlWorkspaceView.cs` already verifies file existence and non-empty content and reports file size for TXT/Markdown/JSON single-page and document exports. DOCX export exists in MainWindow for edited/original. Not manually exercised with Arabic paths/spaces in this pass (NOT VERIFIED in live UI).

### Builds
- WPF Research: `dotnet build -c Research -p:Platform=x64 -m:1` -> 0 errors, 1 pre-existing warning.
- Rust MSVC: `cargo build --release --locked --target x86_64-pc-windows-msvc -j 1` -> success, 5 pre-existing warnings.

### Remaining limitations
- Arabic full-page CER target (<10%) not met (25.19%) due to VLM heading/footer recognition; body-only 4.0%.
- UI export with Arabic paths/spaces and HTML-table export not manually exercised.
- Full 21-page regression not re-run after these changes.
- Nuqta 0.8B default selection not confirmed in Model Manager UI.
- Rust MSVC warnings are pre-existing and unused functions.

## Unlimited-OCR 2 backend integration (scaffolded 2026-12-29)
- New folder `integration/unlimited-ocr2/`: `worker.py` (persistent GPU bridge, JSON-RPC over stdin/stdout, loads model once, supports status/verify/infer/infer_multi/unload), `model-manifest.json` (19 pinned files, revision `main`, ~6.7 GB total, LFS SHA-256 per file), `requirements.txt` (pinned Python 3.10 deps), `README.md`.
- Trusted remote code audit: `modeling_unlimitedocr.py` SHA-256 = `f6df813cef23cc28b1daca40fd8cb20740d05a238e7b9dfa2334531fdcf39f1f` (recorded in manifest and README).
- `native-wpf/Moss.Native/UnlimitedOcr2Engine.cs` added (status helper: ModelFilesPresent/WorkerPresent/RuntimePresent/IsReady). WPF Research build: 0 errors (verified via alternate output dir).
- Worker compiles with the available Python runtime; protocol smoke test reports GPU/CUDA status.
- NOT verified: requires complete model download, a CUDA Python 3.10 runtime with torch, and real inference on NVIDIA hardware (RTX 4070 12 GB available on this machine). CPU inference not supported upstream. Do not mark Ready until genuine inference succeeds. Full WPF Model Manager wiring and export integration remain (follow LightOcrEngine/LightRuntimeProvisioner patterns).

## Finalization pass (2026-12-29) — Windows OCR + Squiddle audit; Unlimited-OCR 2 stopped

### Windows OCR (final audit)
- `Assets/winocr.ps1` runs successfully; installed languages: ar-SA, en-US.
- Test image `Assets/verify-arabic.png`: OCR returned Arabic + English text with word bounding boxes; `TextTools.OrderWindowsOcrLines` reorders Arabic words by descending X. PASS.
- No code changes needed.

### Squiddle PP-OCRv6 Tiny/Small/Medium (final audit)
- Pinned previously-empty SHA-256 for `rec.yml` (inference.yml) and `dict.txt` in `src-tauri/src/paddle.rs`:
  - tiny rec.yml c28ea0ff2a5627157714e1e3ba2ffe7d3039e476826eabf34fbb8802dc27077b
  - tiny dict.txt 0b7c71199be609f1ceedb20d0e2bc136ad8f2a0beee4bb80e6903b444b0560f9
  - small rec.yml d3eb9d29d95cff8ef988823f07e40da528bf8fb999b83c46005b3d43e44d2bb4
  - small dict.txt 0b7c71199be609f1ceedb20d0e2bc136ad8f2a0beee4bb80e6903b444b0560f9
  - medium rec.yml 602938b0189ba02a1e2936c24dbf2e2e82fc970ec2f6d3327586c6ca1b80ca4d
  - medium dict.txt 0b7c71199be609f1ceedb20d0e2bc136ad8f2a0beee4bb80e6903b444b0560f9
- Rust MSVC build: success, 5 pre-existing warnings. PASS.
- WPF Research build: 0 errors, 0 warnings (alternate output dir). PASS.

### Unlimited-OCR 2
- STOPPED: not wired into Model Manager; no runtime provisioning, no download, no WPF integration. Scaffold remains under `integration/unlimited-ocr2/` and `UnlimitedOcr2Engine.cs` (status helper only). Do not mark Ready. No new models added.

### Application status
- Finalized without new models. Existing engines preserved. Builds pass.

## Safe build checkpoint 20261229-141434
- BEFORE: gates RAM 12934 MB, free commit 25591 MB, C:\ free 180.7 GB. Build starting (offline); log work/safe-logs/build-20261229-141434.log

## Safe build checkpoint 20261229-141936
- BEFORE: gates RAM 13200 MB, free commit 25328 MB, C:\ free 180.3 GB. Build starting (offline); log work/safe-logs/build-20261229-141936.log

## Safe build checkpoint 20261229-141936
- AFTER: WPF build+publish OK (-m:1), Cargo OK (-j 1 --locked). Staged distribution/win-x64-next. Moss.Native.exe SHA256 99CB4D59A004B6841D05E2A800604A0E3253A80A8AE6C011B4D2A04BC13E51EC (2026-12-29 14:19:45); worker SHA256 A8BE1964D7BD545A2794DB99DBC85CDA2D3D55D155B64934FAF43685EB66D21E.

## Safe build checkpoint 20261229-141936
- No Models Edition staged at C:\Users\gahzi\Desktop\MOSSStudioLocal-main\MOSSStudioLocal-main\distribution\MOSS OCR Studio - No Models Edition-20261229-141936 (192470703 bytes). License audit and clean-machine validation pending.

## Safe test checkpoint 20261229-142943 (L1)
- STOPPED: Missing test asset: 'work\corpus\ar-p1.png'.

## Safe test checkpoint 20261229-143155 (L1)
- BEFORE: gates RAM 13410 MB, free commit 25226 MB, D: free 180 GB. Level L1 starting; log work/safe-logs/test-L1-20261229-143155.log

## Safe test checkpoint 20261229-143155 (L1)
- AFTER: level L1 engine steps passed (bench CER/WER/time/peak in work/safe-logs/, step-*-20261229-143155 logs); UI smoke passed. Manual checklist still requires human confirmation before claiming UI features verified.

## Full multi-agent engine audit (2026-12-29)

- Audit directory created: `audit/` with 9 required reports + screenshots/ + logs/.
- Build verified: Rust MSVC release (5 warnings), WPF Release x64 (0 errors).
- App launched: PID 2836, title "MOSS OCR Studio", alive, responding, ~132 MB. Screenshot: audit/screenshots/app-launch.png.
- System engines verified: Windows OCR (ar-SA, en-US), Native PDF text, Auto, Compare.
- Model-dependent engines (11): BLOCKED — no model files in data/models/. No inference/CER/WER measured.
- Unlimited-OCR 2: EXPERIMENTAL (disabled, scaffold only).
- Inno Setup: not installed (installer not compiled).
- Final release readiness: NOT READY (no model verification, no installer, no accuracy measurements).
- EngineIndex collision noted: PaddleVL and Waraqa both use index 19 (no runtime impact).

## Final Windows build environment repair (2026-12-29)

- Rust (stable-x86_64-pc-windows-msvc): cargo build --release --locked succeeded (5 pre-existing warnings).
- WPF Release x64 publish succeeded (0 errors; warnings in MainWindow fields).
- SAFE_BUILD.ps1 completed; staged distribution/win-x64-next with Moss.Native.exe + moss-ocr-studio.exe.
- Moss.Native.exe SHA256 99CB4D59A004B6841D05E2A800604A0E3253A80A8AE6C011B4D2A04BC13E51EC; worker SHA256 A8BE1964D7BD545A2794DB99DBC85CDA2D3D55D155B64934FAF43685EB66D21E.
- App launched (PID 25696), title MOSS OCR Studio, alive, responding; UI smoke passed.
- SAFE_TEST L1 passed automated parts; Windows OCR languages ar-SA, en-US; TextTest/ArabicTextPostProcessor/FormulaModeGuard passed.
- No model files present under data/models; OCRia/Paddle/Nuqta engine tests not run. onnxruntime.dll not staged (optional). Unlimited-OCR 2 remains experimental/disabled.
- Inno Setup compiler not installed; installer not compiled.

## System Check, Compatibility, Quick Setup foundation, Model Guides (2026-12-30)
- Added native-wpf/Moss.Native/SystemCheck.cs (real OS/CPU/RAM/GPU/storage/dependency/network detection), SystemCheckView.cs (Help -> System Check), ModelRequirements.cs (machine-readable manifest + compatibility + Quick Setup ranking), ModelGuides.cs (offline Arabic-default guides).
- Wired MainWindow Help menu System Check; ModelManagerView right-click "Model guide" per row. Frozen engine provisioning untouched.
- Verified in app: System Check opened in Research build, report captured (audit/logs/systemcheck-report.txt), manifest written. Builds: WPF Research 0 errors; WPF Release 0 errors.
- Quick Setup: recommendations + explicit approval implemented; unattended multi-model download + smoke test NOT tested (no downloads started).
- NOT DONE: clean-Windows acceptance (no clean VM), Inno Setup installer (iscc missing), fresh real inference/CER/WER for model-dependent engines (models not installed). Release: NOT READY.
- Reports: audit/MODEL_AUDIT_REPORT.md, ENGINE_ACCEPTANCE_MATRIX.csv, SYSTEM_COMPATIBILITY_REPORT.md, QUICK_SETUP_TEST_REPORT.md, MODEL_USER_GUIDES.md, PORTABILITY_REPORT.md, CLEAN_WINDOWS_TEST_REPORT.md, RELEASE_READINESS_REPORT.md, BASELINE_REGRESSION_REPORT.md.

## Fix: repeated Open dialog / missing-file handling (2026-12-30)
- Root cause: test harness work/model_accept.ps1 queued nonexistent mixed-p1.png (corpus has mixed-win.png) and retried filling the Windows Open dialog; Windows showed "File not found" and the picker stayed open (~20 repeats). App PickAndOpenDocumentAsync opens one dialog and Cancel returns without error, so the app was not looping.
- Fixed stale references: work/model_accept.ps1 (mixed-p1.png -> mixed-win.png, validates File.Exists before opening dialog), LightOcrEngine.FindVerifyImage candidate, audit/ARABIC_OCR_QUALITY_REPORT.md.
- Hardened app (MainWindow.xaml.cs): single active file picker guard (_openPickerActive); Cancel returns immediately; missing-file message includes filename + full path + folder + "not retried"; file accessibility probe; error dedup (ShouldShowOpenError, 3s) for identical errors in Open_Click and Window_Drop; logs to app-errors.log.
- Verified in Research WPF build (PID 32488, data root work/model-accept-datadir): one dialog per Open; Cancel -> 0 dialogs after; 3x repeated cancel -> max 1 during, 0 after; existing PNG opens; Arabic+spaces path opens; missing filename -> Windows error only, no app duplicate, no repeated dialogs. Evidence: audit/logs/open-behavior-result.txt, audit/screenshots/open-behavior-fixed.png.
- WPF Research build 0 errors.

## Quick Setup automation, final UI model tests, installer and portable release (2026-12-30)

- Implemented unattended Quick Setup sequence in `QuickSetup.cs`, `ModelSetup.cs` (`InstallEntryAsync`, `RunQuickSetupAsync`), `ModelManagerView.cs` confirmation gate, `SystemCheckView.cs` approval callback, `MainWindow.xaml.cs` (`StartQuickSetup`, `ShowModelManager`). Flow: System Check -> compatibility/recommendations -> explicit approval -> sequential download -> isolated runtime install -> verification -> real OCR test -> Ready -> default engine -> `<DataRoot>/quick-setup-receipt.json`.
- Verified in real WPF UI (isolated DataRoots):
  - RapidOCR fresh: runtime 445.6 MB + model 10.9 MB downloaded, real inference passed (51 chars, 1.0 s, 315 MB), default engine 20. Receipt work/quick-rapid-datadir/quick-setup-receipt.json.
  - Waraqa fresh: runtime 470.9 MB + model 213.7 MB downloaded, real inference passed (55 chars, 1.5 s, 590 MB), default engine 19. Receipt work/quick-waraqa-datadir/quick-setup-receipt.json.
  - PaddleOCR Arabic pre-seeded: verified + real OCR (54 chars, 0.5 s), default engine 2.
- Real WPF UI OCR tests (CER/WER in audit/FULL_MODEL_BY_MODEL_TEST_REPORT.md): Windows OCR ar/en (0% CER page images), Native PDF text (2-page PDF 7.18% CER), PaddleOCR ar (0% image / 10.6% 2-page PDF), Paddle EN (0%), Squiddle Tiny (10% mixed), RapidOCR (12.54% CER, WER 100% word spacing), Waraqa (0.33% CER / 4.26% WER), Auto (6.4% mixed), Compare (real timings/Paddle 1.00s, Win ar 0.46s, Win en 0.43s). Paddle EN and Squiddle Tiny installed via Model Manager UI.
- Export verified via UI with real Arabic path `work/اختبار التصدير`: TXT/Markdown content equals output; DOCX valid ZIP (2514 bytes). PDF 2-page whole-document aggregation passed. Restart persistence passed (default engine restored from ui-settings.json).
- System Check extended: Arabic detailed report with per-model compatibility + Save report button.
- Model guides extended (capabilities, multipage, export, repair, offline, screenshot note).
- Builds: WPF Research 0 errors; WPF Release 0 errors; Rust MSVC release succeeded (2m16s, 5 pre-existing warnings; link.exe available via VS2022 BuildTools).
- Distribution: installer/MOSS_OCR_Studio_Portable.iss compiled with Inno Setup 6.7.3 -> dist/final/MOSS-OCR-Studio-1.0.0-Setup.exe (20,115,129 B, SHA256 ac3710b6...); portable stage distribution/MOSS-OCR-Studio-1.0.0-Portable (README_AR.md, SHA256SUMS.txt, no-models.flag) zipped -> dist/final/MOSS-OCR-Studio-1.0.0-Portable.zip (20,958,977 B, SHA256 14b29f40...). Silent install -> launch (title MOSS OCR Studio) -> uninstall validated; LocalAppData user data preserved.
- BLOCKED: clean second Windows computer test (script work/clean_windows_portability_test.ps1); large model downloads not approved/not run: Squiddle Small 14 MB, Medium 64 MB, OCRia ~58 MB (Research only), Nuqta 0.8B 729 MB, Nuqta 4B 3.4 GB, PaddleOCR-VL ~2.5 GB, OCRgraft runtime. PaddleOCR-VL 21-page regression not re-run.
- Release verdict: CONDITIONALLY READY (No Models Edition). Final reports updated in audit/.

## Finalization pass (2026-12-31) — PaddleOCR-VL real inference, full model closure, final EXE/ZIP

- PaddleOCR-VL 1.8: direct pipeline predict + save_to_markdown/save_to_json succeed on Arabic and English pages (`work/pvl-direct-trace.log`). Real WPF UI Document Parsing on `work/pvl-test-docs/arabic.png`: PASS — "Document Parsing (PP-DocLayoutV4) finished on page 1 in 23.4 s · 6 region(s)", "Engine: Ready"; receipt `moss-verified-paddleocr-vl-1.8.json` updated 2026-12-31T05:18:45Z. Evidence `audit/logs/pvl-final-ui-arabic.log`, `work/ui-shots/pvl-fresh-infer.png`.
- Short runtime path retained: `%LOCALAPPDATA%\MossOCRStudio\runtimes\pvl312`; MAX_PATH fix not regressed.
- Model closure in isolated `work/closure-datadir` via Model Manager UI (Install → Verify → relaunch Ready): PaddleOCR ar/en, Squiddle Tiny/Small/Medium, OCRia-nano, Nuqta 0.8B/4B, PaddleOCR-VL 1.8. Real inference metrics: sq-small 4.29% CER / 48.94% WER, sq-medium 0%/0%, ocria 0.66%/2.13%, rapidocr 0.00%/0.00% after spacing fix, Nuqta 0.8B and 4B ar/en 0% and mixed 3.86% CER (`moss-benchmark.json`). Nuqta 4B peak 6.62 GB; 0.8B 1.78 GB.
- Release x64 publish succeeded (0 errors, 5 pre-existing warnings). Rust MSVC worker binary current (no Rust source changes).
- `dist/final/MOSS-OCR-Studio-1.0.0-Setup.exe` rebuilt: 20,118,204 B, SHA-256 `d55ea0c248d2c85790757fb03ba99a5cf0993526dedbdb46b5a38bc17c5f8079`.
- `dist/final/MOSS-OCR-Studio-1.0.0-Portable.zip` rebuilt: 20,601,878 B, SHA-256 `68154e027597ba312093de866b5449d43a32ef4424f82fd65dd7376046086f2b`. Stage `SHA256SUMS.txt` passes `sha256sum -c`.
- Distribution tests (`work/final_dist_test.ps1`, `audit/logs/final-dist-test.json`): Setup silent install → launch (title MOSS OCR Studio) → uninstall → app removed, user data kept: PASS. Portable extracted to path with spaces + Arabic → launch OK, DataRoot created: PASS.
- Reports updated/created: FINAL_MODEL_DOWNLOAD_MATRIX.csv, FULL_MODEL_INSTALLATION_REPORT.md, MODEL_BY_MODEL_OCR_ACCEPTANCE.md, FINAL_BUILD_REPORT.md, QUICK_SETUP_FINAL_TEST.md, PDF_AND_EXPORT_ACCEPTANCE.md, ENGINE_ACCEPTANCE_MATRIX.csv, MODEL_AUDIT_REPORT.md, RELEASE_READINESS_REPORT.md, PORTABILITY_REPORT.md.
- Still open: clean Windows computer/VM acceptance (BLOCKED, script `work/clean_windows_portability_test.ps1`); PaddleOCR-VL 21-page academic PDF regression NOT re-run; Quick Setup batch/cancel/retry NOT TESTED; OCRgraft runtime NOT installed; HTML table export not implemented; System Check Save-report button not exercised via UI.

## OCRia registration, UI state consistency, DataRoot pass (2026-12-31)

- `ModelRegistry`: OCRia entry is now built in every edition; new `ModelState.LicenseRestricted` ("Unavailable — Research edition only") in Public/Release; `OcriaState()` is the shared state helper. Public edition keeps download/verify/set-default disabled by license; Delete/Open Folder work on residual files. Research edition has full Download/Verify/Delete/Open Folder/Set Default.
- `ModelManagerView`: OCRia row appears in the catalog in Release too (status, size, disabled "Research only" download, Verify disabled, Delete/Open Folder enabled, Set Default disabled). Research actions unchanged plus explicit confirmation dialog showing 60,279,839-byte download, ONNX Runtime, RAM, license.
- Toolbar badge and bottom status bar now use the same computed text and ready color from `UpdateSelectedModelLabels`; static green check replaced by named `ToolbarStatusEllipse`/`ToolbarStatusCheck`. `CheckModel` no longer writes hard-coded OCRia labels; uses unified state.
- Saved `default_engine` is validated after startup probes; unavailable engine resets to Auto with status message and saved setting updated. Public edition marks dropdown item 1 "OCRia-nano 1.5 (unavailable — Research only)" and migrates saved index 1 to Auto.
- Extract with an explicitly selected unavailable model now blocks with a MessageBox prompt; no silent fallback. Auto remains the documented hybrid fallback.
- DataRoot: `MainWindow.StorageConfigPath` fixed from `%LOCALAPPDATA%\MOSS OCR Studio\storage.txt` to `%LOCALAPPDATA%\MossOCRStudio\storage.txt`, matching `DataMigration` and the No Models default root. `ModelRequirements.WriteManifest` runs at startup in the active DataRoot.
- Verification (real default DataRoot `%LOCALAPPDATA%\MossOCRStudio`): Release build showed identical toolbar/bottom text, Auto Hybrid after migrating saved engine; Model Manager OCRia row "Unavailable — Research edition only", Install "Research only" disabled, Verify/Set Default disabled, Delete/Open Folder enabled. Research build: OCRia Ready across toolbar/bottom/Model Manager, Set Default -> default_engine=1, Verify message "OCRia-nano 1.5 verified", relaunch Ready. Fresh isolated DataRoot: Not installed -> Download (2 confirmation dialogs) -> OCRia ready -> Verify -> relaunch Ready.
- 21-page PDF quick test (Release, default DataRoot): open `work/academic-21pages.pdf`, Auto Hybrid selected Native PDF text: "Extraction complete · Native PDF text · 21 page(s) in 2.03 s (10.36 pages/s)", output 70,772 chars. Evidence `work/academic21-release-ui.log`, `work/ocria-registration-ui.log`, `work/ocria-research-ui.log`, `work/ocria-research-fresh-install.log`.
- Final rebuild: Release x64 0 errors (5 pre-existing warnings), Research 0 errors. Stage republished, `SHA256SUMS.txt` (107 entries) passes `sha256sum -c`; `Moss.Native.dll` `3140ef102721ef98783aaad8e989607d8e91d07598355c61cca61419047e17c8`.
- `dist/final/MOSS-OCR-Studio-1.0.0-Setup.exe`: 20,119,466 B, SHA-256 `df9e595e7ed67ee9d398f7bd848a40d820c5fe33cdbd3fc8a5a1b52a70cae636`.
- `dist/final/MOSS-OCR-Studio-1.0.0-Portable.zip`: 20,123,748 B, SHA-256 `9fdb3d18a4aa12308a72fa8aec62318fb29b2121d4da4c22b40032281fcd51e8`.
- Distribution tests (`work/final_dist_test.ps1`, `audit/logs/final-dist-test.json`): Setup silent install exit 0, launch title "MOSS OCR Studio", uninstall exit 0, app removed, default DataRoot models preserved; Portable extracted to path with spaces + Arabic, launch OK, manifest present in default DataRoot: PASS.
- Unchanged: frozen engines (Waraqa, RapidOCR, PaddleOCR PP-OCRv5 ar/en, PaddleOCR-VL 1.8, Nuqta, Windows OCR), Rust worker binary, Unlimited-OCR exclusions, short pvl312 runtime path.
- Note: existing installed-app processes (PIDs 28788, 34120, started before this pass) were left running and not modified by this work.

## Final acceptance closure (2026-12-31) — 21-page PaddleOCR-VL, Quick Setup batch/cancel/retry, exports, license, artifacts

- Rebuilt artifacts after two reproducible delivery fixes; final hashes verified:
  - `dist/final/MOSS-OCR-Studio-1.0.0-Setup.exe`: 20,123,098 B, SHA-256 `87bc6941ef77557f78f075da534d022ac1c6371d77cbc7af126e80ca717245de`.
  - `dist/final/MOSS-OCR-Studio-1.0.0-Portable.zip`: 20,127,229 B, SHA-256 `253957451fd8901bc3542e2626d3af60fbbf1eb28e29bc56937c246cba0d5ffa`.
  - Stage `SHA256SUMS.txt` 109 entries passes `sha256sum -c`; `Moss.Native.exe` `a1092281…`, `Moss.Native.dll` `37203275…`; stage includes `LICENSES.md` + `THIRD_PARTY_NOTICES.md`, excludes pdb/`__pycache__`.
- Functional defect fixed: `MoveDirectoryWithRetry` (30×100 ms, IOException/UnauthorizedAccessException) in `RapidOcrRuntimeProvisioner.cs`, `LightRuntimeProvisioner.cs`, `PaddleVlRuntimeProvisioner.cs` for `Directory.Move` Access denied after staged python exit; Release + Research 0 errors. Notice docs added to stage.
- Distribution test on final artifacts (`work/final_dist_test.ps1`, `audit/logs/final-dist-test.json`): silent install exit 0, launch title `MOSS OCR Studio`, uninstall exit 0, app removed, default DataRoot models preserved; Portable extracted to Arabic+space path, launched OK, manifest present: PASS.
- PaddleOCR-VL 21-page (`work/academic-21pages.pdf`, SHA-256 `3a1d3370…`): actual WPF Document Parsing (PP-DocLayoutV4 + llama.cpp; no Native PDF text substitution). Cancel after page 1 → checkpoint `cancelled` with `1/21`; restart recovered `1 of 21`; earlier attempts reached 4, 6, 7 pages under external memory pressure (low-memory prompt choice used for page 7); final run resumed from 7/21 and completed pages 8–21: checkpoint `state=completed`, `PageCount=21`, `DONE=21`, `FAILED=0`, keys 1..21, all non-empty text, 304 regions, total page inference 1597.4 s (avg 76.1 s). Fresh restart recovered `21 of 21 page(s) completed`. UI whole text 79,399 chars, 21 ordered `--- Page N ---` separators, 0 FAILED markers.
  - Exports in Arabic folder `work/تصدير بادل النهائي`, base `نتيجة المستند الكامل`: JSON 473,334 B, MD 78,617 B, TXT 78,611 B; validation `audit/logs/final-pvl-export-validation.json` shows 21/21 ordered pages, texts equal checkpoint, JSON valid, MD/TXT 21 ordered separators, 0 failed markers, `timing_resume=true`. Evidence `work/pvl-multipage-final.log`, partial logs/checkpoint copies, `work/multipage-whole-ui-final.txt`.
- Quick Setup (`work/final_quick_setup_test.ps1`, `work/final-quick-setup.log`, receipts): approved batch PaddleOCR PP-OCRv5 Arabic + Fast general (light) RapidOCR; cancel during `Step 2/5 · Downloading embedded Python 3.12.16` → receipt `Cancelled=true`, `Skipped=[rapidocr: Cancelled by user]`, no models dir; retry after restart → `Cancelled=false`, `DefaultEngineIndex=2`, `Succeeded=[rapidocr, paddle]`, no failed/skipped; restart persistence `ModelStatus_paddle=Ready`, `ModelStatus_rapidocr=Ready`, `ui-settings.json={"default_engine":2}`, manifest present. Independent real OCR (`work/final-engines-ocr.log`): PaddleOCR ar 303 chars/257 Arabic, 3.38 s, CER 0.0/WER 0.0; RapidOCR 303 chars/257 Arabic, 2.83 s, CER 0.0/WER 0.0. Gap: cancellation during later extraction/wheel-install sub-step not separately exercised.
- Export (`work/final_export_test.ps1`, `audit/logs/final-export-validation.json`): Arabic folder `work/اختبار التصدير النهائي`, files `نتيجة عربي نهائي.txt/.md/.docx` + `... original.docx`; TXT/MD 560 B, 303 chars, 257 Arabic, match base; both DOCX 2,514 B, 6 entries, valid XML, 973 text chars, 257 Arabic: PASS.
- License review: `work/closure-datadir/models/ocria-nano/LICENSE` SHA-256 `f1cee1fc810a9ba0553df347ca1238eb43efb4c9c87f590a8b17a06af6dcfd46` (Modified OpenRAIL-M, LlamaIndex). §III §4 permits Distribution only with enforceable Attachment A restrictions, license copy, modification marks, retained notices; §7 attribution; §8 Share-a-Like. Attachment A: no commercial use above $2M revenue/funding except Research; no Competing Service use (including hosted/API Distribution, document parsing/OCR/extraction products) except Research. Attachment B: LiteParse (Apache-2.0), ONNX Runtime (MIT) or tract (Apache-2.0/MIT); licensing contact LlamaIndex. Release blocks OCRia weights and actions; Research Model Manager downloads pinned official `v1.5.0` files with size/SHA-256 checks, keeps official LICENSE; no bundled/hosted weights. Notices in `LICENSES.md`/`THIRD_PARTY_NOTICES.md` shipped in both artifacts; no legal claims beyond license text.
- Clean Windows 10/11 VM/other computer test: **BLOCKED** (no clean environment available; script `work/clean_windows_portability_test.ps1`). Other open items: OCRgraft optional runtime not installed/tested, HTML table export not implemented, System Check Save-report button not re-exercised this pass.
- Reports updated: `audit/RELEASE_READINESS_REPORT.md` (replaced stale READY text) and this section. Final verdict: **CONDITIONALLY READY** — all executable local acceptance tests passed on the final artifacts; mandatory clean Windows test remains BLOCKED.
- Cleanup: stopped only own test workers/apps; user's running processes (PIDs 28788/34120/7644/36852) were left intact.

## Self-contained x64 distribution rebuild (2026-12-31)
- Detected that the previous `Portable.zip` and `Setup.exe` were framework-dependent (`Moss.Native.exe` 268 KB requiring `.NET 8 Desktop Runtime` on target computers).
- Republished `MOSS-OCR-Studio-1.0.0-Portable` as **fully self-contained Windows x64** (`dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false`, 568 files, 207.59 MB uncompressed, includes `coreclr.dll`, `moss-ocr-studio.exe` MSVC worker `21EFED52...`, `pdfium.dll`, `winocr.ps1`, `LICENSES.md`, `THIRD_PARTY_NOTICES.md`, `README_AR.md`, `no-models.flag`).
- Rebuilt `dist/final/` artifacts:
  - `MOSS-OCR-Studio-1.0.0-Portable.zip`: 90,740,626 B, SHA-256 `35191bbbe7fcb9efdf2ce0a45087069f3c8f29a4e0e8d3b9b0a5b69b7f09a162`.
  - `MOSS-OCR-Studio-1.0.0-Setup.exe`: 81,493,948 B, SHA-256 `dd9f31a3320699ad7e930a709753bd44d943de6de3a155a78dd30c5228b1a3f0` (Inno Setup 6.7.3).
- End-to-end verification passed: Portable extracted to Arabic+spaces path (`coreclr.dll` present, launch title `MOSS OCR Studio`); Setup silent install exit 0 → launch title `MOSS OCR Studio` → silent uninstall exit 0 → removed app, preserved all 7 user models in `%LOCALAPPDATA%\MossOCRStudio\models`.
- Fixed `SAFE_BUILD.ps1` (`Ensure-MsvcEnvironment` via `vswhere.exe`/`vcvars64.bat`, explicit `--target x86_64-pc-windows-msvc`), `SAFE_TEST.ps1` (dynamic `$gates.Drive`), `RUN_DEV.bat` (`vswhere.exe`), and `MOSS_OCR_Studio.py` (removed stale `D:` comment).
- Remaining open item: clean second Windows 10/11 VM/PC verification (`work/clean_windows_portability_test.ps1`).
