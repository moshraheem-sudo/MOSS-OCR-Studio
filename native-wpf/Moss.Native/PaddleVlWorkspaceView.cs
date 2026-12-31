using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using TextBox = System.Windows.Controls.TextBox;
using Path = System.IO.Path;
using Polygon = System.Windows.Shapes.Polygon;
using Image = System.Windows.Controls.Image;
using ProgressBar = System.Windows.Controls.ProgressBar;
using Brushes = System.Windows.Media.Brushes;
using Application = System.Windows.Application;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;
using FlowDirection = System.Windows.FlowDirection;
using TextAlignment = System.Windows.TextAlignment;
using FontWeights = System.Windows.FontWeights;
using Thickness = System.Windows.Thickness;
using Grid = System.Windows.Controls.Grid;
using Border = System.Windows.Controls.Border;
using StackPanel = System.Windows.Controls.StackPanel;
using Viewbox = System.Windows.Controls.Viewbox;
using TextBlock = System.Windows.Controls.TextBlock;
using Expander = System.Windows.Controls.Expander;
using GridSplitter = System.Windows.Controls.GridSplitter;
using WrapPanel = System.Windows.Controls.WrapPanel;
using GridLength = System.Windows.GridLength;
using GridUnitType = System.Windows.GridUnitType;
using Visibility = System.Windows.Visibility;

namespace Moss.Native;

/// <summary>
/// Professional internal PaddleOCR-VL workspace hosted inside MainWindow.
/// Uses the main window's unified document pipeline for Open, Paste and Drop,
/// renders local page previews immediately without waiting for the Python engine,
/// starts the engine lazily in the background, and reports workspace/engine/document/
/// progress/error state to the main bottom status bar.
/// </summary>
public sealed class PaddleVlWorkspaceView : UserControl, IWorkspaceView
{
    static readonly (string Key, string Label)[] Modes =
    [
        ("parse", "Document Parsing (PP-DocLayoutV4)"),
        ("ocr", "Plain OCR"),
        ("spotting", "Spotting (text + polygons)"),
        ("formula", "Formula Recognition"),
        ("table", "Table Recognition"),
        ("chart", "Chart Recognition")
    ];

    readonly MainWindow _owner;
    readonly PaddleVlWorkbenchHost _host = new();
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(15) };
    readonly ComboBox _modeBox = new() { Height = 28, MinWidth = 250, Margin = new Thickness(4, 0, 10, 0) };
    readonly ComboBox _backendBox = new() { Height = 28, MinWidth = 150, Margin = new Thickness(4, 0, 10, 0) };
    readonly Button _openBtn = new();
    readonly Button _pasteBtn = new();
    readonly Button _emptyOpenBtn = new();
    readonly Button _recognizeBtn = new();
    readonly Button _recognizeAllBtn = new();
    readonly Button _cancelBtn = new();
    readonly Button _prevBtn = new();
    readonly Button _nextBtn = new();
    readonly Button _copyBtn = new();
    readonly Button _exportBtn = new();
    readonly ComboBox _resultScopeBox = new() { FontSize = 11, MinWidth = 122, Height = 28, SelectedIndex = 1, ToolTip = "Choose to show the complete processed document or only the selected page." };
    readonly ComboBox _pdfDpiBox = new() { Width = 64, Height = 26, Margin = new Thickness(2, 0, 8, 0), ToolTip = "PDF page render resolution for new sessions." };
    readonly CheckBox _exportCurrentOnlyBox = new() { Content = "Export current page only", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    readonly CheckBox _reprocessPagesBox = new() { Content = "Re-run pages already completed", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    readonly System.Windows.Threading.DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Dictionary<int, PaddleVlPageResult> _pageResults = [];
    string? _docSha;
    string _resultsMode = "parse";
    bool _docRunActive;
    Stopwatch? _docRunWatch;
    string _docRunStage = "";
    int _docRunTotal, _docRunCompleted, _docRunFailed, _docRunCurrent;
    string _docRunTask = "parse";
    PaddleVlDocumentTiming _docTiming = new();
    double _runInferenceSeconds, _runRequestWallSeconds, _runRenderSeconds, _runModelInitSeconds, _runQueueSeconds;
    int _runPagesProcessed, _runPagesCompleted, _runStartedWithCompleted;
    bool _runWasResume;
    readonly Button _openEditorBtn = new() { Content = "✎", Width = 28, Height = 28, MinWidth = 0, Padding = new Thickness(0), FontSize = 16, HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel _formulaPrompt = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 4) };
    readonly TextBlock _formulaPromptText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _formulaSwitchBtn = new() { Content = "Switch to Plain OCR", Margin = new Thickness(0, 0, 6, 0) };
    readonly Button _formulaRunBtn = new() { Content = "Run anyway" };
    readonly StackPanel _memoryPrompt = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 4) };
    readonly TextBlock _memoryPromptText = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 620, Margin = new Thickness(0, 0, 8, 0) };
    readonly Button _memPrimaryBtn = new() { Content = "Run with lowest-memory settings", Margin = new Thickness(0, 0, 6, 0) };
    readonly Button _memLighterBtn = new() { Content = "Use lighter engine", Margin = new Thickness(0, 0, 6, 0) };
    readonly Button _memCancelBtn = new() { Content = "Cancel" };
    readonly Button _memRetryBtn = new() { Content = "Retry after freeing memory", Margin = new Thickness(0, 0, 6, 0) };
    readonly CheckBox _cleanResultBox = new() { Content = "Clean preview and copied text", IsChecked = true, ToolTip = "Hide image HTML, end tokens, and repeated formula noise. Original Markdown remains available for export." };
    readonly Button _restartBtn = new();
    readonly Button _stopBtn = new();
    readonly Button _logsBtn = new();
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4), FontSize = 12 };
    readonly TextBlock _pageLabel = new() { Text = "No document", MinWidth = 90, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "انقر للانتقال إلى رقم صفحة محدد (Click to jump to a page)" };
    readonly Slider _pageSlider = new() { Minimum = 1, Maximum = 1, Value = 1, Width = 110, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), IsEnabled = false, ToolTip = "اسحب للتمرير السريع بين الصفحات (Drag to scroll pages)" };
    bool _syncingSlider;
    readonly TextBlock _advancedText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
    readonly ProgressBar _progress = new() { Height = 6, IsIndeterminate = true, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 4) };
    readonly TextBox _resultBox = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 12, Padding = new Thickness(8) };
    readonly System.Windows.Controls.TabControl _resultMode = new() { Height = 34 };
    readonly TextBox _searchBox = new() { Width = 118, Height = 28, Margin = new Thickness(3), Padding = new Thickness(8, 2, 8, 2), FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBlock _searchCount = new() { FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
    readonly ComboBox _resultsPerPage = new() { FontSize = 11, MinWidth = 64, Height = 28 };
    readonly ComboBox _displayMode = new() { FontSize = 11, MinWidth = 118, Height = 28, SelectedIndex = 0, ToolTip = "Auto: detect text direction from the recognized text. Other options force Arabic RTL, English LTR, or mixed." };
    readonly Button _searchNextBtn = new() { Content = "⌕", Width = 28, Height = 28, FontSize = 14, Padding = new Thickness(0) };
    readonly Button _searchPrevBtn = new() { Content = "‹", Width = 28, Height = 28, FontSize = 14, Padding = new Thickness(0) };
    readonly Button _copyMenuBtn = new() { Content = "Copy ▾", Height = 28 };
    readonly Button _copyPageBtn = new() { Content = "Copy Page", Height = 28 };
    readonly Button _exportMenuBtn = new() { Content = "Export ▾", Height = 28 };
    readonly Button _jumpToPageBtn = new() { Content = "Jump to Page", Height = 28 };
    readonly Button _clearTextBtn = new() { Content = "Clear Text", Height = 28 };
    readonly CheckBox _copyWithNumbers = new() { Content = "Page numbers in copy/export", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    readonly TextBlock _resultEngineLabel = new() { FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
    readonly Button _maximizeEditorBtn = new() { Content = "⛶", Width = 28, Height = 28, MinWidth = 0, Padding = new Thickness(0), FontSize = 14 };
    readonly ProgressBar _extractionProgress = new() { Height = 8, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
    readonly TextBlock _progressLabel = new() { FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2), TextWrapping = TextWrapping.Wrap };
    public TextBox OcrOutput => _resultBox;
    public System.Windows.Controls.TabControl ResultMode => _resultMode;
    public TextBox SearchBox => _searchBox;
    readonly Image _preview = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Canvas _overlay = new() { IsHitTestVisible = false };
    readonly Canvas _selectionCanvas = new() { IsHitTestVisible = false };
    readonly Button _selectRegionBtn = new() { Height = 34, Margin = new Thickness(3, 2, 3, 2), Padding = new Thickness(8, 4, 8, 4), FontSize = 12, ToolTip = "اسحب لتحديد منطقة على الصفحة والتعرف عليها باستخدام PaddleOCR-VL (Select a rectangular region for OCR with PaddleOCR-VL)" };
    bool _selectingRegion, _isDraggingRegion;
    Point _regionStart;
    System.Windows.Shapes.Rectangle? _selectionRect;
    readonly Grid _previewGrid = new() { ClipToBounds = true };
    readonly Grid _emptyState = new() { Visibility = Visibility.Visible };
    readonly Expander _advanced = new() { Header = "Advanced settings (backend, services, diagnostics)", IsExpanded = false, Margin = new Thickness(0, 6, 0, 0) };

    Uri? _baseUri;
    CancellationTokenSource? _engineCts, _workCts, _docCts;
    readonly System.Windows.Threading.DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromMinutes(10) };
    int _engineGeneration;
    string _engineState = "Standby";
    bool _engineReady, _pipelineWarm;

    long _documentVersion = -1;
    long _sessionDocumentVersion = -1;
    bool _hasDocument;
    string _docKind = "none";
    string? _docPath;
    string _docDisplay = "";
    string? _sessionId;
    int _pageCount, _page = 1, _imageWidth, _imageHeight;
    List<JsonElement> _regions = [];
    string _lastResultText = "";
    string _lastRawMarkdown = "";
    string _lastCleanText = "";
    PaddleVlSanitizationStats _lastCleanStats = new(0, 0, 0, 0);
    bool _lastResultCleaned;
    string _lastMode = "parse";
    string _progressState = "Idle";
    bool _busy, _recognizing, _closed;
    bool _formulaOverrideOnce;
    string _memoryChoice = "";
    bool _memoryPromptRed;
    readonly MemoryRecovery _memoryRecovery = new();

    public PaddleVlWorkspaceView(MainWindow owner)
    {
        _owner = owner;
        SetResourceReference(BackgroundProperty, "WindowBackground");
        SetResourceReference(ForegroundProperty, "ForegroundBrush");
        FontSize = 12;
        AllowDrop = true;

        ConfigureButton(_openBtn, "Open PDF / Image…", "Open PDF or Image in PaddleOCR-VL");
        ConfigureButton(_pasteBtn, "Paste Image", "Paste image into PaddleOCR-VL");
        ConfigureButton(_emptyOpenBtn, "Open PDF / Image…", "Open PDF or Image Empty State");
        if (Application.Current?.TryFindResource("PrimaryButton") is Style primaryStyle) _emptyOpenBtn.Style = primaryStyle;
        _emptyOpenBtn.Height = 34;
        _emptyOpenBtn.Padding = new Thickness(16, 0, 16, 0);
        _emptyOpenBtn.Margin = new Thickness(0, 2, 0, 8);
        _emptyOpenBtn.HorizontalAlignment = HorizontalAlignment.Center;
        ConfigureButton(_recognizeBtn, "Recognize Current Page", "Recognize Current Page");
        ConfigureButton(_recognizeAllBtn, "Recognize Entire Document", "Recognize Entire Document");
        ConfigureButton(_cancelBtn, "Cancel", "Cancel PaddleOCR-VL recognition");
        ConfigureButton(_prevBtn, "‹", "Previous page");
        ConfigureButton(_nextBtn, "›", "Next page");
        ConfigureButton(_copyBtn, "Copy Result", "Copy PaddleOCR-VL result");
        ConfigureButton(_exportBtn, "Export Result…", "Export PaddleOCR-VL result");
        ConfigureButton(_restartBtn, "Restart Engine", "Restart PaddleOCR-VL engine");
        ConfigureButton(_stopBtn, "Stop Engine", "Stop PaddleOCR-VL engine");
        ConfigureButton(_logsBtn, "Open Logs Folder", "Open PaddleOCR-VL logs");
        _recognizeBtn.IsEnabled = false;
        _recognizeAllBtn.IsEnabled = false;
        _cancelBtn.IsEnabled = false;
        _prevBtn.IsEnabled = false;
        _nextBtn.IsEnabled = false;
        _copyBtn.IsEnabled = false;
        _exportBtn.IsEnabled = false;
        _prevBtn.Width = 32; _nextBtn.Width = 32;

        foreach (var (_, label) in Modes) _modeBox.Items.Add(label);
        _modeBox.SelectedIndex = 0;
        _modeBox.ToolTip = "Formula Recognition: crop a single formula first.";
        _modeBox.SelectionChanged += async (_, _) =>
        {
            _formulaPrompt.Visibility = Visibility.Collapsed;
            _formulaOverrideOnce = false;
            if (!_closed && !_busy) await SwitchResultsModeAsync();
        };
        _formulaPrompt.Children.Add(_formulaPromptText);
        _formulaPrompt.Children.Add(_formulaSwitchBtn);
        _formulaPrompt.Children.Add(_formulaRunBtn);
        _formulaSwitchBtn.Click += async (_, _) => { _formulaPrompt.Visibility = Visibility.Collapsed; _modeBox.SelectedIndex = 1; await RecognizeAsync(); };
        _formulaRunBtn.Click += async (_, _) => { _formulaPrompt.Visibility = Visibility.Collapsed; _formulaOverrideOnce = true; await RecognizeAsync(); };
        _memoryPrompt.Children.Add(_memoryPromptText);
        _memoryPrompt.Children.Add(_memPrimaryBtn);
        _memoryPrompt.Children.Add(_memLighterBtn);
        _memoryPrompt.Children.Add(_memRetryBtn);
        _memoryPrompt.Children.Add(_memCancelBtn);
        _memPrimaryBtn.Click += async (_, _) =>
        {
            _memoryPrompt.Visibility = Visibility.Collapsed;
            if (_memoryPromptRed)
            {
                try { MemoryRecovery.TrimWorkingSets(Environment.ProcessId); } catch { }
                try { await _owner.ReleaseInactiveOcrEnginesAsync(CancellationToken.None); } catch { }
                await RecognizeAsync();
            }
            else
            {
                _memoryChoice = "low";
                await RecognizeAsync();
            }
        };
        _memLighterBtn.Click += (_, _) =>
        {
            _memoryPrompt.Visibility = Visibility.Collapsed;
            _memoryChoice = "lighter";
            var switched = _owner.SwitchToLighterEngine();
            SetStatus(switched
                ? Localized("Switched to a lighter OCR engine. The document preview is preserved.",
                            "تم التبديل إلى محرك تعرف أخف. تبقى معاينة المستند محفوظة.")
                : Localized("No lighter engine is installed. Open Model Manager to install RapidOCR (light), Waraqa (light), or Squiddle PP-OCRv6 Tiny.",
                            "لا يوجد محرك أخف مثبت. افتح Model Manager لتثبيت RapidOCR (light) أو Waraqa (light) أو Squiddle PP-OCRv6 Tiny."), false);
        };
        _memCancelBtn.Click += (_, _) =>
        {
            _memoryPrompt.Visibility = Visibility.Collapsed;
            _memoryChoice = "cancel";
            SetStatus(Localized("Recognition cancelled. The document preview is preserved.",
                                "تم إلغاء التعرف. تبقى معاينة المستند محفوظة."), false);
        };
        _memRetryBtn.Click += async (_, _) =>
        {
            _memoryPrompt.Visibility = Visibility.Collapsed;
            _memoryChoice = "";
            try { MemoryRecovery.TrimWorkingSets(Environment.ProcessId); } catch { }
            try { await _owner.ReleaseInactiveOcrEnginesAsync(CancellationToken.None); } catch { }
            try { TempCache.ClearCacheFolders(ModelRegistry.DataDirectory); } catch { }
            await RecognizeAsync();
        };
        foreach (var b in Enum.GetValues<ComputeBackend>()) _backendBox.Items.Add(b);
        _backendBox.SelectedItem = ComputeBackend.Auto;
        _backendBox.SelectionChanged += (_, _) =>
        {
            if (_engineReady && !_busy)
            {
                StopEngineCore(_hasDocument
                    ? Localized("Backend changed. Engine unloaded to free memory; click Recognize to load the selected backend automatically.",
                                "تم تغيير المنفذ الحسابي. تم تفريغ المحرك من الذاكرة؛ اضغط Recognize لتحميل المنفذ المحدد تلقائياً.")
                    : Localized("Backend changed. Click Recognize to load the selected backend automatically.",
                                "تم تغيير المنفذ الحسابي. اضغط Recognize لتحميل المنفذ المحدد تلقائياً."));
            }
            UpdateAdvanced();
        };

        _openBtn.Click += async (_, _) => await PickAndOpenAsync();
        _emptyOpenBtn.Click += async (_, _) => await PickAndOpenAsync();
        _pasteBtn.Click += async (_, _) => await PasteImageAsync();
        _recognizeBtn.Click += async (_, _) => await RecognizeAsync();
        _recognizeAllBtn.Click += async (_, _) => await RecognizeDocumentAsync();
        _cancelBtn.Click += (_, _) =>
        {
            _workCts?.Cancel();
            if (!_closed) { _progressState = "Cancelling…"; SetStatus("Cancellation requested…", false); }
        };
        _prevBtn.Click += async (_, _) => await NavigateAsync(_page - 1);
        _nextBtn.Click += async (_, _) => await NavigateAsync(_page + 1);
        _copyBtn.Click += (_, _) => CopyResult();
        _exportBtn.Click += (_, _) => ExportResult();
        _openEditorBtn.ToolTip = _owner.IsUiRtl ? "فتح في محرر النصوص" : "Open in text editor";
        _openEditorBtn.Click += (_, _) => OpenCurrentResultInEditor();
        _cleanResultBox.Checked += (_, _) => RefreshResultPresentation();
        _cleanResultBox.Unchecked += (_, _) => RefreshResultPresentation();
        _restartBtn.Click += async (_, _) =>
        {
            if (_busy || _closed) return;
            StopEngineCore("Engine stopped; restarting PaddleOCR-VL…");
            try
            {
                await EnsureStartedAsync(CancellationToken.None);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                App.LogError("PaddleVL.RestartEngine", ex);
                if (_closed) return;
                _engineReady = false;
                _engineState = ex is PaddleVlMemoryException ? "Paused (memory)" : "Stopped";
                _baseUri = null;
                _progressState = _hasDocument ? "Engine not started" : "Idle";
                SetStatus(DescribeFailure(ex), true);
                UpdateButtons();
                UpdateAdvanced();
            }
        };
        _stopBtn.Click += (_, _) =>
        {
            if (_busy || _closed) return;
            StopEngineCore(_hasDocument
                ? Localized("Engine stopped. The preview remains available; click Recognize to start it again automatically.",
                            "تم إيقاف المحرك. تبقى المعاينة متاحة؛ اضغط Recognize لتشغيله تلقائياً مرة أخرى.")
                : Localized("Engine stopped. Open a file and click Recognize to start it automatically.",
                            "تم إيقاف المحرك. افتح ملفاً واضغط Recognize لتشغيله تلقائياً."));
        };
        _logsBtn.Click += (_, _) =>
        {
            try
            {
                var dir = Path.Combine(ModelRegistry.DataDirectory, "paddle-vl", "logs");
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                App.LogError("PaddleVL.OpenLogs", ex);
                ShowError("Could not open logs folder: " + ex.Message);
            }
        };

        _previewGrid.Children.Add(_preview);
        _previewGrid.Children.Add(_overlay);
        _selectionCanvas.Children.Clear();
        _previewGrid.Children.Add(_selectionCanvas);
        _previewGrid.Children.Add(BuildEmptyState());
        _previewGrid.SizeChanged += (_, _) => RedrawOverlay();
        _previewGrid.SetResourceReference(BackgroundProperty, "ViewerBackground");
        _previewGrid.MouseLeftButtonDown += Preview_MouseLeftButtonDown;
        _previewGrid.MouseMove += Preview_MouseMove;
        _previewGrid.MouseLeftButtonUp += Preview_MouseLeftButtonUp;

        var selIcon = new System.Windows.Controls.Viewbox
        {
            Width = 16,
            Height = 16,
            Margin = new Thickness(0, 0, 6, 0),
            Child = new System.Windows.Shapes.Path
            {
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 2, 1 },
                Data = System.Windows.Media.Geometry.Parse("M4,4 H20 V20 H4 Z")
            }
        };
        if (selIcon.Child is System.Windows.Shapes.Path selPath)
            selPath.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
                new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        _selectRegionBtn.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { selIcon, new TextBlock { Text = "Select Region", VerticalAlignment = VerticalAlignment.Center } }
        };
        _selectRegionBtn.Click += (_, _) => ToggleRegionSelection();

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        toolbar.Children.Add(_openBtn);
        toolbar.Children.Add(_pasteBtn);
        toolbar.Children.Add(_selectRegionBtn);
        toolbar.Children.Add(new TextBlock { Text = "Mode:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        toolbar.Children.Add(_modeBox);
        toolbar.Children.Add(_recognizeBtn);
        toolbar.Children.Add(_recognizeAllBtn);
        toolbar.Children.Add(_cancelBtn);
        toolbar.Children.Add(_prevBtn);
        toolbar.Children.Add(_pageLabel);
        toolbar.Children.Add(_nextBtn);
        toolbar.Children.Add(_pageSlider);
        _pageSlider.ValueChanged += async (_, e) =>
        {
            if (_syncingSlider || !_hasDocument || _busy || _closed) return;
            var target = (int)Math.Round(e.NewValue);
            if (target != _page && target >= 1 && target <= _pageCount)
                await NavigateAsync(target);
        };
        _previewGrid.Focusable = true;
        _previewGrid.PreviewMouseWheel += async (_, e) =>
        {
            if (!_hasDocument || _busy || _closed || _pageCount <= 1) return;
            if (e.Delta < 0 && _page < _pageCount)
            {
                e.Handled = true;
                await NavigateAsync(_page + 1);
            }
            else if (e.Delta > 0 && _page > 1)
            {
                e.Handled = true;
                await NavigateAsync(_page - 1);
            }
        };
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && _selectingRegion)
            {
                e.Handled = true;
                CancelRegionSelection();
                return;
            }
            if (!_hasDocument || _busy || _closed || _pageCount <= 1) return;
            if (System.Windows.Input.Keyboard.FocusedElement is TextBox || System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.RichTextBox) return;
            if (e.Key == System.Windows.Input.Key.PageDown || e.Key == System.Windows.Input.Key.Down)
            {
                if (_page < _pageCount) { e.Handled = true; await NavigateAsync(_page + 1); }
            }
            else if (e.Key == System.Windows.Input.Key.PageUp || e.Key == System.Windows.Input.Key.Up)
            {
                if (_page > 1) { e.Handled = true; await NavigateAsync(_page - 1); }
            }
        };
        toolbar.Children.Add(_copyBtn);
        toolbar.Children.Add(_exportBtn);

        var advancedPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var dpi in new[] { "120", "150", "180", "220" }) _pdfDpiBox.Items.Add(dpi);
        _pdfDpiBox.SelectedItem = "180";
        var advRow = new WrapPanel();
        advRow.Children.Add(new TextBlock { Text = "Backend:", VerticalAlignment = VerticalAlignment.Center });
        advRow.Children.Add(_backendBox);
        advRow.Children.Add(new TextBlock { Text = "PDF DPI:", VerticalAlignment = VerticalAlignment.Center });
        advRow.Children.Add(_pdfDpiBox);
        advRow.Children.Add(_reprocessPagesBox);
        advRow.Children.Add(_exportCurrentOnlyBox);
        advRow.Children.Add(_restartBtn);
        advRow.Children.Add(_stopBtn);
        advRow.Children.Add(_logsBtn);
        advRow.Children.Add(_cleanResultBox);
        advancedPanel.Children.Add(advRow);
        advancedPanel.Children.Add(_advancedText);
        _advanced.Content = advancedPanel;

        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });
        var previewBorder = new Border { BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 0), Child = _previewGrid };
        previewBorder.SetResourceReference(BorderBrushProperty, "BorderBrush");
        Grid.SetColumn(previewBorder, 0);
        content.Children.Add(previewBorder);
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        content.Children.Add(splitter);
        _resultMode.Items.Add(new TabItem { Header = "Original" });
        _resultMode.Items.Add(new TabItem { Header = "Formatted" });
        _resultMode.Items.Add(new TabItem { Header = "Structured" });
        _resultMode.SelectedIndex = 0;
        _resultMode.SelectionChanged += (_, _) => RefreshResultPresentation();
        _resultScopeBox.Items.Add("Whole document");
        _resultScopeBox.Items.Add("Current page");
        _resultScopeBox.SelectedIndex = 1;
        _resultScopeBox.SelectionChanged += (_, _) => RefreshResultPresentation();
        _resultsPerPage.Items.Add("10"); _resultsPerPage.Items.Add("25"); _resultsPerPage.Items.Add("50");
        _resultsPerPage.SelectedIndex = 1;
        _displayMode.Items.Clear();
        _displayMode.Items.Add(new ComboBoxItem { Content = "Auto" });
        _displayMode.Items.Add(new ComboBoxItem { Content = "Arabic RTL" });
        _displayMode.Items.Add(new ComboBoxItem { Content = "English LTR" });
        _displayMode.Items.Add(new ComboBoxItem { Content = "Mixed" });
        _displayMode.SelectedIndex = 0;
        _displayMode.SelectionChanged += (_, _) => ApplyTextDirection();
        _searchBox.TextChanged += (_, _) => UpdateSearchCount();
        _searchNextBtn.Click += (_, _) => SearchNext();
        _searchPrevBtn.Click += (_, _) => SearchPrev();
        _copyMenuBtn.Click += (_, _) => CopyResult();
        _copyPageBtn.Click += (_, _) => CopyResult();
        _exportMenuBtn.Click += (_, _) => ExportResult();
        _jumpToPageBtn.Click += async (_, _) => await JumpToPageAsync();
        _clearTextBtn.Click += (_, _) => { _resultBox.Clear(); _lastResultText = ""; _lastRawMarkdown = ""; UpdateButtons(); };
        _maximizeEditorBtn.Click += (_, _) => OpenCurrentResultInEditor();

        var resultPanel = new Grid();
        resultPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        resultPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        resultPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        resultPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        resultPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        resultPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // header row
        var header = new DockPanel { LastChildFill = false };
        var heading = new TextBlock { Text = "OCR RESULTS", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        header.Children.Add(heading);
        header.Children.Add(_resultEngineLabel);
        header.Children.Add(_maximizeEditorBtn);
        DockPanel.SetDock(_maximizeEditorBtn, Dock.Right);
        header.Children.Add(_openEditorBtn);
        DockPanel.SetDock(_openEditorBtn, Dock.Right);
        Grid.SetRow(header, 0);
        resultPanel.Children.Add(header);
        Grid.SetRow(_resultMode, 1);
        resultPanel.Children.Add(_resultMode);
        // search row
        var searchRow = new WrapPanel();
        searchRow.Children.Add(_searchBox);
        searchRow.Children.Add(_searchNextBtn);
        searchRow.Children.Add(_searchPrevBtn);
        searchRow.Children.Add(_searchCount);
        searchRow.Children.Add(_resultScopeBox);
        searchRow.Children.Add(_resultsPerPage);
        searchRow.Children.Add(_displayMode);
        Grid.SetRow(searchRow, 2);
        resultPanel.Children.Add(searchRow);
        Grid.SetRow(_resultBox, 3);
        resultPanel.Children.Add(_resultBox);
        // buttons row
        var buttonsRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var copyBorder = new Border { Background = null, BorderThickness = new Thickness(0), Padding = new Thickness(0), Margin = new Thickness(0, 2, 6, 2) };
        var copyStack = new StackPanel { Orientation = Orientation.Horizontal };
        copyStack.Children.Add(_copyMenuBtn);
        copyStack.Children.Add(_copyPageBtn);
        copyBorder.Child = copyStack;
        buttonsRow.Children.Add(copyBorder);
        var exportBorder = new Border { Padding = new Thickness(0), Margin = new Thickness(0, 2, 6, 2) };
        var exportStack = new StackPanel { Orientation = Orientation.Horizontal };
        exportStack.Children.Add(_exportMenuBtn);
        exportBorder.Child = exportStack;
        buttonsRow.Children.Add(exportBorder);
        buttonsRow.Children.Add(_jumpToPageBtn);
        buttonsRow.Children.Add(_clearTextBtn);
        buttonsRow.Children.Add(_copyWithNumbers);
        Grid.SetRow(buttonsRow, 4);
        resultPanel.Children.Add(buttonsRow);
        // status row
        var statusRow = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        statusRow.Children.Add(_extractionProgress);
        var statusWrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        statusWrap.Children.Add(_progressLabel);
        statusRow.Children.Add(statusWrap);
        Grid.SetRow(statusRow, 5);
        resultPanel.Children.Add(statusRow);
        var resultBorder = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(6), Child = resultPanel };
        resultBorder.SetResourceReference(BorderBrushProperty, "BorderBrush");
        resultBorder.SetResourceReference(BackgroundProperty, "PanelBackground");
        Grid.SetColumn(resultBorder, 2);
        content.Children.Add(resultBorder);

        var root = new Grid { Margin = new Thickness(10) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var toolbarArea = new StackPanel();
        toolbarArea.Children.Add(toolbar);
        toolbarArea.Children.Add(_formulaPrompt);
        toolbarArea.Children.Add(_memoryPrompt);
        Grid.SetRow(toolbarArea, 0); root.Children.Add(toolbarArea);
        Grid.SetRow(_progress, 1); root.Children.Add(_progress);
        Grid.SetRow(content, 2); root.Children.Add(content);
        Grid.SetRow(_advanced, 3); root.Children.Add(_advanced);
        Grid.SetRow(_status, 4); root.Children.Add(_status);
        Content = root;

        _progressTimer.Tick += (_, _) => { if (_docRunActive) ShowDocumentProgress(); };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _advancedText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _status.Text = "Preview is immediate. PaddleOCR-VL starts automatically when you click Recognize.";
        try { _resultEngineLabel.Text = "PaddleOCR-VL"; } catch { }
        _idleTimer.Tick += (_, _) =>
        {
            _idleTimer.Stop();
            if (_closed || _busy || !_engineReady) return;
            StopEngineCore(_hasDocument
                ? Localized("PaddleOCR-VL was unloaded after 10 minutes idle to free memory. The document preview remains available; click Recognize to reload automatically.",
                            "تم تفريغ PaddleOCR-VL من الذاكرة بعد 10 دقائق من الخمول. تبقى معاينة المستند متاحة؛ اضغط Recognize لإعادة التحميل تلقائياً.")
                : Localized("PaddleOCR-VL was unloaded after 10 minutes idle to free memory.",
                            "تم تفريغ PaddleOCR-VL من الذاكرة بعد 10 دقائق من الخمول."));
        };
        _host.ReleaseInactiveEnginesAsync = _owner.ReleaseInactiveOcrEnginesAsync;
        _host.StatusChanged += s => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closed) return;
            if (_busy || _engineState.StartsWith("Starting", StringComparison.OrdinalIgnoreCase))
            {
                _status.Text = TranslateHostStatus(s);
                ApplyStatusBrush(false);
                SyncOwnerStatus(false);
            }
        }));
        _host.Stopped += (reason, detail) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closed) return;
            var partialSaved = reason == PaddleVlHostStopReason.MemoryReserve ? SavePartialResult("mid-run low memory") : "";
            _engineGeneration++;
            _engineReady = false;
            _engineState = reason == PaddleVlHostStopReason.MemoryReserve ? "Paused (memory)" : "Stopped";
            _baseUri = null;
            _sessionId = null;
            _sessionDocumentVersion = -1;
            _pipelineWarm = false;
            _idleTimer.Stop();
            App.LogLine($"PaddleVL.EngineStopped {reason}: {detail}");
            if (!_busy)
            {
                _progressState = _hasDocument ? "Ready" : "Idle";
                SetStatus(reason == PaddleVlHostStopReason.MemoryReserve
                    ? Localized("PaddleOCR-VL paused to protect system memory. The preview is preserved; click Recognize to restart automatically when memory is available.",
                                "تم إيقاف PaddleOCR-VL مؤقتاً لحماية ذاكرة النظام. تبقى المعاينة محفوظة؛ اضغط Recognize لإعادة التشغيل تلقائياً عند توفر الذاكرة.") +
                                (partialSaved.Length > 0 ? Localized(" Partial result saved to ", " حُفظت نتيجة جزئية في ") + partialSaved : "")
                    : Localized("PaddleOCR-VL stopped unexpectedly. The preview is preserved; click Recognize to restart automatically.",
                                "توقف PaddleOCR-VL بشكل غير متوقع. تبقى المعاينة محفوظة؛ اضغط Recognize لإعادة التشغيل تلقائياً."), true);
                UpdateButtons();
                UpdateAdvanced();
            }
            else
            {
                UpdateButtons();
            }
        }));
        Loaded += (_, _) =>
        {
            UpdateAdvanced();
            SyncOwnerStatus(false);
            _ = SyncDocumentAsync();
        };
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += async (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
            {
                ShowError("Drop a PDF or image file (PNG, JPG, JPEG, BMP, TIFF, WebP).");
                return;
            }
            var path = files.FirstOrDefault(MainWindow.IsSupportedDocumentPath) ?? files[0];
            await OpenExternalFileAsync(path);
        };
        UpdateAdvanced();
    }

    UIElement BuildEmptyState()
    {
        _emptyState.SetResourceReference(BackgroundProperty, "ViewerBackground");
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 640,
            Margin = new Thickness(16)
        };

        var iconBox = new Viewbox { Width = 62, Height = 62, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M7,2 H15 L21,8 V26 H7 Z M15,2 V8 H21 M10,14 H18 M10,18 H18 M10,22 H15"),
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 64,
            MaxHeight = 64
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentBrush");
        iconBox.Child = icon;
        panel.Children.Add(iconBox);

        var titleEn = new TextBlock
        {
            Text = "Open, drop, or paste a document to begin",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        };
        titleEn.SetResourceReference(TextBlock.ForegroundProperty, "ForegroundBrush");
        panel.Children.Add(titleEn);

        panel.Children.Add(_emptyOpenBtn);

        void AddLine(string text, bool bold = false)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                FlowDirection = FlowDirection.LeftToRight,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(0, 0, 0, 4)
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, bold ? "ForegroundBrush" : "MutedBrush");
            panel.Children.Add(block);
        }

        AddLine("Drag and drop a PDF or image anywhere in this workspace.");
        AddLine("Supported formats: PDF · PNG · JPG · JPEG · BMP · TIFF · WebP");
        AddLine("Unicode file names and paths with spaces are supported.");
        AddLine("Clipboard: copy an image, then press Ctrl+V or click Paste Image.");

        var border = new Border
        {
            BorderThickness = new Thickness(0),
            Child = panel
        };
        _emptyState.Children.Add(border);
        return _emptyState;
    }

    void ConfigureButton(Button button, string text, string automationName)
    {
        button.Content = text;
        button.Height = 30;
        button.Padding = new Thickness(10, 0, 10, 0);
        button.Margin = new Thickness(0, 0, 6, 0);
        System.Windows.Automation.AutomationProperties.SetName(button, automationName);
        if (Application.Current?.TryFindResource("SecondaryButton") is Style style) button.Style = style;
    }

    ComputeBackend SelectedBackend => _backendBox.SelectedItem is ComputeBackend b ? b : ComputeBackend.Auto;

    string Localized(string english, string arabic) => _owner.IsUiRtl ? arabic : english;

    string TranslateHostStatus(string status)
    {
        if (status.StartsWith("Loading PaddleOCR-VL model", StringComparison.OrdinalIgnoreCase))
            return Localized("Loading PaddleOCR-VL model in llama.cpp…", "جارٍ تحميل نموذج PaddleOCR-VL في llama.cpp…");
        if (status.StartsWith("Starting the PaddleOCR-VL workbench", StringComparison.OrdinalIgnoreCase))
            return Localized("Starting the PaddleOCR-VL workbench…", "جارٍ تشغيل بيئة عمل PaddleOCR-VL…");
        if (status.Contains("engine is ready", StringComparison.OrdinalIgnoreCase))
            return Localized("PaddleOCR-VL engine is ready.", "محرك PaddleOCR-VL جاهز.");
        return status;
    }

    /// <summary>One concise, localized message for any engine/session/recognition failure.</summary>
    string DescribeFailure(Exception ex)
    {
        if (ex is PaddleVlMemoryException)
            return Localized(
                ex.Message + " Click Recognize to retry, or use a lighter engine.",
                ex.Message + " اضغط Recognize لإعادة المحاولة، أو استخدم محركاً أخف.");
        if (ex is PaddleVlProcessExitException exit)
            return Localized(
                $"PaddleOCR-VL stopped unexpectedly while {(exit.Role == "llama.cpp" ? "loading the model" : "starting")}. " +
                "Click Recognize to retry automatically; the document preview is preserved and technical details were written to the log.",
                $"توقف PaddleOCR-VL بشكل غير متوقع أثناء {(exit.Role == "llama.cpp" ? "تحميل النموذج" : "بدء التشغيل")}. " +
                "اضغط Recognize لإعادة المحاولة تلقائياً؛ تبقى معاينة المستند محفوظة وكُتبت التفاصيل الفنية في السجل.");
        if (ex is TimeoutException)
            return Localized(
                "PaddleOCR-VL took too long to start. Close memory-heavy applications and click Recognize again; the document preview is preserved.",
                "استغرق PaddleOCR-VL وقتاً طويلاً للبدء. أغلق التطبيقات الثقيلة واضغط Recognize مرة أخرى؛ تبقى معاينة المستند محفوظة.");
        if (ex is FileNotFoundException or InvalidDataException)
            return Localized(
                "PaddleOCR-VL is not installed correctly or failed its integrity check: " + TrimForMessage(ex.Message) +
                " The document preview is preserved; repair the model or runtime in Model Manager / Runtime Manager.",
                "تثبيت PaddleOCR-VL غير مكتمل أو فشل فحص السلامة: " + TrimForMessage(ex.Message) +
                " تبقى معاينة المستند محفوظة؛ أصلح النموذج أو بيئة التشغيل من Model Manager / Runtime Manager.");
        if (ex is PlatformNotSupportedException)
            return Localized(
                TrimForMessage(ex.Message) + " Choose Auto or CPU in Advanced settings; the document preview is preserved.",
                TrimForMessage(ex.Message) + " اختر Auto أو CPU في الإعدادات المتقدمة؛ تبقى معاينة المستند محفوظة.");
        if (ex is HttpRequestException or IOException or TaskCanceledException)
            return Localized(
                "The PaddleOCR-VL engine connection was interrupted. Click Recognize to retry; the document preview is preserved.",
                "انقطع الاتصال بمحرك PaddleOCR-VL. اضغط Recognize لإعادة المحاولة؛ تبقى معاينة المستند محفوظة.");
        return Localized(
            "PaddleOCR-VL could not complete the request: " + TrimForMessage(ex.Message) +
            " The document preview is preserved; click Recognize to retry. Technical details are in the log.",
            "تعذر على PaddleOCR-VL إكمال الطلب: " + TrimForMessage(ex.Message) +
            " تبقى معاينة المستند محفوظة؛ اضغط Recognize لإعادة المحاولة. التفاصيل الفنية في السجل.");
    }

    void UpdateAdvanced()
    {
        try
        {
            var hw = HardwareBackend.Detect();
            PaddleVlRuntimePlan? plan = null;
            try { plan = PaddleVlMemoryPolicy.BuildPlan(SelectedBackend, hw); } catch { }
            var st = PaddleVlEngine.GetStatus(SelectedBackend);
            var last = _host.LastMemoryReport;
            var text = $"{hw.Summary}\nResolved backend: {st.ResolvedBackend} · GGUF: {(st.GgufModelPresent ? "ok" : "missing")} · " +
                $"mmproj: {(st.VisionProjectorPresent ? "ok" : "missing")} · PP-DocLayoutV4: {(st.LayoutModelPresent ? "ok" : "missing")} · " +
                $"llama-server: {(st.LlamaServerPresent ? "ok" : "missing")}";
            if (plan is not null)
                text += $"\nLow-memory plan: {plan.MemoryProfile} · {plan.ShortSettings}" +
                        $"\nDerived memory: engine {PaddleVlMemoryPolicy.FormatGiB(plan.StandingPhysicalBytes)} RAM / {PaddleVlMemoryPolicy.FormatGiB(plan.StandingCommitBytes)} commit · " +
                        $"first page +{PaddleVlMemoryPolicy.FormatGiB(plan.ColdRecognitionIncrementalBytes)} · warm page +{PaddleVlMemoryPolicy.FormatMiB(plan.WarmRecognitionIncrementalBytes)}" +
                        $"\nSafety reserves: {PaddleVlMemoryPolicy.FormatGiB(hw.AdaptiveSafeReserveBytes)} RAM / {PaddleVlMemoryPolicy.FormatGiB(hw.AdaptiveCommitReserveBytes)} commit";
            if (last is not null)
                text += $"\nLast measured memory: {PaddleVlMemoryTelemetry.FormatSummary(last)}";
            text += $"\nTelemetry: {PaddleVlMemoryTelemetry.TelemetryPath}" +
                    $"\nLogs: {Path.Combine(ModelRegistry.DataDirectory, "paddle-vl", "logs")}";
            _advancedText.Text = text;
        }
        catch (Exception ex)
        {
            _advancedText.Text = "Diagnostics unavailable: " + ex.Message;
        }
    }

    void SyncOwnerStatus(bool isError)
    {
        if (_closed || _owner is null) return;
        if (Dispatcher.CheckAccess() == false)
        {
            Dispatcher.BeginInvoke(new Action(() => SyncOwnerStatus(isError)));
            return;
        }
        var doc = _hasDocument && !string.IsNullOrWhiteSpace(_docDisplay)
            ? $"{_docDisplay} · page {_page}/{Math.Max(1, _pageCount)}"
            : "None";
        _owner.UpdatePaddleStatus(_engineState, _engineReady, doc, _progressState, _status.Text, isError);
    }

    void ApplyStatusBrush(bool isError)
    {
        if (isError) _status.Foreground = Brushes.Tomato;
        else _status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
    }

    void SetStatus(string text, bool isError)
    {
        if (_closed) return;
        _status.Text = text;
        try { _progressLabel.Text = text; } catch { }
        ApplyStatusBrush(isError);
        SyncOwnerStatus(isError);
    }

    void ShowError(string text) => SetStatus(text, true);

    public void ShowExternalMessage(string message, bool isError) => SetStatus(message, isError);

    void UpdateButtons()
    {
        if (_closed) return;
        _selectRegionBtn.IsEnabled = _hasDocument && !_busy;
        _recognizeBtn.IsEnabled = _hasDocument && !_busy;
        _recognizeAllBtn.IsEnabled = _hasDocument && _pageCount > 1 && !_busy;
        _cancelBtn.IsEnabled = _recognizing;
        _resultScopeBox.IsEnabled = _pageResults.Count > 0 && !_busy;
        _prevBtn.IsEnabled = _hasDocument && !_busy && _page > 1;
        _nextBtn.IsEnabled = _hasDocument && !_busy && _page < _pageCount;
        _pageSlider.IsEnabled = _hasDocument && !_busy && _pageCount > 1;
        _syncingSlider = true;
        _pageSlider.Maximum = Math.Max(1, _pageCount);
        _pageSlider.Value = Math.Clamp(_page, 1, Math.Max(1, _pageCount));
        _syncingSlider = false;
        _copyBtn.IsEnabled = _exportBtn.IsEnabled = !_busy && !string.IsNullOrWhiteSpace(_lastResultText);
        _restartBtn.IsEnabled = !_busy;
        _stopBtn.IsEnabled = !_busy;
        _progress.Visibility = _busy || _engineState.StartsWith("Starting", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
        try { _extractionProgress.Visibility = _progress.Visibility; } catch { }
    }

    async Task<Uri> EnsureStartedAsync(CancellationToken token)
    {
        if (_baseUri is not null && _host.IsRunning)
        {
            _engineReady = true;
            _engineState = "Ready";
            return _baseUri;
        }
        return await StartCoreAsync(token);
    }

    async Task<Uri> StartCoreAsync(CancellationToken token)
    {
        if (_closed) throw new OperationCanceledException(token);
        var generation = ++_engineGeneration;
        _engineReady = false;
        _engineState = "Starting…";
        _pipelineWarm = false;
        if (_hasDocument) _progressState = "Starting engine…";
        SetStatus(Localized("Starting PaddleOCR-VL engine… The document preview remains available.",
                            "جارٍ تشغيل محرك PaddleOCR-VL… تبقى معاينة المستند متاحة."), false);
        UpdateButtons();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        _engineCts = linked;
        try
        {
            var url = await _host.StartAsync(SelectedBackend, linked.Token);
            if (_closed || generation != _engineGeneration || linked.IsCancellationRequested)
            {
                _host.Stop();
                throw new OperationCanceledException(linked.Token);
            }
            _baseUri = url;
            _engineReady = true;
            _engineState = "Ready";
            _pipelineWarm = false;
            _idleTimer.Stop();
            _idleTimer.Start();
            if (!_busy)
            {
                _progressState = _hasDocument ? "Ready" : "Idle";
                SetStatus(_hasDocument
                    ? Localized($"PaddleOCR-VL engine ready for {_docDisplay}. Click Recognize to run {Modes[Math.Max(0, _modeBox.SelectedIndex)].Label}.",
                                $"محرك PaddleOCR-VL جاهز لـ {_docDisplay}. اضغط Recognize لتشغيل {Modes[Math.Max(0, _modeBox.SelectedIndex)].Label}.")
                    : Localized("PaddleOCR-VL engine ready. Open a PDF or image, paste, or drop a file, then click Recognize.",
                                "محرك PaddleOCR-VL جاهز. افتح ملف PDF أو صورة أو الصق أو أفلت ملفاً ثم اضغط Recognize."), false);
            }
            UpdateButtons();
            UpdateAdvanced();
            return url;
        }
        catch (Exception ex)
        {
            if (generation == _engineGeneration)
            {
                if (!(ex is OperationCanceledException)) App.LogError("PaddleVL.EngineStart", ex);
                _engineReady = false;
                _engineState = ex is PaddleVlMemoryException ? "Paused (memory)" : ex is OperationCanceledException ? "Stopped" : "Not ready";
                _baseUri = null;
                _sessionId = null;
                _sessionDocumentVersion = -1;
                _pipelineWarm = false;
                _progressState = _hasDocument ? "Ready" : "Idle";
                UpdateButtons();
                if (!_closed)
                {
                    SyncOwnerStatus(false);
                    UpdateAdvanced();
                }
            }
            throw;
        }
        finally
        {
            if (ReferenceEquals(_engineCts, linked)) _engineCts = null;
        }
    }

    void StopEngineCore(string statusMessage)
    {
        _engineGeneration++;
        try { _engineCts?.Cancel(); } catch { }
        _idleTimer.Stop();
        try { _host.Stop(); } catch (Exception ex) { App.LogError("PaddleVL.StopEngine", ex); }
        _baseUri = null;
        _engineReady = false;
        _engineState = "Stopped";
        _pipelineWarm = false;
        _sessionId = null;
        _sessionDocumentVersion = -1;
        _progressState = _hasDocument ? "Ready" : "Idle";
        if (!_closed)
        {
            SetStatus(statusMessage, false);
            UpdateButtons();
            UpdateAdvanced();
        }
    }

    public async Task OpenExternalFileAsync(string path)
    {
        if (_closed) return;
        if (!CanClose())
        {
            ShowError("Finish or cancel the current recognition before importing another document.");
            return;
        }
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowError("No file path was selected.");
            return;
        }
        var (ok, error) = await _owner.OpenDocumentAsync(path);
        if (!ok && !string.IsNullOrWhiteSpace(error)) ShowError(error);
    }

    async Task PickAndOpenAsync()
    {
        if (_closed) return;
        if (!CanClose())
        {
            ShowError("Finish or cancel the current recognition before importing another document.");
            return;
        }
        try
        {
            var (ok, error) = await _owner.PickAndOpenDocumentAsync();
            if (!ok && !string.IsNullOrWhiteSpace(error)) ShowError(error);
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.PickAndOpen", ex);
            ShowError("Open failed: " + ex.Message);
        }
    }

    async Task PasteImageAsync()
    {
        if (_closed) return;
        if (!CanClose())
        {
            ShowError("Finish or cancel the current recognition before pasting another image.");
            return;
        }
        try
        {
            var (ok, error) = await _owner.PasteClipboardDocumentAsync(false);
            if (!ok && !string.IsNullOrWhiteSpace(error)) ShowError(error);
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.Paste", ex);
            ShowError("Paste failed: " + ex.Message);
        }
    }

    public void OnDocumentChanged() => _ = SyncDocumentAsync();

    void ClearDocumentState()
    {
        try { _docCts?.Cancel(); } catch { }
        _documentVersion = -1;
        _sessionDocumentVersion = -1;
        _sessionId = null;
        _hasDocument = false;
        _docKind = "none";
        _docPath = null;
        _docDisplay = "";
        _pageCount = 0;
        _page = 1;
        _imageWidth = _imageHeight = 0;
        _regions = [];
        _pageResults.Clear();
        _docSha = null;
        _resultsMode = "parse";
        _lastResultText = "";
        _lastRawMarkdown = "";
        _resultBox.Clear();
        _preview.Source = null;
        _overlay.Children.Clear();
        _emptyState.Visibility = Visibility.Visible;
        _pageLabel.Text = "No document";
        _progressState = "Idle";
        _progress.Visibility = Visibility.Collapsed;
        if (!_closed)
        {
            SetStatus(Localized(
                "Open a PDF or image, paste from the clipboard, or drop a file here. PaddleOCR-VL starts automatically when you click Recognize.",
                "افتح ملف PDF أو صورة أو الصق من الحافظة أو أفلت ملفاً هنا. يبدأ PaddleOCR-VL تلقائياً عند الضغط على Recognize."), false);
            UpdateButtons();
        }
    }

    async Task SyncDocumentAsync()
    {
        if (_closed) return;
        MainWindow.DocumentSnapshot snap;
        try { snap = _owner.GetDocumentSnapshot(); }
        catch (Exception ex) { App.LogError("PaddleVL.GetDocumentSnapshot", ex); ShowError("Could not read the active document: " + ex.Message); return; }
        if (!snap.HasDocument)
        {
            if (_hasDocument || _documentVersion != -1) ClearDocumentState();
            return;
        }
        if (snap.Version == _documentVersion) return;

        try { _docCts?.Cancel(); } catch { }
        var docCts = new CancellationTokenSource();
        _docCts = docCts;
        var token = docCts.Token;
        _sessionId = null;
        _sessionDocumentVersion = -1;
        _pageResults.Clear();
        _docSha = null;

        _documentVersion = snap.Version;
        _hasDocument = true;
        _docKind = snap.Kind;
        _docPath = snap.Path;
        _docDisplay = string.IsNullOrWhiteSpace(snap.DisplayName) ? (snap.Path is not null ? Path.GetFileName(snap.Path) : "Document") : snap.DisplayName;
        if (snap.Kind == "image" && (snap.Path is null || snap.DisplayName.Contains("screenshot", StringComparison.OrdinalIgnoreCase)))
            _modeBox.SelectedIndex = 1;
        _pageCount = Math.Max(1, snap.PageCount);
        _page = Math.Clamp(snap.CurrentPage + 1, 1, _pageCount);
        _regions = [];
        _lastResultText = "";
        _lastRawMarkdown = "";
        _resultBox.Clear();
        _preview.Source = null;
        _overlay.Children.Clear();
        _imageWidth = _imageHeight = 0;
        _emptyState.Visibility = Visibility.Collapsed;
        _pageLabel.Text = $"{_page} / {_pageCount}";
        _progressState = "Loading preview…";
        ApplyStatusBrush(false);
        SetStatus($"Loading {_docDisplay}…", false);
        UpdateButtons();

        try
        {
            if (_docPath is not null && File.Exists(_docPath))
            {
                var path = _docPath;
                _docSha = await Task.Run(() =>
                {
                    using var stream = File.OpenRead(path);
                    return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                }, token);
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { App.LogError("PaddleVL.DocumentHash", ex); }
        if (token.IsCancellationRequested || _closed || _documentVersion != snap.Version) return;

        _resultsMode = Modes[Math.Max(0, _modeBox.SelectedIndex)].Key;
        LoadCheckpointForMode();
        var recovered = _pageResults.Count;
        var failed = _pageResults.Values.Count(p => !p.IsDone);

        var previewOk = await LoadLocalPageAsync(token);
        if (token.IsCancellationRequested || _closed || _documentVersion != snap.Version) return;

        _progressState = previewOk ? "Ready" : "Preview error";
        ApplyPageResultToView(_page, refresh: true, autoScope: false);
        if (previewOk)
        {
            if (recovered > 0)
            {
                var doneCount = _pageResults.Values.Count(p => p.IsDone);
                SetStatus(Localized(
                    $"Checkpoint recovered for {_docDisplay}: {doneCount} of {_pageCount} page(s) completed" + (failed > 0 ? $", {failed} failed" : "") + ". Click Recognize Entire Document to resume from the first incomplete page.",
                    $"تم استرجاع نقطة الحفظ لـ {_docDisplay}: {doneCount} من {_pageCount} صفحة. اضغط Recognize Entire Document للمتابعة من أول صفحة غير مكتملة."), failed > 0);
            }
            else
            {
                SetStatus(Localized(
                    $"Loaded {_docDisplay} · {_pageCount} page(s). Preview ready. Click Recognize Current Page or Recognize Entire Document.",
                    $"تم تحميل {_docDisplay} · {_pageCount} صفحة. المعاينة جاهزة. اضغط Recognize Current Page أو Recognize Entire Document."), false);
            }
        }
        UpdateButtons();
        SyncOwnerStatus(false);
    }

    async Task<bool> LoadLocalPageAsync(CancellationToken token)
    {
        if (!_hasDocument) return false;
        try
        {
            BitmapSource? bitmap;
            if (_docKind == "image") bitmap = _owner.GetCurrentDocumentImage();
            else bitmap = await _owner.RenderDocumentPreviewAsync(_page - 1, token);
            token.ThrowIfCancellationRequested();
            if (_closed || !_hasDocument) return false;
            if (bitmap is null) throw new InvalidOperationException("The document page could not be rendered.");
            _preview.Source = bitmap;
            _imageWidth = bitmap.PixelWidth;
            _imageHeight = bitmap.PixelHeight;
            UpdatePageLabel();
            _overlay.Children.Clear();
            RedrawOverlay();
            UpdateButtons();
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && !_closed)
            {
                App.LogError("PaddleVL.Preview", ex);
                _progressState = "Preview error";
                ShowError("Page preview failed: " + ex.Message);
            }
            return false;
        }
    }

    async Task JumpToPageAsync()
    {
        if (_closed || !_hasDocument) return;
        var box = new TextBox { Width = 120, Height = 28, Padding = new Thickness(8, 2, 8, 2), FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
        var ok = new Button { Content = "Go", Width = 64, Height = 28, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "Page number:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        panel.Children.Add(box); panel.Children.Add(ok);
        var window = new Window { Owner = _owner, Title = "Jump to Page", Content = panel, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        window.SetResourceReference(Window.BackgroundProperty, "WindowBackground");
        ok.Click += (_, _) => window.Close();
        box.KeyDown += (_, args) => { if (args.Key == System.Windows.Input.Key.Enter) window.Close(); };
        window.ShowDialog();
        if (!int.TryParse(box.Text, out var page)) return;
        await NavigateAsync(page);
    }

    async Task NavigateAsync(int targetPage)
    {
        if (_closed || _busy || !_hasDocument) return;
        targetPage = Math.Clamp(targetPage, 1, Math.Max(1, _pageCount));
        if (targetPage == _page) return;
        _page = targetPage;
        _owner.SyncDocumentPageFromWorkspace(_page - 1);
        _regions = [];
        _lastResultText = "";
        _lastRawMarkdown = "";
        _resultBox.Clear();
        _overlay.Children.Clear();
        UpdatePageLabel();
        _progressState = $"Loading page {_page}…";
        SetStatus($"Loading page {_page} of {_pageCount}…", false);
        UpdateButtons();
        try { _docCts?.Cancel(); } catch { }
        var cts = new CancellationTokenSource();
        _docCts = cts;
        var ok = await LoadLocalPageAsync(cts.Token);
        if (cts.Token.IsCancellationRequested || _closed || !ok) return;
        _progressState = "Ready";
        ApplyPageResultToView(_page, refresh: true, autoScope: _pageResults.Count > 0);
        var hasPageResult = _pageResults.TryGetValue(_page, out var pageResult);
        SetStatus(hasPageResult
            ? Localized($"Page {_page} of {_pageCount} · {_docDisplay} · {(pageResult!.IsDone ? "result saved" : "failed")}.",
                        $"الصفحة {_page} من {_pageCount} · {_docDisplay} · {(pageResult!.IsDone ? "النتيجة محفوظة" : "فشلت")}.")
            : Localized($"Page {_page} of {_pageCount} · {_docDisplay}. Preview ready. Click Recognize.",
                        $"الصفحة {_page} من {_pageCount} · {_docDisplay}. المعاينة جاهزة. اضغط Recognize."), hasPageResult && !pageResult!.IsDone);
        UpdateButtons();
        SyncOwnerStatus(false);
    }

    static string MimeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".tif" or ".tiff" => "image/tiff",
        _ => "image/png"
    };

    static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    static string TrimForMessage(string? text, int max = 300)
    {
        if (string.IsNullOrWhiteSpace(text)) return "(no details)";
        var normalized = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return normalized.Length <= max ? normalized : normalized[..max] + "…";
    }

    sealed class BackendRequestException : Exception
    {
        public bool Recoverable { get; }
        public BackendRequestException(string message, bool recoverable) : base(message) => Recoverable = recoverable;
    }

    static bool IsRecoverableEngineFailure(Exception ex) => ex switch
    {
        PaddleVlMemoryException => false,
        PaddleVlProcessExitException => true,
        HttpRequestException => true,
        IOException => true,
        TaskCanceledException => true,
        BackendRequestException backend => backend.Recoverable,
        _ => false
    };

    void ResetEngineStateForRecovery()
    {
        _engineGeneration++;
        _idleTimer.Stop();
        try { _host.Stop(); } catch (Exception ex) { App.LogError("PaddleVL.RecoveryStop", ex); }
        _baseUri = null;
        _engineReady = false;
        _engineState = "Stopped";
        _pipelineWarm = false;
        _sessionId = null;
        _sessionDocumentVersion = -1;
    }

    async Task EnsureSessionAsync(long version, CancellationToken token)
    {
        if (_closed) throw new OperationCanceledException(token);
        if (_baseUri is null || !_host.IsRunning)
            throw new HttpRequestException("PaddleOCR-VL engine is not running.");
        if (_sessionId is not null && _sessionDocumentVersion == version) return;
        var baseUri = _baseUri;
        _progressState = "Uploading document…";
        SetStatus(Localized(
            $"Preparing {_docDisplay} for PaddleOCR-VL recognition…",
            $"جارٍ تجهيز {_docDisplay} للتعرف باستخدام PaddleOCR-VL…"), false);
        UpdateButtons();

        byte[] bytes;
        string fileName;
        string mime;
        if (_docPath is not null && File.Exists(_docPath))
        {
            bytes = await File.ReadAllBytesAsync(_docPath, token);
            fileName = Path.GetFileName(_docPath);
            mime = _docKind == "pdf" ? "application/pdf" : MimeFor(_docPath);
        }
        else
        {
            var image = _owner.GetCurrentDocumentImage()
                ?? throw new InvalidOperationException("No image is loaded in the document workspace.");
            bytes = await Task.Run(() => EncodePng(image), token);
            fileName = "clipboard-image.png";
            mime = "image/png";
        }
        if (_closed || token.IsCancellationRequested || version != _documentVersion) throw new OperationCanceledException(token);

        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mime);
        form.Add(content, "file", fileName);
        using var response = await _http.PostAsync(new Uri(baseUri, $"api/sessions?dpi={SelectedPdfDpi}"), form, token);
        var responseText = await response.Content.ReadAsStringAsync(token);
        if (_closed || token.IsCancellationRequested || version != _documentVersion) throw new OperationCanceledException(token);
        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            throw new BackendRequestException(
                $"Backend returned {code} {response.ReasonPhrase}: {TrimForMessage(responseText)}",
                code >= 500 || code == 408 || code == 429);
        }
        using var doc = JsonDocument.Parse(responseText);
        var sessionId = doc.RootElement.GetProperty("id").GetString();
        if (string.IsNullOrWhiteSpace(sessionId)) throw new InvalidDataException("Backend did not return a session id.");
        var serverPages = doc.RootElement.TryGetProperty("page_count", out var pc) && pc.TryGetInt32(out var count) && count > 0 ? count : _pageCount;
        if (_closed || token.IsCancellationRequested || version != _documentVersion) throw new OperationCanceledException(token);

        _sessionId = sessionId;
        _sessionDocumentVersion = version;
        if (serverPages > _pageCount)
        {
            _pageCount = serverPages;
            _page = Math.Clamp(_page, 1, _pageCount);
            _pageLabel.Text = $"{_page} / {_pageCount}";
        }
    }

    async Task RecognizeAsync()
    {
        if (_closed || _busy || !_hasDocument) return;
        var (task, label) = Modes[Math.Max(0, _modeBox.SelectedIndex)];
        if (task == "formula" && !_formulaOverrideOnce && PreviewLooksLikeTextPage())
        {
            ShowFormulaPrompt(false);
            return;
        }
        _formulaOverrideOnce = false;
        if (!await CheckMemoryAdmissionAsync()) return;
        if (_resultsMode != task)
        {
            _resultsMode = task;
            LoadCheckpointForMode();
        }
        _lastMode = task;
        _busy = true;
        _recognizing = true;
        _workCts = new CancellationTokenSource();
        var token = _workCts.Token;
        var version = _documentVersion;
        var page = _page;
        _idleTimer.Stop();
        _progressState = $"Recognizing page {page}…";
        UpdateButtons();
        SetStatus(Localized($"Running {label} on page {page}…", $"جارٍ تشغيل {label} على الصفحة {page}…"), false);
        var watch = Stopwatch.StartNew();
        try
        {
            JsonElement root = default;
            var completed = false;
            Exception? firstFailure = null;
            for (var attempt = 0; attempt < 2 && !completed; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (_closed || version != _documentVersion) throw new OperationCanceledException(token);
                try
                {
                    // Always recheck memory and start/recover the engine automatically on Recognize.
                    await EnsureStartedAsync(token);
                    _host.RequireRecognitionMemory(_pipelineWarm);
                    await EnsureSessionAsync(version, token);
                    token.ThrowIfCancellationRequested();
                    if (_closed || version != _documentVersion) throw new OperationCanceledException(token);
                    _progressState = $"Recognizing page {page}…";
                    SetStatus(Localized(
                        $"Running {label} on page {page}…",
                        $"جارٍ تشغيل {label} على الصفحة {page}…"), false);
                    _host.RecordEvent("recognition_started", _host.SampleProcesses(), note:
                        $"{label} page {page} · pipeline {(_pipelineWarm ? "warm" : "cold")} · {_host.ActivePlan?.ShortSettings}");

                    var payload = JsonSerializer.Serialize(new { page, task, max_tokens = 2048, force = true });
                    using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using var response = await _http.PostAsync(new Uri(_baseUri!, $"api/sessions/{_sessionId}/ocr"), content, token);
                    var responseText = await response.Content.ReadAsStringAsync(token);
                    token.ThrowIfCancellationRequested();
                    if (!response.IsSuccessStatusCode)
                    {
                        var code = (int)response.StatusCode;
                        throw new BackendRequestException(
                            $"Backend returned {code} {response.ReasonPhrase}: {TrimForMessage(responseText)}",
                            code >= 500 || code == 408 || code == 429);
                    }
                    using var doc = JsonDocument.Parse(responseText);
                    root = doc.RootElement.Clone();
                    completed = true;
                    _pipelineWarm = true;
                }
                catch (Exception ex) when (attempt == 0 && !token.IsCancellationRequested && !_closed && IsRecoverableEngineFailure(ex))
                {
                    firstFailure = ex;
                    App.LogError("PaddleVL.RecognizeRetry", ex);
                    _host.RecordEvent("recognition_retry", _host.SampleProcesses(), elapsedSeconds: watch.Elapsed.TotalSeconds,
                        outcome: ex.GetType().Name,
                        note: "Engine/session connection failed once; restarting PaddleOCR-VL automatically and retrying once.");
                    ResetEngineStateForRecovery();
                    SetStatus(Localized(
                        "Engine connection was interrupted. Restarting PaddleOCR-VL and retrying automatically…",
                        "انقطع الاتصال بالمحرك. جارٍ إعادة تشغيل PaddleOCR-VL وإعادة المحاولة تلقائياً…"), false);
                    UpdateButtons();
                }
            }
            if (!completed) throw firstFailure ?? new InvalidOperationException("Recognition did not complete.");
            token.ThrowIfCancellationRequested();
            if (_closed || version != _documentVersion) return;
            _resultsMode = task;
            _lastMode = task;
            ProcessRecognitionResponse(root, label, page, watch.Elapsed);
            var singleResult = BuildPageResult(root, page, task, watch.Elapsed, null);
            singleResult.RequestWallSeconds = watch.Elapsed.TotalSeconds;
            singleResult.QueueSeconds = Math.Max(0, singleResult.RequestWallSeconds - singleResult.ElapsedSeconds);
            _pageResults[page] = singleResult;
            SaveDocumentCheckpoint(_pageResults.Values.Any(p => p.IsDone) ? "in-progress" : "failed");
            TryWriteInferenceReceipt(root);
            ApplyPageResultToView(page, refresh: true, autoScope: false);
            if (_resultScopeBox.SelectedIndex != 1) _resultScopeBox.SelectedIndex = 1;
            if (task == "formula" && FormulaModeGuard.LooksLikeOrdinaryTextLatex(_lastRawMarkdown))
                ShowFormulaPrompt(true);
        }
        catch (OperationCanceledException)
        {
            if (!_closed)
            {
                _progressState = "Cancelled";
                SetStatus(Localized(
                    "Recognition cancelled. The page preview and any previous result remain available.",
                    "تم إلغاء التعرف. تبقى معاينة الصفحة وأي نتيجة سابقة متاحة."), false);
            }
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                App.LogError("PaddleVL.Recognize", ex);
                var partialSaved = SavePartialResult(ex is PaddleVlMemoryException ? "low memory" : ex.Message);
                _progressState = partialSaved.Length > 0 ? "Partial result saved" : "Recognition failed";
                _host.RecordEvent("recognition_failed", _host.SampleProcesses(), elapsedSeconds: watch.Elapsed.TotalSeconds,
                    outcome: ex.GetType().Name, note: ex.Message);
                if (ex is PaddleVlMemoryException && _host.LastMemoryDecision is MemoryDecision memDecision)
                {
                    ShowMemoryPrompt(memDecision, memDecision.Tier == MemoryTier.Red);
                    SetStatus(memDecision.Message, memDecision.Tier == MemoryTier.Red);
                    UpdateAdvanced();
                    return;
                }
                SetStatus(DescribeFailure(ex) + (partialSaved.Length > 0
                    ? Localized(" Partial result saved to ", " حُفظت نتيجة جزئية في ") + partialSaved
                    : ""), true);
                UpdateAdvanced();
            }
        }
        finally
        {
            _busy = false;
            _recognizing = false;
            _workCts?.Dispose();
            _workCts = null;
            if (!_closed)
            {
                UpdateButtons();
                SyncOwnerStatus(_progressState.Contains("failed", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    int SelectedPdfDpi => int.TryParse(_pdfDpiBox.SelectedItem?.ToString(), out var d) ? Math.Clamp(d, 96, 300) : 180;

    public void OnSelectedDocumentPageChanged(int page)
    {
        if (_closed || _busy || !_hasDocument || page == _page) return;
        _ = NavigateAsync(page);
    }

    void UpdatePageLabel()
    {
        var mark = _pageResults.TryGetValue(_page, out var r) ? (r.IsDone ? " ✓" : " !") : "";
        _pageLabel.Text = $"{_page} / {Math.Max(1, _pageCount)}{mark}";
    }

    PaddleVlPageResult BuildPageResult(JsonElement root, int page, string task, TimeSpan wall, string? error)
    {
        if (error is not null)
            return new PaddleVlPageResult { DocumentId = _docSha ?? "", Page = page, PageIndex = page - 1, Status = "failed", Error = error, Task = task, ElapsedSeconds = wall.TotalSeconds };
        if (root.TryGetProperty("page", out var pageEl) && pageEl.TryGetInt32(out var returnedPage) && returnedPage != page)
            throw new InvalidDataException($"Backend returned page {returnedPage} for requested page {page}.");
        var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
        var markdown = root.TryGetProperty("markdown", out var m) ? m.GetString() ?? "" : "";
        var elapsed = root.TryGetProperty("elapsed_seconds", out var el) && el.TryGetDouble(out var seconds) && seconds > 0 ? seconds : wall.TotalSeconds;
        var regions = new List<JsonElement>();
        if (root.TryGetProperty("regions", out var regionsEl) && regionsEl.ValueKind == JsonValueKind.Array)
            foreach (var region in regionsEl.EnumerateArray()) regions.Add(region.Clone());
        var iw = root.TryGetProperty("image_width", out var iwEl) && iwEl.TryGetInt32(out var width) && width > 0 ? width : 0;
        var ih = root.TryGetProperty("image_height", out var ihEl) && ihEl.TryGetInt32(out var height) && height > 0 ? height : 0;
        var partial = root.TryGetProperty("partial", out var partialEl) && partialEl.ValueKind == JsonValueKind.True;
        return new PaddleVlPageResult
        {
            DocumentId = _docSha ?? "",
            Page = page,
            PageIndex = page - 1,
            Status = "done",
            Task = task,
            ElapsedSeconds = elapsed,
            Text = text,
            RawMarkdown = string.IsNullOrWhiteSpace(text) ? markdown : text,
            Partial = partial,
            Regions = regions,
            ImageWidth = iw,
            ImageHeight = ih
        };
    }

    void TryWriteInferenceReceipt(JsonElement root)
    {
        if (!root.TryGetProperty("partial", out var partialEl) || partialEl.ValueKind != JsonValueKind.False) return;
        if (!root.TryGetProperty("text", out var textEl) || string.IsNullOrWhiteSpace(textEl.GetString())) return;
        if (!root.TryGetProperty("regions", out var regionsEl) || regionsEl.ValueKind != JsonValueKind.Array || regionsEl.GetArrayLength() == 0) return;
        if (!PaddleVlRuntimeProvisioner.RuntimeReady(ModelRegistry.DataDirectory) ||
            !PaddleVlRuntimeProvisioner.LlamaReady(ModelRegistry.DataDirectory)) return;
        try { ModelRegistry.WriteVerificationReceipt(PaddleVlEngine.GgufDirectory, "paddleocr-vl-1.8", PaddleVlEngine.ModelFilePaths); }
        catch (Exception ex) { App.LogError("PaddleVL.WriteInferenceReceipt", ex); }
    }

    void LoadCheckpointForMode()
    {
        _pageResults.Clear();
        _docTiming = new PaddleVlDocumentTiming();
        if (_docSha is not null)
        {
            var checkpoint = PaddleVlDocumentStore.Load(ModelRegistry.DataDirectory, _docSha, _resultsMode);
            if (checkpoint is not null && checkpoint.PageCount == _pageCount && checkpoint.Task == _resultsMode)
            {
                _docTiming = checkpoint.Timing ?? new PaddleVlDocumentTiming();
                foreach (var pair in checkpoint.Pages)
                {
                    // Backward-compatible normalization of older checkpoints to stable result identity.
                    var value = pair.Value;
                    value.Page = pair.Key;
                    value.PageIndex = pair.Key - 1;
                    if (string.IsNullOrWhiteSpace(value.DocumentId)) value.DocumentId = _docSha;
                    if (string.IsNullOrWhiteSpace(value.Task)) value.Task = _resultsMode;
                    _pageResults[pair.Key] = value;
                }
            }
        }
        _lastMode = _resultsMode;
        _resultScopeBox.SelectedIndex = _pageResults.Count > 0 ? 0 : 1;
        UpdatePageLabel();
    }

    async Task SwitchResultsModeAsync()
    {
        var task = Modes[Math.Max(0, _modeBox.SelectedIndex)].Key;
        if (_resultsMode == task || _busy || _closed) return;
        _resultsMode = task;
        LoadCheckpointForMode();
        ApplyPageResultToView(_page, refresh: true, autoScope: false);
        if (_pageResults.Count > 0)
        {
            var done = _pageResults.Values.Count(p => p.IsDone);
            var failed = _pageResults.Values.Count(p => !p.IsDone);
            SetStatus($"Checkpoint: {done} of {_pageCount} page(s) completed" + (failed > 0 ? $", {failed} failed" : "") + $" for {Modes[Math.Max(0, _modeBox.SelectedIndex)].Label}.", failed > 0);
        }
        UpdateButtons();
    }

    PaddleVlDocumentCheckpoint SnapshotCheckpoint() => new()
    {
        Sha256 = _docSha ?? "",
        FileName = _docDisplay,
        Kind = _docKind,
        Task = _resultsMode,
        PageCount = _pageCount,
        PdfDpi = SelectedPdfDpi,
        State = _pageResults.Values.Any(p => !p.IsDone) ? "failed" : _pageResults.Count >= _pageCount ? "completed" : "in-progress",
        Pages = _pageResults.ToDictionary(p => p.Key, p => p.Value),
        Timing = _docTiming
    };

    void SaveDocumentCheckpoint(string state)
    {
        if (_docSha is null) return;
        try
        {
            var checkpoint = SnapshotCheckpoint();
            checkpoint.State = state;
            PaddleVlDocumentStore.Save(ModelRegistry.DataDirectory, checkpoint);
        }
        catch (Exception ex) { App.LogError("PaddleVL.SaveCheckpoint", ex); }
    }

    void ApplyPageResultToView(int page, bool refresh, bool autoScope)
    {
        if (_pageResults.TryGetValue(page, out var result))
        {
            _regions = result.Regions.ToList();
            if (result.ImageWidth > 0) _imageWidth = result.ImageWidth;
            if (result.ImageHeight > 0) _imageHeight = result.ImageHeight;
            if (autoScope && _resultScopeBox.SelectedIndex != 1) _resultScopeBox.SelectedIndex = 1;
        }
        else
        {
            _regions = [];
        }
        UpdatePageLabel();
        RedrawOverlay();
        if (refresh) RefreshResultPresentation();
    }

    string CleanPageText(string markdown)
    {
        var clean = PaddleVlResultSanitizer.CleanWithStats(markdown, _cleanResultBox.IsChecked == true);
        return _owner.ImproveArabicText ? ArabicTextPostProcessor.Process(clean.Text) : clean.Text;
    }

    string BuildWholeDocumentText(bool formatted)
    {
        var sb = new StringBuilder();
        for (var page = 1; page <= _pageCount; page++)
        {
            if (!_pageResults.TryGetValue(page, out var result)) continue;
            if (sb.Length > 0) sb.Append("\n\n");
            if (result.IsDone)
            {
                sb.Append($"--- Page {page} ---\n");
                var body = formatted ? CleanPageText(result.Text) : (string.IsNullOrWhiteSpace(result.Text) ? result.RawMarkdown : result.Text);
                sb.Append(body);
            }
            else
            {
                sb.Append($"--- Page {page} (FAILED) ---\n");
                sb.Append($"[Page {page} failed: {result.Error ?? "unknown error"}]");
            }
        }
        return sb.ToString();
    }

    void BeginDocumentRun(string task, int total)
    {
        _docRunActive = true;
        _docRunTask = task;
        _docRunTotal = total;
        _docRunCompleted = _pageResults.Values.Count(p => p.IsDone);
        _docRunFailed = _pageResults.Values.Count(p => !p.IsDone);
        _docRunCurrent = 1;
        _docRunStage = "Starting engine";
        _runInferenceSeconds = _runRequestWallSeconds = _runRenderSeconds = _runModelInitSeconds = _runQueueSeconds = 0;
        _runPagesProcessed = _runPagesCompleted = 0;
        _runStartedWithCompleted = _pageResults.Values.Count(p => p.IsDone);
        _runWasResume = _runStartedWithCompleted > 0 && _runStartedWithCompleted < total;
        _docRunWatch = Stopwatch.StartNew();
        _progress.IsIndeterminate = false;
        _progressTimer.Start();
    }

    void EndDocumentRun()
    {
        _progressTimer.Stop();
        _docRunActive = false;
        _docRunWatch = null;
        _progress.IsIndeterminate = true;
        _progress.Value = 0;
        _extractionProgress.Value = 0;
    }

    void UpdateDocumentCounters()
    {
        _docRunCompleted = _pageResults.Values.Count(p => p.IsDone);
        _docRunFailed = _pageResults.Values.Count(p => !p.IsDone);
    }

    void ShowDocumentProgress()
    {
        if (_closed || !_docRunActive) return;
        var total = Math.Max(1, _docRunTotal);
        var pct = Math.Min(100.0, 100.0 * _docRunCompleted / total);
        var elapsed = _docRunWatch?.Elapsed ?? TimeSpan.Zero;
        var text = $"Page {Math.Max(1, _docRunCurrent)} / {total} · Completed {_docRunCompleted} · Failed {_docRunFailed} · Stage: {_docRunStage} · {pct:F0}% · Elapsed {elapsed:mm\\:ss} · Inference {_runInferenceSeconds:F1}s";
        _progress.IsIndeterminate = false;
        _progress.Value = pct;
        _extractionProgress.Value = pct;
        _progressState = text;
        SetStatus(text, false);
    }

    async Task<JsonElement> RequestPageAsync(int page, string task, long version, CancellationToken token)
    {
        Exception? firstFailure = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (_closed || version != _documentVersion) throw new OperationCanceledException(token);
            try
            {
                await EnsureStartedAsync(token);
                _host.RequireRecognitionMemory(_pipelineWarm);
                await EnsureSessionAsync(version, token);
                token.ThrowIfCancellationRequested();
                if (_closed || version != _documentVersion) throw new OperationCanceledException(token);
                _host.RecordEvent("recognition_started", _host.SampleProcesses(), note:
                    $"{task} page {page}/{_pageCount} · pipeline {(_pipelineWarm ? "warm" : "cold")} · {_host.ActivePlan?.ShortSettings}");
                var payload = JsonSerializer.Serialize(new { page, task, max_tokens = 2048, force = true, pdf_dpi = SelectedPdfDpi });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var response = await _http.PostAsync(new Uri(_baseUri!, $"api/sessions/{_sessionId}/ocr"), content, token);
                var responseText = await response.Content.ReadAsStringAsync(token);
                token.ThrowIfCancellationRequested();
                if (!response.IsSuccessStatusCode)
                {
                    var code = (int)response.StatusCode;
                    throw new BackendRequestException(
                        $"Backend returned {code} {response.ReasonPhrase}: {TrimForMessage(responseText)}",
                        code >= 500 || code == 408 || code == 429);
                }
                using var doc = JsonDocument.Parse(responseText);
                _pipelineWarm = true;
                return doc.RootElement.Clone();
            }
            catch (Exception ex) when (attempt == 0 && !token.IsCancellationRequested && !_closed && IsRecoverableEngineFailure(ex))
            {
                firstFailure = ex;
                App.LogError("PaddleVL.DocumentPageRetry", ex);
                _host.RecordEvent("recognition_retry", _host.SampleProcesses(), outcome: ex.GetType().Name,
                    note: $"Page {page}: engine/session connection failed once; restarting PaddleOCR-VL and retrying once.");
                ResetEngineStateForRecovery();
                SetStatus(Localized("Engine connection was interrupted. Restarting PaddleOCR-VL and retrying automatically…",
                    "انقطع الاتصال بالمحرك. جارٍ إعادة تشغيل PaddleOCR-VL وإعادة المحاولة تلقائياً…"), false);
                UpdateButtons();
            }
        }
        throw firstFailure ?? new InvalidOperationException("Recognition did not complete.");
    }

    async Task FollowProcessingPageAsync(int page, long version, CancellationToken token)
    {
        if (_closed || version != _documentVersion) return;
        _page = page;
        _owner.SyncDocumentPageFromWorkspace(page - 1);
        _regions = _pageResults.TryGetValue(page, out var existing) ? existing.Regions.ToList() : [];
        UpdatePageLabel();
        try { _docCts?.Cancel(); } catch { }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        _docCts = cts;
        await LoadLocalPageAsync(cts.Token);
        token.ThrowIfCancellationRequested();
        if (version == _documentVersion) ApplyPageResultToView(page, refresh: false, autoScope: false);
    }

    async Task RecognizeDocumentAsync()
    {
        if (_closed || _busy || !_hasDocument) return;
        if (_pageCount <= 1)
        {
            await RecognizeAsync();
            return;
        }
        var (task, label) = Modes[Math.Max(0, _modeBox.SelectedIndex)];
        if (task == "formula" && !_formulaOverrideOnce && PreviewLooksLikeTextPage())
        {
            ShowFormulaPrompt(false);
            return;
        }
        _formulaOverrideOnce = false;
        if (!await CheckMemoryAdmissionAsync()) return;
        if (_resultsMode != task)
        {
            _resultsMode = task;
            LoadCheckpointForMode();
        }
        _lastMode = task;
        var version = _documentVersion;
        var reprocess = _reprocessPagesBox.IsChecked == true;
        var pagesToRun = Enumerable.Range(1, _pageCount)
            .Where(p => reprocess || !_pageResults.TryGetValue(p, out var existing) || !existing.IsDone)
            .ToList();
        if (pagesToRun.Count == 0)
        {
            _resultScopeBox.SelectedIndex = 0;
            RefreshResultPresentation();
            SetStatus($"All {_pageCount} page(s) are already completed for {label}. Check 'Re-run pages already completed' to process them again.", false);
            return;
        }
        if (_docSha is null && _docPath is not null && File.Exists(_docPath))
        {
            try
            {
                var path = _docPath;
                _docSha = await Task.Run(() => { using var s = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant(); });
            }
            catch (Exception ex) { App.LogError("PaddleVL.DocumentHash", ex); }
        }

        _resultScopeBox.SelectedIndex = 0;
        RefreshResultPresentation();
        _busy = true;
        _recognizing = true;
        _workCts = new CancellationTokenSource();
        var token = _workCts.Token;
        _idleTimer.Stop();
        BeginDocumentRun(task, _pageCount);
        UpdateButtons();
        var runWatch = Stopwatch.StartNew();
        var cancelled = false;
        Exception? fatal = null;
        try
        {
            // Model/runtime startup and first session warm-up are measured separately
            // from per-page inference and from the whole run wall clock.
            var initWatch = Stopwatch.StartNew();
            await EnsureStartedAsync(token);
            await EnsureSessionAsync(version, token);
            _runModelInitSeconds = initWatch.Elapsed.TotalSeconds;
            foreach (var page in pagesToRun)
            {
                token.ThrowIfCancellationRequested();
                if (_closed || version != _documentVersion) throw new OperationCanceledException(token);
                _docRunCurrent = page;
                _docRunStage = "Rendering page preview";
                ShowDocumentProgress();
                var renderWatch = Stopwatch.StartNew();
                await FollowProcessingPageAsync(page, version, token);
                var previewRenderSeconds = renderWatch.Elapsed.TotalSeconds;
                _runRenderSeconds += previewRenderSeconds;
                _docRunStage = "Layout and multimodal recognition";
                ShowDocumentProgress();
                var pageWatch = Stopwatch.StartNew();
                var requestWatch = Stopwatch.StartNew();
                try
                {
                    var root = await RequestPageAsync(page, task, version, token);
                    var requestWallSeconds = requestWatch.Elapsed.TotalSeconds;
                    token.ThrowIfCancellationRequested();
                    if (_closed || version != _documentVersion) throw new OperationCanceledException(token);
                    var result = BuildPageResult(root, page, task, pageWatch.Elapsed, null);
                    result.RequestWallSeconds = requestWallSeconds;
                    result.PreviewRenderSeconds = previewRenderSeconds;
                    result.QueueSeconds = Math.Max(0, requestWallSeconds - result.ElapsedSeconds);
                    _pageResults[page] = result;
                    _runPagesProcessed++;
                    _runPagesCompleted++;
                    _runInferenceSeconds += result.ElapsedSeconds;
                    _runRequestWallSeconds += requestWallSeconds;
                    _runQueueSeconds += result.QueueSeconds;
                    SaveDocumentCheckpoint("in-progress");
                    if (task == "parse" && result.IsDone) TryWriteInferenceReceipt(root);
                    if (page == _page) ApplyPageResultToView(page, refresh: false, autoScope: false);
                    App.LogLine($"PaddleVL.DocumentPage page={page}/{_pageCount} task={task} elapsed={result.ElapsedSeconds:F2}s request_wall={requestWallSeconds:F2}s queue={result.QueueSeconds:F2}s render={previewRenderSeconds:F2}s regions={result.Regions.Count} partial={result.Partial} result={result.ResultId}");
                }
                catch (OperationCanceledException) { throw; }
                catch (PaddleVlMemoryException) { throw; }
                catch (Exception ex)
                {
                    App.LogError("PaddleVL.DocumentPageFailed", ex);
                    var failedWall = pageWatch.Elapsed.TotalSeconds;
                    var failedRequestWall = requestWatch.Elapsed.TotalSeconds;
                    _pageResults[page] = new PaddleVlPageResult
                    {
                        DocumentId = _docSha ?? "",
                        Page = page,
                        PageIndex = page - 1,
                        Status = "failed",
                        Error = DescribeFailure(ex),
                        Task = task,
                        ElapsedSeconds = failedWall,
                        RequestWallSeconds = failedRequestWall,
                        PreviewRenderSeconds = previewRenderSeconds,
                        QueueSeconds = Math.Max(0, failedRequestWall - failedWall)
                    };
                    _runPagesProcessed++;
                    _runInferenceSeconds += failedWall;
                    _runRequestWallSeconds += failedRequestWall;
                    _runQueueSeconds += Math.Max(0, failedRequestWall - failedWall);
                    SaveDocumentCheckpoint("in-progress");
                    App.LogLine($"PaddleVL.DocumentPageFailed page={page}/{_pageCount} task={task} error={ex.Message}");
                }
                UpdateDocumentCounters();
                if (_resultScopeBox.SelectedIndex == 0) RefreshResultPresentation();
                ShowDocumentProgress();
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (PaddleVlMemoryException mex)
        {
            fatal = mex;
        }
        catch (Exception ex)
        {
            fatal = ex;
            App.LogError("PaddleVL.DocumentRun", ex);
        }
        finally
        {
            if (!_closed && version == _documentVersion)
            {
                UpdateDocumentCounters();
                var done = _docRunCompleted;
                var failed = _docRunFailed;
                var failedPages = _pageResults.Values.Where(p => !p.IsDone).Select(p => p.Page).OrderBy(p => p).ToArray();
                var totalElapsed = runWatch.Elapsed;
                var completedInference = _pageResults.Values.Where(p => p.IsDone).Sum(p => p.ElapsedSeconds);
                var avg = done > 0 ? completedInference / done : 0;
                var runAvg = _runPagesCompleted > 0 ? _runInferenceSeconds / _runPagesCompleted : 0;
                _docTiming = new PaddleVlDocumentTiming
                {
                    LastRunWallSeconds = Math.Round(totalElapsed.TotalSeconds, 3),
                    LastRunPagesProcessed = _runPagesProcessed,
                    LastRunPagesCompleted = _runPagesCompleted,
                    LastRunInferenceSeconds = Math.Round(_runInferenceSeconds, 3),
                    LastRunAverageInferenceSeconds = Math.Round(runAvg, 3),
                    LastRunModelInitializationSeconds = Math.Round(_runModelInitSeconds, 3),
                    LastRunPreviewRenderSeconds = Math.Round(_runRenderSeconds, 3),
                    LastRunRequestWallSeconds = Math.Round(_runRequestWallSeconds, 3),
                    LastRunQueueSeconds = Math.Round(_runQueueSeconds, 3),
                    LastRunWasResume = _runWasResume,
                    ResumedPagesPresent = _runStartedWithCompleted,
                    CumulativeRunWallSeconds = Math.Round((_docTiming.CumulativeRunWallSeconds) + totalElapsed.TotalSeconds, 3),
                    CumulativeRunCount = _docTiming.CumulativeRunCount + 1,
                    TotalPageInferenceSeconds = Math.Round(completedInference, 3),
                    AveragePageInferenceSeconds = Math.Round(avg, 3),
                    CompletedAtUtc = DateTime.UtcNow.ToString("O")
                };
                SaveDocumentCheckpoint(_docRunFailed > 0 ? "failed" : cancelled ? "cancelled" : _docRunCompleted >= _pageCount ? "completed" : "in-progress");
                _resultScopeBox.SelectedIndex = 0;
                ApplyPageResultToView(_page, refresh: false, autoScope: false);
                RefreshResultPresentation();
                var timingSummary = $"run wall {totalElapsed:mm\\:ss} ({totalElapsed.TotalSeconds:F1}s) · model init {_runModelInitSeconds:F1}s · pages this run {_runPagesProcessed} (inference sum {_runInferenceSeconds:F1}s, avg {runAvg:F1}s/page) · all saved pages inference sum {completedInference:F1}s (avg {avg:F1}s/page over {done})" + (_runWasResume ? $" · resumed from {_runStartedWithCompleted} saved page(s)" : "");
                if (cancelled)
                {
                    _progressState = "Cancelled";
                    SetStatus($"Cancelled · {done}/{_pageCount} page(s) completed · {failed} failed · {timingSummary}. Completed page results are saved. Click Recognize Entire Document to resume from the first incomplete page.", false);
                }
                else if (fatal is not null)
                {
                    _progressState = fatal is PaddleVlMemoryException ? "Paused (memory)" : "Stopped with errors";
                    SetStatus((fatal is PaddleVlMemoryException && _host.LastMemoryDecision is MemoryDecision md ? md.Message : DescribeFailure(fatal)) + $" Saved {done}/{_pageCount} page(s) · {timingSummary}. Click Recognize Entire Document to resume.", true);
                }
                else if (failed > 0)
                {
                    _progressState = $"Finished · {failed} failed";
                    SetStatus($"Entire document finished · {done}/{_pageCount} completed · failed pages: {string.Join(", ", failedPages)} · {timingSummary}. Click Recognize Entire Document to retry failed pages.", true);
                }
                else if (done >= _pageCount)
                {
                    _progressState = "Completed";
                    SetStatus($"Entire document finished · {done}/{_pageCount} pages completed · {timingSummary}.", false);
                }
                else
                {
                    _progressState = "Incomplete";
                    SetStatus($"Processed {done}/{_pageCount} page(s) · {timingSummary}. Click Recognize Entire Document to resume.", false);
                }
                App.LogLine($"PaddleVL.DocumentRun task={task} done={done}/{_pageCount} failed={failed} cancelled={cancelled} wall={totalElapsed.TotalSeconds:F1}s init={_runModelInitSeconds:F1}s run_pages={_runPagesProcessed} run_inference={_runInferenceSeconds:F1}s run_avg={runAvg:F1}s all_inference={completedInference:F1}s all_avg={avg:F1}s resumed_from={_runStartedWithCompleted}");
                App.LogLine($"PaddleVL.DocumentTiming {System.Text.Json.JsonSerializer.Serialize(_docTiming)}");
            }
            EndDocumentRun();
            _busy = false;
            _recognizing = false;
            _workCts?.Dispose();
            _workCts = null;
            if (!_closed)
            {
                UpdateButtons();
                SyncOwnerStatus(_docRunFailed > 0 && !cancelled);
            }
        }
    }

    static string Mb(long bytes) => (bytes / (double)MemoryAdmission.MiB).ToString("F0") + " MB";
    static string Gb(long bytes) => (bytes / (double)MemoryAdmission.GiB).ToString("F2") + " GB";

    /// <summary>Tiered memory admission right before a run. Returns false when the
    /// run must not start yet (user choice prompt or REFUSED).</summary>
    async Task<bool> CheckMemoryAdmissionAsync()
    {
        try
        {
            var width = (_preview.Source as BitmapSource)?.PixelWidth ?? _imageWidth;
            var height = (_preview.Source as BitmapSource)?.PixelHeight ?? _imageHeight;
            var mode = _owner.MemoryMode;
            var workload = MemoryAdmission.EstimateWorkloadBytes("paddleocr-vl", width, height, mode);
            var standing = _host.ActivePlan?.StandingPhysicalBytes;
            if (standing is > 0) workload = Math.Max(workload, standing.Value);
            if (!_host.IsRunning)
            {
                try
                {
                    var hw = HardwareBackend.Detect();
                    var plan = PaddleVlMemoryPolicy.BuildPlan(SelectedBackend, hw, _host.LowMemoryMode);
                    workload = Math.Max(workload, plan.StandingPhysicalBytes);
                }
                catch { }
            }

            MemoryDecision Evaluate(MemoryReadings readings) =>
                MemoryAdmission.Decide(readings, workload, mode, _owner.TryAnywayWhenSmall, "PaddleOCR-VL");

            var decision = Evaluate(MemoryReadings.Detect());

            // Automatic recovery once before any prompt: trim working sets, unload idle engines, re-read.
            if (decision.Tier is MemoryTier.Orange or MemoryTier.Red && _memoryRecovery.Begin($"paddle-{_documentVersion}-{_page}-{MemoryAdmission.TierLabel(decision.Tier)}"))
            {
                try { MemoryRecovery.TrimWorkingSets(Environment.ProcessId); } catch { }
                try { await _owner.ReleaseInactiveOcrEnginesAsync(CancellationToken.None); } catch { }
                decision = Evaluate(MemoryReadings.Detect());
            }

            if (decision.Tier == MemoryTier.Green)
            {
                _host.LowMemoryMode = false;
                return true;
            }
            if (decision.Tier == MemoryTier.Yellow)
            {
                if (mode == MemoryMode.Safe)
                {
                    ShowMemoryPrompt(decision, red: false);
                    return false;
                }
                _host.LowMemoryMode = true;
                if (_host.ActivePlan is { MemoryProfile: not "lowest-memory" })
                    StopEngineCore("Switching to low-memory settings…");
                _memoryPrompt.Visibility = Visibility.Collapsed;
                SetStatus(decision.Message, false); // non-blocking notice
                return true;
            }
            if (decision.Tier == MemoryTier.Orange)
            {
                if (_memoryChoice == "low")
                {
                    _host.LowMemoryMode = true;
                    if (_host.ActivePlan is { MemoryProfile: not "lowest-memory" })
                        StopEngineCore("Switching to lowest-memory settings…");
                    return true;
                }
                if (_memoryChoice is "lighter" or "cancel") return false;
                ShowMemoryPrompt(decision, red: false);
                return false;
            }
            // RED
            if (_memoryChoice is "lighter" or "cancel") return false;
            ShowMemoryPrompt(decision, red: true);
            return false;
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.MemoryAdmission", ex);
            SetStatus(Localized("Could not verify available memory. Retry or choose a lighter engine.",
                "تعذّر التحقق من الذاكرة المتاحة. أعد المحاولة أو اختر محركاً أخف."), true);
            return false;
        }
    }

    void ShowMemoryPrompt(MemoryDecision decision, bool red)
    {
        _memoryPromptRed = red;
        var mode = _owner.MemoryMode;
        if (red)
        {
            var top = string.Join(", ", MemoryAdmission.TopMemoryProcesses(3));
            _memoryPromptText.Text = Localized(
                $"Memory is critically low ({Mb(decision.AvailableRamBytes)} free RAM; required {Gb(decision.RequiredRamBytes)} RAM / {Gb(decision.RequiredCommitBytes)} commit; " +
                $"available commit {Gb(decision.AvailableCommitBytes)}; shortfall {Mb(decision.ShortfallBytes)}; mode {mode}; tier RED). Close or restart: {top}.",
                $"الذاكرة منخفضة جداً ({Mb(decision.AvailableRamBytes)} حرة). أغلق أو أعد تشغيل: {top}.");
            _memPrimaryBtn.Content = "Free memory and retry";
            _memPrimaryBtn.Visibility = Visibility.Visible;
            _memLighterBtn.Content = "Use lighter engine";
            _memLighterBtn.Visibility = Visibility.Visible;
            _memRetryBtn.Visibility = Visibility.Collapsed;
            _memCancelBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            _memoryPromptText.Text = decision.Message;
            _memPrimaryBtn.Content = "Run with low-memory settings";
            _memPrimaryBtn.Visibility = Visibility.Visible;
            _memLighterBtn.Content = "Use lighter engine";
            _memLighterBtn.Visibility = Visibility.Visible;
            _memRetryBtn.Visibility = Visibility.Visible;
            _memCancelBtn.Content = "Cancel";
            _memCancelBtn.Visibility = Visibility.Visible;
        }
        _memoryPrompt.Visibility = Visibility.Visible;
        SetStatus(_memoryPromptText.Text, red);
    }

    string SavePartialResult(string reason)
    {
        try
        {
            var text = !string.IsNullOrWhiteSpace(_lastResultText) ? _lastResultText : _lastRawMarkdown;
            if (string.IsNullOrWhiteSpace(text)) text = _resultBox?.Text ?? "";
            if (string.IsNullOrWhiteSpace(text)) return "";
            var dir = PartialResultStore.DefaultDirectory(ModelRegistry.DataDirectory);
            return PartialResultStore.Save(dir, $"{_docDisplay}-page{_page}", text, reason);
        }
        catch { return ""; }
    }

    bool PreviewLooksLikeTextPage()
    {
        if (_preview.Source is not BitmapSource source) return false;
        try
        {
            var gray = new FormatConvertedBitmap(source, PixelFormats.Gray8, null, 0);
            var stride = gray.PixelWidth;
            var pixels = new byte[stride * gray.PixelHeight];
            gray.CopyPixels(pixels, stride, 0);
            return FormulaModeGuard.LooksLikeTextPage(pixels, gray.PixelWidth, gray.PixelHeight, stride);
        }
        catch (Exception ex) { App.LogError("PaddleVL.FormulaModeGuard", ex); return false; }
    }

    void ShowFormulaPrompt(bool afterResult)
    {
        _formulaPromptText.Text = afterResult
            ? Localized("Formula output resembles ordinary text. Re-run in Plain OCR?", "يبدو ناتج المعادلة نصاً عادياً. هل تريد إعادة التحليل بنمط OCR العادي؟")
            : Localized("This looks like a text page. Switch to Plain OCR?", "تبدو هذه صفحة نصية. هل تريد التبديل إلى OCR العادي؟");
        _formulaRunBtn.Visibility = afterResult ? Visibility.Collapsed : Visibility.Visible;
        _formulaPrompt.Visibility = Visibility.Visible;
        SetStatus(_formulaPromptText.Text, true);
    }

    void ProcessRecognitionResponse(JsonElement root, string label, int page, TimeSpan wall)
    {
        var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
        var markdown = root.TryGetProperty("markdown", out var m) ? m.GetString() ?? "" : "";
        _lastRawMarkdown = string.IsNullOrWhiteSpace(text) ? markdown : text;
        RefreshResultPresentation();
        _regions = [];
        if (root.TryGetProperty("regions", out var regions) && regions.ValueKind == JsonValueKind.Array)
            foreach (var region in regions.EnumerateArray()) _regions.Add(region.Clone());
        if (root.TryGetProperty("image_width", out var iw) && iw.TryGetInt32(out var width) && width > 0) _imageWidth = width;
        if (root.TryGetProperty("image_height", out var ih) && ih.TryGetInt32(out var height) && height > 0) _imageHeight = height;
        var elapsed = root.TryGetProperty("elapsed_seconds", out var el) && el.TryGetDouble(out var seconds) && seconds > 0
            ? seconds : wall.TotalSeconds;
        RedrawOverlay();
        _progressState = $"Finished · {elapsed:F1} s";
        SetStatus(Localized(
            $"{label} finished on page {page} in {elapsed:F1} s · {_regions.Count} region(s). {(_lastResultCleaned ? "Preview cleaned; original Markdown available in export." : "Copy or export the result.")}",
            $"اكتمل {label} على الصفحة {page} خلال {elapsed:F1} ثانية · {_regions.Count} منطقة. {(_lastResultCleaned ? "نُظّف العرض؛ ملف Markdown الأصلي متاح في التصدير." : "انسخ النتيجة أو صدّرها.")}"), false);
        if (_cleanResultBox.IsChecked == true && _lastCleanStats.AnyRepetition)
        {
            var warning = Localized(
                $"Warning: repeated output detected on page {page} and was trimmed.",
                $"?????: ?? ?????? ?????? ?????? ?? ?????? {page} ??? ?????.");
            SetStatus(_status.Text + " " + warning, false);
        }
        _host.RecordEvent("recognition_completed", _host.SampleProcesses(), elapsedSeconds: elapsed,
            outcome: $"{label} page {page} · {_regions.Count} region(s)",
            note: _host.ActivePlan?.ShortSettings);
        _idleTimer.Stop();
        _idleTimer.Start();
        UpdateAdvanced();
    }

    void UpdateSearchCount()
    {
        try
        {
            var q = _searchBox.Text ?? "";
            if (string.IsNullOrWhiteSpace(q)) { _searchCount.Text = ""; return; }
            var text = _resultBox.Text ?? "";
            int count = 0, idx = 0;
            while ((idx = text.IndexOf(q, idx, StringComparison.OrdinalIgnoreCase)) >= 0) { count++; idx += q.Length; }
            _searchCount.Text = count > 0 ? $"{count} match(es)" : "0";
        }
        catch { }
    }

    void SearchNext()
    {
        var q = _searchBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(q)) return;
        var text = _resultBox.Text ?? "";
        var hits = new List<int>();
        int at = 0;
        while (at <= text.Length - q.Length)
        {
            var i = text.IndexOf(q, at, StringComparison.OrdinalIgnoreCase);
            if (i < 0) break;
            hits.Add(i); at = i + Math.Max(1, q.Length);
        }
        if (hits.Count == 0) { _searchCount.Text = "0"; return; }
        var start = _resultBox.SelectionStart + _resultBox.SelectionLength;
        var pos = hits.FindIndex(h => h >= start);
        if (pos < 0) pos = 0;
        _resultBox.Select(hits[pos], q.Length); _resultBox.Focus();
        _searchCount.Text = $"{pos + 1}/{hits.Count}";
    }

    void SearchPrev()
    {
        var q = _searchBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(q)) return;
        var text = _resultBox.Text ?? "";
        var hits = new List<int>();
        int at = 0;
        while (at <= text.Length - q.Length)
        {
            var i = text.IndexOf(q, at, StringComparison.OrdinalIgnoreCase);
            if (i < 0) break;
            hits.Add(i); at = i + Math.Max(1, q.Length);
        }
        if (hits.Count == 0) { _searchCount.Text = "0"; return; }
        var start = _resultBox.SelectionStart;
        int pos = -1;
        for (int i = 0; i < hits.Count; i++) if (hits[i] < start) pos = i;
        if (pos < 0) pos = hits.Count - 1;
        _resultBox.Select(hits[pos], q.Length); _resultBox.Focus();
        _searchCount.Text = $"{pos + 1}/{hits.Count}";
    }

    void ApplyTextDirection()
    {
        try
        {
            var item = _displayMode.SelectedItem as ComboBoxItem;
            var mode = item?.Content?.ToString() ?? "Auto";
            _resultBox.FlowDirection = mode switch
            {
                "Arabic RTL" => FlowDirection.RightToLeft,
                "English LTR" => FlowDirection.LeftToRight,
                _ => FlowDirection.LeftToRight
            };
        }
        catch { }
    }

    void RefreshResultPresentation()
    {
        var task = Modes[Math.Max(0, _modeBox.SelectedIndex)].Key;
        if (_pageResults.Count > 0 && _resultsMode == task)
        {
            _lastMode = task;
            var whole = _resultScopeBox.SelectedIndex == 0;
            string original, formatted, structured;
            if (whole)
            {
                original = BuildWholeDocumentText(false);
                formatted = BuildWholeDocumentText(true);
                structured = PaddleVlDocumentStore.BuildStructuredJson(SnapshotCheckpoint());
            }
            else if (_pageResults.TryGetValue(_page, out var pageResult))
            {
                if (pageResult.IsDone)
                {
                    original = string.IsNullOrWhiteSpace(pageResult.Text) ? pageResult.RawMarkdown : pageResult.Text;
                    formatted = CleanPageText(original);
                }
                else
                {
                    original = $"<!-- Page {_page} FAILED -->\n[Page {_page} failed: {pageResult.Error ?? "unknown error"}]";
                    formatted = $"===== Page {_page} (FAILED) =====\n[Page {_page} failed: {pageResult.Error ?? "unknown error"}]";
                }
                structured = PaddleVlDocumentStore.BuildPageJson(pageResult, _pageCount, _docDisplay, task);
            }
            else
            {
                original = "";
                formatted = "";
                structured = "{}";
            }
            _lastRawMarkdown = original;
            _lastCleanText = formatted;
            _lastResultCleaned = false;
            var selectedTab = _resultMode.SelectedIndex;
            var viewText = selectedTab == 2 ? structured : selectedTab == 1 ? formatted : original;
            _lastResultText = viewText;
            _resultBox.Text = viewText;
            _resultBox.ToolTip = selectedTab == 2 ? "Structured JSON with page numbers, regions, coordinates, and text." : null;
            if (!_busy) UpdateButtons();
            return;
        }

        var source = _lastRawMarkdown;
        var clean = PaddleVlResultSanitizer.CleanWithStats(source, _cleanResultBox.IsChecked == true);
        _lastCleanText = clean.Text;
        _lastCleanStats = clean.Stats;
        if (_cleanResultBox.IsChecked == true)
        {
            _lastResultText = _owner.ImproveArabicText ? ArabicTextPostProcessor.Process(clean.Text) : clean.Text;
            _lastResultCleaned = clean.Changed;
        }
        else
        {
            _lastResultText = source;
            _lastResultCleaned = false;
        }
        var tab = _resultMode.SelectedIndex;
        string legacyView;
        if (tab == 1 && !string.IsNullOrWhiteSpace(_lastCleanText)) legacyView = _lastCleanText;
        else if (tab == 2 && !string.IsNullOrWhiteSpace(_lastRawMarkdown))
            legacyView = JsonSerializer.Serialize(new { text = _lastResultText, raw_markdown = _lastRawMarkdown, regions = _regions }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        else legacyView = _lastResultText;
        _lastResultText = legacyView;
        _resultBox.Text = legacyView;
        _resultBox.ToolTip = _lastResultCleaned ? "Preview cleaned. Original raw Markdown stays in the JSON export." : null;
        if (!_busy) UpdateButtons();
    }

    void RedrawOverlay()
    {
        _overlay.Children.Clear();
        if (_regions.Count == 0 || _imageWidth <= 0 || _imageHeight <= 0) return;
        var width = _previewGrid.ActualWidth;
        var height = _previewGrid.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var scale = Math.Min(width / _imageWidth, height / _imageHeight);
        var offsetX = (width - _imageWidth * scale) / 2;
        var offsetY = (height - _imageHeight * scale) / 2;
        var stroke = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
        foreach (var region in _regions)
        {
            if (!region.TryGetProperty("points", out var pointsElement) || pointsElement.ValueKind != JsonValueKind.Array) continue;
            var points = new PointCollection();
            foreach (var point in pointsElement.EnumerateArray())
            {
                if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() < 2) continue;
                var x = point[0].GetDouble();
                var y = point[1].GetDouble();
                points.Add(new Point(offsetX + x * scale, offsetY + y * scale));
            }
            if (points.Count < 3) continue;
            var polygon = new Polygon
            {
                Points = points,
                Stroke = stroke,
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(28, 45, 105, 220)),
                ToolTip = region.TryGetProperty("text", out var rt) ? rt.GetString() : null
            };
            _overlay.Children.Add(polygon);
        }
    }

    void ToggleRegionSelection()
    {
        if (!_hasDocument || _busy || _closed) return;
        if (_selectingRegion)
        {
            CancelRegionSelection();
            return;
        }
        _selectingRegion = true;
        _isDraggingRegion = false;
        _selectionCanvas.Children.Clear();
        _selectionRect = null;
        _previewGrid.Cursor = System.Windows.Input.Cursors.Cross;
        _selectRegionBtn.BorderBrush = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
        _selectRegionBtn.BorderThickness = new Thickness(2);
        SetStatus(Localized(
            "Drag a rectangle on the page to recognize that region with PaddleOCR-VL (press Esc to cancel).",
            "اسحب مستطيلاً على الصفحة للتعرف على هذه المنطقة باستخدام PaddleOCR-VL (اضغط Esc للإلغاء)."), false);
    }

    void CancelRegionSelection()
    {
        _selectingRegion = false;
        _isDraggingRegion = false;
        _previewGrid.ReleaseMouseCapture();
        _previewGrid.Cursor = System.Windows.Input.Cursors.Arrow;
        _selectionCanvas.Children.Clear();
        _selectionRect = null;
        _selectRegionBtn.ClearValue(BorderBrushProperty);
        _selectRegionBtn.ClearValue(BorderThicknessProperty);
    }

    void Preview_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_selectingRegion || !_hasDocument || _busy || _closed) return;
        _regionStart = e.GetPosition(_previewGrid);
        _isDraggingRegion = true;
        _selectionCanvas.Children.Clear();
        var accent = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
        _selectionRect = new System.Windows.Shapes.Rectangle
        {
            Stroke = accent,
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 4, 2 },
            Fill = new SolidColorBrush(Color.FromArgb(44, 59, 130, 246))
        };
        Canvas.SetLeft(_selectionRect, _regionStart.X);
        Canvas.SetTop(_selectionRect, _regionStart.Y);
        _selectionRect.Width = 0;
        _selectionRect.Height = 0;
        _selectionCanvas.Children.Add(_selectionRect);
        _previewGrid.CaptureMouse();
        e.Handled = true;
    }

    void Preview_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingRegion || _selectionRect is null) return;
        var pos = e.GetPosition(_previewGrid);
        var x = Math.Clamp(Math.Min(_regionStart.X, pos.X), 0, _previewGrid.ActualWidth);
        var y = Math.Clamp(Math.Min(_regionStart.Y, pos.Y), 0, _previewGrid.ActualHeight);
        var w = Math.Clamp(Math.Max(_regionStart.X, pos.X), 0, _previewGrid.ActualWidth) - x;
        var h = Math.Clamp(Math.Max(_regionStart.Y, pos.Y), 0, _previewGrid.ActualHeight) - y;
        Canvas.SetLeft(_selectionRect, x);
        Canvas.SetTop(_selectionRect, y);
        _selectionRect.Width = Math.Max(0, w);
        _selectionRect.Height = Math.Max(0, h);
    }

    async void Preview_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_isDraggingRegion || _selectionRect is null) return;
        var pos = e.GetPosition(_previewGrid);
        _isDraggingRegion = false;
        _previewGrid.ReleaseMouseCapture();
        e.Handled = true;

        var rx = Math.Min(_regionStart.X, pos.X);
        var ry = Math.Min(_regionStart.Y, pos.Y);
        var rw = Math.Abs(pos.X - _regionStart.X);
        var rh = Math.Abs(pos.Y - _regionStart.Y);

        var cropBytes = CropPreviewRegionPng(rx, ry, rw, rh);
        CancelRegionSelection();
        if (cropBytes is null)
        {
            SetStatus(Localized(
                "Selection too small or outside the page image. Try dragging a larger area.",
                "المنطقة المحددة صغيرة جداً أو خارج صورة الصفحة. حاول تحديد مساحة أكبر."), false);
            return;
        }
        await RecognizeRegionBytesAsync(cropBytes);
    }

    byte[]? CropPreviewRegionPng(double rx, double ry, double rw, double rh)
    {
        if (rw < 8 || rh < 8) return null;
        if (_preview.Source is not BitmapSource src) return null;
        var viewW = _previewGrid.ActualWidth;
        var viewH = _previewGrid.ActualHeight;
        if (viewW <= 0 || viewH <= 0 || src.PixelWidth <= 0 || src.PixelHeight <= 0) return null;

        var scale = Math.Min(viewW / src.PixelWidth, viewH / src.PixelHeight);
        var offsetX = (viewW - src.PixelWidth * scale) / 2.0;
        var offsetY = (viewH - src.PixelHeight * scale) / 2.0;

        var x1 = (int)Math.Floor((rx - offsetX) / scale);
        var y1 = (int)Math.Floor((ry - offsetY) / scale);
        var x2 = (int)Math.Ceiling((rx + rw - offsetX) / scale);
        var y2 = (int)Math.Ceiling((ry + rh - offsetY) / scale);

        x1 = Math.Clamp(x1, 0, src.PixelWidth);
        y1 = Math.Clamp(y1, 0, src.PixelHeight);
        x2 = Math.Clamp(x2, 0, src.PixelWidth);
        y2 = Math.Clamp(y2, 0, src.PixelHeight);

        var pw = x2 - x1;
        var ph = y2 - y1;
        if (pw < 12 || ph < 12) return null;

        var cropped = new CroppedBitmap(src, new Int32Rect(x1, y1, pw, ph));
        cropped.Freeze();
        return EncodePng(cropped);
    }

    async Task RecognizeRegionBytesAsync(byte[] pngBytes)
    {
        if (_closed || _busy) return;
        var (task, label) = Modes[Math.Max(0, _modeBox.SelectedIndex)];
        if (!await CheckMemoryAdmissionAsync()) return;

        _busy = true;
        _recognizing = true;
        _workCts = new CancellationTokenSource();
        var token = _workCts.Token;
        _idleTimer.Stop();
        _progressState = "Recognizing selected region…";
        UpdateButtons();
        SetStatus(Localized(
            $"Running {label} on selected region (page {_page})…",
            $"جارٍ تشغيل {label} على المنطقة المحددة (صفحة {_page})…"), false);
        var watch = Stopwatch.StartNew();
        try
        {
            await EnsureStartedAsync(token);
            _host.RequireRecognitionMemory(_pipelineWarm);
            if (_baseUri is null || !_host.IsRunning)
                throw new HttpRequestException("PaddleOCR-VL engine is not running.");

            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(pngBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(fileContent, "file", "region.png");
            using var sessResp = await _http.PostAsync(new Uri(_baseUri, $"api/sessions?dpi={SelectedPdfDpi}"), form, token);
            var sessText = await sessResp.Content.ReadAsStringAsync(token);
            if (!sessResp.IsSuccessStatusCode)
                throw new BackendRequestException($"Backend returned {(int)sessResp.StatusCode}: {TrimForMessage(sessText)}", (int)sessResp.StatusCode >= 500);
            using var sessDoc = JsonDocument.Parse(sessText);
            var regionSessionId = sessDoc.RootElement.GetProperty("id").GetString();
            if (string.IsNullOrWhiteSpace(regionSessionId))
                throw new InvalidDataException("Backend did not return a session id for the selected region.");

            var payload = JsonSerializer.Serialize(new { page = 1, task, max_tokens = 2048, force = true });
            using var ocrContent = new StringContent(payload, Encoding.UTF8, "application/json");
            using var ocrResp = await _http.PostAsync(new Uri(_baseUri, $"api/sessions/{regionSessionId}/ocr"), ocrContent, token);
            var ocrText = await ocrResp.Content.ReadAsStringAsync(token);
            if (!ocrResp.IsSuccessStatusCode)
                throw new BackendRequestException($"Backend returned {(int)ocrResp.StatusCode}: {TrimForMessage(ocrText)}", (int)ocrResp.StatusCode >= 500);
            using var ocrDoc = JsonDocument.Parse(ocrText);
            var root = ocrDoc.RootElement;
            _pipelineWarm = true;

            var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            var markdown = root.TryGetProperty("markdown", out var m) ? m.GetString() ?? "" : "";
            _lastRawMarkdown = string.IsNullOrWhiteSpace(text) ? markdown : text;
            var cleaned = PaddleVlResultSanitizer.Clean(_lastRawMarkdown);
            _lastResultCleaned = _cleanResultBox.IsChecked == true && cleaned.Changed;
            var display = _cleanResultBox.IsChecked == true ? cleaned.Text : _lastRawMarkdown;
            if (_owner.ImproveArabicText) display = ArabicTextPostProcessor.Process(display, new ArabicTextPostProcessor.Options(MergeWrappedLines: false));
            _lastResultText = display;
            _resultBox.Text = $"--- Selected Region (Page {_page} · {label}) ---\n{display}";
            _resultBox.FlowDirection = display.Any(c => c is >= '\u0600' and <= '\u06FF') ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

            var elapsed = root.TryGetProperty("elapsed_seconds", out var el) && el.TryGetDouble(out var sec) && sec > 0 ? sec : watch.Elapsed.TotalSeconds;
            _progressState = $"Region finished · {elapsed:F1} s";
            SetStatus(Localized(
                $"Region recognized with {label} in {elapsed:F1} s ({display.Length} characters). Ready to copy or export.",
                $"تم التعرف على المنطقة المحددة باستخدام {label} خلال {elapsed:F1} ثانية ({display.Length} حرف). جاهز للنسخ أو التصدير."), false);
            _idleTimer.Start();
        }
        catch (OperationCanceledException)
        {
            _progressState = "Cancelled";
            SetStatus(Localized("Region recognition cancelled.", "تم إلغاء التعرف على المنطقة."), false);
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.RecognizeRegion", ex);
            _progressState = "Failed";
            ShowError("Region recognition failed: " + ex.Message);
        }
        finally
        {
            _busy = false;
            _recognizing = false;
            _workCts?.Dispose();
            _workCts = null;
            UpdateButtons();
        }
    }

    void CopyResult()
    {
        if (string.IsNullOrEmpty(_lastResultText)) { ShowError("There is no recognition result to copy yet."); return; }
        try
        {
            var textToCopy = _lastResultText;
            if (_copyWithNumbers.IsChecked == true)
                textToCopy = $"PAGE {_page:D3}\n{textToCopy}";
            System.Windows.Clipboard.SetText(textToCopy);
            _progressState = "Completed";
            SetStatus($"Result copied to clipboard ({textToCopy.Length} characters).", false);
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.Copy", ex);
            ShowError("Copy failed: " + ex.Message);
        }
    }

    internal void OpenCurrentResultInEditor()
    {
        if (string.IsNullOrWhiteSpace(_lastResultText)) { ShowError("There is no recognition result to edit yet."); return; }
        _owner.OpenResultInEditor(_owner.ImproveArabicText
            ? ArabicTextPostProcessor.Process(PaddleVlResultSanitizer.Clean(_lastRawMarkdown).Text)
            : PaddleVlResultSanitizer.Clean(_lastRawMarkdown).Text, edited =>
        {
            _lastResultText = edited;
            _resultBox.Text = edited;
            _lastRawMarkdown = edited;
            UpdateButtons();
        }, true);
    }

    void ExportResult()
    {
        var task = Modes[Math.Max(0, _modeBox.SelectedIndex)].Key;
        var hasPages = _pageResults.Count > 0 && _resultsMode == task;
        var currentOnly = _exportCurrentOnlyBox.IsChecked == true || !hasPages;
        if (hasPages && !currentOnly)
        {
            ExportDocument(task);
            return;
        }
        if (hasPages)
        {
            if (!_pageResults.TryGetValue(_page, out var pageResult))
            {
                ShowError($"There is no recognition result for page {_page} yet.");
                return;
            }
            ExportSinglePage(pageResult, task);
            return;
        }
        if (string.IsNullOrEmpty(_lastResultText)) { ShowError("There is no recognition result to export yet."); return; }
        var dialog = new SaveFileDialog
        {
            Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt|JSON (*.json)|*.json",
            FileName = $"paddleocr-vl-{_lastMode}-page{_page}.md",
            DefaultExt = ".md"
        };
        if (dialog.ShowDialog(_owner) != true) return;
        try
        {
            if (dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var json = JsonSerializer.Serialize(new { mode = _lastMode, page = _page, text = _lastResultText, raw_markdown = _lastRawMarkdown, regions = _regions }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                File.WriteAllText(dialog.FileName, json, new UTF8Encoding(false));
            }
            else
            {
                var body = dialog.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    ? (_cleanResultBox.IsChecked == true && !string.IsNullOrWhiteSpace(_lastCleanText) ? _lastCleanText : _lastResultText)
                    : _lastResultText;
                File.WriteAllText(dialog.FileName, body, new UTF8Encoding(false));
            }
            if (!File.Exists(dialog.FileName) || new FileInfo(dialog.FileName).Length == 0)
                throw new IOException("Export verification failed: the output file was not created or is empty.");
            _progressState = "Completed";
            SetStatus("Result saved to " + dialog.FileName + $" ({new FileInfo(dialog.FileName).Length} bytes)", false);
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.Export", ex);
            ShowError("Export failed: " + ex.Message);
        }
    }

    void ExportSinglePage(PaddleVlPageResult pageResult, string task)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt|JSON (*.json)|*.json",
            FileName = $"paddleocr-vl-{task}-page{pageResult.Page}.md",
            DefaultExt = ".md"
        };
        if (dialog.ShowDialog(_owner) != true) return;
        try
        {
            if (dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                File.WriteAllText(dialog.FileName, PaddleVlDocumentStore.BuildPageJson(pageResult, _pageCount, _docDisplay, task), new UTF8Encoding(false));
            }
            else if (pageResult.IsDone)
            {
                var body = dialog.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    ? (_cleanResultBox.IsChecked == true ? CleanPageText(pageResult.Text) : (string.IsNullOrWhiteSpace(pageResult.Text) ? pageResult.RawMarkdown : pageResult.Text))
                    : CleanPageText(pageResult.Text);
                File.WriteAllText(dialog.FileName, body, new UTF8Encoding(false));
            }
            else
            {
                File.WriteAllText(dialog.FileName, $"Page {pageResult.Page} failed: {pageResult.Error ?? "unknown error"}", new UTF8Encoding(false));
            }
            if (!File.Exists(dialog.FileName) || new FileInfo(dialog.FileName).Length == 0)
                throw new IOException("Export verification failed: the output file was not created or is empty.");
            _progressState = "Completed";
            SetStatus($"Page {pageResult.Page} result saved to " + dialog.FileName + $" ({new FileInfo(dialog.FileName).Length} bytes)", false);
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.Export", ex);
            ShowError("Export failed: " + ex.Message);
        }
    }

    void ExportDocument(string task)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt|JSON (*.json)|*.json",
            FileName = $"paddleocr-vl-{task}-document.md",
            DefaultExt = ".md"
        };
        if (dialog.ShowDialog(_owner) != true) return;
        try
        {
            if (dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var checkpoint = SnapshotCheckpoint();
                checkpoint.State = checkpoint.Pages.Values.Any(p => !p.IsDone) ? "failed" : checkpoint.Pages.Count >= _pageCount ? "completed" : "in-progress";
                File.WriteAllText(dialog.FileName, PaddleVlDocumentStore.BuildStructuredJson(checkpoint), new UTF8Encoding(false));
            }
            else if (dialog.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                var sb = new StringBuilder();
                sb.Append("<!-- PaddleOCR-VL document export -->\n");
                sb.Append($"<!-- Document: {_docDisplay} | Task: {task} | Pages: {_pageCount} -->\n");
                for (var page = 1; page <= _pageCount; page++)
                {
                    if (!_pageResults.TryGetValue(page, out var result)) continue;
                    sb.Append("\n");
                    if (result.IsDone)
                    {
                        sb.Append($"--- Page {page} ---\n");
                        var body = _cleanResultBox.IsChecked == true ? CleanPageText(result.Text) : (string.IsNullOrWhiteSpace(result.Text) ? result.RawMarkdown : result.Text);
                        sb.Append(body).Append('\n');
                    }
                    else
                    {
                        sb.Append($"--- Page {page} (FAILED) ---\n[Page {page} failed: {result.Error ?? "unknown error"}]\n");
                    }
                }
                File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(false));
            }
            else
            {
                var sb = new StringBuilder();
                for (var page = 1; page <= _pageCount; page++)
                {
                    if (!_pageResults.TryGetValue(page, out var result)) continue;
                    if (sb.Length > 0) sb.Append("\n\n---\n\n");
                    if (result.IsDone) sb.Append($"--- Page {page} ---\n").Append(CleanPageText(result.Text));
                    else sb.Append($"--- Page {page} (FAILED) ---\n[Page {page} failed: {result.Error ?? "unknown error"}]");
                }
                File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(false));
            }
            if (!File.Exists(dialog.FileName))
                throw new IOException("Export verification failed: the output file was not created.");
            var exportInfo = new FileInfo(dialog.FileName);
            if (exportInfo.Length == 0)
                throw new IOException("Export verification failed: the output file is empty.");
            var done = _pageResults.Values.Count(p => p.IsDone);
            _progressState = "Completed";
            SetStatus($"Document export saved: {done} page(s) to " + dialog.FileName + $" ({exportInfo.Length} bytes)", false);
        }
        catch (Exception ex)
        {
            App.LogError("PaddleVL.ExportDocument", ex);
            ShowError("Export failed: " + ex.Message);
        }
    }

    public void ApplyCleanResultSetting(bool value)
    {
        try { _cleanResultBox.IsChecked = value; RefreshResultPresentation(); } catch { }
    }

    public bool CanClose() => !_closed && !_busy;

    public void OnClosed()
    {
        _closed = true;
        try { _idleTimer.Stop(); } catch { }
        try { _engineCts?.Cancel(); } catch { }
        try { _workCts?.Cancel(); } catch { }
        try { _docCts?.Cancel(); } catch { }
        _engineGeneration++;
        try { _host.Dispose(); } catch { }
        try { _http.Dispose(); } catch { }
    }
}
