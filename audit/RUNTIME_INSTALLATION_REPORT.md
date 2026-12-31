# Runtime Installation Report

## Test environment

- Dedicated test DataRoot: Not used in this audit (no clean-install tests performed due to absence of model files).
- Production DataRoot: C:\Users\gahzi\Desktop\MOSSStudioLocal-main\MOSSStudioLocal-main\data (contains only first-run.done, ui-settings.json, logs/)

## Runtime availability

| Runtime | Status | Location | Notes |
|---|---|---|---|
| ONNX Runtime 1.31.1 | Not installed | data/runtimes/onnxruntime/ | Shared by OCRia-nano and PaddleOCR; hash CB2FA518... required |
| Embedded Python 3.12.16 (Waraqa) | Not installed | data/runtimes/waraqa-py312/ | 28 wheels + waraqa 0.1.0 |
| Embedded Python 3.12.16 (RapidOCR) | Not installed | data/runtimes/rapidocr-ar-py312/ | 24 wheels + RapidOCR 3.10.1 |
| Embedded Python 3.12 (PaddleOCR-VL) | Not installed | data/runtimes/paddle-vl-py312/ | paddlepaddle, paddleocr, fastapi, uvicorn, pypdfium2 |
| llama.cpp b13159 CPU | Not installed | data/runtime/llama-cpp/b13159-cpu/ | Optional; Nuqta + PaddleOCR-VL |
| Rust companion worker | Installed (staged) | distribution/win-x64-next/moss-ocr-studio.exe | SHA-256 A8BE1964... |
| PDFium | Installed (staged) | distribution/win-x64-next/pdfium.dll | Bundled with worker |

## Installation testing performed

None in this audit session. Model installation requires:
1. Launching the app with a dedicated test DataRoot (MOSS_DATA_DIR env var)
2. Opening Model Manager
3. Clicking Download for a specific model
4. Confirming the download dialog
5. Waiting for download + extraction + verification

This workflow was verified in previous sessions for PaddleOCR-VL (see work/pvl-ui-fresh.log) but not re-run in this audit.

## Clean-install verification

NOT PERFORMED. No clean DataRoot was created or tested.

## Cancellation/retry/recovery

NOT TESTED in this audit. Previously verified for PaddleOCR-VL download (cancel/retry) per work logs.

## Missing/corrupted file detection

NOT TESTED in this audit. The code implements VerificationReceiptValid() which checks file existence, size, and SHA-256. This is worker-proven readiness, not file-existence-only.

## Blockers

1. No model files installed → all model-dependent engines BLOCKED
2. No embedded Python runtimes installed → Waraqa, RapidOCR, PaddleOCR-VL cannot run
3. No llama.cpp runtime → Nuqta, PaddleOCR-VL cannot run
4. No ONNX Runtime → OCRia-nano, PaddleOCR cannot run