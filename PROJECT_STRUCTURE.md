# MDocr v1.0 — Project Structure

- `native-wpf/Moss.Native/` — WPF desktop UI (`MainWindow.xaml`, `MainWindow.xaml.cs`, `ModelManagerView.cs`, `RuntimeManagerView.cs`, `ModelRegistry.cs`, `NuqtaWorker.cs`, `WindowsOcr.cs`, `Assets/`).
- `src-tauri/` — Rust worker binary (`moss-ocr-studio.exe`) integrating `liteparse 2.23.3`, `ocria-nano`, `paddle`, `pdfium`, and `ort`.
- `installer/MOSS_OCR_Studio.iss` — Inno Setup 6 script for `MDocr-v1.0-Setup.exe`.
- `AGENTS.md`, `CHECKPOINT.md`, `FINAL_RELEASE_VERIFICATION.md`, `LICENSES.md` — Policies, state, and licensing.
