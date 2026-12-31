using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Moss.Native;

/// <summary>One page result from PaddleOCR-VL. Stored independently in the document checkpoint.</summary>
public sealed class PaddleVlPageResult
{
    public string DocumentId { get; set; } = "";
    public int Page { get; set; }
    public int PageIndex { get; set; }
    public string ResultId => $"{DocumentId}:{PageIndex}:{Task}";
    public string Status { get; set; } = "done";
    public string? Error { get; set; }
    /// <summary>Backend model inference time for this page (monotonic timer).</summary>
    public double ElapsedSeconds { get; set; }
    /// <summary>Full HTTP request wall time from the app to the backend and back (render + queue + inference).</summary>
    public double RequestWallSeconds { get; set; }
    /// <summary>Time spent rendering the page preview before recognition.</summary>
    public double PreviewRenderSeconds { get; set; }
    /// <summary>Backend overhead: RequestWallSeconds minus ElapsedSeconds (render, queue, serialization).</summary>
    public double QueueSeconds { get; set; }
    public string Task { get; set; } = "parse";
    public string Text { get; set; } = "";
    public string RawMarkdown { get; set; } = "";
    public bool Partial { get; set; }
    public List<JsonElement> Regions { get; set; } = [];
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    [JsonIgnore] public bool IsDone => Status == "done";
}

/// <summary>Run and page timing totals with explicit definitions. All values use monotonic timers.</summary>
public sealed class PaddleVlDocumentTiming
{
    public string Definition { get; set; } = "LastRunWallSeconds is the wall clock of the most recent Entire Document run (including model init, preview render, requests and saves). LastRunInferenceSeconds is the sum of backend inference times for pages completed in that run; LastRunAverageInferenceSeconds divides it by pages that succeeded in that run. TotalPageInferenceSeconds is the sum of ElapsedSeconds over all saved completed pages (possibly from several runs). It can exceed LastRunWallSeconds when earlier runs contributed pages. CumulativeRunWallSeconds sums wall clocks of all runs that processed this checkpoint.";
    public double LastRunWallSeconds { get; set; }
    public int LastRunPagesProcessed { get; set; }
    public int LastRunPagesCompleted { get; set; }
    public double LastRunInferenceSeconds { get; set; }
    public double LastRunAverageInferenceSeconds { get; set; }
    public double LastRunModelInitializationSeconds { get; set; }
    public double LastRunPreviewRenderSeconds { get; set; }
    public double LastRunRequestWallSeconds { get; set; }
    public double LastRunQueueSeconds { get; set; }
    public bool LastRunWasResume { get; set; }
    public int ResumedPagesPresent { get; set; }
    public double CumulativeRunWallSeconds { get; set; }
    public int CumulativeRunCount { get; set; }
    public double TotalPageInferenceSeconds { get; set; }
    public double AveragePageInferenceSeconds { get; set; }
    public string CompletedAtUtc { get; set; } = "";
}

/// <summary>Document processing state for one document hash and one task mode.</summary>
public sealed class PaddleVlDocumentCheckpoint
{
    public string Sha256 { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Kind { get; set; } = "pdf";
    public string Task { get; set; } = "parse";
    public int PageCount { get; set; }
    public int PdfDpi { get; set; } = 180;
    public string UpdatedAt { get; set; } = "";
    public string State { get; set; } = "in-progress";
    public Dictionary<int, PaddleVlPageResult> Pages { get; set; } = [];
    public PaddleVlDocumentTiming Timing { get; set; } = new();
}

/// <summary>Page-level checkpoint store and document-level export helpers.</summary>
public static class PaddleVlDocumentStore
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static readonly JsonSerializerOptions JsonPretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string CheckpointDirectory(string dataDirectory, string sha256)
        => Path.Combine(dataDirectory, "paddle-vl", "checkpoints", sha256);

    public static string CheckpointPath(string dataDirectory, string sha256, string task)
        => Path.Combine(CheckpointDirectory(dataDirectory, sha256), task + ".json");

    public static PaddleVlDocumentCheckpoint? Load(string dataDirectory, string sha256, string task)
    {
        try
        {
            var path = CheckpointPath(dataDirectory, sha256, task);
            if (!File.Exists(path)) return null;
            var checkpoint = JsonSerializer.Deserialize<PaddleVlDocumentCheckpoint>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
            if (checkpoint is null) return null;
            checkpoint.Pages ??= [];
            checkpoint.Timing ??= new();
            return checkpoint;
        }
        catch { return null; }
    }

    public static void Save(string dataDirectory, PaddleVlDocumentCheckpoint checkpoint)
    {
        var dir = CheckpointDirectory(dataDirectory, checkpoint.Sha256);
        Directory.CreateDirectory(dir);
        checkpoint.UpdatedAt = DateTime.UtcNow.ToString("O");
        var path = CheckpointPath(dataDirectory, checkpoint.Sha256, checkpoint.Task);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(checkpoint, JsonOptions), new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    public static string PageHeading(int page) => $"Page {page}";

    public static string BuildCombinedMarkdown(PaddleVlDocumentCheckpoint checkpoint, IEnumerable<int>? pagesOnly = null, bool raw = true)
    {
        var wanted = pagesOnly is null ? null : new HashSet<int>(pagesOnly);
        var sb = new StringBuilder();
        for (var page = 1; page <= checkpoint.PageCount; page++)
        {
            if (wanted is not null && !wanted.Contains(page)) continue;
            if (!checkpoint.Pages.TryGetValue(page, out var result)) continue;
            if (sb.Length > 0) sb.Append("\n\n---\n\n");
            if (result.IsDone)
            {
                sb.Append("--- Page ").Append(page).Append(" ---\n");
                var text = raw ? (string.IsNullOrWhiteSpace(result.Text) ? result.RawMarkdown : result.Text) : result.RawMarkdown;
                sb.Append(text ?? "");
            }
            else
            {
                sb.Append("--- Page ").Append(page).Append(" (FAILED) ---\n");
                sb.Append("[Page ").Append(page).Append(" failed: ").Append(result.Error ?? "unknown error").Append(']');
            }
        }
        return sb.ToString();
    }

    public static string BuildStructuredJson(PaddleVlDocumentCheckpoint checkpoint)
    {
        var pages = checkpoint.Pages.Values.OrderBy(p => p.Page).Select(p => new
        {
            result_id = p.ResultId,
            document_id = string.IsNullOrWhiteSpace(p.DocumentId) ? checkpoint.Sha256 : p.DocumentId,
            page = p.Page,
            page_index = p.Page - 1,
            status = p.Status,
            error = p.Error,
            elapsed_seconds = p.ElapsedSeconds,
            request_wall_seconds = p.RequestWallSeconds,
            preview_render_seconds = p.PreviewRenderSeconds,
            queue_seconds = p.QueueSeconds,
            task = p.Task,
            partial = p.Partial,
            image_width = p.ImageWidth,
            image_height = p.ImageHeight,
            text = p.Text,
            raw_markdown = p.RawMarkdown,
            regions = p.Regions
        }).ToArray();
        var payload = new
        {
            document = checkpoint.FileName,
            sha256 = checkpoint.Sha256,
            task = checkpoint.Task,
            page_count = checkpoint.PageCount,
            pdf_dpi = checkpoint.PdfDpi,
            updated_at = checkpoint.UpdatedAt,
            state = checkpoint.State,
            completed_pages = pages.Count(p => p.status == "done"),
            failed_pages = pages.Where(p => p.status != "done").Select(p => p.page).ToArray(),
            timing = checkpoint.Timing ?? new PaddleVlDocumentTiming(),
            pages
        };
        return JsonSerializer.Serialize(payload, JsonPretty);
    }

    public static string BuildPageJson(PaddleVlPageResult page, int totalPages, string fileName, string task)
    {
        var payload = new
        {
            result_id = page.ResultId,
            document_id = page.DocumentId,
            document = fileName,
            mode = task,
            task,
            page_count = totalPages,
            page = page.Page,
            page_index = page.Page - 1,
            status = page.Status,
            error = page.Error,
            elapsed_seconds = page.ElapsedSeconds,
            request_wall_seconds = page.RequestWallSeconds,
            preview_render_seconds = page.PreviewRenderSeconds,
            queue_seconds = page.QueueSeconds,
            partial = page.Partial,
            image_width = page.ImageWidth,
            image_height = page.ImageHeight,
            text = page.Text,
            raw_markdown = page.RawMarkdown,
            regions = page.Regions
        };
        return JsonSerializer.Serialize(payload, JsonPretty);
    }
}
