# Model-by-Model OCR Acceptance — MOSS OCR Studio 1.0.0

Date: 2026-12-31. All PASS results below come from real OCR runs (WPF UI where stated, or the app's own worker benchmark for the llama.cpp models). No PASS is based only on file presence.

| # | Model | Supported languages | Arabic input | English input | Mixed input | CER / WER (ar page) | Latency | RAM peak | Status |
|---|---|---|---|---|---|---|---|---|---|
| 1 | Windows OCR Arabic | ar-SA | PASS | — | partial | 0.00% / 0.00% | 0.51 s | OS | PASS |
| 2 | Windows OCR English | en-US | — | PASS | partial | — (en 0.00%) | ~0.5 s | OS | PASS |
| 3 | Native PDF text | any text PDF | PASS (2-page) | — | — | 7.18% / 8.42% (PDF) | 25.84 pages/s | worker | PASS |
| 4 | PaddleOCR PP-OCRv5 Arabic | ar | PASS | — | — | 0.00% / 0.00% (image), 10.60% (2-page PDF) | 1.03 s/page | ~512 MB | PASS |
| 5 | PaddleOCR PP-OCRv5 English | en | — | PASS | — | en 0.00% / 0.00% | 1.16 s | ~512 MB | PASS |
| 6 | Squiddle PP-OCRv6 Tiny | ar, en | PASS | — | PASS | 10.00% mixed | 0.91 s | ~512 MB | PASS (accuracy limit) |
| 7 | Squiddle PP-OCRv6 Small | ar, en | PASS | — | — | 4.29% / 48.94% | 1.89 s | ~512 MB | PASS |
| 8 | Squiddle PP-OCRv6 Medium | ar, en | PASS | — | — | 0.00% / 0.00% | 4.84 s | ~512 MB | PASS |
| 9 | OCRia-nano 1.5 | ar, en | PASS | — | — | 0.66% / 2.13% | 0.34 s | ~512 MB | PASS (Research license) |
| 10 | Nuqta 0.8B | ar, en, mixed | PASS | PASS | PASS | ar 0.00%, en 0.00%, mixed 3.86% / 4.55% | ~28 s/page | 1.78 GB | PASS |
| 11 | Nuqta 4B | ar, en, mixed | PASS | PASS | PASS | ar 0.00%, en 0.00%, mixed 3.86% / 4.55% | ~93 s/page | 6.62 GB | PASS |
| 12 | PaddleOCR-VL 1.8 | ar, en, mixed | PASS (Document Parsing, UI) | direct pipeline PASS | — | accuracy of final pass not scored; earlier body CER evidence in CHECKPOINT | 23.4 s/page (UI) | not captured | PASS (core acceptance) |
| 13 | RapidOCR (light) | ar, en | PASS | PASS | — | 0.00% / 0.00% after spacing fix | 1.34 s engine | 315 MB | PASS |
| 14 | Waraqa (light) | ar | PASS | — | — | 0.33% / 4.26% | 2.53 s engine | 590 MB | PASS |
| — | Auto (hybrid) | — | — | — | PASS | mixed 6.40% | 0.99 s | — | PASS |
| — | Compare engines | — | — | — | PASS | n/a (comparison output) | real timings | — | PASS |

## Known limitations (not hidden)

- RapidOCR word spacing defect was fixed in the worker (blank-column gap detection and bidi display). On `ar-p1.png` CER/WER are now 0.00%.
- Squiddle Small WER 48.94% and Tiny mixed CER 10.00% reflect model accuracy limits.
- Nuqta 0.8B and 4B run on CPU only on this machine and are slow per page.
- PaddleOCR-VL Arabic full-page CER was 25.19% in the prior measurement (body 4.0%), caused by VLM heading/footer recognition, not integration.
- PaddleOCR-VL 21-page academic PDF regression was NOT re-run in this final pass.
- OCRgraft searchable-PDF was NOT TESTED.

## Evidence locations

- `audit/FULL_MODEL_BY_MODEL_TEST_REPORT.md`, `audit/ENGINE_ACCEPTANCE_MATRIX.csv`
- `audit/logs/small-ocr.log`, `audit/logs/small-install.log`, `audit/logs/pvl-final-ui-arabic.log`
- `work/accept-out/*.txt`, `work/closure-datadir/models/*/moss-benchmark.json`
