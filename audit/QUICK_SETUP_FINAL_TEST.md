# Quick Setup Final Test — MOSS OCR Studio 1.0.0

Date: 2026-12-31. Based on the real WPF UI runs recorded in `audit/QUICK_SETUP_TEST_REPORT.md` and this final verification pass.

## Workflow verified

System Check → compatibility → recommendations → explicit approval → sequential download → isolated runtime install → file verification → real OCR test → Ready → default engine → `<DataRoot>/quick-setup-receipt.json`.

## Real runs (isolated DataRoots, WPF UI)

| DataRoot | Selected | Result |
|---|---|---|
| `work/quick-rapid-datadir` | RapidOCR only | runtime 445.6 MB + model 10.9 MB downloaded, hash-verified, real inference passed, default engine 20, receipt written → PASS |
| `work/quick-waraqa-datadir` | Waraqa only | runtime 470.9 MB + model 213.7 MB downloaded, verified, real inference passed, default engine 19, receipt written → PASS |
| `work/quick-setup-datadir` | PaddleOCR PP-OCRv5 Arabic (pre-seeded) | files + ONNX Runtime verified, real Arabic OCR passed, default engine 2, receipt written → PASS |

Evidence: `audit/logs/quick-rapid-ui.log`, `audit/logs/quick-waraqa-ui.log`, `audit/logs/quick-setup-ui.log`, receipts in each DataRoot, screenshots under `work/ui-shots/`.

Recommendations on this PC: Windows OCR Arabic (0 MB), Windows OCR English (0 MB), RapidOCR (12 MB), PaddleOCR PP-OCRv5 Arabic (13 MB), Waraqa (224 MB), Nuqta 0.8B (729 MB). Nuqta 4B and PaddleOCR-VL 1.8 are not offered in Quick Setup.

## Not verified in this pass

- Multi-model batch selection in one run.
- Cancel mid-run and retry/restart recovery during Quick Setup.
- Low-RAM / small-disk hardware.
- Unlimited-OCR 2 is never offered (disabled).

Status: PASS for the automatic single-model workflow; batch/cancel/retry PARTIAL / NOT TESTED.
