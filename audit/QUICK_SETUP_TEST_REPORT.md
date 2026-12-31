# Quick Setup Test Report

Date: 2026-12-30.

## Implemented this pass

Full unattended workflow: **System Check → hardware assessment → model recommendations → user approval → download → runtime installation → model verification → real OCR test → Ready → default engine → receipt**.

- `ModelManagerView.RunQuickSetupAsync(ids, token)` (in `ModelSetup.cs`) runs the same, integrity-checked install/verify path as the per-row Download button, sequentially, with per-model confirmation dialogs suppressed because approval already happened. Each model: missing file detection → pinned download (resume-safe, SHA-256 verified) → isolated runtime provisioning (embedded Python 3.12 for light engines, ONNX Runtime for Paddle profiles, llama.cpp for Nuqta) → verification (worker session load / real OCR inference) → Ready. Failures are isolated per model and reported; cancellation stops the queue and keeps valid files.
- Default engine chosen after the run from successful models in priority order: PaddleOCR Arabic → RapidOCR → Waraqa → Windows OCR ar/en → Nuqta 0.8B.
- Result receipt persisted to `<DataRoot>/quick-setup-receipt.json` with succeeded/failed/skipped models, storage totals, default engine, timestamps.
- Summary shown in the Model Manager message bar and in a result dialog: installed engines, failures, skipped, storage used, recommended default engine.
- `SystemCheckView` approval dialog now starts the automatic sequence directly (no manual Model Manager step). Individual model checkboxes + total download/disk size remain user-editable.
- Quick Setup awaits `MainWindow.ShowModelManager` callback and refreshes engine readiness after completion.

## Verified in the real WPF UI (Research x64 build)

| Test DataRoot | Selected model | Shown size | What happened | Result |
|---|---|---|---|---|
| `work/quick-rapid-datadir` (fresh) | Fast general (light) — RapidOCR | 12 MB download, 350 MB disk | Approval → runtime 445.6 MB + model 10.9 MB downloaded → SHA-256 verified → real inference passed (51 chars, 1.0 s, peak 315 MB) → Ready → default engine index 20 → receipt written | **PASS** |
| `work/quick-waraqa-datadir` (fresh) | Arabic Books (light) — Waraqa | 224 MB download, 650 MB disk | Approval → runtime 470.9 MB + model 213.7 MB downloaded → verified → real inference passed (55 chars, 1.5 s, peak 590 MB) → Ready → default engine index 19 → receipt written | **PASS** |
| `work/quick-setup-datadir` (Paddle pre-seeded) | PaddleOCR PP-OCRv5 Arabic | 13 MB download, 300 MB disk | Approval → ONNX Runtime + files verified → ONNX sessions loaded → real Arabic OCR passed (54 chars, 0.5 s) → default engine index 2 → receipt written | **PASS** |

Evidence: `audit/logs/quick-rapid-ui.log`, `audit/logs/quick-waraqa-ui.log`, `audit/logs/quick-setup-ui.log`, receipts in each DataRoot, screenshots `work/ui-shots/quick-rapid-result.png`, `work/ui-shots/quick-waraqa-result.png`, `work/ui-shots/quick-setup-result.png`.

Quick Setup recommendations observed on this PC (6 candidates): Windows OCR Arabic (0 MB), Windows OCR English (0 MB), RapidOCR (12 MB), PaddleOCR PP-OCRv5 Arabic (13 MB), Waraqa (224 MB), Nuqta 0.8B (729 MB). Nuqta 4B and PaddleOCR-VL are excluded by design.

## Not verified

- Multi-model queue in a single run (tests selected one model at a time to control download size).
- Cancel mid-download for Quick Setup specifically (Cancel button is wired to the same cancellation token used by per-model installs; per-model cancel was verified previously).
- Retry/restart recovery during a Quick Setup run (install path is resume-safe by design: existing valid files are skipped; not re-tested here).
- Quick Setup on low-RAM/disk-constrained hardware (compatibility filter logic exists; only this PC tested).

## Status

**PASS** for the complete automatic workflow (download → runtime → verify → real OCR → Ready → default engine → receipt) with real downloads of two lightweight models and an already-installed model. Multi-model batch run and cancellation are **PARTIAL / NOT TESTED** as noted above.
