using System.IO;

namespace Moss.Native;

/// <summary>Authoritative model/engine registry shared by the toolbar, the
/// Model Manager, saved settings and the OCR dispatch. File-system facts are
/// probed here exactly once per call site; worker-verified readiness (OCRia
/// session load, PaddleOCR hash/session verification) is passed in by the
/// caller because only the worker can prove it. A model is never reported
/// Ready merely because its files exist.</summary>
public enum ModelState
{
    Available,
    NotInstalled,
    PartiallyInstalled,
    Installed,
    RuntimeMissing,
    VerificationRequired,
    Ready,
    RepairRequired,
    LicenseRestricted
}

public static class ModelStateText
{
    public static string Label(ModelState state) => state switch
    {
        ModelState.Available => "Available on disk",
        ModelState.NotInstalled => "Not installed",
        ModelState.PartiallyInstalled => "Partially installed",
        ModelState.RuntimeMissing => "Runtime missing",
        ModelState.VerificationRequired => "Verification required",
        ModelState.Installed => "Installed",
        ModelState.Ready => "Ready",
        ModelState.RepairRequired => "Repair required",
        ModelState.LicenseRestricted => "Unavailable — Research edition only",
        _ => "Unknown"
    };
}

public sealed class ModelEntry
{
    public string Id = "";
    public string Name = "";
    public string Languages = "";
    public int EngineIndex = -1;
    public ModelState State = ModelState.NotInstalled;
    public long SizeBytes;
    public string Detail = "";
    public string PrimaryDir = "";
    public string Category = "Multilingual OCR";
    public string Capabilities = "";

    public string StateLabel => ModelStateText.Label(State);
    public string SizeLabel => SizeBytes > 0
        ? $"{SizeBytes:N0} bytes ({SizeBytes / 1048576d:F1} MiB)"
        : "no files";
}

/// <summary>An evaluated candidate model that is NOT operational: no files are
/// present, nothing was downloaded, and no inference has run. Candidates are
/// shown for transparency only; they never appear as selectable engines and
/// have no Download/Set-Default action until a real, verified integration
/// (weights inspected, tensors contract-checked, inference benchmarked on
/// the Arabic/English ladder) promotes them into Build() above.</summary>
public sealed class CandidateEntry
{
    public string Name = "";
    public string Languages = "";
    public string Weights = "";
    public string License = "";
    public string Verdict = "";
    public ModelState State = ModelState.NotInstalled;
}


public static class ModelRegistry
{
    // On-demand downloading does not bypass the OCRia-nano Modified OpenRAIL-M license.
    // Enabled only in RESEARCH_EDITION (Debug/Research); disabled in PUBLIC_EDITION (Release/Public).
    // See LICENSE_AUDIT.md and MODEL_LICENSES.json.
#if RESEARCH_EDITION
    public static bool OcriaDownloadEnabled => true;
#else
    public static bool OcriaDownloadEnabled => false;
#endif

    public static string DataDirectory => MainWindow.ResolveDataDirectory();

    public static string OcriaDirectory => Path.Combine(DataDirectory, "models", "ocria-nano");
    public static string PaddleDirectory => Path.Combine(DataDirectory, "models", "paddle-ppocrv5-ar");
    public static string RuntimesDirectory => Path.Combine(DataDirectory, "runtimes");
    public static string EngineProfileSuggestion()
    {
        try
        {
            var hw = HardwareBackend.Detect();
            var gb = hw.TotalPhysicalRamBytes / 1073741824d;
            if (hw.TotalPhysicalRamBytes > 0 && hw.TotalPhysicalRamBytes < 8L * 1024 * 1024 * 1024)
                return $"Engine profile suggestion: PC memory {gb:F1} GB (< 8 GB) — use OCRia-nano 1.5 or a light CPU engine (Arabic Books / Fast general). PaddleOCR-VL needs more memory.";
            return $"Engine profile suggestion: PC memory {gb:F1} GB — PaddleOCR-VL is suitable for complex documents; OCRia-nano or light engines are faster for simple pages.";
        }
        catch { return "Engine profile suggestion: use OCRia-nano or a light engine on small PCs; use PaddleOCR-VL for complex documents."; }
    }
    public static ModelState OcriaState(bool ocriaReady)
    {
        var bytes = Directory.Exists(OcriaDirectory) ? Directory.GetFiles(OcriaDirectory)
            .Where(f => Path.GetExtension(f) is ".onnx" or ".bin").Sum(FileSize) : 0;
        var manifest = File.Exists(Path.Combine(OcriaDirectory, "manifest.json"));
#if RESEARCH_EDITION
        return ocriaReady && manifest && bytes > 0 ? ModelState.Ready
            : manifest ? ModelState.VerificationRequired
            : bytes > 0 ? ModelState.PartiallyInstalled
            : ModelState.NotInstalled;
#else
        _ = ocriaReady; _ = manifest; _ = bytes;
        return ModelState.LicenseRestricted;
#endif
    }

    public static string Nuqta08Directory => Path.Combine(DataDirectory, "models", "nuqta-0.8b");
    public static string Nuqta4bDirectory => Path.Combine(DataDirectory, "models", "nuqta-4b");
    public static string NuqtaRuntimeDirectory => Path.Combine(DataDirectory, "runtime", "llama-cpp", "b13159-cpu");
    public const string Nuqta08ModelSha256 = "e68f6da1531330fa499e30f4b8d240936299ee6e1e2865dd01aa8ec482960f07";
    public const string Nuqta08ProjectorSha256 = "ca24aaf3a572147676411ba661f754eeadb66aa1daf8d133dc001e556370ed41";
    public const string Nuqta4bModelSha256 = "f404e54dbedd6984058b512c5401fa3288b3debf14f4213cd1bc2ce31e961e5e";
    public const string Nuqta4bProjectorSha256 = "69499fb23498321a16c6467084e55cf9a294d69b49809c8b962df5db4ab11026";

    /// <summary>Path of the persistent verification receipt for a managed model.
    /// Written only after the worker has verified the files (size + SHA-256 pins,
    /// YAML/dictionary contracts, ONNX session load); see
    /// <see cref="WriteVerificationReceipt"/>.</summary>
    public static string VerificationReceiptPath(string directory, string id) =>
        Path.Combine(directory, $"moss-verified-{id}.json");

    /// <summary>Persists a verification receipt recording the exact length and
    /// SHA-256 of every verified file (paths stored relative to the receipt
    /// directory, so a relocated install stays valid). The receipt is the
    /// durable record of a past successful worker verification; it is only
    /// trusted while every recorded file still matches byte-for-byte.</summary>
    public static void WriteVerificationReceipt(string directory, string id, IEnumerable<string> absolutePaths)
    {
        Directory.CreateDirectory(directory);
        var files = new List<object>();
        foreach (var path in absolutePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            using var stream = File.OpenRead(path);
            files.Add(new
            {
                rel = Path.GetRelativePath(directory, path).Replace('\\', '/'),
                length = info.Length,
                sha256 = Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant()
            });
        }
        var payload = new { id, verifiedUtc = DateTime.UtcNow.ToString("o"), tool = "MOSS worker verification (size/SHA-256 + session load)", files };
        File.WriteAllText(VerificationReceiptPath(directory, id),
            System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>True only while a stored receipt exists, parses, names this
    /// model, and every expected file still exists with the recorded length
    /// and SHA-256. Any change, corruption, truncation, missing file or
    /// unreadable receipt returns false, so the model falls back to
    /// "Verification required" and can be re-verified (never silently trusted).</summary>
    public static bool VerificationReceiptValid(string directory, string id, IEnumerable<string> absolutePaths)
    {
        try
        {
            var receipt = VerificationReceiptPath(directory, id);
            if (!File.Exists(receipt)) return false;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(receipt));
            var root = doc.RootElement;
            if (!root.TryGetProperty("id", out var idEl) || idEl.GetString() != id) return false;
            if (!root.TryGetProperty("files", out var files) || files.ValueKind != System.Text.Json.JsonValueKind.Array) return false;
            var recorded = files.EnumerateArray().ToList();
            var expected = absolutePaths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (recorded.Count == 0 || recorded.Count != expected.Count) return false;
            foreach (var path in expected)
            {
                var rel = Path.GetRelativePath(directory, path).Replace('\\', '/');
                var record = recorded.FirstOrDefault(r =>
                    string.Equals(r.TryGetProperty("rel", out var relEl) ? relEl.GetString() : null, rel, StringComparison.OrdinalIgnoreCase));
                if (record.ValueKind == System.Text.Json.JsonValueKind.Undefined) return false;
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != record.GetProperty("length").GetInt64()) return false;
                using var sha = System.Security.Cryptography.SHA256.Create();
                using var stream = File.OpenRead(path);
                if (!string.Equals(Convert.ToHexString(sha.ComputeHash(stream)), record.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        catch { return false; }
    }

    public static bool NuqtaBenchmarkValid(int engineIndex)
    {
        var dir = engineIndex == 18 ? Nuqta4bDirectory : Nuqta08Directory;
        var id = engineIndex == 18 ? "nuqta-4b" : "nuqta-0.8b";
        var model = Path.Combine(dir, engineIndex == 18 ? "nuqta-ocr-4b-Q4_K_M.gguf" : "nuqta-ocr-0.8b-Q4_K_M.gguf");
        var projector = Path.Combine(dir, engineIndex == 18 ? "nuqta-ocr-4b-mmproj-f16.gguf" : "nuqta-ocr-0.8b-mmproj-f16.gguf");
        var receipt = Path.Combine(dir, "moss-benchmark.json");
        if (!File.Exists(model) || !File.Exists(projector) || !File.Exists(receipt) || !File.Exists(Path.Combine(NuqtaRuntimeDirectory, "llama-server.exe"))) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(receipt));
            var root = doc.RootElement;
            if (root.GetProperty("profile").GetString() != id || root.GetProperty("runtime").GetString() != "b13159" || !root.GetProperty("stable").GetBoolean()) return false;
            if (root.GetProperty("coldStartupSeconds").GetDouble() <= 0 || root.GetProperty("peakWorkingSetBytes").GetInt64() <= 0) return false;
            var files = root.GetProperty("files");
            var expectedHashes = engineIndex == 18 ? new[] { Nuqta4bModelSha256, Nuqta4bProjectorSha256 } : new[] { Nuqta08ModelSha256, Nuqta08ProjectorSha256 };
            var expectedLengths = engineIndex == 18 ? new long[] { 2_899_676_000, 672_423_072 } : new long[] { 559_595_520, 204_986_688 };
            var index = 0;
            foreach (var path in new[] { model, projector })
            {
                var record = files.EnumerateArray().FirstOrDefault(item =>
                    string.Equals(item.GetProperty("name").GetString(), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
                if (record.ValueKind == System.Text.Json.JsonValueKind.Undefined) return false;
                var info = new FileInfo(path);
                if (info.Length != expectedLengths[index] || info.Length != record.GetProperty("length").GetInt64() ||
                    info.LastWriteTimeUtc.Ticks != record.GetProperty("lastWriteTicks").GetInt64() ||
                    record.GetProperty("sha256").GetString() != expectedHashes[index]) return false;
                index++;
            }
            var pages = root.GetProperty("pages");
            return pages.GetArrayLength() == 3 && new[] { "ar", "en", "mixed" }.All(lang => pages.EnumerateArray().Any(page =>
                page.GetProperty("language").GetString() == lang && page.GetProperty("ok").GetBoolean() &&
                page.GetProperty("seconds").GetDouble() > 0 && page.GetProperty("cer").GetDouble() >= 0 && page.GetProperty("wer").GetDouble() >= 0));
        }
        catch { return false; }
    }

    public static long FileSize(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
        catch { return 0; }
    }

    public static long DirectorySize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    /// <summary>Non-operational candidates evaluated from publisher cards and
    /// file metadata. No entries become selectable until local inference and
    /// the Arabic/English benchmark pass. See CHECKPOINT.md for evidence.</summary>
    public static List<CandidateEntry> Candidates() => new()
    {
        new() { Name = "Nuqta Arabic OCR 0.8B Q4_K_M (GGUF + vision projector)", Languages = "Arabic (printed; visible diacritics), mixed Arabic/English", Weights = "nuqta-ocr-0.8b-Q4_K_M.gguf 559,595,520 B + nuqta-ocr-0.8b-mmproj-f16.gguf 204,986,688 B = 764,582,208 B total", License = "Apache-2.0", Verdict = "RECOMMENDED CPU DEFAULT for Arabic OCR; verified CER 1.3% / WER 1.5% at 1696 MiB peak RAM. Publisher reports about 1.6 GB RAM, Q4_K_M CPU timing 21 s at 1.2 MP / 39 s at 2.4 MP (8-thread laptop), and strong printed tashkeel handling. Slower than current lightweight OCR paths; value is Arabic diacritics and document reading. Requires llama.cpp mtmd with Qwen3.5 support and both GGUF files. HF ETag SHA-256: model 3ae5de8b53b2b4b37899ed43b445c7a658f8cc7c607793fdfaccd9f6fed6103e; mmproj d30b1a27498bef7e72e5c182ea7561ccb2ef5a13bad56f6b73926c1e413fff5c.", State = ModelState.VerificationRequired },
        new() { Name = "Nuqta Arabic OCR 4B Q4_K_M (advanced; GGUF + vision projector)", Languages = "Arabic printed documents, diacritics and tables", Weights = "nuqta-ocr-4b-Q4_K_M.gguf 2,899,676,000 B + nuqta-ocr-4b-mmproj-f16.gguf 672,423,072 B = 3,572,099,072 B total", License = "Apache-2.0", Verdict = "OPTIONAL ADVANCED PROFILE; verified equal CER/WER at 6312 MiB peak RAM. Keep optional, not default. Publisher reports about 6 GB RAM and about 2.5 minutes per 2.4 MP page on CPU; publisher reports improved document/table accuracy versus 0.8B. Keep CPU profile off by default; hardware offload only after driver/resource validation. Requires llama.cpp mtmd/Qwen3.5 and both files. HF ETag SHA-256: model c2543e99104056b0d4cb3564b22d75d5152d338a7ba168ba2bc6907457d0c3ed; mmproj f5aedf09d89c1453bc669a2ed8436f91cf02c7eb9aaf4e6a0da1468abfd55d1a.", State = ModelState.VerificationRequired },
        new() { Name = "Squiddle PP-OCRv6 Medium recognizer (ONNX)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "ONNX 64,149,038 B; ~64.3 MB profile with dict/config; existing Paddle detector reused", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (Squiddle PP-OCRv6 Medium, worker profile sq-medium): same CTC contract as Small. Publisher CER 3.9% on Kraken test, not MOSS; diplomatic conventions may differ from modern OCR. ONNX SHA-256 not published in sidecar.", State = ModelState.VerificationRequired },
        new() { Name = "Squiddle PP-OCRv6 Small recognizer (ONNX)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "ONNX 13,590,885 B; ~13.7 MB profile with dict/config; existing Paddle detector reused", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (Squiddle PP-OCRv6 Small, worker profile sq-small): 96 px RGB lines; CTC softmax [batch,time,1623], blank 0, dict class offset +1; needs 96 px preprocessing and tested Arabic logical-order decoding. Publisher CER 5.4% is Kraken's test, not MOSS. Publisher does not expose ONNX SHA-256 in squiddle.json.", State = ModelState.VerificationRequired },
        new() { Name = "Squiddle PP-OCRv6 Tiny recognizer (ONNX)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "ONNX 3,153,019 B; ~3.28 MB profile with dict/config; existing Paddle detector reused", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (Squiddle PP-OCRv6 Tiny, worker profile sq-tiny): same CTC contract as Small. Publisher CER 8.7% on Kraken test, not MOSS. ONNX SHA-256 pinned from the publisher repository LFS hash.", State = ModelState.VerificationRequired },
        new() { Name = "Kraken PP-OCRv6 native safetensors (small-models-for-glam)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "small.safetensors 13,065,380 B", License = "Apache-2.0", Verdict = "SUPERSEDED for this app by Squiddle's ONNX conversion of this model family: the original requires Kraken/Python runtime and cannot use the existing ONNX worker.", State = ModelState.RuntimeMissing },
        new() { Name = "PaddleOCR v5 English recognizer (en_PP-OCRv5_mobile_rec_onnx)", Languages = "English", Weights = "ONNX 7,848,423 B SHA-256 b5f833dfc5d0eb71da397b4efa06ebeee9b431b690a47d6af40d77d8eabc557f; yml 3,964 B; generated dict 1,416 B; reuse installed Paddle detector", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (PaddleOCR v5 English, worker profile en): pinned upstream; same single CTC worker path with LTR decode. Not operational until Model Manager Verify loads both sessions and MOSS inference/benchmark passes.", State = ModelState.VerificationRequired },
        new() { Name = "PaddleOCR v6 Small detector + recognizer (ONNX)", Languages = "Documented Chinese/English; Arabic not documented", Weights = "det 9,880,512 B + rec 21,159,378 B = 31,039,890 B, plus configs", License = "Apache-2.0", Verdict = "DEFERRED: recognition is CTC+NRTR multi-head, unlike this worker's single CTC output; requires custom decoder and tensor validation. Does not provide verified Arabic support; detector adds 9.88 MB instead of reusing current detector. Mirror-published hashes require upstream confirmation.", State = ModelState.VerificationRequired },
        new() { Name = "Arabic PP-OCRv6 Small rec (medyas experimental)", Languages = "Arabic printed", Weights = "PaddleInference inference.pdiparams 12,381,492 B + config/dict; no ONNX file", License = "Apache-2.0", Verdict = "PROMISING BUT NOT CURRENTLY LOADABLE: publisher now provides a deployable PaddleInference export (the earlier checkpoint claiming no deployable export is stale), but not ONNX. Model card reports 10.2% selection CER / 13.5% held-out CER and 47.3% held-out WER; these are publisher results, not MOSS. Needs conversion/ORT contract and local benchmark.", State = ModelState.VerificationRequired },
        new() { Name = "ocrs (robertknight) + RTen models", Languages = "Latin only (upstream README)", Weights = "RTen detector 2,523,564 B + recognizer 9,716,444 B = 12,240,008 B", License = "Engine Apache-2.0/MIT; weights CC-BY-SA-4.0", Verdict = "EXCLUDED: publisher says Latin-only and early preview; misses Arabic and duplicates English OCR. RTen is a new inference dependency (not in this app's ORT path); model ShareAlike terms need separate distribution review.", State = ModelState.RepairRequired },
        new() { Name = "docTR Mobile ONNX (openmasq/doctr-onnx)", Languages = "Latin-script documents", Weights = "DB 16,076,966 B + CRNN 8,331,379 B = 24,408,345 B", License = "Apache-2.0", Verdict = "DEFERRED/REDUNDANT: publisher SHA-256: DB 5a82788a1907dccec9978c756f56d386fd2242597ba2630322da063af44cf4d3; CRNN d89bbd3e732261c341c4cd50e3ad879233c852062866fd55b32c7d431dce301d. Card targets Latin-script documents; needs separate DB+CRNN pipeline beside the smaller English CTC candidate.", State = ModelState.VerificationRequired },
        new() { Name = "TrOCR Small Printed (Xenova ONNX)", Languages = "English printed receipts (SROIE)", Weights = "Full repo 832 MB; quantized encoder+decoder pair about 63.6 MB plus tokenizer/config", License = "Model-weight license not explicit on linked model card", Verdict = "EXCLUDED: English-only autoregressive encoder-decoder, needs image-line crops and token generation; highly redundant. Model license and MOSS throughput/accuracy are not established.", State = ModelState.RepairRequired },
        new() { Name = "TrOCR Small Handwritten (Microsoft)", Languages = "English handwriting", Weights = "pytorch_model.bin 246 MB", License = "No explicit license shown on linked small-model card", Verdict = "EXCLUDED: English-only autoregressive model; linked checkpoint is PyTorch rather than ONNX and its required runtime/weight license are not established. Redundant for current multilingual OCR goals.", State = ModelState.RepairRequired },
        new() { Name = "Kraken Arabic historical manuscripts (Archatext Arams-28k)", Languages = "Historical Arabic handwriting", Weights = "arman_run1_best.mlmodel 20,139,390 B (174 output classes)", License = "CC-BY-NC-SA-4.0", Verdict = "EXCLUDED from the distributable catalog: non-commercial/share-alike model license conflicts with the app's general distribution; Kraken-native format also needs separate runtime and line segmentation. Domain-limited, not general Arabic print OCR.", State = ModelState.RepairRequired }
    };

    /// <summary>Builds every model entry. Worker-proven facts are parameters:
    /// ocriaReady (session loaded and verified by the worker), paddleState
    /// (worker paddle_status state string), windowsLanguages (installed packs).</summary>
    public static List<ModelEntry> Build(bool ocriaReady, string paddleState, IReadOnlyList<string> windowsLanguages)
    {
        var entries = new List<ModelEntry>();

        entries.Add(new ModelEntry { Id="auto", Name="Auto Hybrid OCR", Languages="PDF text + installed OCR", State=ModelState.Ready, EngineIndex=0, Category="Multilingual OCR", Capabilities="Uses embedded PDF text and installed OCR engines; no separate model files." });
        var ocriaBytes = Directory.Exists(OcriaDirectory) ? Directory.GetFiles(OcriaDirectory)
            .Where(f => Path.GetExtension(f) is ".onnx" or ".bin").Sum(FileSize) : 0;
        var ocriaManifest = File.Exists(Path.Combine(OcriaDirectory, "manifest.json"));
        entries.Add(new ModelEntry
        {
            Id = "ocria", Name = "OCRia-nano 1.5", Languages = "Arabic, English", EngineIndex = 1,
            Category = "Arabic CPU OCR", Capabilities = "Arabic and English printed pages; local ONNX Runtime CPU; Modified OpenRAIL-M research license.",
            State = OcriaState(ocriaReady),
            SizeBytes = ocriaBytes,
            PrimaryDir = OcriaDirectory,
            Detail = $"Dir: {OcriaDirectory}\nManifest: {(ocriaManifest ? "present" : "MISSING")}\n" +
                     $"License: Modified OpenRAIL-M (Research Purposes only; excluded from Public Edition — see LICENSE_AUDIT.md).\n" +
                     (OcriaDownloadEnabled
                        ? "Runtime: local ONNX Runtime (bundled); readiness is proven by the worker session load, not by files alone."
                        : "Not bundled and not available in this Public edition; download, verification, and selection are disabled by the license.")
        });

        var paddleFiles = new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }
            .Count(f => File.Exists(Path.Combine(PaddleDirectory, f)));
        entries.Add(new ModelEntry
        {
            Id = "paddle", Name = "PaddleOCR PP-OCRv5 Arabic", Languages = "Arabic", EngineIndex = 2,
            Category = "Arabic CPU OCR", Capabilities = "Arabic printed text and digits; local ONNX Runtime CPU; tables and diacritics are not a verified feature.",
            State = paddleState switch
            {
                "ready" => ModelState.Ready,
                "installed" => ModelState.VerificationRequired,
                "partial" => ModelState.PartiallyInstalled,
                "repair_required" => ModelState.RepairRequired,
                "downloading" => ModelState.PartiallyInstalled,
                _ => paddleFiles == 5 ? ModelState.VerificationRequired
                    : paddleFiles > 0 ? ModelState.PartiallyInstalled
                    : ModelState.NotInstalled
            },
            SizeBytes = DirectorySize(PaddleDirectory),
            PrimaryDir = PaddleDirectory,
            Detail = $"Dir: {PaddleDirectory}\nFiles present: {paddleFiles}/5 (det.onnx/det.yml, rec.onnx/rec.yml, rec_dict.txt)\n" +
                     "Integrity: SHA-256 pins + YAML/dictionary checks in the Rust worker; Ready only after the isolated --paddle-worker loads both ONNX sessions."
        });

        var hasArabic = windowsLanguages.Any(l => l.StartsWith("ar", StringComparison.OrdinalIgnoreCase));
        var hasEnglish = windowsLanguages.Any(l => l.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        entries.Add(new ModelEntry
        {
            Id = "win-ar", Name = "Windows OCR Arabic", Languages = "Arabic (ar-SA)", EngineIndex = 3,
            Category = "Arabic CPU OCR", Capabilities = "Arabic printed text using the installed Windows OCR language pack.",
            State = hasArabic ? ModelState.Ready : ModelState.RuntimeMissing,
            SizeBytes = 0,
            PrimaryDir = "",
            Detail = $"System engine (Windows.Media.Ocr). Installed language packs: {(windowsLanguages.Count == 0 ? "none detected" : string.Join(", ", windowsLanguages))}. " +
                     (hasArabic ? "Arabic pack present." : "No Arabic pack detected; add Arabic (Saudi Arabia) in Windows Settings > Time & language > Language.")
        });
        entries.Add(new ModelEntry
        {
            Id = "win-en", Name = "Windows OCR English", Languages = "English (en-US)", EngineIndex = 4,
            Category = "Multilingual OCR", Capabilities = "English printed text using the installed Windows OCR language pack.",
            State = hasEnglish ? ModelState.Ready : ModelState.RuntimeMissing,
            SizeBytes = 0,
            PrimaryDir = "",
            Detail = $"System engine (Windows.Media.Ocr). Installed language packs: {(windowsLanguages.Count == 0 ? "none detected" : string.Join(", ", windowsLanguages))}. " +
                     (hasEnglish ? "English pack present." : "No English pack detected; add English in Windows Settings > Time & language > Language.")
        });

        entries.Add(new ModelEntry
        {
            Id = "native-pdf", Name = "Native PDF text", Languages = "Embedded text (any)", EngineIndex = 5,
            Category = "Multilingual OCR", Capabilities = "Reads an existing PDF text layer only; scanned pages need an OCR engine.",
            State = ModelState.Ready,
            SizeBytes = 0,
            PrimaryDir = "",
            Detail = "System engine: PDFium through the local Rust worker (text layer only; scanned pages are reported, not OCRed, by this engine)."
        });

        entries.Add(PaddleProfileEntry("paddle-en", "PaddleOCR PP-OCRv5 English", 13, "paddle-ppocrv5-en", 7_848_423, false));
        entries.Add(PaddleProfileEntry("sq-tiny", "Squiddle PP-OCRv6 Tiny", 14, "squiddle-ppocrv6-tiny-rec", 3_153_019, true));
        entries.Add(PaddleProfileEntry("sq-small", "Squiddle PP-OCRv6 Small", 15, "squiddle-ppocrv6-small-rec", 13_590_885, true));
        entries.Add(PaddleProfileEntry("sq-medium", "Squiddle PP-OCRv6 Medium", 16, "squiddle-ppocrv6-medium-rec", 64_149_038, true));
        entries.Add(NuqtaEntry("nuqta-0.8b", "Nuqta Arabic OCR 0.8B Q4_K_M", 17, Nuqta08Directory,
            "nuqta-ocr-0.8b-Q4_K_M.gguf", 559_595_520, "nuqta-ocr-0.8b-mmproj-f16.gguf", 204_986_688,
            "Arabic CPU OCR", "Printed Arabic with visible diacritics, mixed Arabic/English, and prompted Markdown tables; Apache-2.0; CPU llama.cpp; about 1.6 GB RAM; Ready only after real Arabic/English/mixed inference."));
        entries.Add(NuqtaEntry("nuqta-4b", "Nuqta Arabic OCR 4B Q4_K_M (Advanced)", 18, Nuqta4bDirectory,
            "nuqta-ocr-4b-Q4_K_M.gguf", 2_899_676_000, "nuqta-ocr-4b-mmproj-f16.gguf", 672_423_072,
            "Arabic Document AI", "Optional advanced printed Arabic document and table profile with visible diacritics and mixed Arabic/English; Apache-2.0; CPU needs about 6 GB RAM; independent download and separate verification."));
        var pvl = PaddleVlEngine.GetStatus();
        var pvlBytes = FileSize(PaddleVlEngine.GgufModelPath)
            + FileSize(PaddleVlEngine.VisionProjectorPath)
            + FileSize(Path.Combine(PaddleVlEngine.LayoutDirectory, "inference.pdiparams"));
        entries.Add(new ModelEntry
        {
            Id = "paddleocr-vl-1.8",
            Name = "PaddleOCR-VL-1.8 + PP-DocLayoutV4",
            Languages = "Arabic, English, Mixed (6 modes)",
            EngineIndex = 19,
            Category = "Arabic Document AI",
            Capabilities = "Document parsing with layout boxes, reading order, tables, formulas, charts, and OCR; Arabic/English/mixed; CPU verified on a 21-page PDF.",
            PrimaryDir = PaddleVlEngine.GgufDirectory,
            SizeBytes = pvlBytes,
            State = pvl.IsFullyInstalled
                    ? (PaddleVlRuntimeProvisioner.RuntimeReady(DataDirectory) && PaddleVlRuntimeProvisioner.LlamaReady(DataDirectory) &&
                       VerificationReceiptValid(PaddleVlEngine.GgufDirectory, "paddleocr-vl-1.8", PaddleVlEngine.ModelFilePaths)
                        ? ModelState.Ready : ModelState.VerificationRequired)
                : pvl.GgufModelPresent && pvl.VisionProjectorPresent && pvl.LayoutModelPresent ? ModelState.RuntimeMissing
                : pvlBytes > 0 ? ModelState.PartiallyInstalled
                : ModelState.NotInstalled,
            Detail = $"GGUF: {(pvl.GgufModelPresent ? "ok" : "missing")} · mmproj: {(pvl.VisionProjectorPresent ? "ok" : "missing")} · " +
                     $"PP-DocLayoutV4: {(pvl.LayoutModelPresent ? "ok" : "missing")} · " +
                     $"llama-server ({pvl.ResolvedBackend}): {(pvl.LlamaServerPresent ? "ok" : "missing")}"
        });
        foreach (var light in LightOcrEngine.Specs)
        {
            var lightProbe = LightOcrEngine.Probe(light.Id);
            entries.Add(new ModelEntry
            {
                Id = light.Id,
                Name = light.Name,
                Languages = light.Id == LightOcrEngine.Waraqa.Id ? "Arabic (printed modern and classical books)" : "Arabic (printed; general pages)",
                EngineIndex = light.EngineIndex,
                Category = light.Id == LightOcrEngine.Waraqa.Id ? "Arabic Books OCR" : "Arabic CPU OCR",
                Capabilities = light.Id == LightOcrEngine.Waraqa.Id ? "Printed Arabic books, modern and classical; tables and diacritics are not advertised." : "General printed Arabic pages; CPU ONNX; tables and diacritics are not advertised.",
                PrimaryDir = LightOcrEngine.ModelDirectory(light),
                SizeBytes = lightProbe.PresentBytes,
                State = lightProbe.PresentBytes == 0 ? ModelState.NotInstalled
                    : !lightProbe.ModelsPresent || !lightProbe.SizesMatch ? ModelState.RepairRequired
                    : !lightProbe.RuntimePresent ? ModelState.RuntimeMissing
                    : lightProbe.ReceiptValid ? ModelState.Ready
                    : ModelState.VerificationRequired,
                Detail = $"Provider: {light.Provider}\nLicense: {light.License} (code and model weights)\nModel files: {lightProbe.PresentBytes:N0} / {lightProbe.TotalBytes:N0} bytes\n" +
                         $"Runtime: embedded CPU Python + ONNX Runtime (no system Python install); lazy-loaded only when selected and unloaded after use.\n" +
                         $"{light.Description}\n{lightProbe.Summary}"
            });
        }
        return entries;
    }

    static ModelEntry NuqtaEntry(string id, string name, int index, string dir, string modelName, long modelSize, string projectorName, long projectorSize, string category, string capabilities)
    {
        var model = Path.Combine(dir, modelName); var projector = Path.Combine(dir, projectorName);
        var modelOk = FileSize(model) == modelSize; var projectorOk = FileSize(projector) == projectorSize;
        var runtime = File.Exists(Path.Combine(NuqtaRuntimeDirectory, "llama-server.exe"));
        var complete = modelOk && projectorOk;
        var ram = index == 18 ? "~6 GB RAM" : "~1.6 GB RAM";
        return new ModelEntry
        {
            Id = id, Name = name, Languages = "Arabic, English, mixed", EngineIndex = index,
            Category = category, Capabilities = capabilities,
            PrimaryDir = dir, SizeBytes = FileSize(model) + FileSize(projector),
            State = complete ? runtime ? NuqtaBenchmarkValid(index) ? ModelState.Ready : ModelState.VerificationRequired : ModelState.RuntimeMissing
                : modelOk || projectorOk ? ModelState.PartiallyInstalled : ModelState.NotInstalled,
            Detail = $"GGUF + required mmproj · {ram} published estimate · x64 CPU llama.cpp (2 threads); optional acceleration is not enabled. " +
                $"Runtime: {(runtime ? "present" : "install separately in Model Manager")}. Ready requires a successful local Arabic/English/mixed benchmark."
        };
    }

    /// Catalog entry for a Paddle-family recognizer profile sharing the Arabic
    /// profile's detector. Installed means the recognizer files match their
    /// pinned sizes; Ready additionally requires the Model Manager Verify
    /// (worker loads both ONNX sessions), which the caller tracks.
    private static ModelEntry PaddleProfileEntry(string id, string name, int index, string dirName, long expectedRecSize, bool dictTxt)
    {
        var dir = Path.Combine(DataDirectory, "models", dirName);
        var recPath = Path.Combine(dir, "rec.onnx");
        var recOk = File.Exists(recPath) && new FileInfo(recPath).Length == expectedRecSize;
        var dictOk = File.Exists(Path.Combine(dir, "rec_dict.txt"));
        var ymlOk = File.Exists(Path.Combine(dir, "rec.yml"));
        var dictPresent = !dictTxt || File.Exists(Path.Combine(dir, "dict.txt"));
        var ownComplete = recOk && dictOk && ymlOk && dictPresent;
        var anyOwn = Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any();
        var detOk = File.Exists(Path.Combine(PaddleDirectory, "det.onnx")) && File.Exists(Path.Combine(PaddleDirectory, "det.yml"));
        return new ModelEntry
        {
            Id = id, Name = name, EngineIndex = index,
            Category = "Multilingual OCR",
            Capabilities = id == "paddle-en" ? "English printed text; ONNX CPU; tables and diacritics not advertised." : "Publisher lists 44 languages and 10 scripts including Arabic and English; printed text only; local benchmark required and tables/diacritics not verified.",
            Languages = id == "paddle-en" ? "English" : "Arabic + English (publisher claim: 44 languages/10 scripts)",
            PrimaryDir = dir,
            SizeBytes = DirectorySize(dir),
            State = ownComplete ? detOk ? ModelState.Installed : ModelState.RuntimeMissing
                : anyOwn ? ModelState.PartiallyInstalled : ModelState.NotInstalled,
            Detail = $"Dir: {dir}\nDetector: shared PP-OCRv5 detector in {PaddleDirectory} ({(detOk ? "present" : "MISSING - downloading this profile first offers (with your confirmation) to install the shared detector; it is stored once and reused by all Paddle profiles")})\n" +
                     "Recognizer pinned by exact size + SHA-256 (publisher LFS hash) in the Rust worker; YAML/dictionary contract-checked at install. " +
                     "Run Verify in the Model Manager: Ready only after the isolated --paddle-worker loads both ONNX sessions. No inference has been benchmarked yet."
        };
    }
}


