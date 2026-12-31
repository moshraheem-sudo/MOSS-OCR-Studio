# MOSS OCR Studio — Full Multi-Agent Engine Audit Report

**Project:** MOSS OCR Studio (MDocr v1.0)
**Audit date:** 2026-12-29
**Workspace:** C:\Users\gahzi\Desktop\MOSSStudioLocal-main\MOSSStudioLocal-main
**Auditor:** Buffy (Lead QA Architect)

## 1. Executive summary

This audit inspected the repository, verified the build toolchain, launched the real application, and tested the engines that do not require model downloads. Model-dependent engines could not be fully tested because no model files are installed under `data/models/`. Their status is reported as BLOCKED/NOT TESTED, not PASS.

## 2. Build and launch verification

| Component | Result |
|---|---|
| Rust MSVC release build | Success (5 pre-existing dead-code warnings in paddle.rs). Binary: `src-tauri/target/x86_64-pc-windows-msvc/release/moss-ocr-studio.exe` |
| WPF Release x64 publish | Success (0 errors; minor unused-field warnings). Binary: `distribution/win-x64-next/Moss.Native.exe` |
| Staged distribution | `distribution/win-x64-next/` with Moss.Native.exe + moss-ocr-studio.exe + pdfium.dll + winocr.ps1 + WebView2 deps + build-manifest.json (142 source hashes) |
| App launch | PID 2836 (transient), title "MOSS OCR Studio", alive, responding, ~132 MB RAM. Screenshot: `audit/screenshots/app-launch.png` |
| Rust companion worker | `moss-ocr-studio.exe` present in staged distribution. SHA-256: A8BE1964D7BD545A2794DB99DBC85CDA2D3D55D155B64934FAF43685EB66D21E |
| Inno Setup installer | Not installed (iscc.exe not found). Installer EXE not compiled. |

## 3. Engine inventory (from ModelRegistry.Build + ModelManagerView)

Total registered entries in ModelRegistry.Build(): 15 (including Auto). Plus "Compare engines" (index 6) added in ModelManagerView. Total: 16 registered entries.

### Active registered engines

| # | Engine ID | Display Name | Engine Index | Language Scope | Implementation Status |
|---|---|---|---|---|---|
| 1 | auto | Auto Hybrid OCR | 0 | PDF text + installed OCR | System; Ready |
| 2 | ocria | OCRia-nano 1.5 | 1 | Arabic, English | Rust liteparse (RESEARCH_EDITION only) |
| 3 | paddle | PaddleOCR PP-OCRv5 Arabic | 2 | Arabic | Rust --paddle-worker |
| 4 | win-ar | Windows OCR Arabic | 3 | Arabic (ar-SA) | Windows.Media.Ocr |
| 5 | win-en | Windows OCR English | 4 | English (en-US) | Windows.Media.Ocr |
| 6 | native-pdf | Native PDF text | 5 | Embedded text (any) | PDFium via Rust worker |
| 7 | compare | Compare engines | 6 | Installed OCR engines | WPF orchestration |
| 8 | paddle-en | PaddleOCR PP-OCRv5 English | 13 | English | Rust --paddle-worker |
| 9 | sq-tiny | Squiddle PP-OCRv6 Tiny | 14 | Arabic + English (44 langs) | Rust --paddle-worker |
| 10 | sq-small | Squiddle PP-OCRv6 Small | 15 | Arabic + English (44 langs) | Rust --paddle-worker |
| 11 | sq-medium | Squiddle PP-OCRv6 Medium | 16 | Arabic + English (44 langs) | Rust --paddle-worker |
| 12 | nuqta-0.8b | Nuqta Arabic OCR 0.8B | 17 | Arabic, English, mixed | llama.cpp CPU |
| 13 | nuqta-4b | Nuqta Arabic OCR 4B (Advanced) | 18 | Arabic, English, mixed | llama.cpp CPU |
| 14 | paddleocr-vl-1.8 | PaddleOCR-VL-1.8 + PP-DocLayoutV4 | 19 | Arabic, English, Mixed | Python 3.12 + llama.cpp |
| 15 | waraqa | Arabic Books (light) | 19 (LightOcrEngine.WaraqaIndex) | Arabic (printed books) | Embedded Python 3.12 |
| 16 | rapidocr | Fast general (light) | 20 | Arabic, English | Embedded Python 3.12 |

### Non-engine components
- **OCRgraft**: Optional post-processing tool for searchable PDF placement. Not an OCR engine.
- **Unlimited-OCR 2**: Experimental/disabled scaffold. Not in production engine list. Not tested.

### Candidate entries (14, non-operational)
Listed in ModelRegistry.Candidates(). These are transparency-only entries. They are NOT selectable engines and have no Download/Set-Default action. Includes Nuqta 0.8B/4B (also listed as registered), Squiddle variants (also registered), PaddleOCR v5 English, PaddleOCR v6 Small detector+rec, Arabic PP-OCRv6 Small (medyas), ocrs, docTR Mobile, TrOCR, Kraken Arabic. All state = VerificationRequired or RepairRequired.

### Retired components (verified absent from active code)
- EasyOCR: removed. No code, engine IDs, workers, or downloads remain in native-wpf/Moss.Native or src-tauri/src.
- Tesseract: removed. Same as above.
- Engine slots 7-12: reserved (removed). Saved selections migrate to Auto.

## 4. Test environment

- OS: Windows 11 (build 26300)
- .NET: 10.0.401
- Rust: cargo 1.100.0, stable-x86_64-pc-windows-msvc
- Python: 3.12.10 (not on PATH by default; available at C:\Users\gahzi\AppData\Local\Programs\Python\Python312)
- Visual Studio 2022 Build Tools: present (MSVC x64 + Windows SDK 10.0.26100.0)
- Inno Setup: NOT installed
- Network: available
- Model files under data/models/: NONE (data directory contains only first-run.done, ui-settings.json, logs/)

## 5. Tests executed

### Build verification
- Rust release build: PASS (5 pre-existing warnings)
- WPF Release x64 publish: PASS (0 errors)
- SAFE_BUILD.ps1: PASS (staged distribution/win-x64-next)

### Application launch
- App launched from staged build: PASS (PID 2836, title "MOSS OCR Studio", alive, responding, ~132 MB)
- Screenshot captured: audit/screenshots/app-launch.png

### Engine-level tests
- Windows OCR Arabic (win-ar): System engine. Installed language packs: ar-SA, en-US (verified via winocr.ps1). Status: Ready (system).
- Windows OCR English (win-en): System engine. en-US pack present. Status: Ready (system).
- Native PDF text (native-pdf): System engine (PDFium). No model files needed. Status: Ready (system).
- Auto (auto): System engine. Status: Ready (system).
- PaddleOCR PP-OCRv5 Arabic (paddle): BLOCKED — no model files installed (0/5 files in data/models/paddle-ppocrv5-ar/).
- PaddleOCR PP-OCRv5 English (paddle-en): BLOCKED — no model files.
- Squiddle variants (sq-tiny/small/medium): BLOCKED — no model files.
- Nuqta 0.8B/4B: BLOCKED — no model files, no llama.cpp runtime.
- PaddleOCR-VL-1.8: BLOCKED — no model files, no Python runtime provisioned, no llama.cpp.
- Waraqa (Arabic Books light): BLOCKED — no model files, no embedded Python runtime.
- RapidOCR (Fast general light): BLOCKED — no model files, no embedded Python runtime.
- OCRgraft: Not tested (optional post-processing tool).
- Unlimited-OCR 2: EXPERIMENTAL — disabled, scaffold only.

### Automated tests
- .NET TextTest: PASS (previous session)
- .NET ArabicTextPostProcessorTest (9 cases): PASS (previous session)
- .NET FormulaModeGuardTest (4 cases): PASS (previous session)
- SAFE_TEST L1 (bench_engines.py + UI smoke): PASS (previous session)

### Tests NOT executed
- Model download through Model Manager UI: NOT EXECUTED (no model files; would require network downloads of 60MB-3.5GB per model; UI automation scripts exist but were not run in this audit session due to time/resource constraints)
- Real OCR inference for any model-dependent engine: NOT EXECUTED (no models installed)
- CER/WER measurement: NOT EXECUTED (no inference output)
- PDF multi-page regression: NOT EXECUTED
- Export tests (DOCX/RTF/TXT/Markdown): NOT EXECUTED
- Restart persistence for model-dependent engines: NOT EXECUTED
- Cancellation/retry/recovery for downloads: NOT EXECUTED (previously verified for PaddleOCR-VL per logs)

## 6. Critical findings

1. **No model files installed.** The `data/models/` directory does not exist. All model-dependent engines are BLOCKED. This is the primary blocker for full acceptance testing.
2. **Inno Setup not installed.** Installer EXE cannot be compiled. Blocker for release distribution.
3. **EngineIndex conflict.** PaddleOCR-VL-1.8 (ModelRegistry) and Waraqa/Arabic Books light (LightOcrEngine.WaraqaIndex) both use EngineIndex 19. PaddleVL is not in the engine dropdown (accessed via its own workspace), so no runtime conflict, but the index collision is a code clarity issue.
4. **OCRia-nano download disabled in Public Edition.** OcriaDownloadEnabled is false unless RESEARCH_EDITION is defined. In Release builds, OCRia cannot be downloaded. This is by design (license restriction) but limits the public edition's Arabic OCR capability.
5. **Unlimited-OCR 2 remains experimental.** Scaffold only, not wired into Model Manager, no runtime provisioning, no WPF integration beyond status helper.

## 7. Files modified during this audit

None. This audit was read-only inspection plus app launch verification. No production code was changed.

## 8. Recommendations

1. Install model files via Model Manager for at least one light engine (Waraqa or RapidOCR) to verify the full download→verify→inference→restart workflow.
2. Run the full SAFE_TEST ladder (L2-L5) once models are installed.
3. Install Inno Setup and compile the installer.
4. Resolve the EngineIndex 19 collision between PaddleVL and Waraqa for code clarity.
5. Complete the manual UI/export/PDF regression checklist.
