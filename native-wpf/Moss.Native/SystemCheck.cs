using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Moss.Native;

/// <summary>Snapshot of the destination computer's capabilities used by System Check.</summary>
public sealed class SystemCheckResult
{
    public DateTime CollectedUtc { get; set; } = DateTime.UtcNow;
    public string DataDirectory { get; set; } = "";
    // OS
    public string WindowsVersion { get; set; } = "";
    public string WindowsBuild { get; set; } = "";
    public bool IsWindowsX64 { get; set; }
    public string WindowsCompatibility { get; set; } = "";
    public string DotNetVersion { get; set; } = "";
    public bool WebView2Present { get; set; }
    public bool VcRuntimePresent { get; set; }
    public bool DataRootWritable { get; set; }
    public bool WorkerPresent { get; set; }
    public bool PdfiumPresent { get; set; }
    // CPU
    public string CpuManufacturer { get; set; } = "";
    public string CpuModel { get; set; } = "";
    public int LogicalCores { get; set; }
    public int PhysicalCores { get; set; }
    public bool Avx2Supported { get; set; }
    // Memory
    public long TotalRamBytes { get; set; }
    public long AvailableRamBytes { get; set; }
    // GPU
    public bool HasNvidiaGpu { get; set; }
    public string NvidiaGpuModel { get; set; } = "";
    public string NvidiaDriver { get; set; } = "";
    public long NvidiaVramBytes { get; set; }
    public bool CudaDriverPresent { get; set; }
    // Storage
    public string DataRootDrive { get; set; } = "";
    public long DataRootFreeBytes { get; set; }
    public long DataRootTotalBytes { get; set; }
    // Dependencies / languages
    public bool HasArabicLanguagePack { get; set; }
    public bool HasEnglishLanguagePack { get; set; }
    public List<string> WindowsOcrLanguages { get; set; } = [];
    public List<string> EmbeddedRuntimes { get; set; } = [];
    // Network
    public bool InternetAvailable { get; set; }
    public bool HuggingFaceReachable { get; set; }
    public bool GitHubReachable { get; set; }

    public string ToReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== System Check — MOSS OCR Studio ===");
        sb.AppendLine($"Collected (UTC): {CollectedUtc:O}");
        sb.AppendLine($"Data directory: {DataDirectory}");
        sb.AppendLine();
        sb.AppendLine("-- Operating system --");
        sb.AppendLine($"Windows: {WindowsVersion} (build {WindowsBuild})");
        sb.AppendLine($"x64: {(IsWindowsX64 ? "yes" : "no")}");
        sb.AppendLine($"Compatibility: {WindowsCompatibility}");
        sb.AppendLine($".NET runtime: {DotNetVersion}");
        sb.AppendLine($"WebView2 runtime: {(WebView2Present ? "present" : "not detected")}");
        sb.AppendLine($"VC++ runtime: {(VcRuntimePresent ? "present" : "missing")}");
        sb.AppendLine($"Native worker (moss-ocr-studio.exe): {(WorkerPresent ? "present" : "missing")}");
        sb.AppendLine($"PDFium (pdfium.dll): {(PdfiumPresent ? "present" : "missing")}");
        sb.AppendLine($"DataRoot writable: {(DataRootWritable ? "yes" : "no")}");
        sb.AppendLine();
        sb.AppendLine("-- CPU --");
        sb.AppendLine($"Manufacturer: {CpuManufacturer}");
        sb.AppendLine($"Model: {CpuModel}");
        sb.AppendLine($"Cores: {PhysicalCores} physical / {LogicalCores} logical");
        sb.AppendLine($"AVX2: {(Avx2Supported ? "supported" : "not supported")}");
        sb.AppendLine();
        sb.AppendLine("-- Memory --");
        sb.AppendLine($"Total RAM: {TotalRamBytes / 1073741824d:F1} GB");
        sb.AppendLine($"Available RAM: {AvailableRamBytes / 1073741824d:F1} GB");
        var hw = HardwareBackend.Detect();
        sb.AppendLine($"Adaptive safe reserve: {hw.AdaptiveSafeReserveBytes / 1073741824d:F2} GB");
        sb.AppendLine();
        sb.AppendLine("-- GPU --");
        sb.AppendLine($"NVIDIA GPU: {(HasNvidiaGpu ? NvidiaGpuModel : "none detected")}");
        if (HasNvidiaGpu)
        {
            sb.AppendLine($"NVIDIA driver: {NvidiaDriver}");
            sb.AppendLine($"VRAM (approx): {NvidiaVramBytes / 1073741824d:F1} GB");
        }
        sb.AppendLine($"CUDA driver (nvcuda.dll): {(CudaDriverPresent ? "present" : "not detected")}");
        sb.AppendLine("Note: a detected NVIDIA GPU does not by itself require CUDA. CPU paths remain the verified default.");
        sb.AppendLine();
        sb.AppendLine("-- Storage --");
        sb.AppendLine($"DataRoot drive: {DataRootDrive}");
        sb.AppendLine($"Free: {DataRootFreeBytes / 1073741824d:F1} GB / Total: {DataRootTotalBytes / 1073741824d:F1} GB");
        sb.AppendLine();
        sb.AppendLine("-- Dependencies and languages --");
        sb.AppendLine($"Windows OCR languages: {(WindowsOcrLanguages.Count == 0 ? "none" : string.Join(", ", WindowsOcrLanguages))}");
        sb.AppendLine($"Arabic pack: {(HasArabicLanguagePack ? "yes" : "no")} · English pack: {(HasEnglishLanguagePack ? "yes" : "no")}");
        sb.AppendLine($"Embedded runtimes: {(EmbeddedRuntimes.Count == 0 ? "none installed yet" : string.Join(", ", EmbeddedRuntimes))}");
        sb.AppendLine();
        sb.AppendLine("-- Network --");
        sb.AppendLine($"Internet: {(InternetAvailable ? "reachable" : "unreachable")}");
        sb.AppendLine($"Hugging Face: {(HuggingFaceReachable ? "reachable" : "unreachable")}");
        sb.AppendLine($"GitHub: {(GitHubReachable ? "reachable" : "unreachable")}");
        if (!InternetAvailable)
            sb.AppendLine("A network failure is not a model compatibility failure. Installed models still run offline.");
        return sb.ToString();
    }

    /// <summary>Detailed Arabic system report, including per-model compatibility.</summary>
    public string ToArabicReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== تقرير فحص النظام — MOSS OCR Studio ===");
        sb.AppendLine($"تاريخ الفحص (UTC): {CollectedUtc:O}");
        sb.AppendLine($"مجلد البيانات: {DataDirectory}");
        sb.AppendLine($"نظام التشغيل: {WindowsVersion} (بناء {WindowsBuild}) — {(IsWindowsX64 ? "x64 مدعوم" : "غير مدعوم")}");
        sb.AppendLine($"التوافق: {WindowsCompatibility}");
        sb.AppendLine($"إصدار .NET: {DotNetVersion}");
        sb.AppendLine($"WebView2: {(WebView2Present ? "موجود" : "غير موجود")} · VC++: {(VcRuntimePresent ? "موجود" : "مفقود")}");
        sb.AppendLine($"العامل الأصلي (moss-ocr-studio.exe): {(WorkerPresent ? "موجود" : "مفقود")} · PDFium: {(PdfiumPresent ? "موجود" : "مفقود")}");
        sb.AppendLine($"إمكانية الكتابة في مجلد البيانات: {(DataRootWritable ? "نعم" : "لا")}");
        sb.AppendLine($"المعالج: {CpuManufacturer} {CpuModel} — {PhysicalCores} نواة فيزيائية / {LogicalCores} منطقية · AVX2: {(Avx2Supported ? "مدعوم" : "غير مدعوم")}");
        sb.AppendLine($"الذاكرة: {TotalRamBytes / 1073741824d:F1} GB إجماليًا · {AvailableRamBytes / 1073741824d:F1} GB متاحة");
        sb.AppendLine($"كرت الرسوميات: {(HasNvidiaGpu ? NvidiaGpuModel + " · المشغل " + NvidiaDriver + $" · VRAM ≈ {NvidiaVramBytes / 1073741824d:F1} GB" : "لا يوجد NVIDIA")} · مشغل CUDA: {(CudaDriverPresent ? "موجود" : "غير موجود")}");
        sb.AppendLine("ملاحظة: وجود كرت NVIDIA لا يجعل مسار CUDA مطلوبًا؛ مسار CPU هو الافتراضي الموثق.");
        sb.AppendLine($"مساحة القرص على {DataRootDrive}: {DataRootFreeBytes / 1073741824d:F1} GB متاحة من {DataRootTotalBytes / 1073741824d:F1} GB");
        sb.AppendLine($"لغات Windows OCR: {(WindowsOcrLanguages.Count == 0 ? "لا يوجد" : string.Join(", ", WindowsOcrLanguages))} (العربية: {(HasArabicLanguagePack ? "نعم" : "لا")} · الإنجليزية: {(HasEnglishLanguagePack ? "نعم" : "لا")})");
        sb.AppendLine($"بيئات التشغيل المدمجة: {(EmbeddedRuntimes.Count == 0 ? "لا يوجد بعد" : string.Join(", ", EmbeddedRuntimes))}");
        sb.AppendLine($"الشبكة: الإنترنت {(InternetAvailable ? "متاح" : "غير متاح")} · Hugging Face {(HuggingFaceReachable ? "متاح" : "غير متاح")} · GitHub {(GitHubReachable ? "متاح" : "غير متاح")}");
        sb.AppendLine();
        sb.AppendLine("-- توافق النماذج --");
        foreach (var req in ModelRequirements.All)
        {
            var (level, reason) = ModelRequirements.Evaluate(req, this);
            var levelAr = level switch
            {
                CompatibilityLevel.FullyCompatible => "متوافق",
                CompatibilityLevel.CompatibleCpu => "متوافق (CPU)",
                CompatibilityLevel.CompatibleNvidiaGpu => "متوافق (NVIDIA)",
                CompatibilityLevel.CompatibleWithLimitations => "متوافق مع قيود",
                CompatibilityLevel.InsufficientRam => "الذاكرة غير كافية",
                CompatibilityLevel.InsufficientVram => "VRAM غير كافٍ",
                CompatibilityLevel.InsufficientDisk => "المساحة غير كافية",
                CompatibilityLevel.MissingOsComponent => "مكوّن نظام مفقود",
                CompatibilityLevel.IncompatibleRuntime => "وقت تشغيل غير متوافق",
                CompatibilityLevel.NotSupported => "غير مدعوم",
                _ => "غير معروف"
            };
            sb.AppendLine($"- {req.DisplayName}: {levelAr} — {reason}");
        }
        return sb.ToString();
    }
}

/// <summary>Real detection of OS, CPU, memory, GPU, storage, dependencies and network.</summary>
public static class SystemCheck
{
    static readonly HttpClient Net = new() { Timeout = TimeSpan.FromSeconds(6) };
    static SystemCheck() => Net.DefaultRequestHeaders.UserAgent.ParseAdd("MOSS-OCR-Studio/1.0");

    public static SystemCheckResult Collect()
    {
        var data = ModelRegistry.DataDirectory;
        var hw = HardwareBackend.Detect();
        var r = new SystemCheckResult
        {
            DataDirectory = data,
            LogicalCores = Environment.ProcessorCount,
            TotalRamBytes = hw.TotalPhysicalRamBytes,
            AvailableRamBytes = hw.AvailablePhysicalRamBytes,
            DotNetVersion = RuntimeInformation.FrameworkDescription,
            CudaDriverPresent = hw.HasCudaDriver
        };

        // OS version / build
        try
        {
            var v = Environment.OSVersion.Version;
            r.WindowsVersion = $"Windows {v.Major}.{v.Minor}";
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = k?.GetValue("CurrentBuildNumber")?.ToString();
            var product = k?.GetValue("ProductName")?.ToString();
            if (!string.IsNullOrWhiteSpace(build)) { r.WindowsBuild = build; r.WindowsVersion = $"{product ?? "Windows"} (build {build})"; }
        }
        catch { r.WindowsVersion = Environment.OSVersion.VersionString; }

        r.IsWindowsX64 = OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64
                         && RuntimeInformation.ProcessArchitecture == Architecture.X64;
        int buildNum = int.TryParse(r.WindowsBuild, out var b) ? b : 0;
        r.WindowsCompatibility = r.IsWindowsX64 && buildNum >= 19041
            ? "Compatible (Windows 10 2004+ / Windows 11, x64)"
            : r.IsWindowsX64 ? "Limited: Windows build older than 19041" : "Not supported: requires Windows x64";

        // WebView2 / VC runtime / native components
        r.WebView2Present = WebView2Installed();
        r.VcRuntimePresent = File.Exists(Path.Combine(Environment.SystemDirectory, "vcruntime140.dll"));
        r.WorkerPresent = File.Exists(Path.Combine(AppContext.BaseDirectory, "moss-ocr-studio.exe"));
        r.PdfiumPresent = File.Exists(Path.Combine(AppContext.BaseDirectory, "pdfium.dll"));
        r.DataRootWritable = ProbeWritable(data);

        // CPU
        try
        {
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            r.CpuModel = cpu?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "";
            r.CpuManufacturer = r.CpuModel.StartsWith("AMD", StringComparison.OrdinalIgnoreCase) || r.CpuModel.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)
                || r.CpuModel.Contains("Athlon", StringComparison.OrdinalIgnoreCase) || r.CpuModel.Contains("EPYC", StringComparison.OrdinalIgnoreCase)
                ? "AMD" : r.CpuModel.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : "Unknown";
        }
        catch { }
        try { r.Avx2Supported = System.Runtime.Intrinsics.X86.Avx2.IsSupported; } catch { r.Avx2Supported = false; }
        r.PhysicalCores = PhysicalCoreCount();

        // GPU (NVIDIA) via WMI through PowerShell + nvidia-smi
        DetectNvidia(r);

        // Storage on DataRoot drive
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(data)) ?? data;
            r.DataRootDrive = root;
            var drive = new DriveInfo(root);
            r.DataRootFreeBytes = drive.AvailableFreeSpace;
            r.DataRootTotalBytes = drive.TotalSize;
        }
        catch { }

        // Windows OCR languages
        try
        {
            var langs = WindowsOcr.InstalledLanguagesAsync().GetAwaiter().GetResult();
            r.WindowsOcrLanguages = langs.ToList();
            r.HasArabicLanguagePack = langs.Any(l => l.StartsWith("ar", StringComparison.OrdinalIgnoreCase));
            r.HasEnglishLanguagePack = langs.Any(l => l.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        }
        catch { }

        // Embedded runtimes
        foreach (var name in new[] { "ocrgraft-py312", "waraqa-py312", "rapidocr-ar-py312", "paddle-vl-py312" })
            if (File.Exists(Path.Combine(data, "runtimes", name, "python.exe"))) r.EmbeddedRuntimes.Add(name);

        return r;
    }

    public static async Task ProbeNetworkAsync(SystemCheckResult r)
    {
        r.HuggingFaceReachable = await Reach("https://huggingface.co").ConfigureAwait(false);
        r.GitHubReachable = await Reach("https://github.com").ConfigureAwait(false);
        // Internet is available if any required model source is reachable.
        r.InternetAvailable = r.HuggingFaceReachable || r.GitHubReachable;
    }

    static async Task<bool> Reach(string url)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await Net.SendAsync(req).ConfigureAwait(false);
            return resp.IsSuccessStatusCode || (int)resp.StatusCode is >= 300 and < 500;
        }
        catch { return false; }
    }

    static bool ProbeWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".systemcheck-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    static bool WebView2Installed()
    {
        try
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                using var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}");
                if (k?.GetValue("pv") is string pv && !string.IsNullOrWhiteSpace(pv) && pv != "0.0.0.0") return true;
            }
            // Fixed WebView2 runtime folder fallback
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return Directory.Exists(Path.Combine(pf, "Microsoft", "EdgeWebView", "Application"));
        }
        catch { return false; }
    }

    static int PhysicalCoreCount()
    {
        try
        {
            int size = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref size);
            if (size <= 0) return 0;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buffer, ref size)) return 0;
                int offset = 0, cores = 0;
                while (offset + 8 <= size)
                {
                    var rel = Marshal.ReadInt32(buffer, offset);
                    var entrySize = Marshal.ReadInt32(buffer, offset + 4);
                    if (entrySize <= 0) break;
                    if (rel == 0) cores++;
                    offset += entrySize;
                }
                return cores;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { return 0; }
    }

    static void DetectNvidia(SystemCheckResult r)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -Command \"Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,AdapterRAM | ConvertTo-Json -Compress\"")
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p is null) return;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(4000);
            if (!string.IsNullOrWhiteSpace(output))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(output.Trim());
                    List<System.Text.Json.JsonElement> arr = doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                        ? doc.RootElement.EnumerateArray().ToList()
                        : new List<System.Text.Json.JsonElement> { doc.RootElement };
                    foreach (var gpu in arr)
                    {
                        var name = gpu.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
                        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                        {
                            r.HasNvidiaGpu = true;
                            r.NvidiaGpuModel = name;
                            r.NvidiaDriver = gpu.TryGetProperty("DriverVersion", out var d) ? d.GetString() ?? "" : "";
                            if (gpu.TryGetProperty("AdapterRAM", out var ram) && ram.TryGetInt64(out var bytes)) r.NvidiaVramBytes = bytes;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        if (r.HasNvidiaGpu)
        {
            try
            {
                var psi = new ProcessStartInfo("nvidia-smi.exe", "--query-gpu=name,memory.total,driver_version --format=csv,noheader,nounits")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using var p = Process.Start(psi);
                if (p is not null)
                {
                    var line = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    var parts = line.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mib))
                        r.NvidiaVramBytes = mib * 1048576L;
                    if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2])) r.NvidiaDriver = parts[2];
                }
            }
            catch { }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref int returnedLength);
}
