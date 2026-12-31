# MDocr v1.0

Follow the user-provided project instructions. Do not use Git without explicit authorization. Record verified facts and unfinished work in CHECKPOINT.md.

## Application identity (MDocr v1.0)

- MDocr v1.0 is the official user-facing name. Keep the legacy `Moss.Native` executable filename, internal namespaces, storage paths, settings, model directories, and runtime paths compatible with existing installations. Use the supplied MDocr artwork for executable, window, tray/taskbar, and installer branding.
- Runtime Manager implementation is frozen pending the verification checklist in `CHECKPOINT.md`; branding work must not alter its installation logic or rebuild either runtime archive.

## Export scope (MDocr v1.0)

- The application exports edited text as DOCX, RTF, TXT, and Markdown. PDF export and printer-based PDF workflows are removed. Keep PDF import, rendering, navigation, and native text extraction available.

## Permanent model and distribution policy

- There is no fixed maximum model-weight size. Select models by measured OCR accuracy (CER/WER), page latency, peak RAM, reliability, language/layout support, license, and compatibility with the user's hardware. A larger model may be offered as an optional specialist profile when measured gains justify its resource cost.
- Never include model weights, optional heavyweight inference runtimes, development caches, or personal data in a published application. The base application must remain lightweight, portable, and useful without optional models.
- Download every model and optional runtime separately through Model Manager, only after a clear per-install user confirmation that shows the complete download size, mandatory companion files, published RAM needs, and hardware/runtime compatibility. Keep model/runtime licenses and provenance with their installed files.
- Never report a model Ready or allow Set Default based only on installed files. Require successful local inference plus recorded MOSS benchmark evidence for accuracy (CER/WER), cold/warm latency, peak memory, and stability on the same Arabic, English, and mixed-document corpus. Mark unmeasured profiles Experimental/Verification Required and keep them out of automatic selection.
- Load one neural OCR engine at a time, lazily, reuse its session across pages, and release it when switching engines. Preserve progressive page-by-page extraction and all Safe Mode resource limits. Do not download, initialize, or benchmark models during a blocked Safe Mode recovery gate.
- Runtime and model downloads must be cancellable, resumable where supported, integrity-checked against publisher-pinned digests, and staged so a failed download cannot replace a working installation. Never bundle the downloaded runtime into the base publish output.

## Permanent runtime installation and distribution policy (Research)\r\n\r\n- Keep optional model weights and heavyweight runtimes outside the base application. Install only the selected engine dependencies under per-user application storage.\r\n- Preserve shared ONNX Runtime for OCRia-nano and PaddleOCR. Never remove dependencies still used by retained engines.\r\n- Downloads must remain cancellable, resumable where supported, integrity-checked, and staged so failures do not replace working installations.\r\n
