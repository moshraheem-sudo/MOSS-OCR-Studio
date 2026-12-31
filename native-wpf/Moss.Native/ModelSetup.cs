using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace Moss.Native;

public sealed partial class ModelManagerView
{
    Task Storage()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose model and runtime storage (restart required)" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            var config = MainWindow.StorageConfigPath;
            Directory.CreateDirectory(Path.GetDirectoryName(config)!);
            File.WriteAllText(config,dialog.FolderName);
            _message.Text = "Restart to use " + dialog.FolderName + ". Existing files stay in place.";
        }
        return Task.CompletedTask;
    }

    /// <summary>Shared install/verify path used by both the per-row Download button and Quick Setup.</summary>
    async Task InstallEntryAsync(ModelEntry m, CancellationToken token, bool local, bool light, bool nuqta)
    {
        if (m.Id == "ocria")
        {
            if (!Confirm($"Install OCRia-nano 1.5 (Research edition)?\n\nDownload: 60,279,839 bytes (57.5 MiB) of model files.\nRuntime: shared Microsoft ONNX Runtime 1.31.1; about 82.9 MiB archive only if it is not already installed.\nHardware: Windows x64 CPU with local ONNX Runtime.\nRAM: about 4 GB minimum, 8 GB recommended.\nLicense: Modified OpenRAIL-M (research purposes only; not available in the Public edition).\nFiles stay under: {ModelRegistry.OcriaDirectory}\n\nThe model becomes Ready only after worker verification and real Arabic OCR inference.", m.Name))
                throw new OperationCanceledException();
            await RuntimeManagerView.EnsureOnnxRuntimeAsync(Window.GetWindow(this)!, token,
                message => _message.Text = $"{message} · then installing {m.Name}");
            if (m.SizeBytes > 0 && await _verify()) _message.Text = "OCRia verified";
            else _message.Text = await InstallOcria() ? "OCRia ready" : "OCRia installation incomplete";
        }
        else if (m.Id == "paddle")
        {
            await InstallPaddleProvisioned(m, token);
        }
        else if (PaddleProfileOf(m.Id) is { } downloadProfile)
        {
            await RuntimeManagerView.EnsureOnnxRuntimeAsync(Window.GetWindow(this)!, token,
                message => _message.Text = $"{message} · then installing {m.Name}");
            await InstallPaddleProfile(downloadProfile, m);
        }
        else if (m.Id == "paddleocr-vl-1.8")
        {
            await PaddleVlRuntimeProvisioner.EnsureAsync(DataDirectory, msg =>
            {
                if (Dispatcher.CheckAccess()) _message.Text = msg;
                else Dispatcher.BeginInvoke(new Action(() => _message.Text = msg));
            }, token);
            await Weights(m, true, token);
            _message.Text = "Verifying llama.cpp server startup and model loading through the server API…";
            var loadCheck = await PaddleVlRuntimeProvisioner.VerifyLlamaModelLoadAsync(DataDirectory, token);
            _message.Text = $"PaddleOCR-VL-1.8 installed: {loadCheck}. Run Document Parsing in the PaddleOCR-VL workspace to complete inference verification.";
        }
        else if (light)
        {
            await InstallLightEngine(m, token);
        }
        else if (nuqta)
        {
            // Nuqta needs the llama.cpp CPU runtime as a dependency. Install it
            // automatically before the weights (fresh DataRoot, one click).
            if (!File.Exists(NuqtaWorker.ServerPath)) await SetupNuqtaRuntime(false);
            token.ThrowIfCancellationRequested();
            if (m.Id == "nuqta-4b")
            {
                var avail = NuqtaWorker.AvailablePhysicalRamBytes();
                if (avail > 0 && avail < 5L * 1024 * 1024 * 1024)
                    throw new InvalidOperationException($"Nuqta 4B warning: this profile needs about 6 GB RAM plus the Safe Mode reserve, but available physical RAM is {avail / 1073741824d:F1} GB. Close other apps or use Nuqta 0.8B (about 1.6 GB). No 4B weights were downloaded.");
            }
            await Weights(m, true, token);
        }
        else
        {
            await Weights(m, true, token);
        }
    }

    /// <summary>Runs the complete Quick Setup sequence for the user-approved models:
    /// sequential download, isolated runtime install, file verification, real OCR test,
    /// Ready marking, optional default-engine selection and a persisted receipt.</summary>
    public async Task<QuickSetupReceipt> RunQuickSetupAsync(IReadOnlyList<string> ids, CancellationToken external = default)
    {
        if (_busy) throw new InvalidOperationException("Another Model Manager operation is already running.");
        if (_autoConfirm) throw new InvalidOperationException("Quick Setup is already running.");
        _busy = true; _autoConfirm = true;
        _table.IsEnabled = false;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(external);
        _quickSetupToken = cts.Token;
        _cancelSource = cts; _cancel.Visibility = Visibility.Visible;
        var receipt = new QuickSetupReceipt { StartedUtc = DateTime.UtcNow };
        var entries = ModelRegistry.Build(_ready(), _paddleState, _languages);
        var defaultCandidate = -1;
        var defaultPriority = new[] { "paddle", "rapidocr", "waraqa", "win-ar", "win-en", "nuqta-0.8b" };
        try
        {
            foreach (var id in ids.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cts.Token.ThrowIfCancellationRequested();
                var m = entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
                if (m is null) { receipt.Failed.Add(new QuickSetupItem { Id = id, Error = "Unknown model id." }); continue; }
                try
                {
                    if (m.Id is "win-ar" or "win-en")
                    {
                        if (m.State == ModelState.Ready) receipt.Succeeded.Add(new QuickSetupItem { Id = m.Id, Name = m.Name, Detail = "Windows language pack present." });
                        else receipt.Skipped.Add(new QuickSetupItem { Id = m.Id, Name = m.Name, Error = "Required Windows language pack is not installed." });
                        continue;
                    }
                    _verified.Remove(m.Id);
                    _cancelSource = cts;
                    _downloadCommand = m.Id switch { "paddle" or "paddle-en" or "sq-tiny" or "sq-small" or "sq-medium" => "paddle_cancel", _ => null };
                    _message.Text = $"Quick Setup: installing {m.Name}…";
                    var local = true;
                    var light = LightOcrEngine.SpecForId(m.Id) is not null;
                    var nuqta = m.Id.StartsWith("nuqta-", StringComparison.Ordinal);
                    await InstallEntryAsync(m, cts.Token, local, light, nuqta);
                    if (m.Id == "paddle")
                    {
                        await VerifyPaddle(cts.Token);
                        if (!_paddleReady) throw new InvalidOperationException(_message.Text);
                    }
                    else if (PaddleProfileOf(m.Id) is { } profile)
                    {
                        if (!await VerifyPaddleProfile(profile, m)) throw new InvalidOperationException(_message.Text);
                    }
                    else if (nuqta && _nuqtaVerify is not null)
                    {
                        var corpus = FindBenchmarkCorpus();
                        if (corpus is null) throw new InvalidOperationException("Benchmark corpus not found; model downloaded but not verified.");
                        await _nuqtaVerify(m.EngineIndex, corpus, cts.Token);
                    }
                    _broken.Remove(m.Id);
                    receipt.Succeeded.Add(new QuickSetupItem { Id = m.Id, Name = m.Name, Detail = _message.Text });
                }
                catch (OperationCanceledException)
                {
                    receipt.Cancelled = true;
                    receipt.Skipped.Add(new QuickSetupItem { Id = m.Id, Name = m.Name, Error = "Cancelled by user." });
                    break;
                }
                catch (Exception ex)
                {
                    App.LogError("QuickSetup." + m.Id, ex);
                    receipt.Failed.Add(new QuickSetupItem { Id = m.Id, Name = m.Name, Error = ex.Message });
                }
                await RefreshPaddle();
                Refresh();
            }
            if (!cts.Token.IsCancellationRequested)
            {
                foreach (var id in defaultPriority)
                {
                    var item = entries.FirstOrDefault(e => e.Id == id);
                    if (item is null || item.EngineIndex < 0) continue;
                    if (receipt.Succeeded.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)))
                    {
                        defaultCandidate = item.EngineIndex;
                        break;
                    }
                }
                if (defaultCandidate >= 0 && _applyEngine is not null)
                {
                    try { await _applyEngine(defaultCandidate); receipt.DefaultEngineIndex = defaultCandidate; }
                    catch (Exception ex) { receipt.Failed.Add(new QuickSetupItem { Id = "default", Error = "Default engine not set: " + ex.Message }); }
                }
            }
            try
            {
                var root = DataDirectory;
                receipt.TotalModelDiskBytes = Directory.Exists(Path.Combine(root, "models")) ? Size(Path.Combine(root, "models")) : 0;
                receipt.TotalRuntimeDiskBytes = Directory.Exists(Path.Combine(root, "runtimes")) ? Size(Path.Combine(root, "runtimes")) : 0;
            }
            catch { }
            receipt.FinishedUtc = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(DataDirectory);
                System.IO.File.WriteAllText(Path.Combine(DataDirectory, "quick-setup-receipt.json"),
                    JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
        finally
        {
            _autoConfirm = false; _quickSetupToken = default;
            _cancel.Visibility = Visibility.Collapsed; _downloadCommand = null;
            _cancelSource = null; _busy = false; _table.IsEnabled = true;
            try { Refresh(); } catch { }
        }
        var summary = receipt.ToSummary();
        _message.Text = summary.Replace("\n", " · ");
        return receipt;
    }

    static string? FindBenchmarkCorpus() => new[]
    {
        Path.Combine(AppContext.BaseDirectory, "corpus"),
        Path.Combine(DataDirectory, "corpus"),
        Path.Combine(Directory.GetCurrentDirectory(), "work", "corpus")
    }.FirstOrDefault(d => File.Exists(Path.Combine(d, "ar-scan.pdf")) && File.Exists(Path.Combine(d, "en-scan.pdf"))
        && File.Exists(Path.Combine(d, "mixed-scan.pdf")) && File.Exists(Path.Combine(d, "ground_truth.json")));

    async Task InstallLightEngine(ModelEntry m, CancellationToken token)
    {
        var spec = LightOcrEngine.SpecForId(m.Id) ?? throw new InvalidOperationException($"Unknown light engine {m.Id}.");
        var waraqa = spec.Id == LightOcrEngine.Waraqa.Id;
        if (!waraqa && spec.Id != LightOcrEngine.RapidOcr.Id)
            throw new InvalidOperationException($"{m.Name} automatic runtime provisioning is not implemented for this engine. No runtime files were changed.");
        var data = DataDirectory;
        var planReady = waraqa ? LightRuntimeProvisioner.Plan(data).Ready : RapidOcrRuntimeProvisioner.Plan(data).Ready;
        var runtimeFolder = waraqa ? LightRuntimeProvisioner.RuntimeDirectory(data) : RapidOcrRuntimeProvisioner.RuntimeDirectory(data);
        var workerPath = waraqa ? LightRuntimeProvisioner.WorkerPath(data) : RapidOcrRuntimeProvisioner.WorkerPath(data);
        var describe = waraqa ? LightRuntimeProvisioner.DescribePlan() : RapidOcrRuntimeProvisioner.DescribePlan();
        var runtimeBytes = waraqa
            ? LightRuntimeProvisioner.PythonArchiveBytes + LightRuntimeProvisioner.PackageDownloadBytes
            : RapidOcrRuntimeProvisioner.PythonArchiveBytes + RapidOcrRuntimeProvisioner.PackageDownloadBytes;
        var missingFiles = new List<(Weight File, long Bytes)>();
        foreach (var file in Files(m))
        {
            if (await Valid(file.Path, file.Hash, token, file.Algorithm)) continue;
            missingFiles.Add((file, file.ExpectedBytes ?? 0));
        }
        var modelTotal = missingFiles.Sum(x => x.Bytes);
        var availableRam = NuqtaWorker.AvailablePhysicalRamBytes();
        var details =
            $"{m.Name} needs its own embedded Python 3.12 runtime, pinned Python packages, worker script, and model files.\n\n" +
            $"Runtime: {describe}\n" +
            $"Runtime folder: {runtimeFolder}\n" +
            $"Worker path: {workerPath}\n" +
            (planReady ? "Existing valid runtime found; it will be verified and reused.\n" : $"Runtime download: about {runtimeBytes / 1048576d:F1} MiB (Python archive plus wheels).\n") +
            $"Model files to download: {missingFiles.Count} file(s), {modelTotal:N0} bytes ({modelTotal / 1048576d:F2} MiB).\n" +
            $"License: {spec.License} (code and weights). RAM estimate: about {spec.EstimatedRamBytes / 1048576d:F0} MB plus adaptive Safe Mode reserve. Available physical RAM now: {availableRam / 1073741824d:F1} GB.\n" +
            "Files go under the configured data folder, so a Program Files installation also works. No system Python is needed.\n\n" +
            "The download installs runtime and packages, registers the worker, installs the model, verifies imports, and runs a real Arabic OCR test. " +
            $"{m.Name} becomes Ready only if that test succeeds.";
        if (!Confirm(details, m.Name))
            throw new OperationCanceledException();
        Action<string> report = message =>
        {
            if (Dispatcher.CheckAccess()) _message.Text = message;
            else Dispatcher.BeginInvoke(new Action(() => _message.Text = message));
        };
        string runtimeMessage;
        try
        {
            runtimeMessage = waraqa
                ? await LightRuntimeProvisioner.EnsureAsync(data, report, token)
                : await RapidOcrRuntimeProvisioner.EnsureAsync(data, report, token);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { throw new InvalidOperationException($"Runtime dependency failed for {m.Name} (Python runtime, packages, or worker): " + ex.Message, ex); }
        _message.Text = runtimeMessage + " Installing model files…";
        try
        {
            await Weights(m, true, token, skipConfirm: true);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { throw new InvalidOperationException($"Model download failed for {m.Name}: " + ex.Message, ex); }
        try
        {
            _message.Text = "Model files verified. Running the real Arabic OCR test…";
            var verified = await LightOcrEngine.VerifyAsync(m.EngineIndex, token);
            _verified.Add(m.Id);
            _message.Text = verified;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { throw new InvalidOperationException($"OCR inference test failed for {m.Name} (model is not Ready): " + ex.Message, ex); }
    }

    static async Task<bool> Valid(string path,string expected,CancellationToken token,string algorithm = "SHA256")
    {
        if (!File.Exists(path) || expected.Length == 0) return false;
        await using var input = File.OpenRead(path);
        if (algorithm == "MD5")
            return Convert.ToHexString(await MD5.HashDataAsync(input,token)).Equals(expected,StringComparison.OrdinalIgnoreCase);
        if (!expected.StartsWith("blob:"))
            return Convert.ToHexString(await SHA256.HashDataAsync(input,token)).Equals(expected,StringComparison.OrdinalIgnoreCase);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(System.Text.Encoding.ASCII.GetBytes($"blob {input.Length}\0"));
        byte[] buffer = new byte[65536];
        int n;
        while ((n = await input.ReadAsync(buffer,token)) > 0) hash.AppendData(buffer,0,n);
        return Convert.ToHexString(hash.GetHashAndReset()).Equals(expected[5..],StringComparison.OrdinalIgnoreCase);
    }


    async Task Transfer(Weight file,string temp,long total,long done,Stopwatch clock,CancellationToken token)
    {
        await DownloadHelper.DownloadAsync(Client,file.Url,temp,file.ExpectedBytes ?? 0,token,message =>
        {
            _message.Text = message;
            var percent = double.TryParse(message.Split('%')[0],out var p) ? p : 0;
            _progress.Value = Math.Clamp(percent,0,100);
        });
    }
}

