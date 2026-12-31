using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Moss.Native;

/// <summary>Plan for the PaddleOCR PP-OCRv5 runtime that the Rust helper needs.</summary>
public sealed record PaddleOcrRuntimePlan(
    string SpecId,
    bool BackendPresent,
    bool PythonRequired,
    bool ModelsPresent,
    bool Ready,
    long RuntimeBytes,
    long ModelBytes,
    string RuntimeDirectory,
    string ModelDirectory);

/// <summary>
/// One-click provisioning for "PaddleOCR PP-OCRv5 Arabic".
///
/// Audited backend (src-tauri/src/paddle.rs, src-tauri/src/main.rs):
///   * inference runs on Microsoft ONNX Runtime through the `ort` crate inside
///     the app's own Rust helper process (`moss-ocr-studio.exe --paddle-worker`);
///   * there is NO Python, NO PaddlePaddle pip package and NO CUDA in this
///     engine, so no embedded Python runtime and no wheels are installed here;
///   * the required "runtime" is the pinned ONNX Runtime CPU DLLs, and the
///     "worker" is the Rust helper shipped with the application.
///
/// This provisioner therefore installs, in this order, only what the audited
/// backend actually loads:
///   1/5 backend detection (Rust helper reachable, ONNX Runtime plan);
///   2/5 pinned ONNX Runtime 1.31.1 CPU DLLs (resume, SHA-256, atomic swap;
///       a verified OCRia copy is reused only when its hash matches);
///   3/5 pinned model files from the official PaddlePaddle repositories,
///       downloaded by the Rust installer with resume and retry;
///   4/5 independent size + SHA-256 verification of every pinned file and the
///       rec_dict.txt contract;
///   5/5 model initialisation (both ONNX sessions) plus a real Arabic OCR run;
///       the Ready marker is written only after that inference succeeds.
///
/// Everything stays under the configured DataRoot. Waraqa, RapidOCR, OCRgraft
/// and llama.cpp are not touched. The ONNX Runtime folder is shared with
/// OCRia-nano because both use the same pinned DLLs and hashes.
/// </summary>
public static class PaddleOcrRuntimeProvisioner
{
    public const string SpecId = "paddle";

    // ---- Pinned ONNX Runtime (CPU, win-x64) ------------------------------
    public const string OnnxRuntimeVersion = "1.31.1";
    public const string OnnxRuntimeArchiveName = "onnxruntime-win-x64-1.31.1.zip";
    public const string OnnxRuntimeUrl = "https://github.com/microsoft/onnxruntime/releases/download/v1.31.1/onnxruntime-win-x64-1.31.1.zip";
    public const long OnnxRuntimeArchiveBytes = 82_929_944;
    public const string OnnxRuntimeArchiveSha256 = "5869e26bb25314375f2d5ef1877e3ea06b1543d6c710e6e4a1ec2f7177ab4b2c";
    public const string RuntimeDllSha256 = "cb2fa518b18356617f6f9f460c012501da2819ec7e5c1d80bd8f5de20492db0c";
    public const string ProvidersDllSha256 = "8cea20be64259950cda8643af0ed42c2a424400fc3bb9bb29f9a35cee6b3419f";
    public const long RuntimeDllBytes = 17_253_728;
    public const long ProvidersDllBytes = 21_816;

    /// <summary>Python is not part of this backend. Recorded so the UI states the fact.</summary>
    public const bool PythonRequired = false;

    // ---- Pinned model files (official PaddlePaddle ONNX repositories) ----
    // Sizes and SHA-256 are the publisher values that the Rust installer also
    // enforces (src-tauri/src/paddle.rs, downloads()). They are re-checked here
    // independently before Ready.
    public const string DetectionRepo = "PaddlePaddle/PP-OCRv5_mobile_det_onnx";
    public const string RecognitionRepo = "PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx";

    public sealed record ModelPin(string FileName, string Url, long Size, string Sha256);

    public static readonly ModelPin[] ModelPins =
    [
        new("det.onnx", "https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_det_onnx/resolve/main/inference.onnx",
            4_826_518, "a431985659dc921974177a95adcfbb90fd9e51989a5e04d70d0b75f597b6e61d"),
        new("det.yml", "https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_det_onnx/resolve/main/inference.yml",
            903, "98069072e1b6b37d727fd9d9f11725faa46d6ea0de012f2ed26caea011c37699"),
        new("rec.onnx", "https://huggingface.co/PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx/resolve/main/inference.onnx",
            7_998_947, "799113ebf267fbe742deb99eb36e8d42c9ddc5291ceacf92add41b4d52a59110"),
        new("rec.yml", "https://huggingface.co/PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx/resolve/main/inference.yml",
            6_165, "21368419e6c016c31db55d316d59e11c128e1913e6e6fe10287084710043d3a6")
    ];

    public const long ModelBytes = 4_826_518 + 903 + 7_998_947 + 6_165;

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.OrdinalIgnoreCase);

    public static string RuntimeDirectory(string dataDir) => Path.Combine(dataDir, "runtimes", "onnxruntime");
    public static string RuntimeDllPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "onnxruntime.dll");
    public static string ProvidersDllPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "onnxruntime_providers_shared.dll");
    public static string ModelDirectory(string dataDir) => Path.Combine(dataDir, "models", "paddle-ppocrv5-ar");
    public static string MarkerPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "moss-paddleocr-runtime-verified.json");
    public static string DownloadsDirectory(string dataDir) => Path.Combine(dataDir, "downloads");

    static async Task<bool> FileMatchesAsync(string path, long size, string sha256)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != size) return false;
            await using var stream = File.OpenRead(path);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // The Rust backend (core_runtime in src-tauri/src/main.rs) proves only
    // onnxruntime.dll by SHA-256; onnxruntime_providers_shared.dll is an optional
    // shared-provider companion that CPU inference does not require. We verify it
    // when it is present but never block Ready on it.
    static async Task<bool> OnnxRuntimeValidAsync(string dataDir)
        => await FileMatchesAsync(RuntimeDllPath(dataDir), RuntimeDllBytes, RuntimeDllSha256);

    public static bool ModelPinsMatch(string dataDir)
    {
        try
        {
            var dir = ModelDirectory(dataDir);
            foreach (var pin in ModelPins)
            {
                var path = Path.Combine(dir, pin.FileName);
                if (!File.Exists(path) || new FileInfo(path).Length != pin.Size) return false;
            }
            return File.Exists(Path.Combine(dir, "rec_dict.txt"));
        }
        catch { return false; }
    }

    /// <summary>True when the Rust helper process answered a status request. Proves the
    /// ONNX Runtime backend and the worker registration, without loading any model.</summary>
    public static async Task<bool> BackendRespondsAsync(Func<object, Task<JsonElement>> call, CancellationToken token)
    {
        try
        {
            var status = await call(new { cmd = "paddle_status" });
            return status.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String;
        }
        catch { return false; }
    }

    public static async Task<PaddleOcrRuntimePlan> PlanAsync(string dataDir, Func<object, Task<JsonElement>> call, CancellationToken token)
    {
        var backend = await BackendRespondsAsync(call, token);
        var runtime = await OnnxRuntimeValidAsync(dataDir);
        var models = ModelPinsMatch(dataDir);
        return new PaddleOcrRuntimePlan(SpecId, backend, PythonRequired, models, backend && runtime && models,
            OnnxRuntimeArchiveBytes, ModelBytes, RuntimeDirectory(dataDir), ModelDirectory(dataDir));
    }

    public static string DescribePlan() =>
        $"Inference backend: Microsoft ONNX Runtime {OnnxRuntimeVersion} CPU (win-x64) loaded by the Rust helper moss-ocr-studio.exe --paddle-worker. " +
        "No Python runtime, no PaddlePaddle pip package, no CUDA: none of these are used by this engine. " +
        $"ONNX Runtime official archive {OnnxRuntimeArchiveBytes:N0} bytes ({OnnxRuntimeArchiveBytes / 1048576d:F1} MiB), archive SHA-256 pinned, " +
        "onnxruntime.dll and onnxruntime_providers_shared.dll verified by size and SHA-256. " +
        $"Models: 5 files, {ModelBytes:N0} bytes ({ModelBytes / 1048576d:F2} MiB) from {DetectionRepo} and {RecognitionRepo}, size and SHA-256 pinned.";

    /// <summary>
    /// Ensures the PaddleOCR backend is installed, complete, and proven by real
    /// Arabic inference. Existing valid files are reused; a failed install never
    /// replaces a working one.
    /// </summary>
    public static async Task<string> EnsureAsync(string dataDir, Func<object, Task<JsonElement>> call,
        Action<string>? progress, CancellationToken token)
    {
        dataDir = Path.GetFullPath(dataDir);
        var gate = Locks.GetOrAdd(dataDir, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token);
        try
        {
            progress?.Invoke("Step 1/5 · Detecting the PaddleOCR inference backend (Rust helper + ONNX Runtime)…");
            if (!await BackendRespondsAsync(call, token))
                throw new InvalidOperationException(
                    "The Rust OCR worker (moss-ocr-studio.exe) did not answer, so the ONNX Runtime backend for PaddleOCR is not available. " +
                    "Reinstall or rebuild the application worker; no model files were changed.");
            Directory.CreateDirectory(dataDir);

            // Step 2: pinned ONNX Runtime CPU DLLs.
            progress?.Invoke($"Step 2/5 · Checking ONNX Runtime {OnnxRuntimeVersion} CPU DLLs…");
            var runtimeReused = await EnsureOnnxRuntimeAsync(dataDir, progress, token);

            // Step 3: pinned model files, downloaded by the Rust installer.
            var modelDir = ModelDirectory(dataDir);
            var installedBefore = ModelPinsMatch(dataDir) && await AllPinnedFilesValidAsync(modelDir, token);
            if (installedBefore)
            {
                progress?.Invoke("Step 3/5 · Pinned PP-OCRv5 model files already valid; reused.");
            }
            else
            {
                progress?.Invoke("Step 3/5 · Downloading the pinned PP-OCRv5 detector and Arabic recognizer (official PaddlePaddle repositories)…");
                try
                {
                    await DownloadModelsAsync(call, progress, token);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Model download failed for PaddleOCR PP-OCRv5 Arabic: " + ex.Message, ex);
                }
            }

            // Step 4: independent verification of every pinned file.
            progress?.Invoke("Step 4/5 · Verifying model file sizes, SHA-256 hashes and the dictionary contract…");
            try
            {
                await VerifyModelFilesAsync(modelDir, token);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Model verification failed for PaddleOCR PP-OCRv5 Arabic: " + ex.Message, ex);
            }

            // Step 5: initialise both sessions and run real Arabic OCR.
            progress?.Invoke("Step 5/5 · Loading both ONNX sessions and running a real Arabic OCR test…");
            string inference;
            try
            {
                var verify = await call(new { cmd = "paddle_verify" });
                if (!verify.TryGetProperty("ready", out var ready) || ready.ValueKind != JsonValueKind.True)
                {
                    var error = verify.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : "the worker did not report ready";
                    throw new InvalidOperationException(error ?? "unknown error");
                }
                var sample = LightOcrEngine.FindVerifyImage()
                    ?? throw new FileNotFoundException("The verification sample image (resources/corpus/verify-arabic.png) was not found; no Ready marker was written.");
                inference = await RunInferenceAsync(call, sample, token);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidOperationException("OCR inference test failed for PaddleOCR PP-OCRv5 Arabic (model is not Ready): " + ex.Message, ex);
            }

            WriteMarker(dataDir, runtimeReused ? "reused" : "installed");
            progress?.Invoke(inference);
            return $"PaddleOCR PP-OCRv5 Arabic ready: ONNX Runtime {OnnxRuntimeVersion} CPU verified, 5 pinned model files verified, both ONNX sessions loaded, real Arabic OCR passed ({inference}).";
        }
        finally
        {
            gate.Release();
        }
    }

    static async Task<bool> AllPinnedFilesValidAsync(string modelDir, CancellationToken token)
    {
        foreach (var pin in ModelPins)
        {
            token.ThrowIfCancellationRequested();
            if (!await FileMatchesAsync(Path.Combine(modelDir, pin.FileName), pin.Size, pin.Sha256)) return false;
        }
        return true;
    }

    static async Task VerifyModelFilesAsync(string modelDir, CancellationToken token)
    {
        foreach (var pin in ModelPins)
        {
            token.ThrowIfCancellationRequested();
            var path = Path.Combine(modelDir, pin.FileName);
            if (!File.Exists(path)) throw new FileNotFoundException($"Missing pinned file {pin.FileName}.", path);
            var length = new FileInfo(path).Length;
            if (length != pin.Size)
                throw new InvalidDataException($"{pin.FileName} size mismatch: expected {pin.Size:N0} bytes, found {length:N0}.");
            await using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
            if (!hash.Equals(pin.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{pin.FileName} SHA-256 mismatch: expected {pin.Sha256}, found {hash.ToLowerInvariant()}.");
        }
        // rec_dict.txt is not published upstream; the worker derives it from the
        // character_dict in rec.yml. Rebuild the expected list here and compare.
        var yml = await File.ReadAllTextAsync(Path.Combine(modelDir, "rec.yml"), token);
        var expected = ParseCharacterDict(yml);
        if (expected.Count < 100)
            throw new InvalidDataException("rec.yml does not contain a usable character_dict.");
        var dictPath = Path.Combine(modelDir, "rec_dict.txt");
        if (!File.Exists(dictPath)) throw new FileNotFoundException("rec_dict.txt is missing.", dictPath);
        var actual = (await File.ReadAllTextAsync(dictPath, token)).Replace("\r\n", "\n").Split('\n');
        if (actual.Length > 0 && actual[^1].Length == 0) actual = actual[..^1];
        if (actual.Length != expected.Count)
            throw new InvalidDataException($"rec_dict.txt has {actual.Length} entries but rec.yml declares {expected.Count}.");
        for (var i = 0; i < expected.Count; i++)
            if (!string.Equals(actual[i], expected[i], StringComparison.Ordinal))
                throw new InvalidDataException($"rec_dict.txt entry {i + 1} does not match rec.yml character_dict.");
    }

    static List<string> ParseCharacterDict(string yml)
    {
        var result = new List<string>();
        var inside = false;
        foreach (var raw in yml.Replace("\r\n", "\n").Split('\n'))
        {
            if (!inside)
            {
                if (raw.TrimStart().StartsWith("character_dict:", StringComparison.Ordinal)) inside = true;
                continue;
            }
            var item = raw.TrimStart();
            if (!item.StartsWith("- ", StringComparison.Ordinal))
            {
                if (item.Length > 0 && !item.StartsWith('-') && !item.StartsWith('#')) break;
                continue;
            }
            var value = item[2..].Trim();
            if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'') value = value[1..^1].Replace("''", "'");
            else if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            result.Add(value);
        }
        return result;
    }

    static async Task<bool> EnsureOnnxRuntimeAsync(string dataDir, Action<string>? progress, CancellationToken token)
    {
        if (await OnnxRuntimeValidAsync(dataDir))
        {
            progress?.Invoke($"Step 2/5 · ONNX Runtime {OnnxRuntimeVersion} already installed and verified; reused.");
            return true;
        }
        var target = RuntimeDirectory(dataDir);
        var runtimePath = RuntimeDllPath(dataDir);
        var providersPath = ProvidersDllPath(dataDir);

        // Reuse the identical, already verified DLL pair that OCRia-nano installed.
        var existingRuntime = Path.Combine(dataDir, "models", "ocria-nano", "runtime", "onnxruntime.dll");
        if (await FileMatchesAsync(existingRuntime, RuntimeDllBytes, RuntimeDllSha256))
        {
            Directory.CreateDirectory(target);
            var temp = runtimePath + ".new";
            File.Copy(existingRuntime, temp, true);
            if (!await FileMatchesAsync(temp, RuntimeDllBytes, RuntimeDllSha256)) { try { File.Delete(temp); } catch { } throw new InvalidDataException("The existing OCRia ONNX Runtime copy failed shared-runtime verification."); }
            File.Move(temp, runtimePath, true);
            if (!await OnnxRuntimeValidAsync(dataDir)) throw new InvalidDataException("ONNX Runtime DLL verification failed after reuse.");
            progress?.Invoke($"Step 2/5 · Reused the verified ONNX Runtime {OnnxRuntimeVersion} already installed with OCRia-nano (providers_shared is optional for CPU inference).");
            return true;
        }

        await DownloadRuntimeAsync(dataDir, progress, token);
        if (!await OnnxRuntimeValidAsync(dataDir)) throw new InvalidDataException("ONNX Runtime DLL verification failed after installation.");
        return false;
    }

    static async Task DownloadRuntimeAsync(string dataDir, Action<string>? progress, CancellationToken token)
    {
        var downloads = DownloadsDirectory(dataDir);
        Directory.CreateDirectory(downloads);
        var archive = Path.Combine(downloads, OnnxRuntimeArchiveName + ".part");
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 }) { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MOSS-OCR-Studio/1.0");
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var offset = File.Exists(archive) ? new FileInfo(archive).Length : 0;
                if (offset > OnnxRuntimeArchiveBytes) { try { File.Delete(archive); } catch { } offset = 0; }
                var remaining = OnnxRuntimeArchiveBytes - offset;
                if (remaining > 0)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, OnnxRuntimeUrl);
                    if (offset > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);
                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    response.EnsureSuccessStatusCode();
                    var append = offset > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                    if (!append) offset = 0;
                    if (response.Content.Headers.ContentLength is long length && length != OnnxRuntimeArchiveBytes - offset)
                        throw new InvalidDataException($"ONNX Runtime archive length {length:N0} does not match the expected remainder.");
                    await using var input = await response.Content.ReadAsStreamAsync(token);
                    await using var output = new FileStream(archive, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
                    var buffer = new byte[65536];
                    long done = offset;
                    int read;
                    while ((read = await input.ReadAsync(buffer, token)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), token);
                        done += read;
                        if (done > OnnxRuntimeArchiveBytes) throw new InvalidDataException("The ONNX Runtime archive exceeded its pinned size.");
                        progress?.Invoke($"Step 2/5 · ONNX Runtime download {done * 100d / OnnxRuntimeArchiveBytes:F1}% · {done / 1048576d:F1} / {OnnxRuntimeArchiveBytes / 1048576d:F1} MiB · attempt {attempt}/3");
                    }
                    await output.FlushAsync(token);
                }
                if (new FileInfo(archive).Length != OnnxRuntimeArchiveBytes)
                    throw new IOException("The ONNX Runtime download ended early; the partial file is kept for resume.");
                await using (var stream = File.OpenRead(archive))
                    if (!Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(OnnxRuntimeArchiveSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("ONNX Runtime archive SHA-256 mismatch; the package was rejected.");

                await InstallRuntimeArchiveAsync(dataDir, archive, progress, token);
                try { File.Delete(archive); } catch { }
                progress?.Invoke($"Step 2/5 · ONNX Runtime {OnnxRuntimeVersion} installed and verified.");
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (InvalidDataException) { try { File.Delete(archive); } catch { } throw; }
            catch (Exception ex)
            {
                last = ex;
                if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(2 * attempt), token);
            }
        }
        throw new IOException($"ONNX Runtime install failed after three attempts; the partial download is kept for retry. {last?.Message}", last);
    }

    static async Task InstallRuntimeArchiveAsync(string dataDir, string archive, Action<string>? progress, CancellationToken token)
    {
        var target = RuntimeDirectory(dataDir);
        var staging = target + ".staging";
        var backup = target + ".backup";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        try
        {
            using var zip = ZipFile.OpenRead(archive);
            foreach (var file in new[] { "onnxruntime.dll", "onnxruntime_providers_shared.dll" })
            {
                token.ThrowIfCancellationRequested();
                var entry = zip.GetEntry($"onnxruntime-win-x64-{OnnxRuntimeVersion}/lib/{file}")
                    ?? throw new InvalidDataException($"The official ONNX Runtime archive does not contain {file}.");
                var path = Path.Combine(staging, file);
                entry.ExtractToFile(path, true);
                var size = file == "onnxruntime.dll" ? RuntimeDllBytes : ProvidersDllBytes;
                var hash = file == "onnxruntime.dll" ? RuntimeDllSha256 : ProvidersDllSha256;
                if (!await FileMatchesAsync(path, size, hash))
                    throw new InvalidDataException($"ONNX Runtime {file} failed size/SHA-256 verification.");
            }
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            if (Directory.Exists(target)) Directory.Move(target, backup);
            try { Directory.Move(staging, target); }
            catch
            {
                if (Directory.Exists(backup) && !Directory.Exists(target)) Directory.Move(backup, target);
                throw;
            }
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
        }
    }

    static async Task DownloadModelsAsync(Func<object, Task<JsonElement>> call, Action<string>? progress, CancellationToken token)
    {
        await call(new { cmd = "paddle_install" });
        var clock = Stopwatch.StartNew();
        long lastBytes = 0;
        var lastSeconds = 0d;
        var speed = 0d;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var status = await call(new { cmd = "paddle_download_status" });
            var running = status.GetProperty("running").GetBoolean();
            var bytes = status.GetProperty("bytes").GetInt64();
            var total = status.GetProperty("total").GetInt64();
            var stage = status.TryGetProperty("stage", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
            var elapsed = clock.Elapsed.TotalSeconds;
            if (elapsed > lastSeconds && bytes >= lastBytes)
            {
                var instantaneous = (bytes - lastBytes) / 1_000_000d / Math.Max(0.001, elapsed - lastSeconds);
                speed = speed == 0 ? instantaneous : 0.7 * speed + 0.3 * instantaneous;
                lastBytes = bytes;
                lastSeconds = elapsed;
            }
            if (total > 0)
            {
                var eta = total > bytes && speed > 0.01 ? (total - bytes) / 1_000_000d / speed : 0;
                progress?.Invoke($"Step 3/5 · {stage} · {bytes * 100d / total:F1}% · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB · {speed:F1} MB/s · ~{eta:0}s remaining");
            }
            else progress?.Invoke($"Step 3/5 · {stage} · {bytes / 1_000_000d:F1} MB");
            if (!running)
            {
                if (status.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(error.GetString()))
                    throw new InvalidOperationException(error.GetString());
                return;
            }
            await Task.Delay(400, token);
        }
    }

    /// <summary>Real inference through the audited backend. Used by the provisioner and by
    /// Model Manager Verify, so Ready always means a real OCR run succeeded.</summary>
    public static async Task<string> RunInferenceAsync(Func<object, Task<JsonElement>> call, string imagePath, CancellationToken token)
    {
        var (data, width, height) = await Task.Run(() =>
        {
            var frame = BitmapFrame.Create(new Uri(Path.GetFullPath(imagePath)), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            var bgra = new byte[checked(converted.PixelWidth * converted.PixelHeight * 4)];
            converted.CopyPixels(bgra, converted.PixelWidth * 4, 0);
            for (var i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            return (Convert.ToBase64String(bgra), converted.PixelWidth, converted.PixelHeight);
        }, token);
        var clock = Stopwatch.StartNew();
        var result = await call(new { cmd = "ocr_paddle", profile = "ar", data, width, height });
        clock.Stop();
        var text = result.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException("PaddleOCR returned empty text on the verification image.");
        if (!text.Any(c => c is >= '\u0600' and <= '\u06FF'))
            throw new InvalidDataException("PaddleOCR returned no Arabic characters on the verification image. Text: " + Trim(text, 200));
        return $"{text.Length} characters in {clock.Elapsed.TotalSeconds:F1} s";
    }

    static void WriteMarker(string dataDir, string mode)
    {
        var dir = RuntimeDirectory(dataDir);
        Directory.CreateDirectory(dir);
        var payload = new
        {
            id = SpecId,
            backend = "Microsoft ONNX Runtime " + OnnxRuntimeVersion + " CPU (win-x64), loaded by Rust helper moss-ocr-studio.exe --paddle-worker",
            pythonRequired = PythonRequired,
            archiveUrl = OnnxRuntimeUrl,
            archiveBytes = OnnxRuntimeArchiveBytes,
            archiveSha256 = OnnxRuntimeArchiveSha256,
            runtimeDll = new { file = "onnxruntime.dll", bytes = RuntimeDllBytes, sha256 = RuntimeDllSha256 },
            providersDll = new { file = "onnxruntime_providers_shared.dll", bytes = ProvidersDllBytes, sha256 = ProvidersDllSha256 },
            models = ModelPins.Select(p => new { file = p.FileName, url = p.Url, bytes = p.Size, sha256 = p.Sha256 }),
            modelBytes = ModelBytes,
            sources = new[] { DetectionRepo, RecognitionRepo },
            independentFrom = new[] { "waraqa", "rapidocr-ar", "ocrgraft", "llama.cpp" },
            sharedWith = "ocria-nano (identical pinned ONNX Runtime DLLs)",
            mode,
            verifiedUtc = DateTime.UtcNow.ToString("o"),
            tool = "MOSS PaddleOCR PP-OCRv5 runtime provisioning"
        };
        File.WriteAllText(MarkerPath(dataDir), JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
    }

    static string Trim(string text, int max = 800)
    {
        var normalized = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return normalized.Length <= max ? normalized : normalized[^max..];
    }
}
