# Full Model Installation Report — MOSS OCR Studio 1.0.0

Date: 2026-12-31 (finalization pass).

## Scope and method

Every active production model in `ModelRegistry.Build()` was reviewed, installed through the real WPF app (Model Manager → Download/Install → Verify), and checked for restart persistence. Tests used the isolated DataRoot `work/closure-datadir` (plus fresh DataRoots for Quick Setup: `work/quick-rapid-datadir`, `work/quick-waraqa-datadir`). The production DataRoot was not modified.

## Results

| Model | Install source | Install via Model Manager | Files/integrity | Runtime provisioned | Verify result | Restart Ready | Status |
|---|---|---|---|---|---|---|---|
| Windows OCR Arabic / English | OS language packs (ar-SA, en-US) | N/A (system) | OS component | Windows.Media.Ocr | Real OCR | Yes | PASS |
| Native PDF text | bundled PDFium | N/A (system) | pdfium.dll present | built-in worker | Real PDF extraction | Yes | PASS |
| PaddleOCR PP-OCRv5 Arabic | publisher-pinned URLs | Model Manager UI | 5/5 files + hash receipt | ONNX Runtime | Real OCR | Yes | PASS |
| PaddleOCR PP-OCRv5 English | publisher-pinned URLs | Model Manager UI | files + hash receipt | ONNX Runtime | Real OCR | Yes | PASS |
| Squiddle PP-OCRv6 Tiny | publisher LFS | Model Manager UI | files + hash receipt | ONNX Runtime | Real OCR | Yes | PASS |
| Squiddle PP-OCRv6 Small | publisher LFS | Model Manager UI (`audit/logs/small-install.log`) | 14 MB files + hash receipt | ONNX Runtime | Real OCR | Yes | PASS |
| Squiddle PP-OCRv6 Medium | publisher LFS | Model Manager UI | 64 MB files + hash receipt | ONNX Runtime | Real OCR | Yes | PASS |
| OCRia-nano 1.5 | Hugging Face v1.5.0 (Research build) | Model Manager UI | manifest + files | ONNX Runtime | Real OCR | Yes | PASS |
| Nuqta 0.8B | Hugging Face pinned LFS | Model Manager UI (`audit/logs/install-nuqta-0.8b.log`) | 729 MB + LFS SHA-256 receipt | llama.cpp b13159 | Real inference benchmark | Yes (relaunch Ready) | PASS |
| Nuqta 4B | Hugging Face pinned LFS | Model Manager UI (`audit/logs/install-nuqta-4b.log`) | 3,407 MB + LFS SHA-256 receipt | llama.cpp b13159 | Real inference benchmark | Yes (relaunch Ready) | PASS |
| PaddleOCR-VL 1.8 | Hugging Face pinned GGUF + PP-DocLayoutV4 | Model Manager UI (`audit/logs/install-paddleocr-vl-1.8.log`) | 5 files SHA-256 verified (`moss-verified-paddleocr-vl-1.8.json`) | CPython 3.12 embedded at `%LOCALAPPDATA%\MossOCRStudio\runtimes\pvl312` + llama.cpp b13159 | Real Document Parsing in WPF UI; Ready | Yes | PASS |
| RapidOCR (light) | RapidOCR 3.10 / pinned wheels | Quick Setup (fresh DataRoot) | 24 pinned wheels + model + worker SHA-256 | CPython 3.12 isolated | Real inference (51 chars) | Yes | PASS |
| Waraqa (light) | ieasybooks-org/waraqa 6b7b57c | Quick Setup (fresh DataRoot) | runtime + model hash verified | CPython 3.12 isolated | Real inference (55 chars) | Yes | PASS |
| OCRgraft searchable-PDF | optional runtime | not installed | N/A | not installed | N/A | N/A | NOT TESTED |
| Unlimited-OCR 2 | disabled scaffold | never installed | N/A | N/A | N/A | N/A | EXPERIMENTAL (frozen) |

## PaddleOCR-VL 1.8 final acceptance (this pass)

- Root cause of the earlier `int(Tensor) is not supported in static graph mode` failure was traced to site-packages post-processing; with the runtime at the short path `pvl312`, direct pipeline prediction and markdown/JSON save succeed on Arabic and English pages.
- Real WPF UI: opened `arabic.png` in PaddleOCR-VL Workspace, mode **Document Parsing (PP-DocLayoutV4)**, pressed **Recognize Current Page**. Result: `Document Parsing (PP-DocLayoutV4) finished on page 1 in 23.4 s · 6 region(s)`, `Engine: Ready`. Verification receipt written `2026-12-31T05:18:45Z`.
- Evidence: `audit/logs/pvl-final-ui-arabic.log`, `work/ui-shots/pvl-fresh-infer.png`, `work/ui-shots/pvl-fresh-ready.png`, `work/pvl-direct-trace.log`.

## Repair / recovery

Verify and Repair controls exist for every model. Fresh Quick Setup downloads keep existing valid files and are resume-safe. A full delete-corrupt-then-repair cycle was not repeated for every model in this final pass; see prior per-engine evidence in `CHECKPOINT.md`.

## Notes and remaining gaps

- Heavy model downloads (Nuqta 0.8B/4B, PaddleOCR-VL) were previously approved and completed; results in `work/closure-datadir`.
- OCRgraft optional runtime was not installed.
- Clean second-computer installation is BLOCKED (no clean VM/PC).
