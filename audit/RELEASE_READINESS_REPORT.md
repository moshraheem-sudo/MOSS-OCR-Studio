# Release Readiness Report — MOSS OCR Studio 1.0.0

Date: 2026-12-31 (final acceptance closure).

## Final artifacts (current, verified)

| Artifact | Bytes | SHA-256 |
|---|---:|---|
| `dist/final/MOSS-OCR-Studio-1.0.0-Setup.exe` | 20,123,098 | `87bc6941ef77557f78f075da534d022ac1c6371d77cbc7af126e80ca717245de` |
| `dist/final/MOSS-OCR-Studio-1.0.0-Portable.zip` | 20,127,229 | `253957451fd8901bc3542e2626d3af60fbbf1eb28e29bc56937c246cba0d5ffa` |

- Portable stage `distribution/MOSS-OCR-Studio-1.0.0-Portable`: 109 entries in `SHA256SUMS.txt`; `sha256sum -c` exit 0. Stage contains `LICENSES.md` and `THIRD_PARTY_NOTICES.md`; no `.pdb`, `__pycache__` or `.pyc`.
- App binaries used by the tests match the stage: `Moss.Native.exe` `a109228120b3120fc1cea001910574cf47522301106ce41a18af2fe4f63b4196`, `Moss.Native.dll` `37203275f1f03cc5ed4281d2c577e9a81c91621f896ac2bc806b87cd2f487b61`.
- Distribution test rerun on these artifacts (`work/final_dist_test.ps1`, result `audit/logs/final-dist-test.json`): Setup silent install exit 0, launch title `MOSS OCR Studio`, uninstall exit 0, app removed, default DataRoot models preserved; Portable extracted into a path with Arabic characters and spaces, launched with title `MOSS OCR Studio`, manifest present. All checks true. `setupStatusLine`/`portableStatusLine` were empty in the capture (existing harness limitation, not a failed check).

## Rebuild record (only for reproducible defects)

1. **Reproducible functional defect — Quick Setup runtime install:** immediately after the staged `python.exe` exited, `Directory.Move` failed with `Access to the path '...\.ro-rd-<id>' is denied`. Reproduced in the standalone provisioning harness; a short retry succeeded. Fixed with `MoveDirectoryWithRetry` (30 attempts × 100 ms, catching `IOException` and `UnauthorizedAccessException`) in `native-wpf/Moss.Native/RapidOcrRuntimeProvisioner.cs`, `LightRuntimeProvisioner.cs`, and `PaddleVlRuntimeProvisioner.cs`.
2. **Packaging defect — missing notices:** the stage/Portable ZIP lacked `LICENSES.md` and `THIRD_PARTY_NOTICES.md` although the README referenced them; both added to the stage.
3. Rebuild: WPF Release x64 and Research x64 builds completed with 0 errors (5/1 pre-existing warnings). Stage republished clean, checksums regenerated (109 entries), Portable ZIP and Setup EXE rebuilt, and distribution tests rerun on the rebuilt artifacts. App binaries were unchanged by the notice-only republish.

## 1. PaddleOCR-VL 21-page real Document Parsing — PASS

- PDF: `work/academic-21pages.pdf`, SHA-256 `3a1d3370fe016694994724e495abd20f12f686ca187ca6035b76cdd7e32fdd6a` (21 pages, scanned academic paper).
- Engine: PaddleOCR-VL 1.8 Document Parsing (PP-DocLayoutV4 + llama.cpp CPU); logs record per-page `Document Parsing (PP-DocLayoutV4)` inference. No Native PDF Text extraction was substituted.
- Evidence: `work/pvl-multipage-final.log`, `work/pvl-multipage-partial-4pages.log`, `work/pvl-checkpoint-after-cancel.json`, `work/pvl-checkpoint-4pages.json`, `work/pvl-checkpoint-final.json`, `work/closure-datadir/logs/app-errors.log`, `work/multipage-whole-ui-final.txt`, `audit/logs/final-pvl-export-validation.json`.
- Checkpoint/resume/cancel:
  - Run 1 completed page 1, then cancelled: `Cancelled · 1/21 page(s) completed · 0 failed`; checkpoint `state=cancelled`, done=1, PageCount=21.
  - Fresh app restart recovered the checkpoint (`Checkpoint recovered for academic-21pages.pdf: 1 of 21 page(s) completed…`) and resumed.
  - Earlier attempts reached 4, 6 and 7 pages while other user applications reduced free RAM/commit. A low-memory prompt choice (ctx 2048, batch 128/64) let page 7 run. After other applications released memory, the final run resumed from 7/21 at 10:27 and completed pages 8–21 at 10:44 (one attempt, 1014.3 s).
- Final checkpoint: `state=completed`, `PageCount=21`, `DONE=21`, `FAILED=0`, page keys exactly `1..21`, all 21 pages have non-empty text; 304 regions total (min 8/page). Total page inference 1597.4 s, average 76.1 s/page across all runs.
- Fresh app restart with the completed checkpoint: `Checkpoint recovered for academic-21pages.pdf: 21 of 21 page(s) completed…`.
- Whole-document UI result: length 79,399 chars; separators `--- Page N ---` 21 in exact order 1..21; 0 `(FAILED)` markers.
- Full-document exports (Arabic folder `work/تصدير بادل النهائي`, file base `نتيجة المستند الكامل`, including spaces):
  - JSON 473,334 B `3679c457af9971ee102bc6368262e132cf1a5917d518b9af47132398b54f343d`: valid JSON, `page_count=21`, `state=completed`, `completed_pages=21`, `failed_pages=[]`, 21 pages in order 1..21, all status done, all text non-empty, page texts equal checkpoint, 304 regions.
  - Markdown 78,617 B `5e6c7600e10af4b19749cb14b05f6e584cf0e1dddc79b24bc019abe55e5eb203`: header + 21 ordered separators, 0 failed markers.
  - TXT 78,611 B `9d7cabf5053c7d130faf275fae403d25fe068ec5e7eafff63dd18a03935703d6`: 21 ordered separators, 0 failed markers.
- Note: the scanned PDF is English-language; Arabic-character count in these PVL exports is 0. Arabic paths/names are verified for all three exports; the OCR content language is separate from the folder/file name test.

## 2. Quick Setup — PASS (one minor cancellation-phase gap listed below)

- Script/evidence: `work/final_quick_setup_test.ps1`, `work/final-quick-setup.log`, `work/quick-cancel-receipt.json`, `work/quick-retry-receipt.json`, DataRoot `work/quick-final-datadir`, OCR outputs `work/accept-out/final-quick-paddle-ar.txt`, `work/accept-out/final-quick-rapidocr-ar.txt`.
- Approved batch included PaddleOCR PP-OCRv5 Arabic and Fast general (light) RapidOCR.
- Cancellation: approval clicked; cancel clicked at `Step 2/5 · Downloading embedded Python 3.12.16 (45.4 MiB)…`. Receipt: `Cancelled=true`, `Succeeded=[]`, `Failed=[]`, `Skipped=[rapidocr: Cancelled by user.]`, `DefaultEngineName="not changed"`; no models directory created; partial downloads directory existed empty.
- Retry after app restart: approval clicked; runtime extracted and pinned packages installed; receipt `Cancelled=false`, `DefaultEngineIndex=2`, `Succeeded=[rapidocr, paddle]`, `Failed=[]`, `Skipped=[]`; default engine `PaddleOCR PP-OCRv5 Arabic`; model 24,247,510 B + runtime 484,520,855 B.
- Restart persistence: `ModelStatus_paddle=Ready`, `ModelStatus_rapidocr=Ready`, `ui-settings.json={"default_engine":2}`, model manifest present.
- Independent real OCR (`work/final_engines_ocr_test.ps1`, `work/final-engines-ocr.log`):
  - PaddleOCR PP-OCRv5 Arabic: 303 chars, 257 Arabic, 3.38 s; CER 0.0, WER 0.0 against `/tmp/gt_p1.json`.
  - RapidOCR Fast general (light): 303 chars, 257 Arabic, 2.83 s; CER 0.0, WER 0.0.
- Gap: cancellation was exercised during the runtime download step (Step 2/5), which aborts before extraction and package installation. Cancellation during the later extraction/wheel-install sub-step was not separately captured in this pass.

## 3. Export — PASS

- Main UI export (`work/final_export_test.ps1`, `work/final-export.log`, validation `audit/logs/final-export-validation.json`): Arabic folder `work/اختبار التصدير النهائي`, files `نتيجة عربي نهائي.txt`, `.md`, `.docx` and `نتيجة عربي نهائي original.docx` (Arabic names and spaces).
  - TXT and Markdown: 560 B, 303 chars, 257 Arabic, content matches base text.
  - Both DOCX: 2,514 B, 6 ZIP entries, valid `word/document.xml`, 973 text chars, 257 Arabic; both edited and original exports opened and parsed.
- PaddleOCR-VL full-document exports: JSON, Markdown, TXT in Arabic folder `work/تصدير بادل النهائي`, base `نتيجة المستند الكامل`; all opened and validated as described in section 1.
- HTML table export is not implemented in the app; the requested export formats (TXT, Markdown, JSON, DOCX where supported) are covered.

## 4. OCRia license review — PASS (review of actual installed license)

- Actual file: `work/closure-datadir/models/ocria-nano/LICENSE`, SHA-256 `f1cee1fc810a9ba0553df347ca1238eb43efb4c9c87f590a8b17a06af6dcfd46` (OCRia-nano-1 Model License, Modified OpenRAIL-M, LlamaIndex).
- Redistribution conditions found in the text: Section III §4 allows reproduction/Distribution only if use-based restrictions (Attachment A) are included as enforceable terms, a copy of the License is given, modified files are marked, and notices are retained; §7 attribution/link; §8 Share-a-Like requires the same license for copies/derivatives.
- Use restrictions in Attachment A: commercial use is prohibited above $2M prior-year gross revenue or $2M total funding, except personal/Research Purposes; use/reproduction/modification/Distribution of the Licensed Materials or Output as part of a Competing Service is prohibited regardless of revenue/funding, except Research Purposes. Definitions include hosted/API access as Distribution; Competing Service covers products/services offering document parsing, OCR, or extraction of text/tables/charts/fields; Output includes transcriptions/layout boxes.
- Attachment B third-party notice: model is run by LiteParse (Apache-2.0) and ONNX Runtime (MIT) or tract (Apache-2.0/MIT); those components are not part of the Model and keep their own licenses; licensing inquiries: https://www.llamaindex.ai/contact.
- Application behavior: Public/Release does not bundle OCRia weights and disables download/verify/Set Default/selection (`LicenseRestricted`, “Research edition only”). Research edition downloads pinned official files from `https://huggingface.co/llamaindex/OCRia-nano/resolve/v1.5.0/` through Model Manager with size/SHA-256 checks into the user's DataRoot and keeps the official `LICENSE`. The app does not host or redistribute weights; downloading official files on demand does not remove or bypass the license restrictions above.
- Notices preserved: `LICENSE_AUDIT.md`, `MODEL_LICENSES.json`, `LICENSES.md`, `THIRD_PARTY_NOTICES.md`; PaddleVL and vendor licenses are in the stage; `LICENSES.md` and `THIRD_PARTY_NOTICES.md` now ship in both Setup and Portable ZIP. This report records the license text and app behavior only and makes no legal conclusions beyond that text.

## 5. Clean Windows acceptance — BLOCKED

- No clean Windows 10/11 VM or second computer is available in this environment.
- Setup EXE and Portable ZIP were tested only on this development machine with the distribution harness results in `audit/logs/final-dist-test.json`; the procedure for a clean machine is `work/clean_windows_portability_test.ps1`.
- Required clean-machine steps not executed: System Check, Quick Setup, Arabic OCR, PDF processing, export and restart on a clean OS; separate Portable ZIP test on a clean machine.

## Remaining blockers and open gaps

1. **BLOCKED — clean Windows computer/VM acceptance** (mandatory; no clean environment available).
2. Quick Setup cancellation during the later extraction/wheel-installation sub-step was not separately exercised (download-step cancellation passed).
3. OCRgraft optional searchable-PDF runtime not installed/tested; HTML table export not implemented; System Check Save-report button and low-RAM/no-GPU hardware classes not re-exercised in this closure pass.

## Verdict

**CONDITIONALLY READY.** All executable acceptance tests on this machine passed on the current rebuilt artifacts: PaddleOCR-VL 21/21 pages, Quick Setup batch/cancel/retry/restart, independent real OCR for each model, TXT/Markdown/JSON/DOCX exports with Arabic names and spaces, license review, artifact checksums and distribution tests. The mandatory clean Windows 10/11 machine/VM test remains **BLOCKED** (no clean environment), so full READY FOR RELEASE cannot be claimed. Close the blocker by running `work/clean_windows_portability_test.ps1` on a clean Windows 10/11 VM or another computer with the current Setup EXE and Portable ZIP; re-run on the same final hashes only.
