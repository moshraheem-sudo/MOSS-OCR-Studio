# Model Source and License Audit

## Summary

All model weights are excluded from the base application per permanent distribution policy. Models are downloaded separately through Model Manager after user confirmation.

## License categories

| License | Engines | Notes |
|---|---|---|
| Apache-2.0 | PaddleOCR, Squiddle, Nuqta, Waraqa, RapidOCR, PaddleOCR-VL | Permissive; redistribution allowed with attribution |
| Modified OpenRAIL-M | OCRia-nano 1.5 | Research purposes only; excluded from Public Edition |
| Windows (OS) | Windows OCR | Requires Windows language pack; OS-managed |
| BSD-3-Clause | PDFium (Native PDF text) | Bundled with Rust worker |
| MIT | llama.cpp runtime | Optional; installed separately |

## Model sources and revisions

| Engine | Source | Revision | Model files | SHA-256 status |
|---|---|---|---|---|
| OCRia-nano 1.5 | HuggingFace llamaindex/OCRia-nano | v1.5.0 | 60,279,839 bytes model + 17,253,728 runtime | Pinned per file in liteparse OCRIA_NANO_FILES |
| PaddleOCR PP-OCRv5 Arabic | Publisher-pinned (paddle.rs) | Pinned in src-tauri/src/paddle.rs | det.onnx, det.yml, rec.onnx, rec.yml, rec_dict.txt | Size + SHA-256 + YAML/dict checks in Rust worker |
| Squiddle Tiny/Small/Medium | Publisher LFS | Pinned in src-tauri/src/paddle.rs | rec.yml, dict.txt, rec.onnx | SHA-256 pinned (rec.yml/dict.txt pinned 2026-12-29; rec.onnx LFS hash) |
| Nuqta 0.8B/4B | HuggingFace | Pinned URLs in ModelManagerView.Files | GGUF model + mmproj | SHA-256 pinned (NuqtaModelSha256 etc.) |
| PaddleOCR-VL-1.8 | HuggingFace PaddlePaddle | Pinned revision 160d75a | GGUF (935MB) + mmproj (882MB) + PP-DocLayoutV4 | SHA-256 pinned per file |
| Waraqa | ieasybooks-org/waraqa | 6b7b57c6ce46d284612b5995106e5c7d3964c816 | 6 ONNX files (~224MB total) | SHA-256 pinned per file |
| RapidOCR | monkt/paddleocr-onnx | 7b02d0a30a07ba2b92ad1ff5a8941ae2c633de65 | 5 files (~11.4MB) | SHA-256 pinned per file |

## Key licensing findings

1. OCRia-nano 1.5 uses Modified OpenRAIL-M (research only). Download is disabled in Public Edition (RESEARCH_EDITION guard). This is by design.
2. Kraken Arabic historical manuscripts model uses CC-BY-NC-SA-4.0 (non-commercial/share-alike). Excluded from distributable catalog.
3. ocrs (robertknight) weights use CC-BY-SA-4.0 (ShareAlike). Excluded due to license terms and Latin-only scope.
4. All other active engines use Apache-2.0, which permits redistribution with attribution.

## Candidate models (not operational)

14 candidate entries in ModelRegistry.Candidates() are transparency-only. None are selectable. Includes deferred/redundant/excluded models with various licenses. See ENGINE_INVENTORY.md for details.

## Unlimited-OCR 2

- Trusted remote code audit: modeling_unlimitedocr.py SHA-256 = f6df813cef23cc28b1daca40fd8cb20740d05a238e7b9dfa2334531fdcf39f1f
- Model: ~6.7 GB total, 19 pinned files, revision "main"
- License: not explicitly stated in manifest; requires review before distribution
- Status: EXPERIMENTAL, disabled, scaffold only