using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Moss.Native;

/// <summary>Plan for the embedded Python runtime that "Fast general (light)" / RapidOCR needs.</summary>
public sealed record RapidOcrRuntimePlan(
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
/// Automatic provisioning of the own CPython 3.12 runtime for RapidOCR
/// ("Fast general (light)"). Everything is stored under the configured DataRoot:
///   runtimes/rapidocr-ar-py312/         embedded CPython 3.12 + site-packages overlay
///   workers/rapidocr-ar/rapidocr_worker.py  registered worker script
///   downloads/                          resumable partial downloads
/// No system Python is used. The runtime is separate from Waraqa, OCRgraft, and
/// llama.cpp. Only the pinned, hash-verified CPython archive is reused when it is
/// already present; every package wheel is checked against its pinned SHA-256.
/// </summary>
public static class RapidOcrRuntimeProvisioner
{
    // Same pinned interpreter build as the other provisioned light runtime. The
    // archive is reused only after its exact size and SHA-256 are verified.
    public const string PythonVersion = "3.12.16";
    public const string PythonRelease = "20261215";
    public const string PythonArchiveName = "cpython-3.12.16+20261215-x86_64-pc-windows-msvc-install_only.tar.gz";
    public const string PythonUrl = "https://github.com/astral-sh/python-build-standalone/releases/download/20261215/cpython-3.12.16%2B20261215-x86_64-pc-windows-msvc-install_only.tar.gz";
    public const long PythonArchiveBytes = 47_572_318;
    public const string PythonArchiveSha256 = "b5bd28026facbca690b9bd546d98e638a1fa9351298de0896f0d31073c4e7a81";

    public const string RapidOcrPackageVersion = "3.10.1";
    public const long PackageDownloadBytes = 118_181_130;
    public const string PackagesSource = "PyPI binary wheels pinned by exact version and SHA-256 (pip --require-hashes)";

    // Pinned transitive closure of rapidocr[rtl]==3.10.1 plus onnxruntime==1.32.0
    // for CPython 3.12 win_amd64. pip checks every wheel hash before extraction.
    public const string RapidOcrRequirements = """
certifi==2026.11.20 --hash=sha256:7422df25243767b9877031a2248cb14d09ddac9beee846f4cef3d5c9191d488f
charset_normalizer==3.5.3 --hash=sha256:40b2ba91f0851aa864994b3c7022e4d96d09026717e6a72e44410d6fb3a74a13
colorama==0.4.6 --hash=sha256:4f1d9991f5acc0ca119f9d443620b77f9d6b33703e51011c16baf57afb285fc6
colorlog==6.12.0 --hash=sha256:30d392604e9110045a2c2aeefc27d7a017abbab63f3a8aee594eac0801df784e
flatbuffers==26.12.11 --hash=sha256:d66fbef33012bcb895eed8254f91ced8c3d5ef4ed6019ae3fe96195edd53e6b3
idna==3.22 --hash=sha256:31a31af1332d71003834bba75d6ace36b5c68932a27e803d745d3fb0e78988e4
khatt==0.20.0 --hash=sha256:d666fd79446bf52a9ac777b252f8c12485837aae0c49c7a09d86b337abdf45e6
numpy==2.5.5 --hash=sha256:919eb420662b0b4ba34889df503f3d5329775b0c1d5f7e5f5af4fba8315b1e30
omegaconf==2.4.0 --hash=sha256:f141a664c777582405e3cc6e0545ecc79429e79f844995b1a6e71c35946a025c
onnxruntime==1.32.0 --hash=sha256:efe7456952c243a05a53d5b8732953625144642c2f3989094277f6217f0c0c40
opencv_python_headless==5.1.0.95 --hash=sha256:2fd11ce2e88feb28869ad5762a31546ce0062e7c55c130c425ccd3918a19e4fa
packaging==26.4 --hash=sha256:81383611a09c1bc0b08b76e0fd5829d7c6824c65b27a6aee339da133f4233ea2
pillow==13.0.0 --hash=sha256:ff3fe9eb621fbb9db4c4be33ab946f6bac5f98ab50ca8d3260503653656c961b
protobuf==7.37.1 --hash=sha256:95e9203bdda228df098d4edee78602d00d31939189cddebd488e2c3990834cc8
pyclipper==1.4.0 --hash=sha256:d1e5498d883b706a4ce636247f0d830c6eb34a25b843a1b78e2c969754ca9037
python_bidi==0.6.12 --hash=sha256:cc83590828d48a727923711a1b4e539f40247cae02d7b6fb6d8e22ef532685e5
pyyaml==6.0.5 --hash=sha256:f570b8a68c24563f835c398a63114daabc93edac6d96500018bf944ebe6b3e17
rapidocr==3.10.1 --hash=sha256:2ee479ab844a802aaffb22b8dd3ae05b5a5f73094578cfdd533c16bf8431a31d
requests==2.34.2 --hash=sha256:2a0d60c172f83ac6ab31e4554906c0f3b3588d37b5cb939b1c061f4907e278e0
shapely==2.2.0 --hash=sha256:90895df6542ae039fc6557dec6194e3509e883fbd6f5788e3c3e7a38fe46b257
six==1.17.0 --hash=sha256:4721f391ed90541fddacab5acf947aa0d3dc7d27b2e1e8eda2be8970586c3274
tqdm==4.70.2 --hash=sha256:5420da0446299e28e4ffacbf567e78f76c304202c830ce2d8333284137ec592e
uharfbuzz==0.57.0 --hash=sha256:0448bc4ab92a9c65a8526fa743452c2313314d1d9675d308cf989da99ace8e04
urllib3==2.8.1 --hash=sha256:12e17a1ecf5a4b92c85b50e43c624b039033bf0ffadb98f77cd8e53fa57b0435
""";

    const string ImportProbe = "import rapidocr, onnxruntime, cv2, numpy, PIL, yaml, shapely, pyclipper, bidi, omegaconf, requests\n" +
                               "from importlib.metadata import version\n" +
                               "from rapidocr.utils.utils import validate_rtl_dependency\n" +
                               "validate_rtl_dependency()\n" +
                               "print('MOSS_IMPORT_OK', version('rapidocr'), onnxruntime.__version__)\n";

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.OrdinalIgnoreCase);

    public static string RuntimeDirectory(string dataDir) => Path.Combine(dataDir, "runtimes", "rapidocr-ar-py312");
    public static string SitePackagesDirectory(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "site-packages");
    public static string WorkerDirectory(string dataDir) => Path.Combine(dataDir, "workers", "rapidocr-ar");
    public static string WorkerPath(string dataDir) => Path.Combine(WorkerDirectory(dataDir), "rapidocr_worker.py");
    public static string DownloadsDirectory(string dataDir) => Path.Combine(dataDir, "downloads");
    public static string MarkerPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "moss-rapidocr-runtime-verified.json");
    public static string PythonPath(string dataDir) => Path.Combine(RuntimeDirectory(dataDir), "python.exe");

    static bool WorkerRegistered(string dataDir) => File.Exists(WorkerPath(dataDir));

    // The registered worker must match the bundled worker so app updates reach existing DataRoots
    // (RapidOCR word-space reconstruction fix, 2026-12-30). Runtime packages and weights stay untouched.
    static bool FilesEqual(string a, string b)
    {
        try
        {
            var left = File.ReadAllBytes(a);
            var right = File.ReadAllBytes(b);
            if (left.Length != right.Length) return false;
            return System.Security.Cryptography.SHA256.HashData(left).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(right));
        }
        catch { return false; }
    }

    // Only packages the RapidOCR worker actually imports are required here.
    static readonly string[] RequiredPackages = ["rapidocr", "onnxruntime", "cv2", "bidi", "shapely", "yaml", "omegaconf"];

    static bool PackagesInstalled(string dataDir)
    {
        var overlay = SitePackagesDirectory(dataDir);
        if (!Directory.Exists(overlay)) return false;
        return RequiredPackages.All(p =>
            Directory.Exists(Path.Combine(overlay, p)) || File.Exists(Path.Combine(overlay, p + ".py")));
    }

    public static RapidOcrRuntimePlan Plan(string dataDir)
    {
        var python = File.Exists(PythonPath(dataDir));
        var packages = PackagesInstalled(dataDir);
        var worker = WorkerRegistered(dataDir);
        return new RapidOcrRuntimePlan(
            LightOcrEngine.RapidOcr.Id, python, packages, worker, python && packages && worker,
            PythonArchiveBytes, PackageDownloadBytes,
            RuntimeDirectory(dataDir), SitePackagesDirectory(dataDir), WorkerPath(dataDir));
    }

    public static string DescribePlan() =>
        $"Embedded Python {PythonVersion} x64 runtime (python-build-standalone {PythonRelease}): {PythonArchiveBytes:N0} bytes ({PythonArchiveBytes / 1048576d:F1} MiB), archive SHA-256 pinned. " +
        $"RapidOCR {RapidOcrPackageVersion} with its RTL extra (python-bidi, khatt) and ONNX Runtime CPU, {RapidOcrRequirements.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length} binary wheels, about {PackageDownloadBytes / 1048576d:F1} MiB: {PackagesSource}.";

    /// <summary>
    /// Ensures the RapidOCR runtime exists, is complete, and can import its modules.
    /// Existing valid files are reused. Bad or partial installs are repaired in
    /// staging folders; a working installation is never overwritten by a failure.
    /// The runtime directory is separate from Waraqa, OCRgraft, and llama.cpp.
    /// </summary>
    public static async Task<string> EnsureAsync(string dataDir, Action<string>? progress, CancellationToken token)
    {
        dataDir = Path.GetFullPath(dataDir);
        var gate = Locks.GetOrAdd(dataDir, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token);
        try
        {
            progress?.Invoke("Step 1/5 · Detect embedded Python 3.12 runtime and RapidOCR packages…");
            Directory.CreateDirectory(dataDir);
            var runtimeDir = RuntimeDirectory(dataDir);
            var sitePackages = SitePackagesDirectory(dataDir);

            if (File.Exists(PythonPath(dataDir)) && PackagesInstalled(dataDir) && WorkerRegistered(dataDir)
                && await VerifyImportsAsync(dataDir, token))
            {
                WriteMarker(dataDir, "reused");
                return $"Embedded Python {PythonVersion} runtime and RapidOCR {RapidOcrPackageVersion} packages already valid; reused ({runtimeDir}).";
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
                    progress?.Invoke("Step 2/5 · Reusing the verified Python runtime archive already in downloads (size and SHA-256 match).");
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
                var stage = Path.Combine(Path.GetDirectoryName(runtimeDir)!, ".ro-st-" + suffix);
                var install = Path.Combine(Path.GetDirectoryName(runtimeDir)!, ".ro-rd-" + suffix);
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

            // Step 3: pinned packages, installed into a short-named staging overlay.
            if (extractedFresh || !PackagesInstalled(dataDir) || !await VerifyImportsAsync(dataDir, token))
            {
                progress?.Invoke($"Step 3/5 · Installing pinned RapidOCR {RapidOcrPackageVersion} packages ({PackageDownloadBytes / 1048576d:F1} MiB)…");
                try
                {
                    foreach (var pattern in new[] { ".sp-*", ".site-packages-new-*" })
                        foreach (var stale in Directory.EnumerateDirectories(runtimeDir, pattern))
                            try { Directory.Delete(stale, true); } catch { }
                }
                catch { }
                var req = Path.Combine(runtimeDir, "rapidocr-requirements.txt");
                await File.WriteAllTextAsync(req, RapidOcrRequirements, new UTF8Encoding(false), token);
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
                    progress?.Invoke("Pinned RapidOCR packages installed and hash-verified.");
                }
                finally
                {
                    try { if (Directory.Exists(stagedOverlay)) Directory.Delete(stagedOverlay, true); } catch { }
                }
            }
            else progress?.Invoke("Pinned RapidOCR packages already valid; reused.");

            // Step 4: worker registration under the writable DataRoot.
            progress?.Invoke("Step 4/5 · Registering the RapidOCR worker script…");
            var bundledWorker = LightOcrEngine.FindWorkerSource(LightOcrEngine.RapidOcr);
            if (!WorkerRegistered(dataDir) || (bundledWorker is not null && !FilesEqual(bundledWorker, WorkerPath(dataDir))))
            {
                var source = bundledWorker
                    ?? throw new FileNotFoundException("The RapidOCR worker script (LightOCR/rapidocr_worker.py) is missing from the application bundle and no registered copy exists under data/workers/rapidocr-ar.");
                Directory.CreateDirectory(WorkerDirectory(dataDir));
                var temp = WorkerPath(dataDir) + ".tmp-" + Guid.NewGuid().ToString("N");
                File.Copy(source, temp, false);
                File.Move(temp, WorkerPath(dataDir), true);
            }
            if (!File.Exists(WorkerPath(dataDir))) throw new FileNotFoundException("RapidOCR worker registration failed.", WorkerPath(dataDir));

            // Step 5: import verification (Ready is written only after this passes).
            progress?.Invoke("Step 5/5 · Verifying RapidOCR imports and the RTL dependency in the embedded runtime…");
            var probe = await RunProcessAsync(py, ["-c", ImportProbe], new Dictionary<string, string?> { ["PYTHONPATH"] = sitePackages }, token);
            if (probe.ExitCode != 0 || !probe.Output.Contains("MOSS_IMPORT_OK", StringComparison.Ordinal))
                throw new InvalidOperationException("Embedded Python could not import the RapidOCR packages or the RTL dependency. " + Trim(probe.Output + " " + probe.Error, 800));
            WriteMarker(dataDir, "verified");
            progress?.Invoke("Runtime verified: embedded Python 3.12, pinned RapidOCR packages, worker and RTL dependency OK.");
            return $"Embedded Python {PythonVersion} runtime installed and verified at {runtimeDir}; RapidOCR {RapidOcrPackageVersion} imports OK; worker registered at {WorkerPath(dataDir)}.";
        }
        finally
        {
            gate.Release();
        }
    }

    static async Task<bool> VerifyImportsAsync(string dataDir, CancellationToken token)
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
            id = "rapidocr",
            runtime = "CPython " + PythonVersion + " embedded win-x64 (" + PythonRelease + ")",
            archiveUrl = PythonUrl,
            archiveBytes = PythonArchiveBytes,
            archiveSha256 = PythonArchiveSha256,
            packagesSource = PackagesSource,
            rapidocr = RapidOcrPackageVersion,
            modules = RequiredPackages,
            worker = WorkerPath(dataDir),
            independentFrom = new[] { "waraqa-py312", "ocrgraft-py312", "llama.cpp" },
            mode,
            verifiedUtc = DateTime.UtcNow.ToString("o"),
            tool = "MOSS RapidOCR embedded runtime provisioning"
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
