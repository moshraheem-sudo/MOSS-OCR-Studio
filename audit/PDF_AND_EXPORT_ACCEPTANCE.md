# PDF and Export Acceptance — MOSS OCR Studio 1.0.0

Date: 2026-12-31. Details from `audit/PDF_AND_EXPORT_TEST_REPORT.md`; summary of accepted evidence below.

## PDF processing (real WPF UI)

| Case | File | Engine | Result | Status |
|---|---|---|---|---|
| Native PDF text | `work/corpus/ar-text.pdf` (2 pages) | Native PDF text | 2/2 pages, 0 failed, 25.84 pages/s, whole-document aggregation | PASS |
| OCR on PDF | `work/corpus/ar-text.pdf` (2 pages) | PaddleOCR PP-OCRv5 Arabic | 2/2 pages, 0 failed, 0.81 pages/s | PASS |
| PDF render/navigation | same files | PDFium worker | page count 2, page navigation OK | PASS |

## Export (real Save dialogs, Arabic path with spaces: `work\اختبار التصدير\`)

| Format | File | Check | Status |
|---|---|---|---|
| TXT | `نتائج ar.txt` | content equals OCR output; UTF-8 Arabic intact | PASS |
| Markdown | `نتائج ar.md` | content equals OCR output | PASS |
| DOCX | `نتائج ar.docx` | valid OOXML ZIP, Arabic text present (python-docx parse, 304 chars) | PASS |

## PaddleOCR-VL finalization (this pass)

- Real WPF UI Document Parsing on `arabic.png`: PASS (page 1, 23.4 s, 6 regions, Engine: Ready).
- PaddleOCR-VL export of the parsed result was not re-exercised this pass; the workspace export handlers (TXT/Markdown/JSON with existence/non-empty checks) were verified in prior passes.

## Not accepted / blocked

- HTML table export: no HTML export entry exists in the current application → NOT IMPLEMENTED / NOT TESTED.
- Searchable PDF export (OCRgraft): runtime not installed → BLOCKED.
- 21-page PaddleOCR-VL academic PDF regression: NOT RE-RUN in this final pass (prior CHECKPOINT recorded results only).
- Multi-page cancellation/resume/failed-page recovery: UI controls exist; not exercised in this final pass.
