using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Orientation = System.Windows.Controls.Orientation;
using FontFamily = System.Windows.Media.FontFamily;
using MessageBox = System.Windows.MessageBox;

namespace Moss.Native;

/// <summary>Permanent System Check workspace: inspects the destination computer,
/// shows per-model compatibility, and offers Quick Setup for fast models.</summary>
public sealed class SystemCheckView : UserControl, IWorkspaceView
{
    public bool CanClose() => true;
    public void OnClosed() { }

    readonly TextBox _report = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 11, BorderThickness = new Thickness(0) };
    readonly StackPanel _compatPanel = new();
    readonly StackPanel _quickPanel = new();
    readonly TextBlock _quickTotal = new() { FontSize = 11, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
    readonly List<(ModelRequirement Req, CheckBox Box)> _quickBoxes = [];
    readonly Action? _openModelManager;
    readonly Action<IReadOnlyList<string>>? _runQuickSetup;
    SystemCheckResult? _result;

    public SystemCheckView(Action? openModelManager = null, Action<IReadOnlyList<string>>? runQuickSetup = null)
    {
        _openModelManager = openModelManager;
        _runQuickSetup = runQuickSetup;
        SetResourceReference(BackgroundProperty, "WindowBackground");
        SetResourceReference(ForegroundProperty, "ForegroundBrush");
        var root = new DockPanel { Margin = new Thickness(8) };
        Content = root;

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        var refresh = new Button { Content = "Run System Check", Margin = new Thickness(4), Padding = new Thickness(10, 4, 10, 4) };
        AutomationProperties.SetAutomationId(refresh, "SystemCheckRefresh");
        refresh.Click += async (_, _) => await RunCheckAsync();
        bar.Children.Add(refresh);
        var copy = new Button { Content = "Copy report", Margin = new Thickness(4), Padding = new Thickness(10, 4, 10, 4) };
        copy.Click += (_, _) => { try { System.Windows.Clipboard.SetText(_report.Text); } catch { } };
        bar.Children.Add(copy);
        var saveReport = new Button { Content = "Save report…", Margin = new Thickness(4), Padding = new Thickness(10, 4, 10, 4) };
        AutomationProperties.SetAutomationId(saveReport, "SystemCheckSaveReport");
        saveReport.Click += (_, _) =>
        {
            if (_result is null) return;
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Text report (*.txt)|*.txt", FileName = "moss-system-check.txt", DefaultExt = ".txt" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            System.IO.File.WriteAllText(dialog.FileName, _result.ToReport(), new System.Text.UTF8Encoding(false));
            MessageBox.Show(Window.GetWindow(this)!, "System report saved:\n" + dialog.FileName, "System Check", MessageBoxButton.OK, MessageBoxImage.Information);
        };
        bar.Children.Add(saveReport);
        var open = new Button { Content = "Open Model Manager", Margin = new Thickness(4), Padding = new Thickness(10, 4, 10, 4) };
        open.Click += (_, _) => _openModelManager?.Invoke();
        bar.Children.Add(open);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        root.Children.Add(body);

        var reportScroll = new ScrollViewer { Content = _report, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(reportScroll, 0);
        body.Children.Add(reportScroll);

        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ShowsPreview = true };
        splitter.SetResourceReference(BackgroundProperty, "BorderBrush");
        Grid.SetColumn(splitter, 1);
        body.Children.Add(splitter);

        var rightScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var right = new StackPanel { Margin = new Thickness(10, 0, 10, 8) };
        rightScroll.Content = right;
        Grid.SetColumn(rightScroll, 2);
        body.Children.Add(rightScroll);

        right.Children.Add(Header("Model compatibility"));
        right.Children.Add(_compatPanel);
        right.Children.Add(Header("Quick Setup — install recommended fast models"));
        right.Children.Add(new TextBlock
        {
            Text = "Recommended lightweight engines for this computer. Review the list and sizes, deselect any model you do not want, then confirm. Nothing is downloaded without your approval.",
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 0, 0, 6)
        });
        right.Children.Add(_quickPanel);
        right.Children.Add(_quickTotal);
        var quickBtn = new Button { Content = "Install selected fast models…", Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(10, 6, 10, 6) };
        AutomationProperties.SetAutomationId(quickBtn, "QuickSetupButton");
        quickBtn.Click += (_, _) => ConfirmQuickSetup();
        right.Children.Add(quickBtn);

        _ = RunCheckAsync();
    }

    static TextBlock Header(string text) => new()
    {
        Text = text, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 8, 0, 4)
    };

    async Task RunCheckAsync()
    {
        _report.Text = "Running System Check…";
        SystemCheckResult result;
        try
        {
            result = await Task.Run(SystemCheck.Collect);
            await SystemCheck.ProbeNetworkAsync(result);
        }
        catch (Exception ex)
        {
            _report.Text = "System Check failed: " + ex.Message;
            return;
        }
        _result = result;
        _report.Text = result.ToReport();
        try { ModelRequirements.WriteManifest(result.DataDirectory); } catch { }
        BuildCompatibility(result);
        BuildQuickSetup(result);
    }

    void BuildCompatibility(SystemCheckResult sys)
    {
        _compatPanel.Children.Clear();
        foreach (var req in ModelRequirements.All)
        {
            var (level, reason) = ModelRequirements.Evaluate(req, sys);
            var row = new StackPanel { Margin = new Thickness(0, 3, 0, 3) };
            var title = new TextBlock { Text = $"{req.DisplayName} — {LevelText(level)}", FontSize = 11, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            var detail = new TextBlock { Text = reason, FontSize = 10, TextWrapping = TextWrapping.Wrap };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            row.Children.Add(title);
            row.Children.Add(detail);
            _compatPanel.Children.Add(row);
        }
    }

    static string LevelText(CompatibilityLevel level) => level switch
    {
        CompatibilityLevel.FullyCompatible => "Fully compatible",
        CompatibilityLevel.CompatibleCpu => "Compatible (CPU)",
        CompatibilityLevel.CompatibleNvidiaGpu => "Compatible (NVIDIA GPU)",
        CompatibilityLevel.CompatibleWithLimitations => "Compatible with limitations",
        CompatibilityLevel.InsufficientRam => "Insufficient RAM",
        CompatibilityLevel.InsufficientVram => "Insufficient VRAM",
        CompatibilityLevel.InsufficientDisk => "Insufficient disk space",
        CompatibilityLevel.MissingOsComponent => "Missing OS component",
        CompatibilityLevel.IncompatibleRuntime => "Incompatible runtime",
        CompatibilityLevel.NotSupported => "Not supported on this computer",
        _ => "Unknown"
    };

    void BuildQuickSetup(SystemCheckResult sys)
    {
        _quickPanel.Children.Clear();
        _quickBoxes.Clear();
        foreach (var req in ModelRequirements.RecommendedQuickSetup(sys))
        {
            var box = new CheckBox { IsChecked = true, FontSize = 11, Margin = new Thickness(0, 2, 0, 2),
                Content = $"{req.DisplayName} — {req.EstimatedDownloadMb:F0} MB download" };
            box.Checked += (_, _) => UpdateTotal();
            box.Unchecked += (_, _) => UpdateTotal();
            _quickBoxes.Add((req, box));
            _quickPanel.Children.Add(box);
        }
        if (_quickBoxes.Count == 0)
            _quickPanel.Children.Add(new TextBlock { Text = "No fast model meets the current hardware requirements.", FontSize = 11 });
        UpdateTotal();
    }

    void UpdateTotal()
    {
        var selected = _quickBoxes.Where(b => b.Box.IsChecked == true).Select(b => b.Req).ToList();
        var totalMb = selected.Sum(r => r.EstimatedDownloadMb);
        var diskMb = selected.Sum(r => r.EstimatedDiskMb);
        _quickTotal.Text = selected.Count == 0
            ? "No model selected."
            : $"Selected: {selected.Count} model(s) · download ≈ {totalMb:F0} MB · disk ≈ {diskMb:F0} MB";
    }

    void ConfirmQuickSetup()
    {
        if (_result is null) return;
        var selected = _quickBoxes.Where(b => b.Box.IsChecked == true).Select(b => b.Req).ToList();
        if (selected.Count == 0) { MessageBox.Show("Select at least one model.", "Quick Setup"); return; }
        var sb = new StringBuilder();
        sb.AppendLine("Quick Setup will install these fast models after you confirm:");
        foreach (var r in selected)
            sb.AppendLine($"  • {r.DisplayName} — {r.EstimatedDownloadMb:F0} MB download, {r.EstimatedDiskMb:F0} MB disk, runtime: {r.Runtime}");
        sb.AppendLine();
        sb.AppendLine($"Total download ≈ {selected.Sum(r => r.EstimatedDownloadMb):F0} MB.");
        sb.AppendLine($"Free disk on data drive: {_result.DataRootFreeBytes / 1048576d:F0} MB.");
        sb.AppendLine();
        sb.AppendLine("Quick Setup installs the isolated runtime and model files, verifies every file, runs a real OCR test, marks each model Ready, and sets the recommended default engine. Nothing is installed globally.");
        sb.AppendLine("Continue and start the automatic installation of the selected models?");
        if (MessageBox.Show(sb.ToString(), "Quick Setup", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (_runQuickSetup is not null) _runQuickSetup(selected.Select(r => r.ModelId).ToList());
        else _openModelManager?.Invoke();
    }
}
