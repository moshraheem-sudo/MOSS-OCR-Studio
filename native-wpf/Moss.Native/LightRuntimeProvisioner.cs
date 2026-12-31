using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Moss.Native;

/// <summary>State of the embedded Python runtime required by Arabic Books (light) / Waraqa.</summary>
public sealed record LightRuntimePlan(
    string SpecId,
    bool PythonPresent,
    bool PackagesPresent,
    bool WorkerPresent,
    bool Ready,
    long ArchiveBytes,
    long PackageDownloadBytes,
    string RuntimeDirectory,
    string SitePackagesDirectory,
    string WorkerPath);

/// <summary>
/// Automatic provisioning of the embedded CPython 3.12 / Waraqa runtime.
/// Everything is stored under the application's configured DataRoot:
///   runtimes/waraqa-py312/          embedded CPython 3.12 + site-packages overlay
///   workers/waraqa/waraqa_worker.py registered worker script
///   downloads/                      resumable partial downloads
/// No system Python is used. Waraqa uses its own runtime; it does not borrow
/// the independent ocrgraft-py312 runtime.
/// </summary>
public static class LightRuntimeProvisioner
{
    public const string PythonVersion = "3.12.16";
    public const string PythonRelease = "20261215";
    public const string PythonArchiveName = "cpython-3.12.16+20261215-x86_64-pc-windows-msvc-install_only.tar.gz";
    public const string PythonUrl = "https://github.com/astral-sh/python-build-standalone/releases/download/20261215/cpython-3.12.16%2B20261215-x86_64-pc-windows-msvc-install_only.tar.gz";
    public const long PythonArchiveBytes = 47_572_318;
    public const string PythonArchiveSha256 = "b5bd28026facbca690b9bd546d98e638a1fa9351298de0896f0d31073c4e7a81";
    public const long PackageDownloadBytes = 106_758_896;
    public const string PackagesSource = "PyPI binary wheels pinned by exact version and SHA-256 (--require-hashes)";
    public const string WaraqaPackageVersion = "0.1.0";

    // Pinned transitive closure of waraqa==0.1.0 for CPython 3.12 win_amd64.
    // Every package is checked by pip with --require-hashes before extraction.
    public const string WaraqaRequirements = """
anyio==4.16.0 --hash=sha256:c66ae634e0b8228396b801741beb3294326d4b6102f7bba4041c0dfb58c29026
click==8.5.1 --hash=sha256:8bb5376d2006950386f8c6427613334a2acadc5f559cb80e638d00b4df957e37
colorama==0.4.6 --hash=sha256:4f1d9991f5acc0ca119f9d443620b77f9d6b33703e51011c16baf57afb285fc6
filelock==4.7.0 --hash=sha256:4683ff145006a0a568ae9ebcacedab5b7c36974ff1852beb8d24eb543b68769b
flatbuffers==26.12.11 --hash=sha256:d66fbef33012bcb895eed8254f91ced8c3d5ef4ed6019ae3fe96195edd53e6b3
fonttools==4.69.1 --hash=sha256:fc373eed76df520e33cdc37709f0e86c2b519a54faa0e84e7d9f772ce88d063a
fsspec==2026.9.0 --hash=sha256:8dd6e646e99ea382bd85f97a45e6b526a442d79423a7dc673f1e2756d05fcb5f
h11==0.16.0 --hash=sha256:63cf8bbe7522de3bf65932fda1d9c2772064ffb3dae62d55932da54b31cb6c86
hf_xet==1.8.2 --hash=sha256:314b8ad7f03acfa754cbe42f4e3776da9b5f5e53ee833a5de529ed098cceaaa2
httpcore2==2.18.2 --hash=sha256:cd1679a427a9ae15145b8c5489d38f1a2e3eaf800c6172ad5047c4eb0fececf9
httpx2==2.18.2 --hash=sha256:fd5a5442460e9ee9ca8c20cb8a804353a6405b53ede0deb63eecc530e357acc9
huggingface_hub==2.8.0 --hash=sha256:e70940e7dda7b2c49d5bfe521d380501322ba9b96c33745318ffd902793c5ad6
idna==3.22 --hash=sha256:31a31af1332d71003834bba75d6ace36b5c68932a27e803d745d3fb0e78988e4
lxml==6.2.1 --hash=sha256:104de12ae0c6fae326225dd5f4b04e73226378acab0e4656b151515a7ab8fff7
numpy==2.5.5 --hash=sha256:919eb420662b0b4ba34889df503f3d5329775b0c1d5f7e5f5af4fba8315b1e30
onnxruntime==1.32.0 --hash=sha256:efe7456952c243a05a53d5b8732953625144642c2f3989094277f6217f0c0c40
opencv_python_headless==5.1.0.95 --hash=sha256:2fd11ce2e88feb28869ad5762a31546ce0062e7c55c130c425ccd3918a19e4fa
packaging==26.4 --hash=sha256:81383611a09c1bc0b08b76e0fd5829d7c6824c65b27a6aee339da133f4233ea2
pikepdf==10.19.0 --hash=sha256:a4e3fe877c151e88c4c3bf941bb2f0d224541d1e18f3b4c7c0290ae46313821c
pillow==13.0.0 --hash=sha256:ff3fe9eb621fbb9db4c4be33ab946f6bac5f98ab50ca8d3260503653656c961b
protobuf==7.37.1 --hash=sha256:95e9203bdda228df098d4edee78602d00d31939189cddebd488e2c3990834cc8
pyclipper==1.4.0 --hash=sha256:d1e5498d883b706a4ce636247f0d830c6eb34a25b843a1b78e2c969754ca9037
pypdfium2==5.16.1 --hash=sha256:90e3484ee3eec10daddf2d1509e7d7bd06e845437b76941e870720633df13391
pyyaml==6.0.5 --hash=sha256:f570b8a68c24563f835c398a63114daabc93edac6d96500018bf944ebe6b3e17
tqdm==4.70.2 --hash=sha256:5420da0446299e28e4ffacbf567e78f76c304202c830ce2d8333284137ec592e
truststore==0.10.5 --hash=sha256:9aaaedaefaf06d8b206278cf8b5012bc897f485a874503501e12d776df78951c
typing_extensions==4.16.0 --hash=sha256:481caa481374e813c1b176ada14e97f1f67a4539ce9cfeb3f350d78d6370c2e8
waraqa==0.1.0 --hash=sha256:21f0a5ebb062005688e4bc8c3feb51a13ad27d2f02693d20eefb2fc9f5a1b178
""";

    const string ImportProbe = "import waraqa, onnxruntime, cv2, numpy, PIL, pikepdf, pyclipper, pypdfium2, fontTools\n" +
                               "from waraqa.book.convert import convert, load_models_from_paths, resolve_model_paths\n" +
                               "print('MOSS_IMPORT_OK', onnxruntime.__version__)\n";

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.OrdinalIgnoreCase);

    public static string RuntimeDirectory(string dataDir) => Path.Combine(dataDir, "runtimes", "waraqa-py312");
    public static string SitePackagesDirectory(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "site-packages");
    public static string WorkerDirectory(string dataDir) => Path.Combine(dataDir, "workers", "waraqa");
    public static string WorkerPath(string dataDir) => Path.Combine(WorkerDirectory(dataDir), "waraqa_worker.py");
    public static string DownloadsDirectory(string dataDir) => Path.Combine(dataDir, "downloads");
    public static string MarkerPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "moss-runtime-verified.json");
    public static string PythonPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "python.exe");

    static bool WorkerRegistered(string dataDir) => File.Exists(WorkerPath(dataDir));
    static bool PackagesInstalled(string dataDir)
    {
        var overlay = SitePackagesDirectory(dataDir);
        if (!Directory.Exists(overlay)) return false;
        return LightOcrEngine.WaraqaRequiredPackages.All(p =>
            Directory.Exists(Path.Combine(overlay, p)) || File.Exists(Path.Combine(overlay, p + ".py")));
    }

    public static LightRuntimePlan Plan(string dataDir) => new(
        LightOcrEngine.Waraqa.Id,
        File.Exists(PythonPath(dataDir)),
        PackagesInstalled(dataDir),
        WorkerRegistered(dataDir),
        File.Exists(PythonPath(dataDir)) && PackagesInstalled(dataDir) && WorkerRegistered(dataDir),
        PythonArchiveBytes,
        PackageDownloadBytes,
        RuntimeDirectory(dataDir),
        SitePackagesDirectory(dataDir),
        WorkerPath(dataDir));

    public static string DescribePlan() =>
        $"Embedded Python {PythonVersion} x64 runtime (python-build-standalone {PythonRelease}): {PythonArchiveBytes:N0} bytes ({PythonArchiveBytes / 1048576d:F1} MiB), archive SHA-256 pinned. " +
        $"Waraqa {WaraqaPackageVersion} + pinned Python packages ({WaraqaRequirements.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length} binary wheels, about {PackageDownloadBytes / 1048576d:F1} MiB): {PackagesSource}.";

    /// <summary>
    /// Ensures the Waraqa runtime exists, is complete, and can import its modules.
    /// Existing valid files are reused. Bad or partial installs are repaired in
    /// staging folders; working installations are never overwritten by a failure.
    /// </summary>
    public static async Task<string> EnsureAsync(string dataDir, Action<string>? progress, CancellationToken token)
    {
        dataDir = Path.GetFullPath(dataDir);
        var gate = Locks.GetOrAdd(dataDir, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token);
        try
        {
            progress?.Invoke("Step 1/5 · Detect embedded Python 3.12 runtime and Waraqa packages…");
            Directory.CreateDirectory(dataDir);
            var runtimeDir = RuntimeDirectory(dataDir);
            var sitePackages = SitePackagesDirectory(dataDir);

            // Reuse path: complete runtime, worker, and successful import probe.
            if (File.Exists(PythonPath(dataDir)) && PackagesInstalled(dataDir) && WorkerRegistered(dataDir))
            {
                if (await VerifyImportsAsync(dataDir, token))
                {
                    WriteMarker(dataDir, "reused");
                    return $"Embedded Python {PythonVersion} runtime and Waraqa packages already valid; reused ({runtimeDir}).";
                }
                progress?.Invoke("Existing runtime failed import verification; repairing…");
            }

            // Step 2: Python interpreter.
            var py = PythonPath(dataDir);
            var extractedFresh = false;
            if (!File.Exists(py))
            {
                progress?.Invoke($"Step 2/5 · Downloading embedded Python {PythonVersion} ({PythonArchiveBytes / 1048576d:F1} MiB)…");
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
                if (await ArchiveValid())
                {
                    progress?.Invoke("Step 2/5 · Reusing valid verified Python runtime archive in downloads.");
                }
                else
                {
                    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 }) { Timeout = TimeSpan.FromMinutes(30) };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("MOSS-OCR-Studio/1.0");
                    await DownloadHelper.DownloadAsync(client, PythonUrl, archive, PythonArchiveBytes, token,
                        m => progress?.Invoke("Step 2/5 · Python runtime " + m));
                    token.ThrowIfCancellationRequested();
                    if (!File.Exists(archive) || new FileInfo(archive).Length != PythonArchiveBytes)
                        throw new InvalidDataException($"Embedded Python {PythonVersion} archive size mismatch; expected {PythonArchiveBytes:N0} bytes.");
                    if (!await ArchiveValid())
                    {
                        try { File.Delete(archive); } catch { }
                        throw new InvalidDataException($"Embedded Python {PythonVersion} archive SHA-256 mismatch; the download was rejected.");
                    }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(runtimeDir)!);
                var suffix = Guid.NewGuid().ToString("N")[..8];
                var stage = Path.Combine(Path.GetDirectoryName(runtimeDir)!, ".wq-st-" + suffix);
                var install = Path.Combine(Path.GetDirectoryName(runtimeDir)!, ".wq-rd-" + suffix);
                try
                {
                    progress?.Invoke("Step 2/5 · Extracting embedded Python runtime (staged)…");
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
                    extractedFresh = true;
                    try { File.Delete(archive); } catch { }
                    progress?.Invoke($"Embedded Python {PythonVersion} installed at {runtimeDir}.");
                }
                finally
                {
                    try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                    try { if (Directory.Exists(install)) Directory.Delete(install, true); } catch { }
                }
            }
            else
            {
                progress?.Invoke($"Step 2/5 · Reusing embedded Python at {runtimeDir}.");
            }

            // Step 3: Python packages (only when missing or invalid).
            if (extractedFresh || !PackagesInstalled(dataDir) || !await VerifyImportsAsync(dataDir, token, quiet: true))
            {
                progress?.Invoke($"Step 3/5 · Installing pinned Waraqa {WaraqaPackageVersion} packages ({PackageDownloadBytes / 1048576d:F1} MiB)…");
                try
                {
                    foreach (var pattern in new[] { ".sp-*", ".site-packages-new-*" })
                        foreach (var stale in Directory.EnumerateDirectories(runtimeDir, pattern))
                            try { Directory.Delete(stale, true); } catch { }
                }
                catch { }
                var req = Path.Combine(runtimeDir, "waraqa-requirements.txt");
                await File.WriteAllTextAsync(req, WaraqaRequirements, new UTF8Encoding(false), token);
                // Short staging names keep deep package paths below the Windows 260-character limit.
                var stagedOverlay = Path.Combine(runtimeDir, ".sp-" + Guid.NewGuid().ToString("N")[..8]);
                var backupOverlay = sitePackages + ".prev-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                try
                {
                    Directory.CreateDirectory(stagedOverlay);
                    var install = await RunProcessAsync(py,
                        ["-m", "pip", "install", "--only-binary=:all:", "--require-hashes", "--no-warn-script-location",
                         "--disable-pip-version-check", "--no-input", "--target", stagedOverlay, "-r", req],
                        null, token, line =>
                        {
                            if (line.Contains("Downloading", StringComparison.OrdinalIgnoreCase) ||
                                line.Contains("Collecting", StringComparison.OrdinalIgnoreCase) ||
                                line.Contains("Installing", StringComparison.OrdinalIgnoreCase))
                                progress?.Invoke("Step 3/5 · Packages · " + line.Trim());
                        });
                    if (install.ExitCode != 0 && !await VerifyImportsInAsync(py, stagedOverlay, token))
                        throw new InvalidOperationException($"Python package installation failed (exit {install.ExitCode}): {Trim(install.Output + " " + install.Error, 1200)}");
                    if (install.ExitCode != 0)
                        progress?.Invoke($"Pip exited with code {install.ExitCode} after installing; staged package imports passed.");
                    if (Directory.Exists(sitePackages)) Directory.Move(sitePackages, backupOverlay);
                    try { MoveDirectoryWithRetry(stagedOverlay, sitePackages); }
                    catch
                    {
                        if (Directory.Exists(backupOverlay) && !Directory.Exists(sitePackages)) Directory.Move(backupOverlay, sitePackages);
                        throw;
                    }
                    try { if (Directory.Exists(backupOverlay)) Directory.Delete(backupOverlay, true); } catch { }
                    progress?.Invoke("Pinned Waraqa packages installed and hash-verified.");
                }
                finally
                {
                    try { if (Directory.Exists(stagedOverlay)) Directory.Delete(stagedOverlay, true); } catch { }
                }
            }
            else progress?.Invoke("Pinned Waraqa packages already valid; reused.");

            // Step 4: Worker registration under the writable DataRoot.
            progress?.Invoke("Step 4/5 · Registering the Waraqa worker script…");
            if (!WorkerRegistered(dataDir))
            {
                var source = LightOcrEngine.FindWorkerSource(LightOcrEngine.Waraqa)
                    ?? throw new FileNotFoundException("The Waraqa worker script (LightOCR/waraqa_worker.py) is missing from the application bundle and no registered copy exists under data/workers/waraqa.");
                Directory.CreateDirectory(WorkerDirectory(dataDir));
                var temp = WorkerPath(dataDir) + ".tmp-" + Guid.NewGuid().ToString("N");
                File.Copy(source, temp, false);
                File.Move(temp, WorkerPath(dataDir), true);
            }
            if (!File.Exists(WorkerPath(dataDir))) throw new FileNotFoundException("Waraqa worker registration failed.", WorkerPath(dataDir));

            // Step 5: Import verification (the runtime is not Ready until this passes).
            progress?.Invoke("Step 5/5 · Verifying Waraqa module imports in the embedded runtime…");
            var probe = await RunProcessAsync(py, ["-c", ImportProbe], new Dictionary<string, string?> { ["PYTHONPATH"] = sitePackages }, token);
            if (probe.ExitCode != 0 || !probe.Output.Contains("MOSS_IMPORT_OK", StringComparison.Ordinal))
                throw new InvalidOperationException("Embedded Python could not import the Waraqa packages. " + Trim(probe.Output + " " + probe.Error, 800));
            WriteMarker(dataDir, "verified");
            progress?.Invoke("Runtime verified: embedded Python 3.12, pinned packages, and worker imports OK.");
            return $"Embedded Python {PythonVersion} runtime installed and verified at {runtimeDir}; worker registered at {WorkerPath(dataDir)}.";
        }
        finally
        {
            gate.Release();
        }
    }

    static async Task<bool> VerifyImportsAsync(string dataDir, CancellationToken token, bool quiet = false)
    {
        try { return await VerifyImportsInAsync(PythonPath(dataDir), SitePackagesDirectory(dataDir), token); }
        catch { return false; }
    }

    static async Task<bool> VerifyImportsInAsync(string pythonExe, string overlay, CancellationToken token)
    {
        try
        {
            var probe = await RunProcessAsync(pythonExe, ["-c", ImportProbe],
                new Dictionary<string, string?> { ["PYTHONPATH"] = overlay }, token);
            return probe.ExitCode == 0 && probe.Output.Contains("MOSS_IMPORT_OK", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    static void WriteMarker(string dataDir, string mode)
    {
        var dir = RuntimeDirectory(dataDir);
        Directory.CreateDirectory(dir);
        var payload = new
        {
            id = "waraqa",
            runtime = "CPython " + PythonVersion + " embedded win-x64 (" + PythonRelease + ")",
            archiveUrl = PythonUrl,
            archiveBytes = PythonArchiveBytes,
            archiveSha256 = PythonArchiveSha256,
            packagesSource = PackagesSource,
            waraqa = WaraqaPackageVersion,
            modules = LightOcrEngine.WaraqaRequiredPackages,
            worker = WorkerPath(dataDir),
            mode,
            verifiedUtc = DateTime.UtcNow.ToString("o"),
            tool = "MOSS embedded Python runtime provisioning"
        };
        File.WriteAllText(MarkerPath(dataDir), JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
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
            if (entry.EntryType == TarEntryType.Directory)
            {
                Directory.CreateDirectory(target);
                continue;
            }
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

    static async Task<ProcessResult> RunProcessAsync(string exe, IReadOnlyList<string> args, Dictionary<string, string?>? env,
        CancellationToken token, Action<string>? onLine = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PIP_DISABLE_PIP_VERSION_CHECK"] = "1";
        if (env is not null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start " + Path.GetFileName(exe) + ".");
        var output = new StringBuilder();
        var error = new StringBuilder();
        proc.OutputDataReceived += (_, e) => { if (e.Data is null) return; lock (output) output.AppendLine(e.Data); onLine?.Invoke(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is null) return; lock (error) error.AppendLine(e.Data); onLine?.Invoke(e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        try { await proc.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            throw;
        }
        proc.WaitForExit();
        return new ProcessResult(proc.ExitCode, output.ToString(), error.ToString());
    }

    static string Trim(string text, int max = 800)
    {
        var normalized = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return normalized.Length <= max ? normalized : normalized[^max..];
    }
}
