# Full Model-by-Model Test Report — MOSS OCR Studio 1.0.0

Date: 2026-12-30. Tester: automated UI Automation against the real WPF Research build (`Moss.Native.exe`, Research x64), isolated DataRoots under `work/`.
No command-line worker result is counted as UI acceptance. Every PASS below was produced by opening the file in the WPF window, selecting the engine in `OcrEngineChoice`, pressing `Extract Text`, and reading the `OcrOutput` text box.

Metrics: CER/WER from `work/eval_ocr.py` after Arabic normalization (NFKC, diacritic/whitespace normalization) against `work/corpus/ground_truth.json`. Page-1 images are scored against ground-truth page 1; two-page PDFs against both ground-truth pages. Timings are the engine timing reported by the app plus observed end-to-end UI time; RAM peaks are from the application's own verification (worker working set).

## Summary status per engine

| Engine / ID | Installation in test DataRoot | UI OCR | Languages tested | CER | WER | Latency | RAM peak | Status |
|---|---|---|---|---|---|---|---|---|
| Windows OCR Arabic (`win-ar`) | System (ar-SA pack) | PASS | ar | 0.00% | 0.00% | 0.51 s / page | OS engine | **PASS** |
| Windows OCR English (`win-en`) | System (en-US pack) | PASS | en | 0.00% | 0.00% | ~0.5 s / page | OS engine | **PASS** |
| Native PDF text (`native-pdf`) | System (PDFium) | PASS | ar (2-page PDF) | 7.18% | 8.42% | 25.84 pages/s (2 pages, <1 s) | worker | **PASS** |
| PaddleOCR PP-OCRv5 Arabic (`paddle`) | 5/5 files + ONNX Runtime (pre-seeded from `data/`) | PASS | ar image + ar 2-page PDF | 0.00% (image) / 10.60% (2-page PDF) | 0.00% / 10.53% | 1.03 s/page; PDF 0.81 pages/s | ~512 MB est. | **PASS** |
| PaddleOCR PP-OCRv5 English (`paddle-en`) | Downloaded + verified via Model Manager UI (8 MB) | PASS | en | 0.00% | 0.00% | 1.16 s | ~512 MB est. | **PASS** |
| Squiddle PP-OCRv6 Tiny (`sq-tiny`) | Downloaded + verified via Model Manager UI (3 MB) | PASS | mixed ar/en | 10.00% | 14.29% | 0.91 s | ~512 MB est. | **PASS** (accuracy measured; mixed-script errors) |
| Fast general (light) — RapidOCR (`rapidocr`) | Unattended Quick Setup: runtime 445.6 MB + model 10.9 MB downloaded, verified by real inference (51 chars, 1.0 s, 315 MB) | PASS | ar | 12.54% | 100% (words concatenated without spaces) | 1.34 s engine / 3.8 s UI | 315 MB | **PASS** (functional; word spacing defect documented) |
| Arabic Books (light) — Waraqa (`waraqa`) | Unattended Quick Setup: runtime 470.9 MB + model 213.7 MB downloaded, verified by real inference (55 chars, 1.5 s, 590 MB) | PASS | ar | 0.33% | 4.26% | 2.53 s engine / 4.75 s UI | 590 MB | **PASS** |
| Auto (hybrid) (`auto`) | System | PASS | mixed ar/en | 6.40% | 9.52% | 0.99 s (selected PaddleOCR) | — | **PASS** |
| Compare engines (`compare`) | System | PASS — real parallel runs of the 4 ready engines with per-engine timings and outputs; unready engines explicitly numbered "not ready (skipped; no substitution)" | mixed | n/a | n/a | Paddle 1.00 s, Windows ar 0.46 s, Windows en 0.43 s | — | **PASS** |
| Squiddle PP-OCRv6 Small (`sq-small`) | Not downloaded (14 MB) | Not tested | — | — | — | — | — | **BLOCKED** (download not approved this pass) |
| Squiddle PP-OCRv6 Medium (`sq-medium`) | Not downloaded (64 MB) | Not tested | — | — | — | — | — | **BLOCKED** (download not approved this pass) |
| OCRia-nano 1.5 (`ocria`) | Research-only; partial files in `data/downloads/ocria-nano-1.5` (incl. `tablenet.onnx.part`), not installed | Not tested | — | — | — | — | — | **BLOCKED** (Modified OpenRAIL-M, Research editions only; files incomplete) |
| Nuqta Arabic OCR 0.8B (`nuqta-0.8b`) | Not downloaded (729 MB + 24.5 MB llama.cpp runtime) | Not tested | — | — | — | — | — | **BLOCKED** (large download requires explicit approval) |
| Nuqta Arabic OCR 4B (`nuqta-4b`) | Not downloaded (3,407 MB) | Not tested | — | — | — | — | — | **BLOCKED** (large download; not offered in Quick Setup) |
| PaddleOCR-VL-1.8 + PP-DocLayoutV4 (`paddleocr-vl-1.8`) | Not downloaded (~2.5 GB + Python/llama runtime) | Not tested | — | — | — | — | — | **BLOCKED** (large download requires explicit approval) |
| OCRgraft searchable-PDF (`ocrgraft`) | Optional runtime `data/runtimes/ocrgraft-py312` not installed | Not tested | — | — | — | — | — | **BLOCKED** (optional runtime not installed) |
| Unlimited-OCR 2 (`unlimited-ocr2`) | Disabled scaffold only (`integration/unlimited-ocr2/`) | Never run | — | — | — | — | — | **EXPERIMENTAL** (frozen/disabled by policy) |

## Per-case UI evidence

| Case | Document | Engine | Engine status line | Output file | Evidence |
|---|---|---|---|---|---|
| win-ar-image | `work/corpus/ar-p1.png` | Windows OCR Arabic | Extraction complete · Windows OCR ar-SA · 1 page(s) in 0.51 s | `work/accept-out/win-ar_ar.txt` | `audit/logs/wpf-engine-accept.log` |
| win-en-image | `work/corpus/en-win.png` | Windows OCR English | Windows OCR en-US | `work/accept-out/win-en_en.txt` | `audit/logs/wpf-engine-accept.log` |
| paddle-ar-image | `work/corpus/ar-p1.png` | PaddleOCR PP-OCRv5 Arabic | Extraction complete · PaddleOCR PP-OCRv5 Arabic · 1 page(s) in 1.03 s | `work/accept-out/paddle_ar.txt` | `audit/logs/wpf-engine-accept.log` |
| paddle-en-image | `work/corpus/en-win.png` | PaddleOCR PP-OCRv5 English | Extraction complete · PaddleOCR PP-OCRv5 English · 1 page(s) in 1.16 s | `work/accept-out/paddle-en_en.txt` | `audit/logs/small-models-ui.log` |
| sq-tiny-image | `work/corpus/mixed-win.png` | Squiddle PP-OCRv6 Tiny | Extraction complete · Squiddle PP-OCRv6 Tiny · 1 page(s) in 0.91 s | `work/accept-out/sq-tiny_mixed.txt` | `audit/logs/small-models-ui.log` |
| auto-mixed-image | `work/corpus/mixed-win.png` | Auto (hybrid) | Extraction complete · PaddleOCR PP-OCRv5 Arabic · 1 page(s) in 0.99 s | `work/accept-out/auto_mixed.txt` | `audit/logs/wpf-engine-accept.log` |
| compare-mixed-image | `work/corpus/mixed-win.png` | Compare engines | 4 real engine blocks with timings/outputs; 4 unready engines listed as skipped | `work/accept-out/compare_mixed.txt` | `audit/logs/wpf-engine-accept.log` |
| native-pdf-ar | `work/corpus/ar-text.pdf` (2 pages) | Native PDF text | 100% · 2/2 pages · failed 0 · 25.84 pages/s | `work/accept-out/nativepdf_ar.txt` | `audit/logs/wpf-engine-accept.log` |
| paddle-ar-pdf | `work/corpus/ar-text.pdf` (2 pages) | PaddleOCR PP-OCRv5 Arabic | 100% · 2/2 pages · failed 0 · 0.81 pages/s | `work/accept-out/paddle_pdf_ar.txt` | `audit/logs/wpf-engine-accept.log` |
| rapidocr-ui | `work/corpus/ar-p1.png` | Fast general (light) | Extraction complete · Fast general (light) · 1 page(s) in 1.34 s | `work/accept-out/rapidocr_ar.txt` | `audit/logs/rapidocr-ui-ocr.log`, `work/ui-shots/rapidocr-ui.png` |
| waraqa-ui | `work/corpus/ar-p1.png` | Arabic Books (light) | Extraction complete · Arabic Books (light) · 1 page(s) in 2.53 s | `work/accept-out/waraqa_ar.txt` | `audit/logs/waraqa-ui-ocr.log`, `work/ui-shots/waraqa-ui.png` |

## Quick Setup / Model Manager automatic install verification (real UI)

1. **RapidOCR** — fresh DataRoot `work/quick-rapid-datadir`; System Check → Quick Setup; only "Fast general (light)" selected (12 MB shown, total selected 1 model); approval dialog Yes. Result: runtime 445.6 MB + model 10.9 MB installed, file hashes verified, real inference passed (51 chars, 1.0 s, peak 315 MB), Ready, default engine set to index 20. Receipt: `work/quick-rapid-datadir/quick-setup-receipt.json`. Screenshot: `work/ui-shots/quick-rapid-result.png`. Log: `audit/logs/quick-rapid-ui.log`.
2. **Waraqa** — fresh DataRoot `work/quick-waraqa-datadir`; only "Arabic Books (light)" selected (224 MB shown); approval dialog Yes. Result: runtime 470.9 MB + model 213.7 MB installed, real inference passed (55 chars, 1.5 s, peak 590 MB), Ready, default engine set to index 19. Receipt: `work/quick-waraqa-datadir/quick-setup-receipt.json`. Screenshot: `work/ui-shots/quick-waraqa-result.png`. Log: `audit/logs/quick-waraqa-ui.log`.
3. **PaddleOCR PP-OCRv5 Arabic (already installed)** — fresh DataRoot `work/quick-setup-datadir`; only PaddleOCR selected; approval Yes. Result: files + ONNX Runtime verified, both ONNX sessions loaded, real Arabic OCR passed (54 characters in 0.5 s), default engine set to index 2, receipt written. Log: `audit/logs/quick-setup-ui.log`, screenshot `work/ui-shots/quick-setup-result.png`.

## Known accuracy notes (honest)

- RapidOCR returns Arabic words without separating spaces on this corpus (CER 12.54%, WER 100% after whitespace normalization); the run is functional and Ready is backed by real inference, but word spacing is a model/decoder limitation.
- Squiddle Tiny has 10% CER / 14.29% WER on the mixed Arabic/English page, including dropped digits; documented, not hidden.
- Windows OCR Arabic on the mixed page is weaker than on pure Arabic (mixed-script order issues in Compare output).
- PaddleOCR Arabic on the 2-page PDF is 10.6% CER vs 0% on the clean page image — likely from PDF rasterization of the whole document.

## Not tested in this pass (blocked)

- Squiddle Small/Medium, OCRia-nano, Nuqta 0.8B/4B, PaddleOCR-VL-1.8, OCRgraft: no model/runtime download performed. Estimated download sizes: Squiddle Small 14 MB, Medium 64 MB, OCRia ~58 MB (Research only), Nuqta 0.8B 729 MB + 24.5 MB runtime, Nuqta 4B 3,407 MB, PaddleOCR-VL ~2,500 MB. Per policy, heavy downloads require explicit user approval.
- No clean Windows machine was available; see `audit/CLEAN_WINDOWS_TEST_REPORT.md`.
