using System.IO;
using System.Linq;

namespace Moss.Native;

/// <summary>
/// Status helper for the optional Baidu Unlimited-OCR 2 engine.
/// Unlimited-OCR 2 requires an NVIDIA GPU with CUDA and a Python 3.10 runtime
/// with torch (CUDA), transformers, tokenizers, huggingface-hub, addict,
/// einops and easydict. CPU inference is not supported by the upstream model.
/// This helper only reports readiness; it does not provision or run inference.
/// </summary>
public static class UnlimitedOcr2Engine
{
    public static string ModelDirectory =>
        Path.Combine(ModelRegistry.DataDirectory, "models", "Unlimited-OCR-2");

    public static string WorkerPath =>
        Path.Combine(ModelRegistry.DataDirectory, "workers", "unlimited-ocr2", "worker.py");

    public static string RuntimeDirectory =>
        Path.Combine(ModelRegistry.DataDirectory, "runtimes", "unlimited-ocr2-py310");

    public static bool ModelFilesPresent =>
        File.Exists(Path.Combine(ModelDirectory, "config.json")) &&
        File.Exists(Path.Combine(ModelDirectory, "modeling_unlimitedocr.py")) &&
        Directory.EnumerateFiles(ModelDirectory, "*.safetensors").Any();

    public static bool WorkerPresent => File.Exists(WorkerPath);

    public static bool RuntimePresent => File.Exists(Path.Combine(RuntimeDirectory, "python.exe"));

    public static bool IsReady => ModelFilesPresent && WorkerPresent && RuntimePresent;
}