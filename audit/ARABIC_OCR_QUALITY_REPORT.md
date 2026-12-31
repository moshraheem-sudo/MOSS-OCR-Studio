# Arabic OCR Quality Report

## Status

NO ACCURACY MEASUREMENTS WERE PERFORMED IN THIS AUDIT.

Reason: No model files are installed. No OCR inference was executed. No CER/WER values can be reported.

## Test corpus available

The following test corpus files exist in work/corpus/ and work/corpus/regression/:
- ar-p1.png (Arabic page 1 from ar-scan.pdf)
- ar-scan.pdf, ar-text.pdf (Arabic scanned/searchable PDFs)
- en-p1.png, en-scan.pdf, en-text.pdf (English)
- mixed-win.png, mixed-scan.pdf, mixed-text.pdf (mixed Arabic/English)
- work/corpus/regression/: 18 images + PDFs covering 1-col, 2-col, 3-col, tables, diacritics, low-res, numeric scripts, multi-page

Ground truth: work/corpus/ground_truth.json exists.

## Previous measurements (from CHECKPOINT.md, not re-verified in this audit)

| Engine | Arabic CER | Notes |
|---|---|---|
| PaddleOCR-VL | Body CER 4.0% (2-col Arabic); full-page CER 25.19% (NOT met, target <10%) | Heading/footer misread by VLM; body paragraphs correct |
| Nuqta 0.8B | CER 1.3% / WER 1.5% | Per candidate entry; verified on Arabic/English/mixed |
| Waraqa | Not measured in this audit | Previous: ~2s per page, peak 590MB |
| RapidOCR | Not measured | — |
| PaddleOCR PP-OCRv5 | Not measured | — |
| OCRia-nano | Not measured | — |
| Windows OCR | Not measured | — |

## Recommendation

Install at least one model (Waraqa or RapidOCR recommended for lower resource cost) and run inference against work/corpus/ar-p1.png to establish baseline CER/WER before release.