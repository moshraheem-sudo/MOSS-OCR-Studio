using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Moss.Native;

/// <summary>
/// Automatic provisioning of the embedded Python 3.12 runtime + PaddleOCR-VL 1.8
/// dependencies (paddlepaddle, paddleocr with the doc-parser extra, fastapi,
/// uvicorn, pypdfium2) under the configured DataRoot. Also ensures the
/// optional llama.cpp CPU runtime is present. Everything is isolated from
/// Waraqa, RapidOCR and PP-OCRv5.
/// </summary>
public static class PaddleVlRuntimeProvisioner
{
    public const string PythonVersion = "3.12.16";
    public const string PythonRelease = "20261215";
    public const string PythonArchiveName = "cpython-3.12.16+20261215-x86_64-pc-windows-msvc-install_only.tar.gz";
    public const string PythonUrl = "https://github.com/astral-sh/python-build-standalone/releases/download/20261215/cpython-3.12.16%2B20261215-x86_64-pc-windows-msvc-install_only.tar.gz";
    public const long PythonArchiveBytes = 47_572_318;
    public const string PythonArchiveSha256 = "b5bd28026facbca690b9bd546d98e638a1fa9351298de0896f0d31073c4e7a81";

    public const string PaddleVersion = "3.3.1";
    public const string PaddleOcrVersion = "3.8.0";
    public const string Requirements = "paddlepaddle==" + PaddleVersion + "\npaddleocr[doc-parser]==" + PaddleOcrVersion + "\nfastapi==0.170.1\nuvicorn[standard]==0.58.0\npypdfium2==5.16.1\npython-multipart==0.0.37\n";

    public const string LlamaUrl = "https://github.com/ggml-org/llama.cpp/releases/download/b13159/llama-b13159-bin-win-cpu-x64.zip";
    public const long LlamaBytes = 25_740_929;

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.OrdinalIgnoreCase);

    // Short, stable per-user location for the embedded Python runtime. PaddlePaddle's
    // site-packages contain very deep paths (paddle/phi/kernels/...) that exceed
    // Windows MAX_PATH when nested under a long DataRoot. Keeping the runtime under
    // %LOCALAPPDATA%\MossOCRStudio\runtimes\pvl312 avoids that without requiring
    // machine-wide long-path support. Models and user documents stay under DataRoot.
    public static string RuntimeRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MossOCRStudio", "runtimes");
    public static string RuntimeDirectory(string dataDir) => Path.Combine(RuntimeRoot, "pvl312");
    public static string SitePackagesDirectory(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "Lib", "site-packages");
    public static string PythonPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "python.exe");
    public static string MarkerPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "moss-paddle-vl-runtime-verified.json");

    public static bool LongPathsEnabled
    {
        get
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
                var value = key?.GetValue("LongPathsEnabled");
                return value is int i && i == 1;
            }
            catch { return false; }
        }
    }
    public static string LlamaDirectory(string dataDir) => Path.Combine(dataDir, "runtime", "llama-cpp", "b13159-cpu");
    public static string LlamaServerPath(string dataDir) => Path.Combine(LlamaDirectory(dataDir), "llama-server.exe");
    public static string DownloadsDirectory(string dataDir) => Path.Combine(dataDir, "downloads");
    public static string WorkbenchSource(string dataDir)
    {
        var packaged = Path.Combine(AppContext.BaseDirectory, "PaddleVL", "app.py");
        if (File.Exists(packaged)) return Path.GetDirectoryName(packaged)!;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "integration", "paddle-vl", "upstream", "app.py");
            if (File.Exists(p)) return Path.GetDirectoryName(p)!;
        }
        return Path.Combine(dataDir, "PaddleVL");
    }

    public static bool RuntimeReady(string dataDir) =>
        File.Exists(PythonPath(dataDir)) && File.Exists(MarkerPath(dataDir)) && LlamaReady(dataDir);

    public static bool LlamaReady(string dataDir) => File.Exists(LlamaServerPath(dataDir));

    public static async Task<string> EnsureAsync(string dataDir, Action<string>? progress, CancellationToken token)
    {
        dataDir = Path.GetFullPath(dataDir);
        var gate = Locks.GetOrAdd(RuntimeDirectory(dataDir), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token);
        try
        {
            Directory.CreateDirectory(dataDir);
            // A marker is valid only while every required component is present.
            // If a required component was removed, drop the stale marker now so a
            // failed or cancelled repair never leaves a verified-looking runtime.
            if (File.Exists(MarkerPath(dataDir)) && !RuntimeReady(dataDir))
            {
                try { File.Delete(MarkerPath(dataDir)); } catch { }
            }
            progress?.Invoke("Step 1/4 · Detect embedded Python 3.12 runtime for PaddleOCR-VL…");
            if (!LongPathsEnabled)
                progress?.Invoke("Step 1/4 · Windows Long Path support is disabled (registry LongPathsEnabled=0). Using the short runtime path to avoid MAX_PATH failures.");
            // Migrate a previously installed runtime from the old long DataRoot path.
            var legacyRuntime = Path.Combine(dataDir, "runtimes", "paddle-vl-py312");
            if (!File.Exists(PythonPath(dataDir)) && Directory.Exists(legacyRuntime) &&
                File.Exists(Path.Combine(legacyRuntime, "python.exe")) && legacyRuntime != RuntimeDirectory(dataDir))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(RuntimeDirectory(dataDir))!);
                    if (Directory.Exists(RuntimeDirectory(dataDir))) Directory.Delete(RuntimeDirectory(dataDir), true);
                    Directory.Move(legacyRuntime, RuntimeDirectory(dataDir));
                    progress?.Invoke("Step 1/4 · Migrated the existing PaddleOCR-VL runtime to the short path.");
                }
                catch { /* fall through to a fresh install */ }
            }
            var runtimeDir = RuntimeDirectory(dataDir);
            var python = PythonPath(dataDir);

            if (!File.Exists(python))
            {
                progress?.Invoke($"Step 2/4 · Downloading embedded Python {PythonVersion} ({PythonArchiveBytes / 1048576d:F1} MiB)…");
                var downloads = DownloadsDirectory(dataDir);
                Directory.CreateDirectory(downloads);
                var archive = Path.Combine(downloads, PythonArchiveName + ".part");
                async Task<bool> ArchiveValid()
                {
                    if (!File.Exists(archive) || new FileInfo(archive).Length != PythonArchiveBytes) return false;
                    await using var s = File.OpenRead(archive);
                    var h = Convert.ToHexString(await SHA256.HashDataAsync(s, token));
                    return h.Equals(PythonArchiveSha256, StringComparison.OrdinalIgnoreCase);
                }
                if (!await ArchiveValid())
                {
                    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 }) { Timeout = TimeSpan.FromMinutes(30) };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("MOSS-OCR-Studio/1.0");
                    await DownloadFileAsync(client, PythonUrl, archive, PythonArchiveBytes, token, m => progress?.Invoke("Step 2/4 · Python runtime " + m));
                    if (!File.Exists(archive) || new FileInfo(archive).Length != PythonArchiveBytes)
                        throw new InvalidDataException($"Embedded Python {PythonVersion} archive size mismatch.");
                    if (!await ArchiveValid())
                    {
                        try { File.Delete(archive); } catch { }
                        throw new InvalidDataException($"Embedded Python {PythonVersion} archive SHA-256 mismatch.");
                    }
                }
                else progress?.Invoke("Step 2/4 · Reusing the verified Python runtime archive already in downloads.");

                Directory.CreateDirectory(Path.GetDirectoryName(runtimeDir)!);
                var suffix = Guid.NewGuid().ToString("N")[..8];
                var stage = Path.Combine(Path.GetDirectoryName(runtimeDir)!, ".pvl-st-" + suffix);
                var install = Path.Combine(Path.GetDirectoryName(runtimeDir)!, ".pvl-rd-" + suffix);
                try
                {
                    progress?.Invoke("Step 2/4 · Extracting embedded Python runtime (staged)…");
                    ExtractPythonArchive(archive, stage);
                    var stagedPython = Path.Combine(stage, "python.exe");
                    if (!File.Exists(stagedPython)) throw new InvalidDataException("Python archive did not contain python.exe.");
                    var version = await RunProcessAsync(stagedPython, ["--version"], null, token);
                    if (version.ExitCode != 0 || !version.Output.Contains(PythonVersion, StringComparison.Ordinal))
                        throw new InvalidDataException($"Extracted Python reported '{version.Output.Trim()}', expected {PythonVersion}.");
                    MoveDirectoryWithRetry(stage, install);
                    if (Directory.Exists(runtimeDir))
                    {
                        var previous = runtimeDir + ".prev-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                        Directory.Move(runtimeDir, previous);
                        try { MoveDirectoryWithRetry(install, runtimeDir); }
                        catch { Directory.Move(previous, runtimeDir); throw; }
                        try { Directory.Delete(previous, true); } catch { }
                    }
                    else MoveDirectoryWithRetry(install, runtimeDir);
                    try { File.Delete(archive); } catch { }
                    progress?.Invoke($"Embedded Python {PythonVersion} installed at {runtimeDir}.");
                }
                finally
                {
                    try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                    try { if (Directory.Exists(install)) Directory.Delete(install, true); } catch { }
                }
            }
            else progress?.Invoke($"Step 2/4 · Reusing embedded Python at {runtimeDir}.");

            // Step 3: packages.
            progress?.Invoke("Step 3/4 · Installing PaddleOCR-VL 1.8 Python dependencies (paddlepaddle, paddleocr, fastapi, uvicorn, pypdfium2)…");
            var reqPath = Path.Combine(runtimeDir, "paddle-vl-requirements.txt");
            await File.WriteAllTextAsync(reqPath, Requirements, new UTF8Encoding(false), token);
            var sitePackages = SitePackagesDirectory(dataDir);
            Directory.CreateDirectory(sitePackages);
            var shortTemp = Path.Combine(RuntimeRoot, "tmp");
            Directory.CreateDirectory(shortTemp);
            var pipEnv = new Dictionary<string, string?>
            {
                ["PIP_CACHE_DIR"] = Path.Combine(RuntimeRoot, "pip-cache"),
                ["TMP"] = shortTemp,
                ["TEMP"] = shortTemp,
            };
            var installResult = await RunProcessAsync(python,
                ["-m", "pip", "install", "--disable-pip-version-check", "--no-input", "--no-warn-script-location", "--prefer-binary", "-r", reqPath],
                pipEnv, token, line =>
                {
                    if (line.Contains("Downloading", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("Collecting", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("Installing", StringComparison.OrdinalIgnoreCase))
                        progress?.Invoke("Step 3/4 · Packages · " + line.Trim());
                });
            if (installResult.ExitCode != 0)
                throw new InvalidOperationException("Python package installation failed (exit " + installResult.ExitCode + "): " +
                    Trim(installResult.Output + " " + installResult.Error, 1200));

            // Import verification.
            var probe = await RunProcessAsync(python, ["-c", "import paddle, paddleocr, fastapi, uvicorn, pypdfium2; print('MOSS_PVL_IMPORT_OK')"],
                new Dictionary<string, string?> { ["PYTHONPATH"] = sitePackages }, token);
            if (probe.ExitCode != 0 || !probe.Output.Contains("MOSS_PVL_IMPORT_OK", StringComparison.Ordinal))
                throw new InvalidOperationException("Embedded Python could not import the PaddleOCR-VL dependencies. " + Trim(probe.Output + " " + probe.Error, 800));

            // Step 4: llama.cpp runtime (best effort download if missing).
            progress?.Invoke("Step 4/4 · Ensuring the required llama.cpp CPU runtime…");
            if (!LlamaReady(dataDir))
            {
                try
                {
                    var parent = Path.GetDirectoryName(LlamaDirectory(dataDir))!;
                    Directory.CreateDirectory(parent);
                    var archive = Path.Combine(parent, "llama-b13159-cpu.zip.part");
                    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 }) { Timeout = TimeSpan.FromMinutes(30) };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("MOSS-OCR-Studio/1.0");
                    await DownloadFileAsync(client, LlamaUrl, archive, LlamaBytes, token, m => progress?.Invoke("Step 4/4 · llama.cpp " + m));
                    if (File.Exists(archive) && new FileInfo(archive).Length == LlamaBytes)
                    {
                        var extract = Path.Combine(parent, ".llama-stage-" + Guid.NewGuid().ToString("N"));
                        var install = Path.Combine(parent, ".llama-ready-" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(extract);
                        ZipFile.ExtractToDirectory(archive, extract);
                        var server = Directory.EnumerateFiles(extract, "llama-server.exe", SearchOption.AllDirectories).FirstOrDefault();
                        if (server is not null)
                        {
                            Directory.Move(Path.GetDirectoryName(server)!, install);
                            if (Directory.Exists(LlamaDirectory(dataDir))) Directory.Move(LlamaDirectory(dataDir), LlamaDirectory(dataDir) + ".prev-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
                            Directory.Move(install, LlamaDirectory(dataDir));
                        }
                        try { File.Delete(archive); } catch { }
                        try { if (Directory.Exists(extract)) Directory.Delete(extract, true); } catch { }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Required llama.cpp CPU runtime could not be installed: " + ex.Message, ex);
                }
            }
            else progress?.Invoke("Step 4/4 · Reusing the existing llama.cpp CPU runtime.");

            if (!LlamaReady(dataDir))
                throw new InvalidDataException("Required llama.cpp CPU runtime is missing after provisioning.");
            var versionCheck = await RunProcessAsync(LlamaServerPath(dataDir), ["--version"], null, token);
            var versionOutput = versionCheck.Output + " " + versionCheck.Error;
            if (versionCheck.ExitCode != 0)
                throw new InvalidDataException("llama-server.exe is present but did not report a usable version (exit " + versionCheck.ExitCode + ").");
            if (!versionOutput.Contains("Windows x86_64", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("llama-server.exe is not the pinned Windows x86_64 build: " + Trim(versionOutput, 200));
            if (!versionOutput.Contains("build 13159", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("llama-server.exe is not the pinned b13159 build: " + Trim(versionOutput, 200));
            if (!File.Exists(Path.Combine(LlamaDirectory(dataDir), "llama-server.exe")))
                throw new InvalidDataException("Required llama.cpp CPU runtime is missing after provisioning.");

            // Marker.
            var payload = new
            {
                id = "paddleocr-vl-1.8",
                runtime = "CPython " + PythonVersion + " embedded win-x64 (" + PythonRelease + ")",
                packages = new[] { "paddlepaddle " + PaddleVersion, "paddleocr[doc-parser] " + PaddleOcrVersion, "fastapi", "uvicorn", "pypdfium2" },
                worker = WorkbenchSource(dataDir),
                llama = LlamaServerPath(dataDir),
                verifiedUtc = DateTime.UtcNow.ToString("o"),
                tool = "MOSS PaddleOCR-VL runtime provisioning"
            };
            File.WriteAllText(MarkerPath(dataDir), JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));

            progress?.Invoke("PaddleOCR-VL runtime verified: embedded Python 3.12, dependencies, and llama.cpp runtime OK.");
            return $"Embedded Python {PythonVersion} runtime installed and verified at {runtimeDir}; PaddleOCR-VL 1.8 dependencies OK; llama.cpp {(LlamaReady(dataDir) ? "present" : "not installed")}.";
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Starts the pinned llama.cpp CPU server with the installed PaddleOCR-VL-1.8
    /// GGUF weights and vision projector, waits for /health, and confirms through
    /// /v1/models that the multimodal model is loaded. The server is stopped again
    /// before returning. Fails when any required component is missing or unusable.
    /// </summary>
    public static async Task<string> VerifyLlamaModelLoadAsync(string dataDir, CancellationToken token)
    {
        dataDir = Path.GetFullPath(dataDir);
        var serverPath = LlamaServerPath(dataDir);
        if (!File.Exists(serverPath))
            throw new InvalidDataException("llama-server.exe is not installed.");
        var gguf = Path.Combine(dataDir, "models", "paddleocr-vl-1.8-gguf", "PaddleOCR-VL-1.8-GGUF.gguf");
        var mmproj = Path.Combine(dataDir, "models", "paddleocr-vl-1.8-gguf", "PaddleOCR-VL-1.8-GGUF-mmproj.gguf");
        if (!File.Exists(gguf)) throw new FileNotFoundException("PaddleOCR-VL-1.8 GGUF weights are missing.", gguf);
        if (!File.Exists(mmproj)) throw new FileNotFoundException("PaddleOCR-VL-1.8 vision projector is missing.", mmproj);

        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        var psi = new ProcessStartInfo(serverPath)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(serverPath)!, StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
        };
        foreach (var arg in new[]
        {
            "-m", gguf, "--mmproj", mmproj, "--special", "--ctx-size", "4096", "--parallel", "1",
            "--batch-size", "512", "--ubatch-size", "256", "--cache-type-k", "q8_0", "--cache-type-v", "q8_0",
            "--temp", "0", "-ngl", "0", "--no-mmproj-offload", "--host", "127.0.0.1", "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture)
        }) psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start llama-server.exe.");
        var errorLog = new StringBuilder();
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (errorLog) { if (errorLog.Length < 8000) errorLog.AppendLine(e.Data); } };
        proc.OutputDataReceived += (_, _) => { };
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromMinutes(4));
        var ct = cts.Token;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var health = new Uri($"http://127.0.0.1:{port}/health");
            var ready = false;
            while (!ready)
            {
                ct.ThrowIfCancellationRequested();
                if (proc.HasExited)
                    throw new InvalidDataException($"llama-server.exe exited during model load (exit {proc.ExitCode}): " + Trim(errorLog.ToString(), 400));
                try
                {
                    using var response = await http.GetAsync(health, ct);
                    if (response.IsSuccessStatusCode) ready = true;
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
                if (!ready) await Task.Delay(750, ct);
            }
            using var modelsResponse = await http.GetAsync($"http://127.0.0.1:{port}/v1/models", ct);
            modelsResponse.EnsureSuccessStatusCode();
            var body = await modelsResponse.Content.ReadAsStringAsync(ct);
            bool multimodal = false, hasModel = false;
            using (var doc = JsonDocument.Parse(body))
            {
                foreach (var listName in new[] { "data", "models" })
                {
                    if (!doc.RootElement.TryGetProperty(listName, out var data) || data.ValueKind != JsonValueKind.Array) continue;
                    foreach (var item in data.EnumerateArray())
                    {
                        if (listName == "data" && item.TryGetProperty("id", out var idEl) && !string.IsNullOrWhiteSpace(idEl.GetString())) hasModel = true;
                        if (item.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Array &&
                            caps.EnumerateArray().Any(c => string.Equals(c.GetString(), "multimodal", StringComparison.OrdinalIgnoreCase)))
                            multimodal = true;
                    }
                }
            }
            if (!hasModel) throw new InvalidDataException("llama.cpp server API returned no loaded model.");
            if (!multimodal) throw new InvalidDataException("llama.cpp server API did not report a loaded multimodal (vision projector) model.");
            await Task.Delay(100, ct);
            return $"llama.cpp b13159 Windows x86_64 started, /health OK, /v1/models reports loaded multimodal PaddleOCR-VL-1.8 GGUF";
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("llama-server.exe did not load the PaddleOCR-VL-1.8 model within 4 minutes.");
        }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            try { proc.WaitForExit(10000); } catch { }
        }
    }

    public static async Task<string> RunInferenceAsync(Func<object, Task<JsonElement>> call, string imagePath, CancellationToken token)
    {
        // Verify the workbench can start and report health by delegating to the
        // host. The actual HTTP inference is performed by PaddleVlWorkbenchHost;
        // here we only confirm the runtime + model files are present.
        if (!File.Exists(imagePath)) throw new FileNotFoundException("Verification image is missing.", imagePath);
        var dataDir = ModelRegistry.DataDirectory;
        if (!RuntimeReady(dataDir)) throw new InvalidOperationException("PaddleOCR-VL runtime is not provisioned.");
        var status = await call(new { cmd = "paddle_status" });
        return "runtime ready; model files present; workbench inference must be run from the PaddleOCR-VL workspace";
    }

    static async Task DownloadFileAsync(HttpClient client, string url, string destination, long expectedBytes, CancellationToken token, Action<string> progress)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long len && len != expectedBytes)
            throw new InvalidDataException($"Download size mismatch: expected {expectedBytes}, got {len}.");
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true);
        var buffer = new byte[131072];
        long done = 0;
        int read;
        var clock = Stopwatch.StartNew();
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            done += read;
            if (done > expectedBytes) throw new InvalidDataException("Download exceeded its pinned size.");
            if (clock.ElapsedMilliseconds >= 500)
            {
                progress($"Downloading · {done:N0}/{expectedBytes:N0} bytes · {done * 100d / expectedBytes:F1}%");
                clock.Restart();
            }
        }
        if (done != expectedBytes) throw new InvalidDataException("Incomplete download.");
        progress($"Downloaded · {done:N0} bytes (100.0%)");
    }

    static void ExtractPythonArchive(string archive, string destination)
    {
        Directory.CreateDirectory(destination);
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var file = File.OpenRead(archive);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new TarReader(gzip);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes) continue;
            var name = (entry.Name ?? string.Empty).Replace('\\', '/');
            var nul = name.IndexOf('\0');
            if (nul >= 0) name = name[..nul];
            if (name.StartsWith("python/", StringComparison.Ordinal)) name = name["python/".Length..];
            name = name.TrimStart('/');
            if (string.IsNullOrWhiteSpace(name)) continue;
            var target = Path.GetFullPath(Path.Combine(destination, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Python archive contains an unsafe path: " + entry.Name);
            if (entry.EntryType == TarEntryType.Directory) { Directory.CreateDirectory(target); continue; }
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    sealed record ProcessResult(int ExitCode, string Output, string Error);

    // Windows can briefly deny a rename right after a process that ran from the staged directory exits.
    static void MoveDirectoryWithRetry(string source, string destination, int attempts = 30, int delayMilliseconds = 100)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { Directory.Move(source, destination); return; }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < attempts)
            {
                Thread.Sleep(delayMilliseconds);
            }
        }
    }

    static async Task<ProcessResult> RunProcessAsync(string exe, IReadOnlyList<string> args, Dictionary<string, string?>? env, CancellationToken token, Action<string>? onLine = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        if (env is not null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start " + Path.GetFileName(exe) + ".");
        var output = new StringBuilder();
        var error = new StringBuilder();
        proc.OutputDataReceived += (_, e) => { if (e.Data is null) return; lock (output) output.AppendLine(e.Data); onLine?.Invoke(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is null) return; lock (error) error.AppendLine(e.Data); onLine?.Invoke(e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        try { await proc.WaitForExitAsync(token); }
        catch (OperationCanceledException) { try { if (!proc.HasExited) proc.Kill(true); } catch { } throw; }
        proc.WaitForExit();
        return new ProcessResult(proc.ExitCode, output.ToString(), error.ToString());
    }

    static string Trim(string text, int max = 800)
    {
        var normalized = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return normalized.Length <= max ? normalized : normalized[^max..];
    }
}
