using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using MessageBox = System.Windows.MessageBox;
using MenuItem = System.Windows.Controls.MenuItem;
using VerticalAlignment = System.Windows.VerticalAlignment;

using UserControl = System.Windows.Controls.UserControl;
using ProgressBar = System.Windows.Controls.ProgressBar;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace Moss.Native;

/// <summary>Compact registry-backed manager for local and system OCR engines.</summary>
public sealed partial class ModelManagerView : UserControl, IWorkspaceView
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,SemaphoreSlim> WeightLocks = new(StringComparer.OrdinalIgnoreCase);
    public Action<string, UIElement>? Navigate { get; set; }
    public bool CanClose() => !_busy;
    public void OnClosed() { _cancelSource?.Cancel(); }

    // Must match the persisted engine selector indices.
    static readonly string[] EngineNames =
    [
        "Auto (hybrid)",
#if RESEARCH_EDITION
        "OCRia-nano 1.5",
#else
        "OCRia-nano 1.5 (unavailable — Research only)",
#endif
        "PaddleOCR PP-OCRv5 Arabic", "Windows OCR Arabic", "Windows OCR English", "Native PDF text", "Compare engines", "(removed)", "(removed)", "(removed)", "(removed)", "(removed)", "(removed)", "PaddleOCR PP-OCRv5 English", "Squiddle PP-OCRv6 Tiny", "Squiddle PP-OCRv6 Small", "Squiddle PP-OCRv6 Medium", "Nuqta Arabic OCR 0.8B Q4_K_M", "Nuqta Arabic OCR 4B Q4_K_M (Advanced)", "Arabic Books (light)", "Fast general (light)", "(removed)", "(removed)", "(removed)", "(removed)"
    ];

    static string PaddleDirectory => Path.Combine(DataDirectory, "models", "paddle-ppocrv5-ar");

    static string DataDirectory => MainWindow.ResolveDataDirectory();
    static string ModelDirectory => Path.Combine(DataDirectory, "models", "ocria-nano");
    static string SettingsFile => Path.Combine(DataDirectory, "ui-settings.json");

    readonly Func<Task<bool>> _verify;
    readonly Func<Task<bool>> _install;
    readonly Func<object, Task<JsonElement>> _call;
    readonly Func<bool> _ready;
    readonly Action _stopWorker;
    readonly Func<int, Task>? _applyEngine;
    readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    readonly Func<int,string,CancellationToken,Task<string>>? _nuqtaVerify;
    readonly Func<Task>? _stopNuqta;
    string _paddleState = "unknown";
    bool _paddleReady;
    // Quick Setup runs the same install/verify code path without per-model confirmation dialogs.
    bool _autoConfirm;
    CancellationToken _quickSetupToken;
    bool Confirm(string text, string caption, MessageBoxImage image = MessageBoxImage.Question)
    {
        if (_autoConfirm) { _message.Text = text.Split('\n')[0]; return true; }
        return MessageBox.Show(Window.GetWindow(this)!, text, caption, MessageBoxButton.YesNo, image) == MessageBoxResult.Yes;
    }

    public ModelManagerView(Func<Task<bool>> verify, Func<Task<bool>> install, Func<bool> ready,
        Action stopWorker, Func<object, Task<JsonElement>> call, Func<int, Task>? applyEngine = null, int defaultEngine = 0,
        Func<int,string,CancellationToken,Task<string>>? nuqtaVerify = null,
        Func<Task>? stopNuqta = null)
    {
        _verify = verify; _install = install; _ready = ready; _stopWorker = stopWorker; _applyEngine = applyEngine; _call = call;
        AutomationProperties.SetAutomationId(_message, "ModelManagerMessage");
        AutomationProperties.SetAutomationId(_cancel, "ModelManagerCancel");
        AutomationProperties.SetAutomationId(_progress, "ModelManagerProgress");
        _nuqtaVerify = nuqtaVerify; _stopNuqta = stopNuqta;
        SetResourceReference(BackgroundProperty, "WindowBackground");
        SetResourceReference(ForegroundProperty, "ForegroundBrush");
        FontSize = 12;
        var root = new DockPanel { Margin = new Thickness(8) };
        Content = root;
        DockPanel.SetDock(_message, Dock.Bottom);
        _message.Margin = new Thickness(8); _message.FontSize = 11; root.Children.Add(_message);
        _default = Math.Clamp(defaultEngine,0,EngineNames.Length-1);
        _cancel.Click += async (_, _) =>
        {
            try
            {
                _cancelSource?.Cancel();
                if (_downloadCommand != null) await _call(new { cmd = _downloadCommand });
            }
            catch (Exception ex) { _message.Text = ex.Message; }
        };
        var footer = new DockPanel { Margin = new Thickness(4,8,4,0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        DockPanel.SetDock(_cancel, Dock.Right);
        footer.Children.Add(_cancel);
        DockPanel.SetDock(_progress, Dock.Right);
        footer.Children.Add(_progress);
        foreach (var (caption, action) in new (string,Func<Task>)[] { ("Storage…",Storage) })
        {
            var button = new Button { Content = caption, FontSize = 11 };
            button.Click += async (_,_) => await Run(action);
            DockPanel.SetDock(button,Dock.Right);
            footer.Children.Add(button);
        }
        AddSetupActions(footer);
        root.Children.Add(new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch });
        Loaded += async (_, _) => await Run(async () =>
        {
            _languages = (await WindowsOcr.InstalledLanguagesAsync()).ToList();
            await RefreshPaddle();
        });
    }

    readonly Grid _table = new();
    readonly Button _cancel = new() { Content = "Cancel", Visibility = Visibility.Collapsed };
    readonly ProgressBar _progress = new() { Width = 180, Height = 12, Minimum = 0, Maximum = 100, Margin = new Thickness(4,0,4,0), VerticalAlignment = VerticalAlignment.Center };
    List<string> _languages = [];
    int _default;
    internal Func<string>? ProgressSource { get; set; }
    void AddSetupActions(DockPanel footer)
    {
        foreach (var (caption,action) in new (string,Func<Task>)[]
            { (File.Exists(NuqtaWorker.ServerPath) ? "Remove llama.cpp CPU runtime" : "Install llama.cpp CPU runtime…", () => SetupNuqtaRuntime()) })
        {
            var button = new Button { Content=caption, FontSize=11 };
            button.Click += async (_,_) => await Run(action);
            DockPanel.SetDock(button,Dock.Right); footer.Children.Add(button);
        }
    }

    async Task SetupNuqtaRuntime(bool confirm = true)
    {
        var target = NuqtaWorker.RuntimeDirectory;
        if (File.Exists(NuqtaWorker.ServerPath))
        {
            if (!Confirm($"Remove the optional llama.cpp CPU runtime from:\n{target}?\nNuqta model weights will remain installed.", "Remove runtime", MessageBoxImage.Warning)) return;
            if (_stopNuqta is not null) await _stopNuqta();
            Directory.Delete(target,true);
            _message.Text = "llama.cpp CPU runtime removed; model weights were kept.";
            return;
        }
        if (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture != System.Runtime.InteropServices.Architecture.X64 ||
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
            throw new PlatformNotSupportedException("The selected llama.cpp package supports Windows x64 only; no compatible accelerator/runtime package is available.");

        const string url = "https://github.com/ggml-org/llama.cpp/releases/download/b13159/llama-b13159-bin-win-cpu-x64.zip";
        const long pinnedSize = 25_740_929;
        using (var head = new HttpRequestMessage(HttpMethod.Head,url))
        using (var response = await Client.SendAsync(head))
        {
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength != pinnedSize)
                throw new InvalidDataException("The official llama.cpp release size changed; refusing an unreviewed runtime package.");
        }
        var available = NuqtaWorker.AvailablePhysicalRamBytes();
        EnsureNuqtaDiskReserve(Path.GetDirectoryName(target)!,pinnedSize);
        if (confirm && !Confirm($"Install the separate llama.cpp b13159 Windows x64 CPU runtime?\nDownload: {pinnedSize:N0} bytes (24.5 MiB), plus extracted files.\nHardware: x64 CPU, 2 inference threads; no CUDA/Vulkan runtime.\nMemory is model-dependent: 0.8B ~1.6 GB; 4B ~6 GB. Available now: {available/1073741824d:F1} GB.\nLicense: MIT. The runtime and its license stay under the data directory and are excluded from published app files.\n\nThe release does not publish a SHA-256 digest; installation checks its pinned official URL/version and exact byte length, then records the downloaded archive SHA-256.", "Install optional runtime")) return;

        var parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        var tokenSource = _autoConfirm ? CancellationTokenSource.CreateLinkedTokenSource(_quickSetupToken) : new CancellationTokenSource();
        if (!_autoConfirm) { _cancelSource = tokenSource; _cancel.Visibility = Visibility.Visible; }
        var token = tokenSource.Token;
        var archive = Path.Combine(parent,"llama-b13159-cpu.zip.part");
        var extract = Path.Combine(parent,".llama-b13159-stage-"+Guid.NewGuid().ToString("N"));
        var install = Path.Combine(parent,".llama-b13159-ready-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var response = await Client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength != pinnedSize) throw new InvalidDataException("llama.cpp runtime response size did not match the verified release metadata.");
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = new FileStream(archive,FileMode.Create,FileAccess.Write,FileShare.None,131072,true))
            {
                var buffer = new byte[131072]; long done = 0; int read;
                while ((read = await input.ReadAsync(buffer,token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0,read),token); done += read;
                    if (done > pinnedSize) throw new InvalidDataException("Runtime archive exceeded its pinned release size.");
                    _message.Text = $"Downloading llama.cpp CPU runtime · {done:N0}/{pinnedSize:N0} bytes · {done*100d/pinnedSize:F1}%";
                }
                if (done != pinnedSize) throw new InvalidDataException("Incomplete llama.cpp CPU runtime download.");
            }
            string archiveHash;
            await using (var archiveStream = File.OpenRead(archive))
                archiveHash = Convert.ToHexString(await SHA256.HashDataAsync(archiveStream,token));
            Directory.CreateDirectory(extract);
            ZipFile.ExtractToDirectory(archive,extract);
            var server = Directory.EnumerateFiles(extract,"llama-server.exe",SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new InvalidDataException("Official archive does not contain llama-server.exe.");
            var sourceDir = Path.GetDirectoryName(server)!;
            Directory.Move(sourceDir,install);
            var licensePath = Path.Combine(install,"LICENSE");
            if (!File.Exists(licensePath))
            {
                var license = await Client.GetStringAsync("https://raw.githubusercontent.com/ggml-org/llama.cpp/b13159/LICENSE",token);
                await File.WriteAllTextAsync(licensePath,license,token);
            }
            await File.WriteAllTextAsync(Path.Combine(install,"SOURCE.json"),JsonSerializer.Serialize(new
            {
                project = "ggml-org/llama.cpp", release = "b13159", package = Path.GetFileName(url),
                url, bytes = pinnedSize, archiveSha256 = archiveHash, license = "MIT", installedUtc = DateTime.UtcNow
            },new JsonSerializerOptions { WriteIndented = true }),token);
            if (_stopNuqta is not null) await _stopNuqta();
            if (Directory.Exists(target)) Directory.Move(target,target+".previous-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
            Directory.Move(install,target);
            _message.Text = "llama.cpp CPU runtime installed separately. Nuqta Verify will check model compatibility by real inference.";
        }
        finally
        {
            _cancel.Visibility = Visibility.Collapsed; _cancelSource = null; tokenSource.Dispose();
            try { if (File.Exists(archive)) File.Delete(archive); } catch { }
            try { if (Directory.Exists(extract)) Directory.Delete(extract,true); } catch { }
            try { if (Directory.Exists(install)) Directory.Delete(install,true); } catch { }
        }
    }
    async Task<bool> InstallOcria()
    {
#if !RESEARCH_EDITION
        throw new NotSupportedException("OCRia-nano 1.5 download is disabled in the Public Edition (license restriction; see LICENSE_AUDIT.md).");
#else
        var run = _install();
        while (!run.IsCompleted)
        {
            if (ProgressSource != null) _message.Text = ProgressSource();
            await Task.WhenAny(run,Task.Delay(300));
        }
        return await run;
#endif
    }

        bool _busy;
    readonly HashSet<string> _verified = [], _broken = [];
    string? _downloadCommand;
    CancellationTokenSource? _cancelSource;

    async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        _table.IsEnabled = false;
        _message.Text = "Working…";
        try
        {
            await action();
            if (_message.Text == "Working…") _message.Text = "";
        }
        catch (OperationCanceledException) { _message.Text = "Cancelled"; }
        catch (Exception ex) { App.LogError("ModelManager.Action", ex); _message.Text = ex.Message; }
        finally
        {
            _cancel.Visibility = Visibility.Collapsed;
            _downloadCommand = null;
            _cancelSource?.Dispose();
            _cancelSource = null;
            _busy = false;
            _table.IsEnabled = true;
            try { Refresh(); } catch (Exception ex) { _message.Text = ex.Message; }
        }
    }

    void Refresh()
    {
        AutomationProperties.SetAutomationId(_table, "ModelManagerCatalog");
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        _table.ColumnDefinitions.Clear();
        string[] headers = ["Model","Language","Size","Status","Download/Install","Verify","Delete","Open Folder","Set Default","Category"];
        void Cell(FrameworkElement element, int col)
        {
            Grid.SetColumn(element, col);
            Grid.SetRow(element, _table.RowDefinitions.Count - 1);
            _table.Children.Add(element);
        }
        TextBlock Label(string text) => new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text, FontSize = 11, Margin = new Thickness(6,5,6,5),
            VerticalAlignment = VerticalAlignment.Center };
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < headers.Length; i++)
        {
            _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(new double[] { 2.6,1.7,1.15,1.35,1.25,.7,.65,1,1,1.35 }[i], GridUnitType.Star) });
            var title = Label(headers[i]);
            title.FontWeight = FontWeights.Bold;
            title.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Cell(title,i);
        }
        var entries = ModelRegistry.Build(_ready(), _paddleState, _languages)
            .Where(m => m.Id != "auto" && m.Id != "compare")
            .OrderBy(m => m.EngineIndex < 0 ? int.MaxValue : m.EngineIndex).ToList();
        foreach (var m in entries)
        {
            _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (_table.RowDefinitions.Count % 2 == 0)
            {
                var stripe = new Border { IsHitTestVisible = false };
                stripe.SetResourceReference(Border.BackgroundProperty, "PanelBackground");
                Grid.SetColumnSpan(stripe, headers.Length);
                Cell(stripe,0);
            }
            bool managed = m.Id is "paddle" or "paddle-en" or "sq-tiny" or "sq-small" or "sq-medium" or "nuqta-0.8b" or "nuqta-4b" or "paddleocr-vl-1.8";
            bool ocriaLicenseRestricted = m.Id == "ocria" && !ModelRegistry.OcriaDownloadEnabled;
            if (m.Id == "ocria" && ModelRegistry.OcriaDownloadEnabled) managed = true;
            bool nuqta = m.Id.StartsWith("nuqta-");
            bool light = LightOcrEngine.SpecForId(m.Id) is not null;
            managed = managed || light;
            bool weights = nuqta;
            if (m.Id == "paddle")
            {
                var files = new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }
                    .Select(f => Path.Combine(PaddleDirectory,f)).Where(File.Exists).ToList();
                m.SizeBytes = files.Sum(f => new FileInfo(f).Length);
                var allFiles = new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }
                    .Select(f => Path.Combine(PaddleDirectory,f)).ToList();
                m.State = _paddleReady ? ModelState.Ready
                    : _paddleState == "repair_required" ? ModelState.RepairRequired
                    : files.Count == 5 && ModelRegistry.VerificationReceiptValid(PaddleDirectory, "paddle", allFiles) ? ModelState.Ready
                    : files.Count == 5 ? ModelState.VerificationRequired
                    : files.Count > 0 ? ModelState.PartiallyInstalled : ModelState.NotInstalled;
            }
            if (m.Id == "ocria" && ModelRegistry.OcriaDownloadEnabled && !_ready())
                m.State = m.SizeBytes == 0 ? ModelState.NotInstalled
                    : File.Exists(Path.Combine(ModelDirectory,"manifest.json")) ? ModelState.VerificationRequired : ModelState.PartiallyInstalled;
            bool local = managed || weights;
            if (weights && !nuqta && (m.State is ModelState.Installed or ModelState.VerificationRequired) &&
                (_verified.Contains(m.Id) || ModelRegistry.VerificationReceiptValid(m.PrimaryDir, m.Id, Files(m).Select(f => f.Path))))
                m.State = ModelState.Ready;
            if (PaddleProfileOf(m.Id) is { } receiptProfile && m.State == ModelState.Installed &&
                ModelRegistry.VerificationReceiptValid(m.PrimaryDir, m.Id, PaddleProfileFiles(receiptProfile)))
                m.State = ModelState.Ready;
            if (_broken.Contains(m.Id) && m.SizeBytes > 0) m.State = ModelState.RepairRequired;
            bool available = m.State == ModelState.Ready || managed && m.State == ModelState.Installed;
            bool missing = m.State is ModelState.NotInstalled or ModelState.PartiallyInstalled or ModelState.RepairRequired or ModelState.RuntimeMissing ||
                (light && Files(m).Any(f => !File.Exists(f.Path)));
            var name = Label(m.Name);
            AutomationProperties.SetAutomationId(name, $"ModelName_{m.Id}");
            name.ToolTip = m.Languages + (string.IsNullOrWhiteSpace(m.Capabilities) ? "" : "\nCapabilities: " + m.Capabilities);
            Cell(name,0);
            Cell(Label(m.Languages),1);
            var requiredNuqtaBytes = m.Id switch { "nuqta-0.8b" => 764_582_208L, "nuqta-4b" => 3_572_099_072L, _ => 0L };
            var downloadBytes = Files(m).Sum(f => f.ExpectedBytes ?? 0);
            if (m.Id == "ocria") downloadBytes = 60_279_839L;
            if (requiredNuqtaBytes > 0) downloadBytes = requiredNuqtaBytes;
            var sizeText = downloadBytes > 0
                ? $"{m.SizeBytes/1048576d:F1} / {downloadBytes/1048576d:F1} MiB"
                : m.SizeBytes > 0 ? $"{m.SizeBytes/1048576d:F1} MiB" : "—";
            Cell(Label(sizeText),2);
            var status = Label(m.EngineIndex < 0 ? "System" : m.StateLabel);
            AutomationProperties.SetAutomationId(status, $"ModelStatus_{m.Id}");
            Cell(status,3);
            Button Add(int col, string caption, bool enabled, string automationId, Func<Task> action)
            {
                var button = new Button { Content = caption, IsEnabled = enabled, FontSize = 11,
                    Padding = new Thickness(6,2,6,2), Margin = new Thickness(2) };
                AutomationProperties.SetAutomationId(button, automationId);
                button.Click += async (_, _) => await Run(action);
                Cell(button,col);
                return button;
            }
            Add(4, ocriaLicenseRestricted ? "Research only" : local ? (missing ? (_broken.Contains(m.Id) || m.State == ModelState.RepairRequired ? "Repair" : "Download") : "Install/Repair") : m.Id.StartsWith("win-") ? "Languages…" : "—",
                !ocriaLicenseRestricted && (local || m.Id.StartsWith("win-")), $"ModelInstall_{m.Id}", async () =>
            {
                if (!local) { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true }); return; }
                _verified.Remove(m.Id);
                _cancel.Visibility = Visibility.Visible;
                _cancelSource = new();
                _downloadCommand = m.Id switch { "ocria" => "cancel_model", "paddle" or "paddle-en" or "sq-tiny" or "sq-small" or "sq-medium" => "paddle_cancel", _ => null };
                _message.Text = $"Downloading {m.Name}…";
                await InstallEntryAsync(m, _cancelSource.Token, local, light, nuqta);
                _broken.Remove(m.Id);
                await RefreshPaddle();
            });
            if (m.Id is "win-en" or "win-ar")
            {
                name.ToolTip = "Open Windows language settings";
                name.Cursor = System.Windows.Input.Cursors.Hand;
                name.MouseLeftButtonUp += (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true }); }
                    catch (Exception ex) { _message.Text = ex.Message; }
                };
            }
            var ctx = new System.Windows.Controls.ContextMenu();
            var guideItem = new MenuItem { Header = "Model guide (دليل النموذج)…" };
            guideItem.Click += (_, _) => ShowGuide(m.Id, m.Name);
            ctx.Items.Add(guideItem);
            if (local)
            {
                name.ToolTip = m.Languages + " · Right-click for the model guide or to add/import a model folder";
                var import = new MenuItem { Header = "Add model from folder…" };
                import.Click += async (_,_) => await Run(() => ImportModelFolder(m));
                ctx.Items.Add(import);
                var importZip = new MenuItem { Header = "Import model from zip…" };
                importZip.Click += async (_,_) => await Run(() => ImportWeightArchive(m));
                ctx.Items.Add(importZip);
            }
            name.ContextMenu = ctx;
            Add(5,"Verify",local && !missing && (managed || weights || m.Id == "paddle"), $"ModelVerify_{m.Id}", async () =>
            {
                _verified.Remove(m.Id);
                string? verificationMessage = null;
                try
                {
                    if (m.Id == "ocria")
                    {
                        if (!await _verify()) throw new InvalidDataException("OCRia verification failed");
                    }
                    else if (m.Id == "paddle")
                    {
                        await VerifyPaddle();
                        if (!_paddleReady) throw new InvalidDataException(_message.Text);
                    }
                    else if (PaddleProfileOf(m.Id) is { } verifyProfile)
                    {
                        if (!await VerifyPaddleProfile(verifyProfile, m)) throw new InvalidDataException(_message.Text);
                    }
                    else if (m.Id == "paddleocr-vl-1.8")
                    {
                        await VerifyPaddleVl(m);
                    }
                    else if (light)
                    {
                        await Weights(m,false,CancellationToken.None);
                        _cancelSource = new CancellationTokenSource();
                        _cancel.Visibility = Visibility.Visible;
                        verificationMessage = await LightOcrEngine.VerifyAsync(m.EngineIndex, _cancelSource.Token);
                    }
                    else if (nuqta)
                    {
                        await Weights(m,false,CancellationToken.None);
                        if (_nuqtaVerify is null) throw new InvalidOperationException("Nuqta benchmark verifier is unavailable");
                        var autoCorpus = new[]
                        {
                            Path.Combine(AppContext.BaseDirectory, "corpus"),
                            Path.Combine(ModelRegistry.DataDirectory, "corpus"),
                            Path.Combine(Directory.GetCurrentDirectory(), "work", "corpus")
                        }.FirstOrDefault(d =>
                            File.Exists(Path.Combine(d, "ar-scan.pdf")) &&
                            File.Exists(Path.Combine(d, "en-scan.pdf")) &&
                            File.Exists(Path.Combine(d, "mixed-scan.pdf")) &&
                            File.Exists(Path.Combine(d, "ground_truth.json")));
                        if (autoCorpus is null)
                            throw new InvalidOperationException("Benchmark corpus (ar-scan.pdf, en-scan.pdf, mixed-scan.pdf, ground_truth.json) not found in data\\corpus or work\\corpus.");
                        _cancelSource = new CancellationTokenSource();
                        _cancel.Visibility = Visibility.Visible;
                        verificationMessage = await _nuqtaVerify(m.EngineIndex, autoCorpus, _cancelSource.Token);
                    }
                    _verified.Add(m.Id);
                    _broken.Remove(m.Id);
                    _message.Text = verificationMessage ?? (m.Name + " verified");
                    if (weights && !nuqta)
                    {
                        try { ModelRegistry.WriteVerificationReceipt(m.PrimaryDir, m.Id, Files(m).Select(f => f.Path)); }
                        catch (Exception ex) { _message.Text += $" Verification receipt not saved ({ex.Message}); verification may be requested again after restart."; }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { _broken.Add(m.Id); throw; }
            });
            Add(6,"Delete",managed && m.SizeBytes > 0 || weights && m.SizeBytes > 0 || m.Id == "paddle" && m.SizeBytes > 0 || ocriaLicenseRestricted && m.SizeBytes > 0, $"ModelDelete_{m.Id}", async () =>
            {
                if (weights)
                {
                    if (MessageBox.Show(Window.GetWindow(this)!,$"Remove {m.Name} weights and its MOSS benchmark receipt? The separately installed llama.cpp runtime is kept.","Delete",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    if (nuqta) { _stopWorker(); if (_stopNuqta is not null) await _stopNuqta(); }
                    if (nuqta)
                    {
                        foreach (var file in Files(m))
                        {
                            var directory = Path.GetDirectoryName(file.Path)!;
                            var prefix = Path.GetFileName(file.Path) + ".";
                            foreach (var leftover in Directory.Exists(directory)
                                ? Directory.EnumerateFiles(directory).Where(path => Path.GetFileName(path).StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                                : Array.Empty<string>()) File.Delete(leftover);
                        }
                        var benchPath = Path.Combine(m.PrimaryDir, "moss-benchmark.json");
                        if (File.Exists(benchPath)) File.Delete(benchPath);
                    }
                    try { File.Delete(ModelRegistry.VerificationReceiptPath(m.PrimaryDir, m.Id)); } catch { }
                    _verified.Clear(); _broken.Clear();
                }
                else if (light)
                {
                    if (MessageBox.Show(Window.GetWindow(this)!, $"Remove {m.Name} model files?\n\n{LightOcrEngine.ModelDirectory(LightOcrEngine.SpecForId(m.Id)!)}\n\nThe embedded Python runtime and other engines are kept. This cannot be undone.", "Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                    LightOcrEngine.Stop(m.Id);
                    var spec = LightOcrEngine.SpecForId(m.Id)!;
                    foreach (var file in Files(m)) if (File.Exists(file.Path)) File.Delete(file.Path);
                    try { File.Delete(LightOcrEngine.ReceiptPath(spec)); } catch { }
                    _verified.Remove(m.Id); _broken.Remove(m.Id);
                    _message.Text = $"{m.Name} model files removed; embedded CPU runtime kept.";
                }
                else if (m.Id == "ocria") await RemoveModel();
                else if (m.Id == "paddle") await RemovePaddle();
                else if (m.Id == "paddleocr-vl-1.8") await RemovePaddleVl(m);
                else if (PaddleProfileOf(m.Id) is { } removeProfile) await RemovePaddleProfile(removeProfile, m);
                bool profileRemoved = PaddleProfileOf(m.Id) is { } removedProfile && !File.Exists(Path.Combine(ProfileDirectory(removedProfile),"rec.onnx"));
                bool removedDefault = weights ? Files(m).All(f => !File.Exists(f.Path))
                    : light ? Files(m).All(f => !File.Exists(f.Path))
                    : m.Id == "ocria" ? !File.Exists(Path.Combine(ModelDirectory,"manifest.json"))
                    : m.Id == "paddle" && !File.Exists(Path.Combine(PaddleDirectory,"det.onnx")) || profileRemoved;
                if ((m.EngineIndex == _default || (false)) && removedDefault)
                {
                    await SetDefault(0);
                    _message.Text = "Default model removed · Auto selected";
                }
            });
            Add(7,"Open Folder",(local || ocriaLicenseRestricted) && !string.IsNullOrWhiteSpace(m.PrimaryDir), $"ModelOpenFolder_{m.Id}", () => { OpenFolder(m.PrimaryDir); return Task.CompletedTask; });
            Add(8,m.EngineIndex < 0 ? "—" : m.EngineIndex == _default ? "Default" : "Set Default",available && m.EngineIndex >= 0 && m.EngineIndex != _default,
                $"ModelSetDefault_{m.Id}", () => SetDefault(m.EngineIndex));
            var category = Label(m.Category);
            AutomationProperties.SetAutomationId(category, $"ModelCategory_{m.Id}");
            category.ToolTip = m.Capabilities;
            Cell(category,9);
        }
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var specialEntries = new[]
        {
            new ModelEntry { Id="auto",Name="Auto (hybrid)",Languages="PDF text + installed OCR",EngineIndex=0,State=ModelState.Ready,Category="Multilingual OCR",Capabilities="Uses PDF text and installed OCR engines." },
            new ModelEntry { Id="compare",Name="Compare engines",Languages="Installed OCR engines",EngineIndex=6,State=ModelState.Ready,Category="Multilingual OCR",Capabilities="Runs all ready engines on the same image." }
        };
        foreach (var special in specialEntries)
        {
            _table.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            var label=Label(special.Name); Cell(label,0);
            Cell(Label(special.Languages),1); Cell(Label("—"),2); Cell(Label("System"),3);
            void SpecialButton(int col,string caption,bool enabled,Func<Task> action)
            {
                var button=new Button { Content=caption,IsEnabled=enabled,FontSize=11,Padding=new Thickness(6,2,6,2),Margin=new Thickness(2) };
                button.Click+=async (_,_)=>await Run(action); Cell(button,col);
            }
            SpecialButton(4,"—",false,()=>Task.CompletedTask); SpecialButton(5,"—",false,()=>Task.CompletedTask);
            SpecialButton(6,"—",false,()=>Task.CompletedTask); SpecialButton(7,"—",false,()=>Task.CompletedTask);
            SpecialButton(8,special.EngineIndex == _default ? "Default" : "Set Default",special.EngineIndex != _default,
                () => SetDefault(special.EngineIndex));
            Cell(Label(special.Category),9);
        }
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var defaultStripe = new Border { Padding = new Thickness(6,7,6,7), Margin = new Thickness(0,8,0,0) };
        defaultStripe.SetResourceReference(Border.BackgroundProperty,"PanelBackground");
        Grid.SetColumnSpan(defaultStripe,headers.Length);
        Grid.SetRow(defaultStripe,_table.RowDefinitions.Count-1);
        _table.Children.Add(defaultStripe);
        var defaultName = Label($"Default model · {EngineNames[_default]}");
        defaultName.FontWeight = FontWeights.SemiBold;
        Grid.SetColumn(defaultName,0); Grid.SetColumnSpan(defaultName,headers.Length);
        Grid.SetRow(defaultName,_table.RowDefinitions.Count-1); _table.Children.Add(defaultName);
    }

    void ShowGuide(string id, string name)
    {
        var text = ModelGuides.ForId(id);
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"), FontSize = 12,
            FlowDirection = System.Windows.FlowDirection.RightToLeft,
            BorderThickness = new Thickness(0), Padding = new Thickness(10)
        };
        box.SetResourceReference(TextBox.BackgroundProperty, "WindowBackground");
        box.SetResourceReference(TextBox.ForegroundProperty, "ForegroundBrush");
        var window = new Window
        {
            Title = "Model guide — " + name, Width = 720, Height = 640,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this), Content = box
        };
        window.ShowDialog();
    }

    async Task SetDefault(int index)
    {
        if (_applyEngine == null) return;
        await _applyEngine(index);
        _default = index;
    }

    record Weight(string Path, string Url, string Hash, string Algorithm = "SHA256", long? ExpectedBytes = null);
    static IEnumerable<Weight> Files(ModelEntry model)
    {
        if (LightOcrEngine.SpecForId(model.Id) is { } lightSpec)
        {
            var lightDir = LightOcrEngine.ModelDirectory(lightSpec);
            foreach (var file in lightSpec.Files)
            {
                var rel = file.RelativePath.Replace('/', Path.DirectorySeparatorChar);
                yield return new(Path.Combine(lightDir, rel),
                    $"https://huggingface.co/{lightSpec.Repo}/resolve/{lightSpec.Revision}/{file.RelativePath}",
                    file.Sha256, ExpectedBytes: file.Size);
            }
            yield break;
        }
        if (model.Id == "nuqta-0.8b")
        {
            const string nuqta08BaseUrl = "https://huggingface.co/SalahALHaismawi/Nuqta-Arabic-OCR-0.8B-GGUF/resolve/main/";
            yield return new(Path.Combine(ModelRegistry.Nuqta08Directory,"nuqta-ocr-0.8b-Q4_K_M.gguf"),nuqta08BaseUrl+"nuqta-ocr-0.8b-Q4_K_M.gguf","e68f6da1531330fa499e30f4b8d240936299ee6e1e2865dd01aa8ec482960f07",ExpectedBytes:559_595_520);
            yield return new(Path.Combine(ModelRegistry.Nuqta08Directory,"nuqta-ocr-0.8b-mmproj-f16.gguf"),nuqta08BaseUrl+"nuqta-ocr-0.8b-mmproj-f16.gguf","ca24aaf3a572147676411ba661f754eeadb66aa1daf8d133dc001e556370ed41",ExpectedBytes:204_986_688);
            yield break;
        }
        if (model.Id == "nuqta-4b")
        {
            const string nuqta4bBaseUrl = "https://huggingface.co/SalahALHaismawi/Nuqta-Arabic-OCR-4B-GGUF/resolve/main/";
            yield return new(Path.Combine(ModelRegistry.Nuqta4bDirectory,"nuqta-ocr-4b-Q4_K_M.gguf"),nuqta4bBaseUrl+"nuqta-ocr-4b-Q4_K_M.gguf","f404e54dbedd6984058b512c5401fa3288b3debf14f4213cd1bc2ce31e961e5e",ExpectedBytes:2_899_676_000);
            yield return new(Path.Combine(ModelRegistry.Nuqta4bDirectory,"nuqta-ocr-4b-mmproj-f16.gguf"),nuqta4bBaseUrl+"nuqta-ocr-4b-mmproj-f16.gguf","69499fb23498321a16c6467084e55cf9a294d69b49809c8b962df5db4ab11026",ExpectedBytes:672_423_072);
            yield break;
        }
        if (model.Id == "paddleocr-vl-1.8")
        {
            const string ggufUrl = "https://huggingface.co/PaddlePaddle/PaddleOCR-VL-1.8-GGUF/resolve/160d75aebaf1c56c6bd3b8b195e14d2a2b9b52a2/";
            const string layoutUrl = "https://huggingface.co/PaddlePaddle/PP-DocLayoutV4/resolve/d77d29861881a39d6ca2585a586c34d8e0caffb1/";
            yield return new(Path.Combine(PaddleVlEngine.GgufDirectory,"PaddleOCR-VL-1.8-GGUF.gguf"),ggufUrl+"PaddleOCR-VL-1.8-GGUF.gguf","01583c92c074f87c87b6b79f40097848fdc79c752eb312dd77dfed4af61414ac",ExpectedBytes:935_768_736);
            yield return new(Path.Combine(PaddleVlEngine.GgufDirectory,"PaddleOCR-VL-1.8-GGUF-mmproj.gguf"),ggufUrl+"PaddleOCR-VL-1.8-GGUF-mmproj.gguf","7562bdda11508e21e988791409a01b2e65a7e7dd97d8ecd5baec475ec76ab567",ExpectedBytes:881_770_560);
            yield return new(Path.Combine(PaddleVlEngine.LayoutDirectory,"inference.pdiparams"),layoutUrl+"inference.pdiparams","7d05848c1c8639b11c550b3579c46050079489d1dceb236e84c373ba29cbcc8b",ExpectedBytes:135_557_882);
            yield return new(Path.Combine(PaddleVlEngine.LayoutDirectory,"inference.json"),layoutUrl+"inference.json","9c4cdcecfee996d8c3f209b896ed10171e5e82821e8de5fdeecdef8769a3793b",ExpectedBytes:1_277_796);
            yield return new(Path.Combine(PaddleVlEngine.LayoutDirectory,"inference.yml"),layoutUrl+"inference.yml","12073ce49d0f7c96fc5ad5ebda2098267913b6b4a21fe453a9085765034ee408",ExpectedBytes:1_482);
            yield break;
        }
    }

    async Task VerifyPaddleVl(ModelEntry m)
    {
        foreach (var file in Files(m))
        {
            if (!await Valid(file.Path, file.Hash, CancellationToken.None, file.Algorithm))
                throw new InvalidDataException("SHA-256 mismatch or missing file: " + Path.GetFileName(file.Path));
        }
        var server = HardwareBackend.FindLlamaServer(ComputeBackend.LlamaCppCpu);
        if (server is null)
            throw new InvalidDataException("PaddleOCR-VL model files verified, but no llama.cpp CPU runtime (llama-server.exe) is installed. Run the PaddleOCR-VL provisioner or install it from Model Manager.");
        if (!PaddleVlRuntimeProvisioner.RuntimeReady(DataDirectory))
            throw new InvalidDataException("PaddleOCR-VL model files verified, but the embedded Python 3.12 runtime is not provisioned. Run Download first.");
        var loadCheck = await PaddleVlRuntimeProvisioner.VerifyLlamaModelLoadAsync(DataDirectory, CancellationToken.None);
        _message.Text = "PaddleOCR-VL-1.8 + PP-DocLayoutV4 files verified by SHA-256; embedded Python runtime provisioned; " + loadCheck + ". Live Document Parsing inference is still required before this engine is marked Ready.";
    }

    async Task RemovePaddleVl(ModelEntry m)
    {
        if (MessageBox.Show(Window.GetWindow(this)!, "Remove PaddleOCR-VL-1.8 GGUF weights and PP-DocLayoutV4 files? The separately installed llama.cpp runtime and Python runtime are kept.", "Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await Task.CompletedTask;
        foreach (var file in Files(m))
        {
            if (File.Exists(file.Path)) File.Delete(file.Path);
        }
        try { File.Delete(ModelRegistry.VerificationReceiptPath(m.PrimaryDir, m.Id)); } catch { }
        _message.Text = "PaddleOCR-VL-1.8 model files removed; runtimes kept.";
    }

    static readonly System.Net.Http.HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(20) };
    static ModelManagerView() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("MOSS-OCR-Studio/1.0");

    static void EnsureNuqtaDiskReserve(string directory,long downloadBytes)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(directory));
        if (string.IsNullOrEmpty(root)) throw new IOException("Cannot determine the destination drive for the optional Nuqta files.");
        var free = new DriveInfo(root).AvailableFreeSpace;
        const long safeReserve = 10L * 1024 * 1024 * 1024;
        if (free < checked(downloadBytes + safeReserve))
            throw new IOException($"Nuqta download requires {downloadBytes:N0} bytes plus the existing 10 GB Safe Mode disk reserve; {free:N0} bytes are free on {root}.");
    }

    async Task Weights(ModelEntry m, bool install, CancellationToken token, bool skipConfirm = false)
    {
        var downloads = new List<(Weight File,long Bytes)>();
        var expectedHashes = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Files(m))
        {
            var f = file;
            var expected = f.Hash;

            expectedHashes[f.Path] = expected;
            if (await Valid(f.Path,expected,token,f.Algorithm))
            {
                continue;
            }
            if (!install) throw new InvalidDataException(Path.GetFileName(f.Path)+" missing or corrupt");
            using var head = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Head,f.Url);
            using var info = await Client.SendAsync(head,token);
            info.EnsureSuccessStatusCode();
            var size = info.Content.Headers.ContentLength ?? throw new IOException("Server did not declare download size");
            if (size <= 0) throw new InvalidDataException("Server returned an invalid model size");
            if (f.ExpectedBytes is long expectedBytes && size != expectedBytes)
                throw new InvalidDataException($"Official artifact size changed for {Path.GetFileName(f.Path)}: expected {expectedBytes:N0} bytes, got {size:N0}; no files were changed.");
            downloads.Add((f,size));
        }
        var total = downloads.Sum(x => x.Bytes);
        if (total > 0 && m.Id.StartsWith("nuqta-",StringComparison.Ordinal))
            EnsureNuqtaDiskReserve(Path.GetDirectoryName(downloads[0].File.Path)!,total);
        var availableRam = NuqtaWorker.AvailablePhysicalRamBytes();
        var lightSpec = LightOcrEngine.SpecForId(m.Id);
        var details = lightSpec is not null
            ? $"\nLicense: {lightSpec.License} (code and model weights). Publisher: {lightSpec.Provider}. Files: {lightSpec.Files.Length} model files, {lightSpec.Files.Sum(f => f.Size):N0} bytes total ({lightSpec.Files.Sum(f => f.Size)/1048576d:F1} MiB). Pinned revision: {lightSpec.Revision}. Every file is checked against its pinned SHA-256 after download and before it is moved into place. RAM estimate: about {lightSpec.EstimatedRamBytes/1048576d:F0} MB plus adaptive Safe Mode reserve. Available physical RAM now: {availableRam/1073741824d:F1} GB. Runs on CPU with the embedded Python runtime (no system Python install); model is lazy-loaded only when selected and unloaded after use."
            : m.Id == "nuqta-0.8b"
            ? $"\nLicense: Apache-2.0. Required files: 0.8B Q4_K_M GGUF 559,595,520 B + mmproj-f16 204,986,688 B. Published RAM need: about 1.6 GB. Hardware: Windows x64 CPU, 2 threads. Available physical RAM now: {availableRam/1073741824d:F1} GB; Safe Mode requires model estimate plus 3,253 MiB reserve. Install the llama.cpp runtime separately."
            : m.Id == "nuqta-4b"
                ? $"\nLicense: Apache-2.0. Advanced profile. Required files: 4B Q4_K_M GGUF 2,899,676,000 B + mmproj-f16 672,423,072 B. Published RAM need: about 6 GB. Hardware: Windows x64 CPU, 2 threads. Available physical RAM now: {availableRam/1073741824d:F1} GB; Safe Mode requires model estimate plus 3,253 MiB reserve. This profile is optional and not the default. Install the llama.cpp runtime separately."
                : m.Id == "paddleocr-vl-1.8"
                ? $"\nPaddleOCR-VL-1.8 warning: this is a large installation. It installs an embedded Python 3.12 runtime with PaddlePaddle/PaddleOCR dependencies (~1.3 GB on disk), the llama.cpp b13159 CPU runtime (~65 MB on disk), and five pinned model files ({total/1048576d:F1} MiB to download now, ~1.9 GB total). Published RAM need: about 4 GB available RAM for CPU inference (about 1.9 GB llama-server plus 0.6 GB workbench/layout). Available physical RAM now: {availableRam/1073741824d:F1} GB. License: Apache-2.0 (code and models). Hardware: Windows x64 CPU by default; GPU is optional and not provisioned automatically."
                : " Runtime setup is separate.";
        var filePlan = downloads.Count == 0 ? "" : "\n\nFiles to download:\n" + string.Join("\n",downloads.Select(item => $"{Path.GetFileName(item.File.Path)} — {item.Bytes:N0} bytes"));
        if (!skipConfirm && total > 0 && MessageBox.Show(Window.GetWindow(this)!,$"Download {total:N0} bytes ({total/1048576d:F2} MiB) of missing files?{filePlan}{details}",
            m.Name,MessageBoxButton.YesNo) != MessageBoxResult.Yes) throw new OperationCanceledException();
        if (total > 0 && m.Id.StartsWith("nuqta-",StringComparison.Ordinal))
        {
            Directory.CreateDirectory(m.PrimaryDir);
            var benchPath = Path.Combine(m.PrimaryDir,"moss-benchmark.json");
            if (File.Exists(benchPath)) File.Delete(benchPath);
        }
        long done = 0;
        var clock = Stopwatch.StartNew();
        foreach (var (f,bytes) in downloads)
        {
            var name = Path.GetFileName(f.Path);
            var fileGate = WeightLocks.GetOrAdd(Path.GetFullPath(f.Path), _ => new SemaphoreSlim(1,1));
            await fileGate.WaitAsync(token);
            try
            {
                if (await Valid(f.Path,expectedHashes[f.Path],token,f.Algorithm)) continue;
            if (!skipConfirm && File.Exists(f.Path) && MessageBox.Show(Window.GetWindow(this)!,$"Replace {name}? A backup will be kept.","Repair",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) throw new OperationCanceledException();
            Directory.CreateDirectory(Path.GetDirectoryName(f.Path)!);
            var temp = f.Path + "." + Guid.NewGuid().ToString("N");
            try
            {
                _message.Text = $"Downloading {name}…";
                await Transfer(f,temp,total,done,clock,token);
                if (new FileInfo(temp).Length != bytes) throw new InvalidDataException("Incomplete download");
                done += bytes;
                if (f.Url.EndsWith(".zip"))
                {
                    File.Move(temp,temp+".zip");
                    using var zip = System.IO.Compression.ZipFile.OpenRead(temp+".zip");
                    var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Missing " + name);
                    await using var input = entry.Open();
                    await using var output = File.Create(temp);
                    await input.CopyToAsync(output,token);
                }
                var expected = expectedHashes[f.Path];
                if (!await Valid(temp,expected,token,f.Algorithm)) throw new InvalidDataException($"{f.Algorithm} check failed for {name}");
                if (File.Exists(f.Path)) File.Replace(temp,f.Path,temp+".bak");
                else File.Move(temp,f.Path);
            }
            finally { File.Delete(temp); File.Delete(temp+".zip"); }
            }
            finally { fileGate.Release(); }
        }
        _message.Text = "Weights verified";
        if (m.Id.StartsWith("nuqta-"))
        {
            _message.Text = "Nuqta GGUF files passed publisher SHA-256 checks. The llama.cpp CPU runtime is installed or checked automatically. Click Verify to run the Arabic/English/mixed benchmark and real model load before Set Default.";
        }
        else if (lightSpec is not null)
        {
            _message.Text = "Model files passed publisher SHA-256 checks. Click Verify to run real local inference (Arabic output check) and create the verification receipt.";
        }
    }

    static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }
    static long Size(string path) => Directory.Exists(path)
        ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0;

    static string PaddleStateLabel(string state, bool inferenceReady) => state switch
    {
        "ready" => "Ready (files verified, ONNX sessions loaded)",
        "installed" => inferenceReady ? "Ready (files verified, ONNX sessions loaded)" : "Installed (files verified; run Verify (inference) for readiness)",
        "partial" => "Partially installed",
        "repair_required" => "Repair required",
        "not_installed" => "Not installed",
        "downloading" => "Downloading…",
        "failed" => "Failed",
        _ => "Verification required",
    };

    async Task RefreshPaddle()
    {
        try
        {
            var status = await _call(new { cmd = "paddle_status" });
            _paddleState = status.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.String
                ? stateEl.GetString() ?? "unknown" : "unknown";
            if (_paddleState is not ("installed" or "ready")) _paddleReady = false;
        }
        catch (Exception ex) { _paddleState = "unknown"; _paddleReady = false; _message.Text = ex.Message; }
    }

    async Task VerifyPaddle(CancellationToken token = default)
    {
        _message.Text = "Verifying PaddleOCR files (size, SHA-256, YAML, dictionary) and loading both ONNX sessions…";
        try
        {
            var result = await _call(new { cmd = "paddle_verify" });
            _paddleReady = result.TryGetProperty("ready", out var readyEl) && readyEl.ValueKind == JsonValueKind.True;
            if (!_paddleReady && result.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.String)
                _paddleState = stateEl.GetString() ?? _paddleState;
            if (_paddleReady) _paddleState = "ready";
            await RefreshPaddle();
            if (_paddleReady)
            {
                try
                {
                    var sample = LightOcrEngine.FindVerifyImage();
                    if (!string.IsNullOrWhiteSpace(sample))
                    {
                        var inference = await PaddleOcrRuntimeProvisioner.RunInferenceAsync(_call, sample, token);
                        _message.Text = $"PaddleOCR ready: files verified, both ONNX sessions loaded, real Arabic OCR passed ({inference}).";
                    }
                    else _message.Text = "PaddleOCR ready: files verified and both ONNX sessions loaded in the worker.";
                }
                catch (Exception ex)
                {
                    _paddleReady = false;
                    _paddleState = "repair_required";
                    _message.Text = $"PaddleOCR not ready: OCR inference test failed: {ex.Message}";
                }
                try { ModelRegistry.WriteVerificationReceipt(PaddleDirectory, "paddle",
                    new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }.Select(f => Path.Combine(PaddleDirectory, f))); }
                catch (Exception ex) { _message.Text += $" (Verification receipt not saved: {ex.Message} - verification may be requested again after restart.)"; }
            }
            else
            {
                var error = result.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : "see PaddleOCR row";
                _message.Text = $"PaddleOCR not ready ({PaddleStateLabel(_paddleState, false)}): {error}";
            }
        }
        catch (Exception ex)
        {
            _paddleReady = false;
            _message.Text = $"PaddleOCR verification failed: {ex.Message}";
            await RefreshPaddle();
        }
    }

    async Task InstallPaddle()
    {
        await RefreshPaddle();
        if (_paddleState is "installed" or "ready")
        {
            if (!_paddleReady) await VerifyPaddle();
            else _message.Text = "PaddleOCR verified and ready.";
            return;
        }
        try
        {
            _paddleState = "downloading";


            _message.Text = "Downloading only missing or corrupted PaddleOCR files (official PaddlePaddle repositories)…";
            await _call(new { cmd = "paddle_install" });
            var watch = Stopwatch.StartNew();
            long lastBytes = 0;
            double lastSeconds = 0;
            double speedMbPerSecond = 0;
            while (true)
            {
                var progress = await _call(new { cmd = "paddle_download_status" });
                var running = progress.GetProperty("running").GetBoolean();
                var bytes = progress.GetProperty("bytes").GetInt64();
                var total = progress.GetProperty("total").GetInt64();
                var stage = progress.GetProperty("stage").GetString() ?? "";
                var elapsed = watch.Elapsed.TotalSeconds;
                if (elapsed > lastSeconds && bytes >= lastBytes)
                {
                    var instantaneous = (bytes - lastBytes) / 1_000_000d / Math.Max(0.001, elapsed - lastSeconds);
                    speedMbPerSecond = speedMbPerSecond == 0 ? instantaneous : 0.7 * speedMbPerSecond + 0.3 * instantaneous;
                    lastBytes = bytes;
                    lastSeconds = elapsed;
                }
                if (total > 0)
                {
        var eta = total > bytes && speedMbPerSecond > 0.01 ? (total - bytes) / 1_000_000d / speedMbPerSecond : 0;
                    _message.Text = $"{stage} · {bytes * 100d/total:F1}% · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB · {speedMbPerSecond:F1} MB/s · ~{eta:0}s remaining";
                }
                else _message.Text = $"{stage} · {bytes / 1_000_000d:F1} MB";
                if (!running)
                {
                    if (progress.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.String)
                        throw new InvalidOperationException(errorEl.GetString());
                    break;
                }
                await Task.Delay(400);
            }
            _paddleReady = false;
            await RefreshPaddle();
            if (_paddleState == "installed") await VerifyPaddle();
            else _message.Text = $"Install finished but the model state is {PaddleStateLabel(_paddleState, false)}; see the PaddleOCR row.";
        }
        catch (Exception ex)
        {
            _message.Text = $"Install failed: {ex.Message} Valid existing files were preserved; partial downloads can resume on retry.";
            await RefreshPaddle();
        }

    }

    async Task InstallPaddleProvisioned(ModelEntry m, CancellationToken token)
    {
        var availableRam = NuqtaWorker.AvailablePhysicalRamBytes();
        var plan = await PaddleOcrRuntimeProvisioner.PlanAsync(DataDirectory, _call, token);
        var details =
            $"{m.Name} uses its own inference backend: Microsoft ONNX Runtime {PaddleOcrRuntimeProvisioner.OnnxRuntimeVersion} CPU (win-x64) loaded by the Rust worker, not an embedded Python runtime. " +
            "No Python, PaddlePaddle pip package, or CUDA is installed for this engine.\n\n" +
            $"{PaddleOcrRuntimeProvisioner.DescribePlan()}\n\n" +
            $"Runtime folder: {PaddleOcrRuntimeProvisioner.RuntimeDirectory(DataDirectory)}\n" +
            $"Model folder: {PaddleOcrRuntimeProvisioner.ModelDirectory(DataDirectory)}\n" +
            $"Worker: moss-ocr-studio.exe --paddle-worker\n" +
            (plan.Ready ? "Existing valid runtime and models found; they will be verified and reused.\n" : $"Runtime download: about {PaddleOcrRuntimeProvisioner.OnnxRuntimeArchiveBytes / 1048576d:F1} MiB (ONNX Runtime archive).\n") +
            $"Model files to download: 5 files, {PaddleOcrRuntimeProvisioner.ModelBytes:N0} bytes ({PaddleOcrRuntimeProvisioner.ModelBytes / 1048576d:F2} MiB).\n" +
            $"License: Apache-2.0 (code and weights). RAM estimate: about 512 MB plus adaptive Safe Mode reserve. Available physical RAM now: {availableRam / 1073741824d:F1} GB.\n" +
            "Files go under the configured data folder, so a Program Files installation also works. No system Python or CUDA is needed.\n\n" +
            "The download installs the ONNX Runtime, registers the worker, downloads the model, verifies every size and SHA-256, loads both ONNX sessions, and runs a real Arabic OCR test. " +
            $"{m.Name} becomes Ready only if that test succeeds.";
        if (!Confirm(details, m.Name))
            throw new OperationCanceledException();
        Action<string> report = message =>
        {
            _message.Text = message;
            var percent = 0d;
            if (message.Contains('%'))
            {
                var start = message.LastIndexOf(' ');
                var candidate = message.Split('%')[0];
                if (double.TryParse(candidate.Split(' ').Last(), out var p)) percent = Math.Clamp(p, 0, 100);
            }
            if (percent > 0) _progress.Value = percent;
        };
        try
        {
            var summary = await PaddleOcrRuntimeProvisioner.EnsureAsync(DataDirectory, _call, report, token);
            _paddleReady = true;
            _paddleState = "ready";
            _message.Text = summary;
            try
            {
                ModelRegistry.WriteVerificationReceipt(PaddleDirectory, "paddle",
                    new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }.Select(f => Path.Combine(PaddleDirectory, f)));
            }
            catch { }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { throw new InvalidOperationException(ex.Message, ex); }
    }

    async Task RemovePaddle()
    {
        if (MessageBox.Show(Window.GetWindow(this)!, $"Delete the PaddleOCR PP-OCRv5 model files?\n\n{PaddleDirectory}\n\nThis cannot be undone.",
                "Remove PaddleOCR model", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _stopWorker();
            await Task.Delay(600);
            await _call(new { cmd = "paddle_remove" });
            try { File.Delete(ModelRegistry.VerificationReceiptPath(PaddleDirectory, "paddle")); } catch { }
            _paddleReady = false;
            await RefreshPaddle();
            _message.Text = "PaddleOCR model files removed.";
        }
        catch (Exception ex) { _message.Text = $"Removal failed: {ex.Message}"; }
    }

    // ---- Paddle-family recognizer profiles (en / Squiddle PP-OCRv6) ----
    // These share the Arabic profile's detector; all downloads/verifies go
    // through the same worker commands with a `profile` field. Only missing
    // or corrupt recognizer files are fetched - the detector is never duplicated.

    static string? PaddleProfileOf(string id) => id switch
    {
        "paddle-en" => "en",
        "sq-tiny" => "sq-tiny",
        "sq-small" => "sq-small",
        "sq-medium" => "sq-medium",
        _ => null
    };

    static string ProfileDirectory(string profile) => Path.Combine(DataDirectory, "models", profile switch
    {
        "en" => "paddle-ppocrv5-en",
        "sq-tiny" => "squiddle-ppocrv6-tiny-rec",
        "sq-small" => "squiddle-ppocrv6-small-rec",
        "sq-medium" => "squiddle-ppocrv6-medium-rec",
        _ => "paddle-ppocrv5-ar"
    });

    /// <summary>Files covered by a profile verification receipt: the profile's
    /// recognizer files plus the shared detector files (stored once, hashed
    /// in every profile receipt that was verified against them).</summary>
    List<string> PaddleProfileFiles(string profile)
    {
        var dir = ProfileDirectory(profile);
        var files = new List<string>
        {
            Path.Combine(dir, "rec.onnx"), Path.Combine(dir, "rec.yml"), Path.Combine(dir, "rec_dict.txt")
        };
        if (profile.StartsWith("sq-")) files.Add(Path.Combine(dir, "dict.txt"));
        files.Add(Path.Combine(PaddleDirectory, "det.onnx"));
        files.Add(Path.Combine(PaddleDirectory, "det.yml"));
        return files;
    }

    async Task ImportWeightArchive(ModelEntry model)
    {
        var dialog = new OpenFileDialog { Title = $"Select a zip with {model.Name} files", Filter = "Zip archives (*.zip)|*.zip" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var tempDir = Path.Combine(Path.GetTempPath(), "moss-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            ZipFile.ExtractToDirectory(dialog.FileName, tempDir);
            await ImportWeightFolder(model, tempDir);
        }
        finally { try { Directory.Delete(tempDir, true); } catch { } }
    }

    async Task ImportModelFolder(ModelEntry model)
    {
        if (model.Id == "ocria") await ImportModel();
        else if (model.Id == "paddle") await ImportPaddle();
        else if (PaddleProfileOf(model.Id) is { } profile) await ImportPaddleProfile(profile, model);
        else if (LightOcrEngine.SpecForId(model.Id) is not null)
            await ImportWeightFolder(model);
    }

    async Task<bool> VerifyPaddleProfile(string profile, ModelEntry m)
    {
        _message.Text = $"Verifying {m.Name} (size, SHA-256, YAML, dictionary) and loading detector + recognizer sessions…";
        try
        {
            var result = await _call(new { cmd = "paddle_verify", profile });
            var ready = result.TryGetProperty("ready", out var readyEl) && readyEl.ValueKind == JsonValueKind.True;
            if (ready)
            {
                _message.Text = $"{m.Name} ready: files verified and both ONNX sessions loaded in the worker.";
                try { ModelRegistry.WriteVerificationReceipt(ProfileDirectory(profile), m.Id, PaddleProfileFiles(profile)); }
                catch (Exception ex) { _message.Text += $" (Verification receipt not saved: {ex.Message} - verification may be requested again after restart.)"; }
            }
            else
            {
                var error = result.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : "see row state";
                _message.Text = $"{m.Name} not ready: {error}";
            }
            return ready;
        }
        catch (Exception ex) { _message.Text = $"{m.Name} verification failed: {ex.Message}"; return false; }
    }

    async Task InstallPaddleProfile(string profile, ModelEntry m)
    {
        if (!File.Exists(Path.Combine(PaddleDirectory, "det.onnx")))
        {
            if (!Confirm($"{m.Name} also needs the shared PaddleOCR PP-OCRv5 detector (det.onnx + det.yml, about 4.8 MB), which is not installed yet.\n\nDownload it now from the official PaddlePaddle repository? It is stored once and reused by every PaddleOCR profile - never duplicated per profile.",
                    "Shared detector missing"))
            {
                _message.Text = $"{m.Name} not downloaded: the shared detector is required.";
                return;
            }
            await InstallPaddle();
            if (_paddleState is not ("installed" or "ready"))
            {
                _message.Text = $"Shared detector install did not complete (state: {_paddleState}); {m.Name} was not downloaded.";
                return;
            }
        }
        try
        {
            _message.Text = $"Downloading only missing or corrupted {m.Name} recognizer files (official repositories)…";
            await _call(new { cmd = "paddle_install", profile });
            while (true)
            {
                var progress = await _call(new { cmd = "paddle_download_status" });
                var running = progress.GetProperty("running").GetBoolean();
                var bytes = progress.GetProperty("bytes").GetInt64();
                var total = progress.GetProperty("total").GetInt64();
                var stage = progress.GetProperty("stage").GetString() ?? "";
                _message.Text = total > 0 ? $"{stage} · {bytes * 100d/total:F1}% · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB" : $"{stage} · {bytes / 1_000_000d:F1} MB";
                if (!running)
                {
                    if (progress.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.String && errorEl.GetString() is { } err)
                        throw new InvalidOperationException(err);
                    break;
                }
                await Task.Delay(400);
            }
            if (await VerifyPaddleProfile(profile, m)) _verified.Add(m.Id);
        }
        catch (Exception ex)
        {
            _message.Text = $"Install failed: {ex.Message} Valid existing files were preserved; partial downloads can resume on retry.";
        }
    }

    async Task RemovePaddleProfile(string profile, ModelEntry m)
    {
        var dir = ProfileDirectory(profile);
        if (MessageBox.Show(Window.GetWindow(this)!, $"Delete the {m.Name} recognizer files?\n\n{dir}\n\nThe shared PaddleOCR detector is kept. This cannot be undone.",
                "Remove model", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _stopWorker();
            await Task.Delay(600);
            await _call(new { cmd = "paddle_remove", profile });
            _verified.Remove(m.Id);
            try { File.Delete(ModelRegistry.VerificationReceiptPath(ProfileDirectory(profile), m.Id)); } catch { }
            _message.Text = $"{m.Name} recognizer files removed (shared detector kept).";
        }
        catch (Exception ex) { _message.Text = $"Removal failed: {ex.Message}"; }
    }

    async Task ImportPaddleProfile(string profile, ModelEntry m)
    {
        var dir = ProfileDirectory(profile);
        var dialog = new OpenFolderDialog { Title = $"Select a folder with {m.Name} files (rec.onnx, rec.yml" + (profile == "en" ? ")" : ", dict.txt)") };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            _stopWorker();
            Directory.CreateDirectory(dir);
            var copied = 0;
            foreach (var file in Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(dialog.FolderName, file);
                var target = Path.Combine(dir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
                copied++;
            }
            _verified.Remove(m.Id);
            _broken.Remove(m.Id);
            if (await VerifyPaddleProfile(profile, m))
            {
                _verified.Add(m.Id);
                _message.Text = $"Imported and verified {m.Name}; it is ready for OCR.";
            }
            else _broken.Add(m.Id);
        }
        catch (Exception ex) { _message.Text = $"Import failed: {ex.Message}"; }
    }

    async Task ImportPaddle()
    {
        var dialog = new OpenFolderDialog { Title = "Select a folder with PaddleOCR files (det.onnx, det.yml, rec.onnx, rec.yml)" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            _stopWorker();
            Directory.CreateDirectory(PaddleDirectory);
            var copied = 0;
            foreach (var file in Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(dialog.FolderName, file);
                var target = Path.Combine(PaddleDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
                copied++;
            }
            _paddleReady = false;
            await RefreshPaddle();
            if (_paddleState is "installed" or "ready") await VerifyPaddle();
            else _message.Text = $"Imported {copied} file(s), but the Paddle model is {_paddleState}; check its files before OCR.";
        }
        catch (Exception ex) { _message.Text = $"Import failed: {ex.Message}"; }
    }

    async Task ImportWeightFolder(ModelEntry model, string? selectedFolder = null)
    {
        string folder = selectedFolder ?? "";
        if (string.IsNullOrWhiteSpace(folder))
        {
            var dialog = new OpenFolderDialog { Title = $"Select the extracted weight folder for {model.Name}" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            folder = dialog.FolderName;
        }
        var required = Files(model).ToList();
        required = required.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var staged = new List<(Weight File, string Temp)>();
        var published = new List<(string Target, string? Backup)>();
        try
        {
            var sources = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToArray();
            foreach (var file in required)
            {
                var expected = file.Hash;
                if (string.IsNullOrWhiteSpace(expected))
                    throw new InvalidDataException($"Could not resolve the official checksum for {Path.GetFileName(file.Path)}.");
                var source = sources.FirstOrDefault(p => string.Equals(Path.GetFileName(p), Path.GetFileName(file.Path), StringComparison.OrdinalIgnoreCase));
                if (source is null) throw new FileNotFoundException($"Folder is missing {Path.GetFileName(file.Path)}.");
                Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
                var temp = file.Path + ".import-" + Guid.NewGuid().ToString("N");
                staged.Add((file, temp));
                await Task.Run(() => File.Copy(source, temp, false));
                if (!await Valid(temp, expected, CancellationToken.None, file.Algorithm))
                    throw new InvalidDataException($"Checksum mismatch: {Path.GetFileName(file.Path)}. Existing installed files were left untouched.");
            }

            _stopWorker();
            foreach (var (file, temp) in staged)
            {
                string? backup = null;
                if (File.Exists(file.Path))
                {
                    backup = file.Path + ".preimport-" + Guid.NewGuid().ToString("N");
                    File.Move(file.Path, backup);
                }
                try { File.Move(temp, file.Path); }
                catch
                {
                    if (backup is not null && File.Exists(backup)) File.Move(backup, file.Path);
                    throw;
                }
                published.Add((file.Path, backup));
            }
        }
        catch (Exception ex)
        {
            foreach (var (target, backup) in published.AsEnumerable().Reverse())
            {
                try { if (File.Exists(target)) File.Delete(target); if (backup is not null && File.Exists(backup)) File.Move(backup, target); } catch { }
            }
            _message.Text = $"Import rejected: {ex.Message}";
            return;
        }
        finally
        {
            foreach (var (_, temp) in staged) try { File.Delete(temp); } catch { }
        }
        foreach (var (_, backup) in published) if (backup is not null) try { File.Delete(backup); } catch { }

        try
        {
            await Weights(model, false, CancellationToken.None);
            if (LightOcrEngine.SpecForId(model.Id) is not null)
            {
                _message.Text = await LightOcrEngine.VerifyAsync(model.EngineIndex, CancellationToken.None);
            }
            _verified.Add(model.Id);
            _broken.Remove(model.Id);
            _message.Text = $"{model.Name} files passed checksum and runtime verification; ready to select.";
            try { ModelRegistry.WriteVerificationReceipt(Path.GetDirectoryName(Files(model).Select(f => f.Path).First())!, model.Id, Files(model).Select(f => f.Path)); }
            catch (Exception ex) { _message.Text += $" Verification receipt not saved ({ex.Message}); verification may be requested again after restart."; }
        }
        catch (Exception ex)
        {
            _verified.Remove(model.Id);
            _message.Text = $"Files were copied, but {model.Name} verification failed: {ex.Message}";
        }
    }

    async Task RemoveModel()
    {
        if (MessageBox.Show(Window.GetWindow(this)!, $"Delete the installed OCRia-nano model files?\n\n{ModelDirectory}\n\n" +
                "The Windows OCR engine still works after removal. This cannot be undone.",
                "Remove model", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _stopWorker();
            await Task.Delay(600);
            foreach (var file in new[]{"manifest.json","LICENSE","det.onnx","det.meta.json","router.onnx","tablenet.onnx","tablenet_axial.bin",
                "rec_latin.u8.onnx","rec_latin.onnx","rec_rtl.onnx","rec_world.onnx","rec_cjk.onnx",
                "rec_latin.charset.json","rec_latin.meta.json","rec_rtl.charset.json","rec_rtl.meta.json",
                "rec_world.charset.json","rec_world.meta.json","rec_cjk.charset.json","rec_cjk.meta.json"})
                File.Delete(Path.Combine(ModelDirectory,file));
            _message.Text = "OCRia removed. Shared runtime retained.";
            Refresh();
        }
        catch (Exception ex)
        {
            _message.Text = $"Removal failed: {ex.Message}";
        }
    }

    async Task ImportModel()
    {
        var dialog = new OpenFolderDialog { Title = "Select a folder with OCRia-nano 1.5.0 files" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            _stopWorker();
            Directory.CreateDirectory(ModelDirectory);
            var copied = 0;
            foreach (var file in Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(dialog.FolderName, file);
                var target = Path.Combine(ModelDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
                copied++;
            }
            _message.Text = $"Imported {copied} file(s). Verifying integrity…";
            _message.Text = await _verify() ? "Imported model verified and ready." : "Import copied files but verification failed. See the status bar.";
            Refresh();
        }
        catch (Exception ex) { _message.Text = $"Import failed: {ex.Message}"; }
    }
}





