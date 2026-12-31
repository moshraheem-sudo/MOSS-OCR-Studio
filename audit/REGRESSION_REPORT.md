# Regression Report

## Automated tests executed

| Test | Result | Notes |
|---|---|---|
| Rust MSVC build (cargo build --release --locked) | PASS | 5 pre-existing dead-code warnings |
| WPF Release x64 publish (dotnet build) | PASS | 0 errors; minor unused-field warnings |
| .NET TextTest | PASS | Previous session |
| .NET ArabicTextPostProcessorTest (9 cases) | PASS | Previous session |
| .NET FormulaModeGuardTest (4 cases) | PASS | Previous session |
| SAFE_TEST L1 (bench_engines.py + UI smoke) | PASS | Previous session |
| SAFE_BUILD.ps1 | PASS | Staged distribution/win-x64-next |

## Tests NOT executed

- SAFE_TEST L2-L5 (require model files)
- Full 21-page PDF regression
- UI automation scripts (exist in work/ but not re-run)
- Python tests in work/tests/ (test_table_quality.py, test_footer_quality.py, test_reading_order.py) — not re-run in this audit

## Regression risks identified

1. EngineIndex collision: PaddleVL (19) and Waraqa (19) share the same index. No runtime impact (PaddleVL uses separate workspace) but code clarity issue.
2. EasyOCR/Tesseract removal: verified absent from active code. Engine slots 7-12 reserved.
3. Unlimited-OCR 2 scaffold: status helper only; not in Model Manager. No regression risk.
4. OCRia download disabled in Public Edition by design (RESEARCH_EDITION guard).

## Build warnings

- Rust: 5 pre-existing dead-code warnings in paddle.rs
- WPF: unused MainWindow fields and _nextAppendPage