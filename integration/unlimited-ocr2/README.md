# Unlimited-OCR 2 backend integration (MOSS OCR Studio)

Backend-only integration of Baidu Unlimited-OCR 2 into the WPF + Rust
architecture. No Tkinter UI is used; the Tkinter reference application is the
specification source only.

## Components
- `worker.py` - persistent GPU bridge (JSON-RPC over stdin/stdout). Loads the
  model once and keeps it loaded across chunked `infer_multi` calls.
- `model-manifest.json` - pinned file list (revision `main`) with LFS SHA-256
  values and the audited SHA-256 of `modeling_unlimitedocr.py`.
- `requirements.txt` - pinned Python dependencies for the isolated runtime.

## Trusted remote code audit
- `modeling_unlimitedocr.py` SHA-256:
  `f6df813cef23cc28b1daca40fd8cb20740d05a238e7b9dfa2334531fdcf39f1f`
- The WPF side must require the user to acknowledge this hash before loading
  with `trust_remote_code=True`. Do not execute unverified model code.

## GPU compatibility
- Requires an NVIDIA GPU with >= 10 GB VRAM (12 GB recommended) and CUDA.
- CPU inference is NOT supported by the upstream model (it calls `.cuda()`).
- Keep the engine optional; do not affect existing CPU OCR engines.

## Multi-page inference
- `infer` for single page (gundam mode by default).
- `infer_multi` for a chunk of pages; output contains one `<PAGE>` marker per
  input page, in order. Pass pages in page order to preserve context.
- Chunked processing must not reload the model between chunks.
- Validate page-marker count against the input page count after each run.

## Status
Scaffolded. Not verified: requires a complete model download (~6.7 GB), a
CUDA-capable Python 3.10 runtime with torch, and real inference on NVIDIA
hardware. Do not mark Ready until genuine inference succeeds.