using System.Diagnostics;
using System.IO;
using System.Text;

namespace Moss.Native;

public enum OcrGraftLocatorMode { Auto, RapidOcr }

public sealed record OcrGraftStatus(bool RuntimePresent, string? PythonExe, string? UpstreamDirectory, string? VersionNote)
{
    public bool IsReady => RuntimePresent && PythonExe is not null && UpstreamDirectory is not null;
}

/// <summary>Independent optional searchable-PDF integration: runs the pinned ocrgraft
/// CLI/runtime (Apache-2.0) from its own isolated Python runtime. It is a PDF
/// text-placement tool, not an OCR engine, and is not listed as an OCR catalog
/// engine. RapidOCR is the locator used by ocrgraft; it is not duplicated here.</summary>
public static class OcrGraftEngine
{
    public const string PinnedCommit = "c93db99abe88703684667932b4ef59f36b20cb4e";
    public static bool IsExperimental => true;
    public static string RuntimeDirectory => Path.Combine(ModelRegistry.DataDirectory, "runtimes", "ocrgraft-py312");

    public static string? FindPythonExe()
    {
        var portable = Path.Combine(RuntimeDirectory, "python.exe");
        if (File.Exists(portable)) return portable;
        var legacy = Path.Combine(RuntimeDirectory, "Scripts", "python.exe");
        return File.Exists(legacy) ? legacy : null;
    }

    public static string? FindUpstreamDirectory()
    {
        foreach (var dir in SearchBases())
        {
            var p = Path.Combine(dir, "integration", "ocrgraft", "upstream");
            if (Directory.Exists(p)) return p;
            var installed = Path.Combine(dir, "ocrgraft", "upstream");
            if (Directory.Exists(installed)) return installed;
        }
        var site = Path.Combine(RuntimeDirectory, "Lib", "site-packages", "ocrgraft");
        return Directory.Exists(site) ? site : null;
    }

    static IEnumerable<string> SearchBases()
    {
        yield return AppContext.BaseDirectory;
        yield return ModelRegistry.DataDirectory;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            yield return dir.FullName;
    }

    public static OcrGraftStatus GetStatus() => new(FindPythonExe() is not null, FindPythonExe(), FindUpstreamDirectory(),
        $"Experimental · Apache-2.0 · commit {PinnedCommit[..12]}");

    public static async Task<string> GraftAsync(string inputPdf, string outputPdf,
        IReadOnlyList<string> pageTextFiles, bool strictNoFill = true,
        OcrGraftLocatorMode locatorMode = OcrGraftLocatorMode.Auto, CancellationToken token = default)
    {
        var py = FindPythonExe() ?? throw new FileNotFoundException("Isolated ocrgraft Python 3.12 runtime is not installed under data/runtimes/ocrgraft-py312.");
        if (!File.Exists(inputPdf)) throw new FileNotFoundException("Input PDF not found.", inputPdf);
        if (pageTextFiles.Count == 0) throw new ArgumentException("At least one page text file is required.", nameof(pageTextFiles));
        var psi = new ProcessStartInfo(py) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["MOSS_DATA_DIR"] = ModelRegistry.DataDirectory;
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("import sys; from ocrgraft.cli import main; sys.argv = sys.argv[1:]; main()");
        psi.ArgumentList.Add("ocrgraft"); psi.ArgumentList.Add(inputPdf); psi.ArgumentList.Add(outputPdf);
        if (strictNoFill) psi.ArgumentList.Add("--no-fill");
        psi.ArgumentList.Add("--text");
        foreach (var file in pageTextFiles) psi.ArgumentList.Add(file);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ocrgraft process.");
        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.ReadToEndAsync();
        try { await proc.WaitForExitAsync(token); }
        catch (OperationCanceledException) { try { if (!proc.HasExited) proc.Kill(true); } catch { } throw; }
        var output = await stdout; var error = await stderr;
        if (proc.ExitCode != 0) throw new InvalidOperationException($"ocrgraft failed (exit {proc.ExitCode}): {error}".Trim());
        return string.IsNullOrWhiteSpace(output) ? $"Searchable PDF saved to {outputPdf}" : output.Trim();
    }
}
