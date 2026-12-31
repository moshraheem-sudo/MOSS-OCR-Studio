using System.IO;
using System.Text.Json;

namespace Moss.Native;

/// <summary>Compatibility level between a model and the computer.</summary>
public enum CompatibilityLevel
{
    FullyCompatible,
    CompatibleCpu,
    CompatibleNvidiaGpu,
    CompatibleWithLimitations,
    InsufficientRam,
    InsufficientVram,
    InsufficientDisk,
    MissingOsComponent,
    IncompatibleRuntime,
    NotSupported
}

/// <summary>Machine-readable requirements for one model/engine. Values come from
/// verified model specs in the source (LightOcrEngine, paddle.rs, ModelRegistry)
/// and are used for system compatibility and Quick Setup recommendations.</summary>
public sealed class ModelRequirement
{
    public string ModelId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool CpuSupported { get; set; } = true;
    public bool GpuSupported { get; set; }
    public double MinimumRamGb { get; set; }
    public double RecommendedRamGb { get; set; }
    public double EstimatedDownloadMb { get; set; }
    public double EstimatedDiskMb { get; set; }
    public string Runtime { get; set; } = "";
    public string[] Languages { get; set; } = [];
    public string PerformanceTier { get; set; } = "";
    public bool IsSystemEngine { get; set; }
    public bool QuickSetupCandidate { get; set; }
    public string Notes { get; set; } = "";
}

/// <summary>Authoritative requirements manifest and compatibility evaluator.</summary>
public static class ModelRequirements
{
    public const string ManifestFileName = "model-requirements.json";

    public static IReadOnlyList<ModelRequirement> All { get; } =
    [
        new() { ModelId = "win-ar", DisplayName = "Windows OCR Arabic", IsSystemEngine = true, QuickSetupCandidate = true,
            CpuSupported = true, MinimumRamGb = 0, RecommendedRamGb = 0, Runtime = "windows-ocr", Languages = ["ar"], PerformanceTier = "fast",
            Notes = "Built into Windows. Needs the Arabic language pack." },
        new() { ModelId = "win-en", DisplayName = "Windows OCR English", IsSystemEngine = true, QuickSetupCandidate = true,
            CpuSupported = true, MinimumRamGb = 0, RecommendedRamGb = 0, Runtime = "windows-ocr", Languages = ["en"], PerformanceTier = "fast",
            Notes = "Built into Windows. Needs the English language pack." },
        new() { ModelId = "native-pdf", DisplayName = "Native PDF text", IsSystemEngine = true,
            CpuSupported = true, MinimumRamGb = 0, RecommendedRamGb = 0, Runtime = "pdfium", Languages = ["any"], PerformanceTier = "fast",
            Notes = "Reads an existing PDF text layer only." },
        new() { ModelId = "rapidocr", DisplayName = "Fast general (light) — RapidOCR", QuickSetupCandidate = true,
            CpuSupported = true, MinimumRamGb = 2, RecommendedRamGb = 4, EstimatedDownloadMb = 12, EstimatedDiskMb = 350,
            Runtime = "isolated-python-312", Languages = ["ar", "en"], PerformanceTier = "fast",
            Notes = "Embedded CPython 3.12 + ONNX Runtime. Fast general pages." },
        new() { ModelId = "waraqa", DisplayName = "Arabic Books (light) — Waraqa", QuickSetupCandidate = true,
            CpuSupported = true, MinimumRamGb = 2, RecommendedRamGb = 4, EstimatedDownloadMb = 224, EstimatedDiskMb = 650,
            Runtime = "isolated-python-312", Languages = ["ar"], PerformanceTier = "balanced",
            Notes = "Embedded CPython 3.12 + ONNX Runtime. Printed Arabic books." },
        new() { ModelId = "paddle", DisplayName = "PaddleOCR PP-OCRv5 Arabic", QuickSetupCandidate = true,
            CpuSupported = true, MinimumRamGb = 4, RecommendedRamGb = 8, EstimatedDownloadMb = 13, EstimatedDiskMb = 300,
            Runtime = "onnxruntime", Languages = ["ar"], PerformanceTier = "fast",
            Notes = "Shared ONNX Runtime with OCRia; Arabic printed text." },
        new() { ModelId = "paddle-en", DisplayName = "PaddleOCR PP-OCRv5 English",
            CpuSupported = true, MinimumRamGb = 4, RecommendedRamGb = 8, EstimatedDownloadMb = 8, EstimatedDiskMb = 300,
            Runtime = "onnxruntime", Languages = ["en"], PerformanceTier = "fast",
            Notes = "Shares the PP-OCRv5 detector with the Arabic profile." },
        new() { ModelId = "ocria", DisplayName = "OCRia-nano 1.5",
            CpuSupported = true, MinimumRamGb = 4, RecommendedRamGb = 8, EstimatedDownloadMb = 58, EstimatedDiskMb = 250,
            Runtime = "onnxruntime", Languages = ["ar", "en"], PerformanceTier = "fast",
            Notes = "Research editions only (Modified OpenRAIL-M license)." },
        new() { ModelId = "sq-tiny", DisplayName = "Squiddle PP-OCRv6 Tiny",
            CpuSupported = true, MinimumRamGb = 4, RecommendedRamGb = 8, EstimatedDownloadMb = 3, EstimatedDiskMb = 300,
            Runtime = "onnxruntime", Languages = ["ar", "en"], PerformanceTier = "fast",
            Notes = "Shares the PP-OCRv5 detector." },
        new() { ModelId = "sq-small", DisplayName = "Squiddle PP-OCRv6 Small",
            CpuSupported = true, MinimumRamGb = 4, RecommendedRamGb = 8, EstimatedDownloadMb = 14, EstimatedDiskMb = 300,
            Runtime = "onnxruntime", Languages = ["ar", "en"], PerformanceTier = "balanced",
            Notes = "Shares the PP-OCRv5 detector." },
        new() { ModelId = "sq-medium", DisplayName = "Squiddle PP-OCRv6 Medium",
            CpuSupported = true, MinimumRamGb = 4, RecommendedRamGb = 8, EstimatedDownloadMb = 64, EstimatedDiskMb = 350,
            Runtime = "onnxruntime", Languages = ["ar", "en"], PerformanceTier = "balanced",
            Notes = "Shares the PP-OCRv5 detector." },
        new() { ModelId = "nuqta-0.8b", DisplayName = "Nuqta Arabic OCR 0.8B Q4_K_M", QuickSetupCandidate = true,
            CpuSupported = true, MinimumRamGb = 4, RecommendedRamGb = 8, EstimatedDownloadMb = 729, EstimatedDiskMb = 1000,
            Runtime = "llama.cpp", Languages = ["ar", "en", "mixed"], PerformanceTier = "balanced",
            Notes = "GGUF + mmproj; optional llama.cpp CPU runtime." },
        new() { ModelId = "nuqta-4b", DisplayName = "Nuqta Arabic OCR 4B Q4_K_M (Advanced)",
            CpuSupported = true, MinimumRamGb = 8, RecommendedRamGb = 16, EstimatedDownloadMb = 3407, EstimatedDiskMb = 4500,
            Runtime = "llama.cpp", Languages = ["ar", "en", "mixed"], PerformanceTier = "quality",
            Notes = "Large; not offered for Quick Setup." },
        new() { ModelId = "paddleocr-vl-1.8", DisplayName = "PaddleOCR-VL-1.8 + PP-DocLayoutV4",
            CpuSupported = true, MinimumRamGb = 8, RecommendedRamGb = 16, EstimatedDownloadMb = 2500, EstimatedDiskMb = 5000,
            Runtime = "paddle-vl-python+llama.cpp", Languages = ["ar", "en", "mixed"], PerformanceTier = "quality",
            Notes = "Document parsing with layout/tables/formulas; not offered for Quick Setup." }
    ];

    public static ModelRequirement? ForId(string id) =>
        All.FirstOrDefault(r => string.Equals(r.ModelId, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Evaluates a model against detected hardware facts.</summary>
    public static (CompatibilityLevel Level, string Reason) Evaluate(ModelRequirement req, SystemCheckResult sys)
    {
        if (!sys.IsWindowsX64)
            return (CompatibilityLevel.NotSupported, "Requires Windows x64.");
        if (req.IsSystemEngine)
        {
            if (req.ModelId == "win-ar" && !sys.HasArabicLanguagePack)
                return (CompatibilityLevel.MissingOsComponent, "Windows Arabic language pack not installed.");
            if (req.ModelId == "win-en" && !sys.HasEnglishLanguagePack)
                return (CompatibilityLevel.MissingOsComponent, "Windows English language pack not installed.");
            return (CompatibilityLevel.FullyCompatible, "System engine ready.");
        }
        var ramGb = sys.TotalRamBytes / 1073741824d;
        var diskMb = sys.DataRootFreeBytes / 1048576d;
        if (ramGb > 0 && ramGb < req.MinimumRamGb)
            return (CompatibilityLevel.InsufficientRam, $"Needs at least {req.MinimumRamGb:F0} GB RAM; this PC has {ramGb:F1} GB.");
        if (diskMb > 0 && diskMb < req.EstimatedDiskMb)
            return (CompatibilityLevel.InsufficientDisk, $"Needs about {req.EstimatedDiskMb:F0} MB disk; {diskMb:F0} MB free on the data drive.");
        if (req.Runtime.Contains("llama.cpp") && !sys.WorkerPresent && !sys.CudaDriverPresent)
            return (CompatibilityLevel.CompatibleWithLimitations, "Needs the optional llama.cpp CPU runtime (downloaded on demand).");
        if (sys.HasNvidiaGpu && req.GpuSupported)
            return (CompatibilityLevel.CompatibleNvidiaGpu, "NVIDIA GPU detected; CPU path verified, GPU optional.");
        if (ramGb >= req.RecommendedRamGb)
            return (CompatibilityLevel.FullyCompatible, "Meets recommended RAM and disk.");
        return (CompatibilityLevel.CompatibleCpu, "Runs on CPU with enough RAM for the minimum; less than recommended.");
    }

    /// <summary>Fast, lightweight models ranked by tier then download size, filtered to compatible ones.</summary>
    public static List<ModelRequirement> RecommendedQuickSetup(SystemCheckResult sys)
    {
        return All
            .Where(r => r.QuickSetupCandidate)
            .Select(r => (Req: r, Eval: Evaluate(r, sys)))
            .Where(x => x.Eval.Level is CompatibilityLevel.FullyCompatible or CompatibilityLevel.CompatibleCpu or CompatibilityLevel.CompatibleNvidiaGpu or CompatibilityLevel.CompatibleWithLimitations)
            .OrderBy(x => x.Req.PerformanceTier == "fast" ? 0 : 1)
            .ThenBy(x => x.Req.EstimatedDownloadMb)
            .Select(x => x.Req)
            .ToList();
    }

    /// <summary>Writes the machine-readable requirements manifest into the data directory.</summary>
    public static string WriteManifest(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        var path = Path.Combine(dataDirectory, ManifestFileName);
        File.WriteAllText(path, JsonSerializer.Serialize(All, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }
}
