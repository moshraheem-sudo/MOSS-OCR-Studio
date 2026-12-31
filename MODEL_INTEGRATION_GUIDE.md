# MDocr v1.0 — Model & Runtime Integration Guide

- **OCRia-nano 1.5**: ONNX models under `data/models/ocria-nano/` (OpenRAIL-M license; commercial use <$2M revenue & <$2M funding; no competing OCR service).
- **PaddleOCR / Squiddle**: ONNX models under `data/models/paddle-ppocrv5-*` and `squiddle-ppocrv6-*`.
- **Nuqta 0.8B / 4B**: GGUF + mmproj under `data/models/nuqta-*`, requires `llama-server.exe` and `moss-benchmark.json` verification.
- **PaddleOCR-VL-1.8**: GGUF + mmproj + PP-DocLayoutV4 under `data/models/` with the embedded `paddle-vl-py312` runtime and `llama-server.exe`.
- **Waraqa / RapidOCR light engines**: ONNX models under `data/models/waraqa` and `data/models/rapidocr-ar`, with embedded Python runtimes under `data/runtimes/`.
- **Windows OCR**: Uses installed Windows language packs; no model files.
- **Native PDF text**: Built into the Rust worker with PDFium; no model files.
- **Runtime Downloads**: ONNX Runtime is SHA-256 verified before extraction. EasyOCR and Tesseract were removed as active integrations.
