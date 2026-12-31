using System.Text;

namespace Moss.Native;

/// <summary>One model line in a Quick Setup result.</summary>
public sealed class QuickSetupItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Error { get; set; } = "";
}

/// <summary>Persisted result of one Quick Setup run (quick-setup-receipt.json in DataRoot).</summary>
public sealed class QuickSetupReceipt
{
    public DateTime StartedUtc { get; set; }
    public DateTime FinishedUtc { get; set; }
    public bool Cancelled { get; set; }
    public int DefaultEngineIndex { get; set; } = -1;
    public long TotalModelDiskBytes { get; set; }
    public long TotalRuntimeDiskBytes { get; set; }
    public List<QuickSetupItem> Succeeded { get; set; } = [];
    public List<QuickSetupItem> Failed { get; set; } = [];
    public List<QuickSetupItem> Skipped { get; set; } = [];

    public string DefaultEngineName => DefaultEngineIndex switch
    {
        0 => "Auto (hybrid)",
        2 => "PaddleOCR PP-OCRv5 Arabic",
        3 => "Windows OCR Arabic",
        4 => "Windows OCR English",
        5 => "Native PDF text",
        19 => "Arabic Books (light)",
        20 => "Fast general (light)",
        17 => "Nuqta Arabic OCR 0.8B Q4_K_M",
        _ => DefaultEngineIndex < 0 ? "not changed" : $"engine #{DefaultEngineIndex}"
    };

    public string ToSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Quick Setup result" + (Cancelled ? " (cancelled)" : ""));
        sb.AppendLine("Installed and verified: " + (Succeeded.Count == 0 ? "none" : string.Join(", ", Succeeded.Select(s => s.Name))));
        sb.AppendLine("Failed: " + (Failed.Count == 0 ? "none" : string.Join("; ", Failed.Select(f => $"{f.Name}: {f.Error}"))));
        sb.AppendLine("Skipped: " + (Skipped.Count == 0 ? "none" : string.Join("; ", Skipped.Select(s => $"{s.Name}: {s.Error}"))));
        sb.AppendLine($"Storage: models {TotalModelDiskBytes / 1048576d:F1} MB · runtimes {TotalRuntimeDiskBytes / 1048576d:F1} MB");
        sb.AppendLine("Recommended default engine: " + DefaultEngineName);
        return sb.ToString();
    }
}
