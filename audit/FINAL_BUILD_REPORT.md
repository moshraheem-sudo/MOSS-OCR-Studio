# Final Build Report — MOSS OCR Studio 1.0.0 (Windows x64)

Date: 2026-12-31.

## Builds verified

| Component | Command / tool | Result |
|---|---|---|
| WPF Release x64 publish | `dotnet publish native-wpf/Moss.Native/Moss.Native.csproj -c Release -r win-x64 --self-contained false -o distribution/MOSS-OCR-Studio-1.0.0-Portable -m:1` | Success, 0 errors, 5 pre-existing unused-field warnings |
| Rust MSVC release worker | `x86_64-pc-windows-msvc`, `cargo build --release --locked` (rebuilt earlier; no Rust source newer than binary) | Success, 5 pre-existing warnings |
| Inno Setup 6.7.3 installer | `ISCC.exe installer/MOSS_OCR_Studio_Portable.iss` | Successful compile, 3.7 s |
| Portable ZIP | 7-Zip from stage with `SHA256SUMS.txt` (verified via `sha256sum -c`) | Created |

## Final artifacts (`dist/final/`)

| Artifact | Size (bytes) | SHA-256 |
|---|---|---|
| `MOSS-OCR-Studio-1.0.0-Setup.exe` | 20,118,204 | `d55ea0c248d2c85790757fb03ba99a5cf0993526dedbdb46b5a38bc17c5f8079` |
| `MOSS-OCR-Studio-1.0.0-Portable.zip` | 20,601,878 | `68154e027597ba312093de866b5449d43a32ef4424f82fd65dd7376046086f2b` |

Portable stage: `distribution/MOSS-OCR-Studio-1.0.0-Portable/` (published Dec 31 from Release build, includes fresh `Moss.Native.dll` `54e0aee5…`, PaddleVL workbench assets, LightOCR workers, Rust worker, `pdfium.dll`, `winocr.ps1`, WebView2 loader, resources, `README_AR.md`, `SHA256SUMS.txt`). No large OCR models or runtimes are bundled; they download on demand into the per-user DataRoot.

## Distribution tests (real, this pass)

Script `work/final_dist_test.ps1`, result `audit/logs/final-dist-test.json`:

- Setup EXE: silent install exit 0; `Moss.Native.exe`, `moss-ocr-studio.exe`, `pdfium.dll` present; launched with isolated DataRoot → process alive, window title `MOSS OCR Studio`; silent uninstall exit 0; application files removed; pre-existing user data preserved.
- Portable ZIP: extracted with 7-Zip into a path containing spaces and Arabic characters; `Moss.Native.exe` and `moss-ocr-studio.exe` present; launched from the extracted folder → process alive, window title `MOSS OCR Studio`; DataRoot created.

## Still not verified

- Clean Windows computer/VM acceptance (BLOCKED, no clean environment): `audit/CLEAN_WINDOWS_TEST_REPORT.md`, script `work/clean_windows_portability_test.ps1`.
- Installer requires the .NET 8 Desktop Runtime and WebView2 on the target machine (checked by the installer script).
