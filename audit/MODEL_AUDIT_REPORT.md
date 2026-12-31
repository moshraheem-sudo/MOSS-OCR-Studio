# Model Audit Report — MOSS OCR Studio (MDocr v1.0)

Date: 2026-12-30 (updated after full UI model testing pass). Scope: every active model/engine registered in `ModelRegistry.Build()`.

## Inventory (from actual source code)

| # | ID | Display name | Source / pinned version | License | Runtime | Verified on disk this pass | Final status |
|---|----|--------------|-------------------------|---------|---------|----------------------------|--------------|
| 0 | auto | Auto Hybrid OCR | system hybrid | N/A | built-in | Yes (system) | PASS |
| 1 | ocria | OCRia-nano 1.5 | Hugging Face v1.5.0 (Research only) | Modified OpenRAIL-M | local ONNX Runtime | Installed via Model Manager UI (Research) + verified; CER 0.66% | PASS |
| 2 | paddle | PaddleOCR PP-OCRv5 Arabic | Publisher-pinned (paddle.rs) | Apache-2.0 | ONNX Runtime | 5/5 files + receipt + ONNX Runtime; tested in UI | PASS |
| 3 | win-ar | Windows OCR Arabic | Windows ar-SA pack | Windows | Windows.Media.Ocr | Yes (system); tested in UI | PASS |
| 4 | win-en | Windows OCR English | Windows en-US pack | Windows | Windows.Media.Ocr | Yes (system); tested in UI | PASS |
| 5 | native-pdf | Native PDF text | PDFium | BSD-3-Clause | built-in worker | Yes (system); tested in UI | PASS |
| 6 | compare | Compare engines | system | N/A | built-in | Yes (system); tested in UI | PASS |
| 13 | paddle-en | PaddleOCR PP-OCRv5 English | Publisher-pinned | Apache-2.0 | ONNX Runtime | Downloaded + verified via UI | PASS |
| 14 | sq-tiny | Squiddle PP-OCRv6 Tiny | Publisher LFS | Apache-2.0 | ONNX Runtime | Downloaded + verified via UI | PASS |
| 15 | sq-small | Squiddle PP-OCRv6 Small | Publisher LFS | Apache-2.0 | ONNX Runtime | Installed via Model Manager UI + verified; CER 4.29% | PASS |
| 16 | sq-medium | Squiddle PP-OCRv6 Medium | Publisher LFS | Apache-2.0 | ONNX Runtime | Installed via Model Manager UI + verified; CER 0.00% | PASS |
| 17 | nuqta-0.8b | Nuqta Arabic OCR 0.8B Q4_K_M | Hugging Face | Apache-2.0 | llama.cpp | Installed via Model Manager UI + verified; ar/en 0%, mixed 3.86% | PASS |
| 18 | nuqta-4b | Nuqta Arabic OCR 4B Q4_K_M (Advanced) | Hugging Face | Apache-2.0 | llama.cpp | Installed via Model Manager UI + verified; ar/en 0%, mixed 3.86% | PASS |
| 19 | paddleocr-vl-1.8 | PaddleOCR-VL-1.8 + PP-DocLayoutV4 | Hugging Face pinned rev | Apache-2.0 | Python + llama.cpp | Installed + verified; real WPF UI Document Parsing PASS (23.4 s) | PASS |
| 19 | waraqa | Arabic Books (light) — Waraqa | ieasybooks-org/waraqa 6b7b57c | Apache-2.0 | embedded Python 3.12 | Installed via unattended Quick Setup; tested in UI | PASS |
| 20 | rapidocr | Fast general (light) — RapidOCR | RapidOCR 3.10 / monkt 7b02d0a | Apache-2.0 | embedded Python 3.12 | Installed via unattended Quick Setup; tested in UI | PASS |
| — | ocrgraft | OCRgraft searchable-PDF | independent optional tool | Apache-2.0 | embedded Python 3.12 | Runtime not installed | BLOCKED |

Notes:
- Tesseract and EasyOCR remain removed. Unlimited-OCR 2 remains experimental/disabled (never downloaded/tested).
- EngineIndex 19 is shared by PaddleVL and Waraqa (known pre-existing, no runtime impact observed).

## Per-model acceptance (this pass)

Details, CER/WER, timing and evidence are in `audit/FULL_MODEL_BY_MODEL_TEST_REPORT.md` and `audit/ENGINE_ACCEPTANCE_MATRIX.csv`.
- **PASS** (real OCR/benchmark): auto, compare, win-ar, win-en, native-pdf, paddle, paddle-en, sq-tiny, sq-small, sq-medium, ocria, nuqta-0.8b, nuqta-4b, paddleocr-vl-1.8, rapidocr, waraqa.
- **NOT TESTED**: ocrgraft (optional runtime not installed).
- **EXPERIMENTAL**: unlimited-ocr2.

## Frozen engines

No changes were made to runtime provisioning algorithms, model weights, pinned hashes/sizes, package versions, engine indices, download URLs, or inference routes for Waraqa, RapidOCR, PaddleOCR PP-OCRv5, PaddleOCR-VL, Nuqta 0.8B/4B, OCRia-nano, or Windows OCR. New code adds System Check, requirements manifest, guides, and the Quick Setup orchestration that reuses the existing install/verify path.
