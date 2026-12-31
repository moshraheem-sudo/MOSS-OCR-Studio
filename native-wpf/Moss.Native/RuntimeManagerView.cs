using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace Moss.Native;

internal static class RuntimeManagerView
{
    internal static async Task EnsureOnnxRuntimeAsync(Window owner, CancellationToken token, Action<string>? report = null)
    {
        const string version = "1.31.1";
        const long archiveBytes = 82_929_944;
        const string archiveSha = "5869e26bb25314375f2d5ef1877e3ea06b1543d6c710e6e4a1ec2f7177ab4b2c";
        const string runtimeSha = "cb2fa518b18356617f6f9f460c012501da2819ec7e5c1d80bd8f5de20492db0c";
        const string providersSha = "8cea20be64259950cda8643af0ed42c2a424400fc3bb9bb29f9a35cee6b3419f";
        const long runtimeBytes = 17_253_728, providersBytes = 21_816;
        const string url = "https://github.com/microsoft/onnxruntime/releases/download/v1.31.1/onnxruntime-win-x64-1.31.1.zip";
        var data = ModelRegistry.DataDirectory;
        var target = Path.Combine(data, "runtimes", "onnxruntime");
        var runtimePath = Path.Combine(target, "onnxruntime.dll");
        var providersPath = Path.Combine(target, "onnxruntime_providers_shared.dll");
        static async Task<bool> Valid(string path, long size, string hash, CancellationToken ct)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != size) return false;
            await using var stream = File.OpenRead(path);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).Equals(hash, StringComparison.OrdinalIgnoreCase);
        }
        if (await Valid(runtimePath, runtimeBytes, runtimeSha, token) && await Valid(providersPath, providersBytes, providersSha, token))
        {
            report?.Invoke($"ONNX Runtime {version} already installed and verified.");
            return;
        }
        var existingRuntime = Path.Combine(ModelRegistry.OcriaDirectory, "runtime", "onnxruntime.dll");
        if (await Valid(existingRuntime, runtimeBytes, runtimeSha, token))
        {
            Directory.CreateDirectory(target);
            var tempRuntime = runtimePath + ".new";
            await using (var input = File.OpenRead(existingRuntime))
            await using (var output = new FileStream(tempRuntime, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                await input.CopyToAsync(output, token);
            if (!await Valid(tempRuntime, runtimeBytes, runtimeSha, token)) { File.Delete(tempRuntime); throw new InvalidDataException("Existing OCRia ONNX Runtime failed shared-runtime verification."); }
            File.Move(tempRuntime, runtimePath, true);
            report?.Invoke($"Reused the verified ONNX Runtime {version} already installed with OCRia-nano.");
            return;
        }
        if (MessageBox.Show(owner, $"Install Microsoft ONNX Runtime {version} for the selected PaddleOCR profile?\n\nOfficial Windows x64 package: {archiveBytes:N0} bytes ({archiveBytes / 1048576d:F1} MiB). The two required DLLs will be SHA-256 verified and installed under {target}.", "Install ONNX Runtime", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            throw new OperationCanceledException("ONNX Runtime installation was declined.");
        var downloadDir = Path.Combine(data, "downloads"); Directory.CreateDirectory(downloadDir);
        var archive = Path.Combine(downloadDir, "onnxruntime-win-x64-1.31.1.zip.download");
        var driveRoot = Path.GetPathRoot(Path.GetFullPath(downloadDir));
        if (driveRoot is not null && new DriveInfo(driveRoot).AvailableFreeSpace < archiveBytes * 4)
            throw new IOException($"At least {archiveBytes * 4:N0} bytes of free space are required for ONNX Runtime download and staging.");
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 }) { Timeout = TimeSpan.FromMinutes(30) };
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var offset = File.Exists(archive) ? new FileInfo(archive).Length : 0;
                if (offset >= archiveBytes) offset = 0;
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (offset > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                var append = offset > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                if (!append) offset = 0;
                var expectedRemaining = archiveBytes - offset;
                if (response.Content.Headers.ContentLength is long length && length != expectedRemaining)
                    throw new InvalidDataException($"ONNX Runtime archive length {length:N0} does not match expected remainder {expectedRemaining:N0}.");
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = new FileStream(archive, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
                var buffer = new byte[65536]; var done = offset; int count;
                while ((count = await input.ReadAsync(buffer, token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, count), token); done += count;
                    if (done > archiveBytes) throw new InvalidDataException("ONNX Runtime archive exceeded the pinned size.");
                    report?.Invoke($"Downloading ONNX Runtime {version} · {done / 1048576d:F1} / {archiveBytes / 1048576d:F1} MiB · {done * 100d / archiveBytes:F1}% · attempt {attempt}/3");
                }
                await output.FlushAsync(token);
                // Release the write handle before hashing, zip extraction and cleanup.
                // Keeping it open made the first download appear as a file lock on
                // Windows and forced unnecessary retries.
                await output.DisposeAsync();
                if (new FileInfo(archive).Length != archiveBytes) throw new IOException("ONNX Runtime download ended early; partial bytes remain for retry.");
                await using (var stream = File.OpenRead(archive))
                    if (!Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(archiveSha, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("ONNX Runtime archive SHA-256 mismatch; package was rejected.");

                var staging = target + ".staging"; var backup = target + ".backup";
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                Directory.CreateDirectory(staging);
                try
                {
                    using var zip = ZipFile.OpenRead(archive);
                    foreach (var file in new[] { "onnxruntime.dll", "onnxruntime_providers_shared.dll" })
                    {
                        token.ThrowIfCancellationRequested();
                        var entry = zip.GetEntry($"onnxruntime-win-x64-{version}/lib/{file}")
                            ?? throw new InvalidDataException($"Official ONNX Runtime archive is missing {file}.");
                        var path = Path.Combine(staging, file);
                        entry.ExtractToFile(path, true);
                        var expectedSize = file == "onnxruntime.dll" ? runtimeBytes : providersBytes;
                        var expectedHash = file == "onnxruntime.dll" ? runtimeSha : providersSha;
                        if (!await Valid(path, expectedSize, expectedHash, token)) throw new InvalidDataException($"ONNX Runtime {file} failed size/SHA-256 verification.");
                    }
                    token.ThrowIfCancellationRequested();
                    if (Directory.Exists(backup)) Directory.Delete(backup, true);
                    if (Directory.Exists(target)) Directory.Move(target, backup);
                    try { Directory.Move(staging, target); }
                    catch { if (Directory.Exists(backup) && !Directory.Exists(target)) Directory.Move(backup, target); throw; }
                    if (Directory.Exists(backup)) Directory.Delete(backup, true);
                }
                finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                File.Delete(archive);
                report?.Invoke($"ONNX Runtime {version} installed and verified.");
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (InvalidDataException) { try { File.Delete(archive); } catch { } throw; }
            catch (Exception ex) { last = ex; if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(2 * attempt), token); }
        }
        throw new IOException($"ONNX Runtime install failed after three attempts; partial download was retained for retry. {last?.Message}", last);
    }
}
