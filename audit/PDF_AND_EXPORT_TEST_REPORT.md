# PDF and Export Test Report

Date: 2026-12-30. All tests performed through the real WPF UI (Research x64 build) with isolated DataRoots.

## PDF processing (verified)

| Case | File | Engine | Result |
|---|---|---|---|
| Native PDF text | `work/corpus/ar-text.pdf` (2 pages) | Native PDF text | 2/2 pages complete, failed 0, 25.84 pages/s, whole-document aggregation; output `work/accept-out/nativepdf_ar.txt`; CER 7.18% / WER 8.42% against both ground-truth pages |
| OCR on scanned/rendered PDF | `work/corpus/ar-text.pdf` (2 pages) | PaddleOCR PP-OCRv5 Arabic | 2/2 pages complete, failed 0, 0.81 pages/s, page status lines "page 1 / page 2"; output `work/accept-out/paddle_pdf_ar.txt`; CER 10.60% / WER 10.53% |
| PDF open, page count, render, page navigation | same files | PDFium worker | PASS (page count 2, page thumbnails and status "1 / 2", whole-document mode auto-selected) |

Evidence: `audit/logs/wpf-engine-accept.log`.

## Export (verified with real UI Save dialogs)

Tested with the Arabic path `work\اختبار التصدير\` and file names containing Arabic and a space (`نتائج ar.txt` etc.). Each output was reopened from disk and validated:

| Format | Path | Check | Result |
|---|---|---|---|
| TXT | `work\اختبار التصدير\نتائج ar.txt` | Exists, 560 bytes, 303 chars, content equals OCR output exactly | **PASS** |
| Markdown | `work\اختبار التصدير\نتائج ar.md` | Exists, 560 bytes, 303 chars, content equals OCR output exactly | **PASS** |
| DOCX (edited export) | `work\اختبار التصدير\نتائج ar.docx` | Exists, 2514 bytes, valid ZIP/OOXML header (`PK`) | **PASS** |

Evidence: `audit/logs/export-arabic-path.log` (log has the real Arabic path; console rendering is mojibake only).

Additional notes:
- Export entry points verified reachable via File menu: Save Results as TXT, Save Results as Markdown, Export Edited as DOCX (also Export Original as DOCX, Word/RTF, Searchable PDF via ocrgraft).
- Export success is only shown after the file exists; TXT/Markdown write the OCR output text directly. DOCX structurally validated (ZIP header + size) but not opened in Microsoft Word in this pass.
- Export button on main toolbar ("Export ▾" → Word/RTF, TXT, Markdown) opens the same handlers.

## Not tested

- HTML table export: no HTML export entry exists in the current UI/handlers (not a supported format); **NOT TESTED / not implemented**.
- Searchable PDF export (ocrgraft): optional runtime `data/runtimes/ocrgraft-py312` is not installed → **BLOCKED**.
- 21-page PaddleOCR-VL regression: PaddleOCR-VL model/runtime not installed in this session → **NOT RE-RUN** (blocked).
- Multi-page cancellation/resume/failed-page recovery: UI controls exist; not exercised in this pass.
- DOCX opened in Word: not done.

## Status

PDF (native text + OCR on 2-page document) and TXT/Markdown/DOCX export with Arabic paths/spaces: **PASS**.
Multi-page cancel/resume, OCRgraft, PaddleOCR-VL 21-page regression: **BLOCKED / NOT TESTED**.
