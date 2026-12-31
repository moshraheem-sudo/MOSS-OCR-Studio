# Build report

Windows development toolchain: PASS. Visual Studio Build Tools 2022 17.14.47 is installed with MSVC 14.44.35207 and Windows SDK 10.0.26100.0. `rustup` now defaults to `stable-x86_64-pc-windows-msvc`; `RUN_DEV.bat` initializes `VsDevCmd` and checks `link.exe` before launching the development build.

Rust worker: PASS. `cargo build --locked --target x86_64-pc-windows-msvc` and `cargo build --release --locked` succeeded. Release output: `src-tauri/target/release/moss-ocr-studio.exe`. Eight existing dead-code warnings remain.

WPF: PASS. `dotnet build native-wpf/Moss.Native/Moss.Native.csproj -c Release -p:Platform=x64 --no-restore` succeeded with 0 warnings and 0 errors.

Frontend: PASS. `npm ci` followed by `npm run build` succeeded. Vite now writes to the `dist-frontend` directory expected by `src-tauri/tauri.conf.json`.

Worker smoke checks: PASS for status, two-page PDF count and geometry, native PDF text extraction, PDF raster render, and PNG decode. Arabic OCRia model files and ONNX Runtime passed the worker integrity check; `prepare_model` and Arabic image inference succeeded on a generated sample. Model inference and UI features were not verified through the WPF controls.

Desktop launch: the workspace WPF executable launched and remained responsive. Its log records an `OpenPdf` worker-not-found failure at 14:29, before the Release worker was built; the missing file was at the expected `src-tauri/target/release` path and now exists. The accessibility bridge rejected the live window handle, so the PDF action could not be rerun through WPF after the fix. DOCX, RTF, TXT, Markdown export interaction, editor RTL behavior, text selection, and interactive page navigation remain untested. The installed OCRia model is disabled in the Release/Public WPF configuration by the existing licensing gate; OCR inference above was through the Rust worker.
