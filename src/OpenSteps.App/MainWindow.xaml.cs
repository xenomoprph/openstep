using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenSteps.Capture;
using OpenSteps.Core.Models;
using OpenSteps.Core.Services;
using WinForms = System.Windows.Forms;

namespace OpenSteps.App;

public sealed record ScreenshotModeOption(string DisplayName, ScreenshotMode Mode);

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const int ActivationSettleDelayMs = 150;

    private readonly ActiveWindowService _activeWindowService = new();
    private readonly ClickTargetClassifier _clickTargetClassifier = new();
    private readonly CaptureTargetResolver _captureTargetResolver = new();
    private readonly MonitorService _monitorService = new();
    private readonly ScreenshotService _screenshotService;
    private readonly UiAutomationService _uiAutomationService = new();
    private readonly DpiAwarenessService _dpiAwarenessService = new();
    private readonly ScreenshotRedactionService _redactionService = new();
    private readonly StepTitleGenerator _titleGenerator = new();
    private readonly MarkdownExporter _markdownExporter = new();
    private readonly SessionStore _sessionStore = new();
    private readonly SettingsService _settingsService = new();
    private readonly SemaphoreSlim _captureLock = new(1, 1);
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly DispatcherTimer _typingTimer;
    private readonly DispatcherTimer _recordingStatusTimer;

    private RecordingSession _session = new();
    private GlobalMouseHook? _mouseHook;
    private GlobalKeyboardHook? _keyboardHook;
    private HotkeyHook? _hotkeyHook;
    private bool _capturingHotkey;
    private Action? _cancelHotkeyCapture;
    private RecordedStep? _pendingTypingStep;
    private RecordedStep? _screenshotCaptureTargetStep;
    private SessionEditorWindow? _editorWindow;
    private SessionPickerWindow? _sessionPickerWindow;
    private WinForms.NotifyIcon? _trayIcon;
    private WinForms.ToolStripMenuItem? _trayPauseItem;
    private int _pendingTypingKeyCount;

    /// <summary>本段输入按下的字符（ASCII/英文准确；中文输入法只有拼音，靠读控件文本纠正）。</summary>
    private readonly StringBuilder _typingBuffer = new();

    /// <summary>"这段输入开始前"控件文本的快照任务：异步读，封口时再用，不阻塞按键链路。</summary>
    private Task<string?>? _typingBeforeRead;

    /// <summary>本段输入是否已经截过图（截图在停顿 0.9 秒时先拍，封口时不再重拍）。</summary>
    private bool _typingScreenshotTaken;

    /// <summary>本段输入开始前的控件全文（退格判断要用：文本没变 ⇒ 删的是候选/拼音）。</summary>
    private string? _typingBeforeText;

    /// <summary>最近一次点击的屏幕坐标：Chromium/Electron 里焦点读不到文字时，用它按点重取元素。</summary>
    private int _lastClickScreenX = int.MinValue;
    private int _lastClickScreenY = int.MinValue;

    /// <summary>
    /// "点进这个输入框时"框里已有的文字（段前基线）。Chromium 读一次要几百毫秒，
    /// 放在第一次按键时才读，往往读到的是"已经打进去的字"，diff 就永远为空。
    /// </summary>
    private string? _fieldBaselineText;
    private bool _fieldBaselinePending;

    /// <summary>空闲时"看"到的输入框文字（没有在打字时读）。用作下一段输入的基线。</summary>
    private string? _idleFieldText;
    private DateTimeOffset _idleFieldTextAt = DateTimeOffset.MinValue;
    private bool _idlePollInFlight;

    /// <summary>本段输入的"段前基线"是否真的读到了。没读到就不做 diff（会切掉前半句）。</summary>
    private bool _baselineTrusted;

    /// <summary>打字过程中"偷偷看"到的输入框文字：Chromium 一旦失焦就读不到了，只能边打边记。</summary>
    private string? _observedFieldText;

    private bool _fieldObserveInFlight;
    private readonly DispatcherTimer _fieldObserverTimer;
    private readonly DispatcherTimer _idleFieldTimer;

    private HotkeyHook? _noteHotkeyHook;
    private StepNoteWindow? _noteWindow;
    private IntPtr _noteWindowHandle;

    private bool _isRecording;

    /// <summary>
    /// 当前会话是否已经「开始」（内存里有步骤，或刚从存档载入）。
    /// 用途：EnsureSession 只有在此为 false 时才新建会话——否则录制过程中
    /// 每记录一步都会因「清单文件还没写出」把步骤列表整个清空（v0.3.3 引入的严重回归）。
    /// </summary>
    private bool _sessionHasBegun;

    /// <summary>主窗口是否已被关闭。关闭后的 WPF 窗口**永远不能再 Show**（会抛异常）。</summary>
    private bool _mainWindowClosed;

    /// <summary>外壳资源（钩子/热键/托盘）是否已拆，防止重复拆。</summary>
    private bool _shellTornDown;

    /// <summary>关窗流程是否已放过一次（用于"先保存、再真正关闭"的重入）。</summary>
    private bool _allowClose;

    /// <summary>程序内部正在从查看器切到存档（此时关查看器不算用户退出）。</summary>
    private bool _switchingToPicker;

    /// <summary>关窗保存是否已在进行中（防止保存期间再次点 X 而重复进入保存分支）。</summary>
    private bool _closingSaveStarted;

    /// <summary>录制状态正在切换（启动/停止进行中）——防止热键连按或按钮连点造成并发启停。</summary>
    private bool _recordingTransition;

    /// <summary>上一次录制状态变化的时刻，用于热键冷却（避免同一次动作被响应两次）。</summary>
    private DateTimeOffset _recordingStateChangedAt = DateTimeOffset.MinValue;

    private const int HotkeyCooldownMs = 700;
    private readonly ScrollAggregator _scrollAggregator = new();
    private DispatcherTimer? _scrollFlushTimer;
    private int _lastScrollX;
    private int _lastScrollY;
    private RecordedStep? _lastClickStep;      // 本次按下对应的、已创建的点击步骤
    private DateTime _clickDownAt;
    private int _clickDownX;
    private int _clickDownY;
    private bool _gestureHadScroll;
    private bool _skipNextRelease;
    private string? _lastScrollModifiers;
    private string? _gestureModifiers;
    private bool _isPaused;
    private DateTimeOffset _recordingStartedAt;
    private AppSettings _settings = new();
    private ScreenshotMode _screenshotMode = ScreenshotMode.FullDesktop;
    private bool _loadingSettings;

    public MainWindow()
    {
        _screenshotService = new ScreenshotService(_monitorService);
        InitializeComponent();
        DataContext = this;
        Loaded += async (_, _) =>
        {
            PositionControllerBottomCenter();
            await LoadSettingsAsync();
            StartHotkeyHook();
        };
        // 输入封口不再按"停顿多久"判定（用户口径：回车 / 退格 / 换动作才算一句话结束）。
        // 这个定时器只负责"敲字停下来后先补一张截图"——否则一整段话不回车，截图会拖到停止录制时才拍。
        // Chromium/Electron：输入框一失焦（鼠标点别处）就读不到文字了，所以打字期间要边打边看，
        // 封口时再用"最后一次看到的输入框内容"补上。
        _fieldObserverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _fieldObserverTimer.Tick += async (_, _) => await ObserveFieldTextAsync();

        // 空闲轮询：没在打字时也隔一会儿看一眼输入框。
        // 目的：给"下一段输入"准备一个可靠的基线——第一次按键时才去读，往往已经晚了。
        _idleFieldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
        _idleFieldTimer.Tick += async (_, _) => await PollIdleFieldTextAsync();

        _typingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _typingTimer.Tick += async (_, _) => await CapturePendingTypingScreenshotAsync();
        _recordingStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _recordingStatusTimer.Tick += (_, _) => RefreshRecordingStatus();
        ResetSession();
        Closing += MainWindow_Closing;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        ExternalActivation.Hook(this, OnExternalActivation);
        Loaded += (_, _) => DisableNativeToolTips();
        RefreshRecordingStatus();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<RecordedStep> Steps { get; } = [];

    public ScreenshotModeOption[] ScreenshotModeOptions { get; } =
    [
        new("整个屏幕", ScreenshotMode.FullDesktop),
        new("仅活动窗口", ScreenshotMode.ActiveWindow)
    ];

    public ScreenshotMode ScreenshotMode
    {
        get => _screenshotMode;
        set
        {
            if (_screenshotMode == value)
            {
                return;
            }

            _screenshotMode = value;
            _settings.ScreenshotMode = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ScreenshotMode)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ScreenshotModeDisplayText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CaptureModeLabel)));
            RefreshRecordingStatus();
            if (!_loadingSettings)
            {
                _ = SaveSettingsAsync();
            }
        }
    }

    public string ScreenshotModeDisplayText => ScreenshotModeLabels.GetDisplayText(ScreenshotMode);

    public string CaptureModeLabel => $"正在截图：{ScreenshotModeDisplayText}";

    internal string SessionsRootDirectory => _sessionStore.RootDirectory;

    private async Task LoadSettingsAsync()
    {
        _loadingSettings = true;
        try
        {
            _settings = await _settingsService.LoadAsync();
            ScreenshotMode = _settings.ScreenshotMode;
            if (_hotkeyHook is not null)
            {
                _hotkeyHook.Hotkey = _settings.Hotkey;
            }
            HotkeyButton.ToolTip = $"修改快捷键，当前 {_settings.Hotkey}";
            SyncScreenshotModeCombo();
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            await _settingsService.SaveAsync(_settings);
        }
        catch
        {
            // Settings persistence should not block recording.
        }
    }

    private async void StartRecording_Click(object sender, RoutedEventArgs e)
        => await StartRecordingUnifiedAsync();

    private void MoveControl_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // 拖动开始：立刻清掉待显示/已显示的气泡，避免长按时冒出来
        CancelPendingHoverTip();
        _tipOwner = null;
        if (_hoverTip is not null)
        {
            _hoverTip.IsOpen = false;
        }
        // DragMove 是模态循环，模板触发器在其中不渲染，
        // 因此按住变色在这里手动做：按下变深，拖动结束恢复。
        System.Windows.Shapes.Ellipse? ring = null;
        System.Windows.Shapes.Ellipse? dot = null;
        if (sender is System.Windows.Controls.Button btn)
        {
            btn.ApplyTemplate();
            ring = btn.Template?.FindName("Ring", btn) as System.Windows.Shapes.Ellipse;
            dot = btn.Template?.FindName("Dot", btn) as System.Windows.Shapes.Ellipse;
        }
        var pressed = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1A, 0x22, 0x33));
        var normal = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD5, 0xE1, 0xF4));
        pressed.Freeze();
        normal.Freeze();
        if (ring is not null)
        {
            ring.Stroke = pressed;
        }
        if (dot is not null)
        {
            dot.Fill = pressed;
        }
        // 先等本帧渲染提交：Render 优先级高于 Loaded，Invoke(Loaded) 会先把渲染帧跑完，
        // 之后变色的画面已经呈现。随后必须**同步**调用 DragMove——异步执行时鼠标按下
        // 事件已结束、捕获已释放，窗口根本拖不动。
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => { }));
        try
        {
            DragMove();
        }
        catch
        {
        }
        if (ring is not null)
        {
            ring.Stroke = normal;
        }
        if (dot is not null)
        {
            dot.Fill = normal;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    /// <summary>让下拉框显示与当前设置一致。</summary>
    private void SyncScreenshotModeCombo()
    {
        if (ScreenshotModeCombo is null)
        {
            return;
        }
        var tag = ScreenshotMode == ScreenshotMode.ActiveWindow ? "ActiveWindow" : "FullDesktop";
        foreach (var item in ScreenshotModeCombo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                ScreenshotModeCombo.SelectedItem = item;
                break;
            }
        }
    }

    private void ScreenshotModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0 || e.AddedItems[0] is not ComboBoxItem item)
        {
            return;
        }
        var mode = string.Equals(item.Tag as string, "ActiveWindow", StringComparison.Ordinal)
            ? ScreenshotMode.ActiveWindow
            : ScreenshotMode.FullDesktop;
        if (mode != ScreenshotMode)
        {
            ScreenshotMode = mode;
        }
    }

    /// <summary>启动常驻快捷键监听。未录制时也能触发，窗口隐藏后依然有效。</summary>
    /// <summary>
    /// 启动时清理"孤儿会话目录"：没有 session.json 且没有任何截图的空壳目录。
    ///
    /// 目录现在是**惰性创建**的（首次截图/保存才建），所以正常使用不会再产生空目录；
    /// 这里兜底两类历史遗留：早期版本"启动即建目录"的残留、以及异常中断留下的空壳。
    /// 判据保守——只要目录里有清单或任意一张图就一律保留；删除清单写日志留痕。
    /// </summary>
    private void CleanupOrphanSessionDirectories()
    {
        try
        {
            var removed = _sessionStore.CleanOrphanDirectories();
            if (removed.Count == 0)
            {
                return;
            }

            var logPath = Path.Combine(Path.GetTempPath(), "opensteps_orphan_cleanup.log");
            var lines = new List<string> { $"{DateTimeOffset.Now:O} 清理 {removed.Count} 个空会话目录：" };
            lines.AddRange(removed);
            File.AppendAllText(logPath, string.Join(Environment.NewLine, lines) + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception)
        {
            // 清理失败不影响启动
        }
    }

    private void StartHotkeyHook()
    {
        if (_hotkeyHook is not null)
        {
            return;
        }

        _hotkeyHook = new HotkeyHook
        {
            Hotkey = _settings.Hotkey
        };
        _hotkeyHook.HotkeyPressed += HotkeyHook_HotkeyPressed;
        try
        {
            _hotkeyHook.Start();
        }
        catch
        {
            // 监听装不上时保持按钮可用，不影响鼠标点击录制。
            _hotkeyHook.Dispose();
            _hotkeyHook = null;
        }
    }

    /// <summary>快捷键按下：一个键切换开始/停止。捕获设置中不触发。</summary>
    private void HotkeyHook_HotkeyPressed(object? sender, string combo)
    {
        if (_capturingHotkey)
        {
            return;
        }

        // ── 以下检查与置位**全部在同步阶段完成** ──
        // 历史缺陷：互斥标志与冷却时间戳原先都在 Dispatcher.InvokeAsync 的异步 lambda 里设置，
        // 而 F9 的两次按键事件几乎同时到达 ⇒ 两次调用都通过了检查（各自看到"还没置位"），
        // 于是"停止录制"与"又开一个录制"同时发生（用户实测：结束那一瞬间又弹出开始通知）。
        if (_recordingTransition)
        {
            LogHotkeyRace("已在进行状态切换，忽略本次热键");
            return;
        }

        var sinceLastChange = (DateTimeOffset.Now - _recordingStateChangedAt).TotalMilliseconds;
        if (sinceLastChange < HotkeyCooldownMs)
        {
            LogHotkeyRace($"冷却中（距上次 {sinceLastChange:0} ms），忽略本次热键");
            return;
        }

        LogHotkeyRace($"触发（录制中={_isRecording}，查看器可见={_editorWindow?.IsVisible == true}）");

        // 立刻占位：后续到的事件在这里就被挡住，不会再走到异步分支
        _recordingTransition = true;
        _recordingStateChangedAt = DateTimeOffset.Now;
        var wasRecording = _isRecording;

        _ = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                // 热键与按钮走**同一条渠道**：不再按"当前哪个窗口可见"分叉。
                // 无论查看器/存档/主界面开着哪个，触发一次录制就收起全部窗口、只留托盘。
                if (wasRecording)
                {
                    await StopRecordingAsync();
                }
                else
                {
                    await StartRecordingCoreAsync();   // 互斥已在同步阶段置位
                }
            }
            catch (Exception ex)
            {
                LogHotkeyRace($"热键处理异常：{ex.Message}");
            }
            finally
            {
                _recordingTransition = false;
            }
        });
    }

    /// <summary>记录热键事件序列，用于排查"一次按键触发两次动作"这类时序问题。</summary>
    private static void LogHotkeyRace(string message)
    {
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_hotkey.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}\n");
        }
        catch (Exception)
        {
            // 日志失败不影响主流程
        }
    }

    /// <summary>点快捷键按钮后进入等待按键状态，下一次按键即为新快捷键。</summary>
    private async void HotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_capturingHotkey)
        {
            // 再次点击表示放弃修改，退出等待态。
            _cancelHotkeyCapture?.Invoke();
            return;
        }

        _capturingHotkey = true;
        // 等待态：持续高亮 + 提示气泡引导用户按键。
        HotkeyButton.Tag = "Capturing";
        ShowHotkeyTip("请设置快捷键（F1-F12，或 Ctrl/Alt/Shift 加一个字母）", 0);

        var captured = await WaitForNextHotkeyAsync();
        _capturingHotkey = false;

        if (!string.IsNullOrWhiteSpace(captured))
        {
            _settings.Hotkey = captured;
            if (_hotkeyHook is not null)
            {
                _hotkeyHook.Hotkey = captured;
            }
            // 完成态：主题色一闪而过 + 结果提示
            HotkeyButton.Tag = "Done";
            await SaveSettingsAsync();
            ShowHotkeyTip($"已设置快捷键 {captured}", 2000);
            await Task.Delay(180);
            HotkeyButton.Tag = null;
        }
        else
        {
            HotkeyButton.Tag = null;
            CloseHotkeyTip();
        }
    }

    // ────────────────────────── 工具栏气泡 ──────────────────────────
    // 界面是窄长条，WPF 默认 ToolTip 会盖住按钮。这里统一用自建 Popup：
    // 贴在工具栏左侧外部，纵向跟随鼠标位置。
    private System.Windows.Controls.Primitives.Popup? _hoverTip;
    private System.Windows.Controls.Border? _hoverTipBorder;
    private System.Windows.Controls.TextBlock? _hoverTipText;
    private System.Windows.Controls.Primitives.Popup? _hotkeyTip;
    private System.Windows.Controls.Border? _hotkeyTipBorder;
    private System.Windows.Controls.TextBlock? _hotkeyTipText;

    private System.Windows.Controls.Primitives.Popup EnsureTip(ref System.Windows.Controls.Primitives.Popup? popup,
                                                             ref System.Windows.Controls.Border? border,
                                                             ref System.Windows.Controls.TextBlock? text)
    {
        if (popup is null)
        {
            text = new System.Windows.Controls.TextBlock
            {
                // 与下拉栏（DesignComboBox）文字一致
                FontSize = 13,
                FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1A, 0x22, 0x33)),
                TextWrapping = System.Windows.TextWrapping.Wrap,
                MaxWidth = 240
            };
            border = new System.Windows.Controls.Border
            {
                // 复用下拉栏背景样式：#FAFCFF 底 / #D5E1F4 边 / 圆角 10
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFA, 0xFC, 0xFF)),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD5, 0xE1, 0xF4)),
                BorderThickness = new System.Windows.Thickness(1),
                CornerRadius = new System.Windows.CornerRadius(10),
                Padding = new System.Windows.Thickness(12, 8, 12, 8),
                Child = text
            };
            popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = this,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Custom,
                StaysOpen = true,
                AllowsTransparency = true,
                Child = border,
                // 回调由 WPF 提供气泡真实尺寸（物理像素）：右边缘贴窗口左边缘外侧，纵向以鼠标居中。
                // 横向以鼠标为中心，纵向贴主界面上边缘外侧（上方优先，空间不足时自动落到下方）。
                CustomPopupPlacementCallback = (popupSize, targetSize, offset) =>
                {
                    var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
                    var mouseX = System.Windows.Input.Mouse.GetPosition(this).X * dpi.DpiScaleX;
                    var x = mouseX - popupSize.Width / 2;
                    // 白色实体底板距窗口边缘还有 12 逻辑像素留白（阴影在更外侧），
                    // 气泡要贴底板的实边而不是阴影外缘。
                    var inset = 12 * dpi.DpiScaleY;
                    // 底板外侧有投影带，气泡微盖住最浓的一段（4px）即可视觉无缝，
                    // 又不至于明显侵入底板。
                    var overlap = 6;
                    return new[]
                    {
                        // 上方：气泡底边压住底板上沿
                        new System.Windows.Controls.Primitives.CustomPopupPlacement(
                            new System.Windows.Point(x, inset - popupSize.Height + overlap),
                            System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
                        // 下方：气泡顶边压住底板下沿（窗口底减去底部留白）
                        new System.Windows.Controls.Primitives.CustomPopupPlacement(
                            new System.Windows.Point(x, targetSize.Height - inset - overlap),
                            System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)
                    };
                }
            };
        }
        return popup;
    }

    /// <summary>把气泡贴到工具栏左边缘外侧，纵向以鼠标位置为中心。</summary>
    private void ShowHoverTip(string text)
    {
        var popup = EnsureTip(ref _hoverTip, ref _hoverTipBorder, ref _hoverTipText);
        if (_hoverTipText is not null) _hoverTipText.Text = text;
        popup.IsOpen = true;
    }

    private System.Windows.FrameworkElement? _tipOwner;

    /// <summary>系统原生 ToolTip 会重复弹在按钮下方，逐个禁用（该附加属性不向子元素继承）。</summary>
    private void DisableNativeToolTips()
    {
        void Walk(System.Windows.DependencyObject node)
        {
            // 与 GetParent 同源的坑：对内容元素/非 Visual 调用视觉树 API 会抛
            // 「不是 Visual 或 Visual3D」，曾导致整个程序退出。
            try
            {
                var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
                for (var i = 0; i < count; i++)
                {
                    var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                    if (child is System.Windows.FrameworkElement fe)
                    {
                        System.Windows.Controls.ToolTipService.SetIsEnabled(fe, false);
                    }
                    Walk(child);
                }
            }
            catch (Exception)
            {
                // 该节点不可遍历就跳过，不影响其他节点
            }
        }
        Walk(this);
    }

    /// <summary>鼠标移动时自己判断落在哪个带提示的按钮上，显示贴边气泡（系统提示已禁用）。</summary>
    private System.Windows.FrameworkElement? _pendingTipHost;
    private DispatcherTimer? _hoverTipDelayTimer;

    /// <summary>鼠标移动时自己判断落在哪个带提示的按钮上；停留 1 秒后才显示气泡（与原生提示一致）。</summary>
    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        // 改键气泡优先，避免两个气泡重叠
        if (_hotkeyTip?.IsOpen == true)
        {
            CancelPendingHoverTip();
            _tipOwner = null;
            if (_hoverTip is not null) _hoverTip.IsOpen = false;
            return;
        }

        // 护栏：左键按住期间不算悬停（拖动工具栏、长按按钮时不应弹气泡）
        if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            CancelPendingHoverTip();
            _tipOwner = null;
            if (_hoverTip is not null) _hoverTip.IsOpen = false;
            return;
        }

        var host = FindTipHost(e.OriginalSource as System.Windows.DependencyObject);
        if (host is null)
        {
            CancelPendingHoverTip();
            _tipOwner = null;
            if (_hoverTip is not null) _hoverTip.IsOpen = false;
            return;
        }
        if (ReferenceEquals(host, _tipOwner) || ReferenceEquals(host, _pendingTipHost))
        {
            return;   // 同一按钮：已显示或已在等待，不重置计时
        }

        // 换了按钮：收起旧气泡，重新开始 1 秒等待
        if (_hoverTip is not null) _hoverTip.IsOpen = false;
        _tipOwner = null;
        StartHoverTipDelay(host);
    }

    private void StartHoverTipDelay(System.Windows.FrameworkElement host)
    {
        CancelPendingHoverTip();
        _pendingTipHost = host;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!ReferenceEquals(_pendingTipHost, host))
            {
                return;
            }
            _pendingTipHost = null;
            // 护栏：计时到点时若左键仍按着（拖动 / 长按），不算悬停、不弹气泡。
            if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            {
                return;
            }
            if (host.ToolTip is string text && !string.IsNullOrWhiteSpace(text))
            {
                _tipOwner = host;
                ShowHoverTip(text);
            }
        };
        timer.Start();
        _hoverTipDelayTimer = timer;
    }

    private void CancelPendingHoverTip()
    {
        _hoverTipDelayTimer?.Stop();
        _hoverTipDelayTimer = null;
        _pendingTipHost = null;
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        CancelPendingHoverTip();
        _tipOwner = null;
        if (_hoverTip is not null) _hoverTip.IsOpen = false;
    }

    private static System.Windows.FrameworkElement? FindTipHost(System.Windows.DependencyObject? el)
    {
        while (el is not null)
        {
            if (el is System.Windows.FrameworkElement fe
                && fe.ToolTip is string text && !string.IsNullOrWhiteSpace(text))
            {
                return fe;
            }
            el = VisualTreeSafe.GetParentSafe(el);
        }
        return null;
    }

    /// <summary>改键流程用独立气泡（与悬停气泡互不干扰），同样贴工具栏左边缘外侧。</summary>
    private void ShowHotkeyTip(string text, int autoCloseMs)
    {
        CloseHotkeyTip();
        var popup = EnsureTip(ref _hotkeyTip, ref _hotkeyTipBorder, ref _hotkeyTipText);
        if (_hotkeyTipText is not null) _hotkeyTipText.Text = text;
        popup.IsOpen = true;

        if (autoCloseMs > 0)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(autoCloseMs) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                CloseHotkeyTip();
            };
            timer.Start();
        }
    }

    private void CloseHotkeyTip()
    {
        if (_hotkeyTip is not null) _hotkeyTip.IsOpen = false;
    }

    /// <summary>等待用户按下功能键，用短轮询读取按键状态。不设超时——由用户主动取消（再点按钮 / Esc）。</summary>
    private Task<string> WaitForNextHotkeyAsync()
    {
        var completion = new TaskCompletionSource<string>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };

        _cancelHotkeyCapture = () =>
        {
            timer.Stop();
            completion.TrySetResult(string.Empty);
        };

        timer.Tick += (_, _) =>
        {
            var combo = HotkeyHook.CapturePressedCombo();
            if (!string.IsNullOrWhiteSpace(combo))
            {
                timer.Stop();
                completion.TrySetResult(combo);
            }
        };
        timer.Start();
        return completion.Task;
    }

    private async void PauseRecording_Click(object sender, RoutedEventArgs e)
    {
        if (!_isPaused)
        {
            // 暂停前把正在敲的那句话封口，免得停止/继续之后它才落进步骤里
            await FinalizePendingTypingAsync();
        }

        _isPaused = !_isPaused;
        RefreshRecordingStatus();
    }

    private async void StopRecording_Click(object sender, RoutedEventArgs e)
    {
        await StopRecordingAsync();
    }

    private async void CaptureTestStep_Click(object sender, RoutedEventArgs e)
    {
        if (!_isRecording)
        {
            EnsureSession();
        }

        var point = GetTestCapturePoint();
        await CaptureStepAsync(point.X, point.Y);
        ShowSessionEditor();
    }

    private async Task StartRecordingAsync()
    {
        await LoadSettingsAsync();
        EnsureSession();
        StopHooks();
        _isRecording = true;
        _isPaused = false;

        try
        {
            _recordingStartedAt = DateTimeOffset.Now;
            _recordingStatusTimer.Start();
            RefreshRecordingStatus();

            _mouseHook = new GlobalMouseHook(ShouldIgnoreClick);
            _mouseHook.ClickCaptured += MouseHook_ClickCaptured;
            _mouseHook.ScrollCaptured += MouseHook_ScrollCaptured;
            _mouseHook.LeftButtonPressed += MouseHook_LeftButtonPressed;
            _mouseHook.LeftButtonReleased += MouseHook_LeftButtonReleased;
            _mouseHook.Start();

            _keyboardHook = new GlobalKeyboardHook(ShouldIgnoreKeyboard);
            _keyboardHook.KeyboardInputCaptured += KeyboardHook_KeyboardInputCaptured;
            _keyboardHook.Start();

            StartNoteHotkeyHook();

            _idleFieldTimer.Start();
            ShowRecordingTray();
            if (!_mainWindowClosed)
            {
                Hide();
            }
        }
        catch (Exception ex)
        {
            // 记录失败原因：这一支会弹窗挡住界面，排查时看不到现场，必须留痕。
            LogHotkeyRace($"启动录制失败：{ex.GetType().Name}: {ex.Message}");
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_start_failure.txt"),
                    $"{DateTimeOffset.Now:O}\n{ex}\n\n");
            }
            catch (Exception)
            {
                // 日志失败不阻塞错误提示
            }

            _isRecording = false;
            _isPaused = false;
            RefreshRecordingStatus();
            HideRecordingTray();
            if (!_mainWindowClosed)
            {
                Show();
            }
            WinForms.MessageBox.Show($"无法开始录制：\n{ex.Message}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
            return;
        }

        await Task.CompletedTask;
    }

    /// <summary>
    /// 点击是否落在本程序自己的窗口上（工具栏、步骤查看器、录制存档、通知等）。
    ///
    /// 历史缺陷：这里曾写死 `return false`，于是**录制期间操作自己的界面也会被记成步骤**
    /// （实测一条 89 步的记录里大半是「滚动（在"步骤查看器"上）」）。
    /// 判定方式：取点下窗口所属进程，与本进程一致即忽略。
    /// 两个 API 都是微秒级，可在低级鼠标钩子回调里安全调用。
    /// </summary>
    private bool ShouldIgnoreClick(int x, int y)
    {
        try
        {
            var hwnd = WindowFromPointNative(new System.Drawing.Point(x, y));
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            GetWindowThreadProcessId(hwnd, out var processId);
            return processId == (uint)Environment.ProcessId;
        }
        catch (Exception)
        {
            return false;

        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr WindowFromPointNative([System.Runtime.InteropServices.In] System.Drawing.Point point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// <summary>滚轮事件先累积，600 毫秒无新事件才合并成一条步骤（否则滚一下会生成几十条）。</summary>
    private void MouseHook_ScrollCaptured(object? sender, ScrollCapturedEventArgs e)
    {
        if (!_isRecording || _isPaused)
        {
            return;
        }

        if (_lastClickStep is not null)
        {
            _gestureHadScroll = true;   // 处于"按住"期间发生了滚动 → 判定为滚选，不计长按
        }

        _lastScrollModifiers = e.Modifiers;
        _scrollAggregator.Add(e.Delta, e.IsHorizontal);
        _lastScrollX = e.X;
        _lastScrollY = e.Y;

        _scrollFlushTimer ??= CreateScrollFlushTimer();
        _scrollFlushTimer.Stop();   // 每次新事件都把静默窗口往后推
        _scrollFlushTimer.Start();
    }

    private DispatcherTimer CreateScrollFlushTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var summary = _scrollAggregator.Flush();
            if (summary is null || !_isRecording || _isPaused)
            {
                return;
            }

            var x = _lastScrollX;
            var y = _lastScrollY;
            _ = Dispatcher.InvokeAsync(async () => await CaptureStepAsync(
                x, y, null, StepActionType.Scroll, "Wheel", 1, null, step =>
                {
                    step.ScrollDirection = summary.Direction;
                    step.ScrollTicks = summary.Ticks;
                    if (_lastScrollModifiers is { Length: > 0 } scrollModifiers)
                    {
                        step.Modifiers = scrollModifiers;
                    }
                }));
        };
        return timer;
    }

    /// <summary>
    /// 左键按下：记录手势起点（不受双击判定窗口延迟）。
    /// </summary>
    private void MouseHook_LeftButtonPressed(object? sender, (int X, int Y) e)
    {
        if (!_isRecording || _isPaused)
        {
            return;
        }

        _gestureModifiers = GlobalMouseHook.CurrentModifiers;
        _clickDownAt = DateTime.UtcNow;
        _clickDownX = e.X;
        _clickDownY = e.Y;
        _gestureHadScroll = false;
        _skipNextRelease = false;
    }

    /// <summary>
    /// 左键松开：给本次手势定型。
    /// - 无中间动作 + 短（&lt;0.4 秒）→ 保持「点击」
    /// - 无中间动作 + 长（≥0.4 秒）→ 改写为「按住 X 秒」
    /// - 有移动或滚轮 → 改写按下段为「拖拽·按下」，并补一条「松开」段
    /// 移动判定只比较起点与终点距离，不监听移动事件（避免高频事件影响性能）。
    /// </summary>
    /// <summary>
    /// 左键松开：**只做轻量投递，实际定型在界面线程执行**。
    ///
    /// 关键教训：低级鼠标钩子回调必须立即返回（系统有 LowLevelHooksTimeout）。
    /// 原先这里同步调用 RefreshStepViews()（编辑器 Items.Refresh()），
    /// 列表一大就阻塞数百毫秒 ⇒ 系统挂起所有鼠标输入，表现为
    /// 「所有程序的点击/拖动全失效，但快捷键正常，点一下任务栏才恢复」。
    /// </summary>
    private void MouseHook_LeftButtonReleased(object? sender, (int X, int Y) e)
    {
        if (!_isRecording || _isPaused || _skipNextRelease)
        {
            _skipNextRelease = false;
            return;
        }

        var x = e.X;
        var y = e.Y;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ApplyGestureOnRelease(x, y)));
    }

    /// <summary>
    /// 给本次手势定型（在界面线程执行）：
    /// 无中间动作 + 短（&lt;0.4 秒）→ 保持「点击」；+ 长 → 改写为「按住 X 秒」；
    /// 有移动或滚轮 → 改写按下段为「拖拽·按下」并补一条「松开」段。
    /// </summary>
    private void ApplyGestureOnRelease(int x, int y)
    {
        if (!_isRecording || _isPaused)
        {
            return;
        }

        var step = _lastClickStep;
        _lastClickStep = null;
        if (step is null)
        {
            return;   // 短点击：步骤尚未创建（0.5 秒后才会生成），无需改写
        }

        // 只改写"同一次按下"产生的步骤（坐标须与按下点一致）
        if (step.ClickX != _clickDownX || step.ClickY != _clickDownY)
        {
            return;
        }

        var durationMs = (int)(DateTime.UtcNow - _clickDownAt).TotalMilliseconds;
        var moved = Math.Abs(x - _clickDownX) > GestureMoveThresholdPx
                    || Math.Abs(y - _clickDownY) > GestureMoveThresholdPx;

        if (_gestureHadScroll || moved)
        {
            step.ActionType = StepActionType.DragStart;
            if (_gestureModifiers is { Length: > 0 } gestureModifiers)
            {
                step.Modifiers = gestureModifiers;
            }
            RebuildTitle(step);
            RefreshStepViews();
            var mods = step.Modifiers;
            _ = Dispatcher.InvokeAsync(async () =>
            {
                await CaptureStepAsync(x, y, null, StepActionType.DragEnd, "Left", 1, null,
                    mods is null ? null : st => st.Modifiers = mods);
                await SaveSessionAsync(showMessage: false);
            });
            return;
        }

        if (durationMs >= LongPressThresholdMs)
        {
            step.HoldDurationMs = durationMs;
            RebuildTitle(step);
            RefreshStepViews();
            _ = SaveSessionAsync(showMessage: false);
        }
    }

    private const int GestureMoveThresholdPx = 8;
    private const int LongPressThresholdMs = 400;

    private void RebuildTitle(RecordedStep step)
    {
        var title = _titleGenerator.GenerateWithReason(step);
        step.GeneratedTitle = title.Title;
        step.GeneratedTitleReason = title.Reason;
        step.UserTitle = step.GeneratedTitle;
    }

    private void MouseHook_ClickCaptured(object? sender, ClickCapturedEventArgs e)
    {
        if (!_isRecording || _isPaused)
        {
            return;
        }

        if (e.ActionType == StepActionType.DoubleClick)
        {
            // 双击不是"按住"：清掉待改写步骤，并跳过紧随其后的松开定型。
            _lastClickStep = null;
            _skipNextRelease = true;
        }

        Dispatcher.BeginInvoke(async () => await HandleCapturedClickAsync(e.X, e.Y, e.ActionType, e.MouseButton, e.ClickCount, e.DoubleClickDetectionReason, e.Modifiers));
    }

    private void KeyboardHook_KeyboardInputCaptured(object? sender, KeyboardInputEventArgs e)
    {
        if (!_isRecording || _isPaused || _screenshotCaptureTargetStep is not null)
        {
            return;
        }

        Dispatcher.BeginInvoke(async () => await HandleKeyboardInputAsync(e));
    }

    private async Task HandleCapturedClickAsync(
        int x,
        int y,
        StepActionType actionType,
        string mouseButton,
        int clickCount,
        string? doubleClickDetectionReason,
        string? modifiers = null)
    {
        var openStepsHandles = GetOpenStepsWindowHandles();
        var immediateTarget = _clickTargetClassifier.ClassifyPoint(x, y, openStepsHandles);

        if (immediateTarget.Classification is ClickClassification.OpenStepsWindow or ClickClassification.TaskbarOrShell)
        {
            return;
        }

        // 记住这个点：用户"点进输入框再打字"是最常见路径，后面读文字要靠它兜底
        _lastClickScreenX = x;
        _lastClickScreenY = y;

        // 顺手把"这个输入框现在有什么"读下来当基线（此刻还在焦点上，读得到）
        _ = RefreshFieldBaselineAsync();

        await Task.Delay(ActivationSettleDelayMs);
        if (!_isRecording || _isPaused)
        {
            return;
        }

        openStepsHandles = GetOpenStepsWindowHandles();
        var foregroundAfterDelay = _activeWindowService.GetForegroundWindowHandle();
        var foregroundTarget = _clickTargetClassifier.ClassifyWindow(foregroundAfterDelay, openStepsHandles);
        var resolution = _captureTargetResolver.Resolve(immediateTarget, foregroundTarget);
        if (!resolution.ShouldRecord)
        {
            return;
        }

        if (_screenshotCaptureTargetStep is { } targetStep)
        {
            await CaptureScreenshotForExistingStepAsync(targetStep, x, y, resolution);
            return;
        }

        var created = await CaptureStepAsync(
            x, y, resolution, actionType, mouseButton, clickCount, doubleClickDetectionReason,
            modifiers is null ? null : step => step.Modifiers = modifiers);
        if (created is not null && actionType == StepActionType.Click)
        {
            // 留待松开时定型：短点击保持原样；长按 / 拖拽会在这里被改写。
            _lastClickStep = created;
        }
    }

    private async Task<RecordedStep?> CaptureStepAsync(
        int x,
        int y,
        CaptureTargetResolution? resolution = null,
        StepActionType actionType = StepActionType.Click,
        string mouseButton = "Left",
        int clickCount = 1,
        string? doubleClickDetectionReason = null,
        Action<RecordedStep>? fillStep = null)
    {
        if (!await _captureLock.WaitAsync(0))
        {
            return null;
        }

        try
        {
            EnsureSession();
            var step = new RecordedStep
            {
                Index = Steps.Count + 1,
                ActionType = actionType,
                MouseButton = mouseButton,
                ClickCount = clickCount,
                DoubleClickDetectionReason = doubleClickDetectionReason,
                ClickX = x,
                ClickY = y,
                VirtualScreenBounds = GetVirtualScreenBounds(),
                ProcessDpiAwareness = _dpiAwarenessService.GetCurrentThreadAwareness()
            };

            try
            {
                ApplyActiveWindowMetadata(step, resolution?.TargetHwnd ?? IntPtr.Zero, x, y);
            }
            catch (Exception ex)
            {
                step.CaptureError = AppendError(step.CaptureError, $"窗口信息读取失败：{ex.Message}");
            }

            try
            {
                // 滚轮不做词级精修：它只需要「在哪个区域滚动」，精修会把整句标题切成单字。
                var element = _uiAutomationService.GetElementAt(x, y, preferPreciseText: actionType != StepActionType.Scroll);
                step.UiAutomationSucceeded = element.Quality != UiAutomationQuality.UiAutomationFailed;
                step.UiAutomationQuality = element.Quality;
                step.UsefulElementFound = element.UsefulElementFound;
                step.RawElementDebug = element.RawElementDebug;
                step.ParentChainDebug = element.ParentChainDebug;
                step.CandidateElementsDebug = element.CandidateElementsDebug;
                if (element is not null)
                {
                    step.ElementName = element.Name;
                    step.AutomationId = element.AutomationId;
                    step.ControlType = element.ControlType;
                    step.ClassName = element.ClassName;
                    step.ElementBounds = element.Bounds;
                step.ParentElementName = element.ParentName;
                    step.InputTargetName = element.IsEditable && element.UsefulElementFound ? element.Name : null;
                    step.InputTargetControlType = element.ControlType;
                    step.IsSensitiveInput = element.IsPassword;
                }
            }
            catch (Exception ex)
            {
                step.CaptureError = AppendError(step.CaptureError, $"界面元素识别失败：{ex.Message}");
            }

            fillStep?.Invoke(step);

            var title = _titleGenerator.GenerateWithReason(step);
            step.GeneratedTitle = title.Title;
            step.GeneratedTitleReason = title.Reason;
            step.UserTitle = step.GeneratedTitle;

            try
            {
                var screenshot = await _screenshotService.CaptureAsync(GetSessionImagesDirectory(), step.Index, x, y, ScreenshotMode, resolution?.TargetHwnd ?? IntPtr.Zero);
                ApplyScreenshotResult(step, screenshot);
                step.ScreenshotCaptured = true;
            }
            catch (Exception ex)
            {
                step.ScreenshotCaptured = false;
                step.CaptureError = AppendError(step.CaptureError, $"截图失败：{ex.Message}");
            }

            Steps.Add(step);
            RenumberSteps();
            RefreshRecordingStatus();
            UpdateSessionSummary();
            return step;
        }
        finally
        {
            _captureLock.Release();
        }
    }

    private async Task HandleKeyboardInputAsync(KeyboardInputEventArgs input)
    {
        if (!_isRecording || _isPaused || ShouldIgnoreKeyboard())
        {
            return;
        }

        // 开关类按键（开录热键 / 注释键）不该入册，**必须在 Text 分支之前拦**：
        // 可打印字符当热键时，钩子给过来的是 Text 事件（KeyName 是 "Text"，不是 "`"），
        // 靠 IsHotkeyEvent 比字符串永远匹配不上 ⇒ 反引号会被当成"输入了一个字符"记进缓冲。
        // 这里按虚拟键码判定，与用户的键盘布局/输入法状态无关。
        if (IsHotkeyVirtualKey(input))
        {
            return;
        }

        if (input.Kind == KeyboardInputKind.Text)
        {
            AddTextKeyToPendingStep(input);
            return;
        }

        // 录制的开始/停止热键本身不该入册：它只是操作本程序的开关，
        // 却被键盘钩子当成普通按键记了一步（实测每次用 F9 停止都会多一条「按下 F9」）。
        if (IsHotkeyEvent(input, _settings.Hotkey) || IsHotkeyEvent(input, _settings.NoteHotkey))
        {
            return;
        }

        // ── 退格：正在打字的这一段里，退格是在改这句话，不该拆段、也不该单独记一步 ──
        // 用户实测：中文打字时用退格删候选/拼音，一段话被切成好几段「输入 “拼音”」+「按下 Backspace」。
        // 只有"删的是这段话之前就存在的文字"才按老规矩断句+记步。
        if (string.Equals(input.KeyName, "Backspace", StringComparison.OrdinalIgnoreCase)
            && _pendingTypingStep is not null
            && !await DeletedPreBurstTextAsync())
        {
            TrimPendingTypingBuffer();
            return;
        }

        if (string.Equals(input.KeyName, "Enter", StringComparison.OrdinalIgnoreCase)
            && ImeComposition.IsComposing())
        {
            // 这个回车是"把候选字上屏"，不是用户按了回车提交：留给后面的封口去收
            return;
        }

        await FinalizePendingTypingAsync();

        var actionType = input.Kind == KeyboardInputKind.Shortcut ? StepActionType.Shortcut : StepActionType.SpecialKey;
        var step = CreateKeyboardActionStep(actionType, input.KeyName, input.ShortcutName);
        Steps.Add(step);
        RenumberSteps();
        RefreshRecordingStatus();
        UpdateSessionSummary();
        await RefreshKeyboardActionScreenshotAsync(step);
    }

    private void AddTextKeyToPendingStep(KeyboardInputEventArgs input)
    {
        var isNewTypingRun = _pendingTypingStep is null;
        var step = _pendingTypingStep ?? CreateOrUpdateTextEntryStep();
        _pendingTypingStep = step;
        if (isNewTypingRun)
        {
            _pendingTypingKeyCount = step.KeyCount ?? 0;
            _typingBuffer.Clear();
            _typingScreenshotTaken = false;
            _observedFieldText = null;
            // 段前文本优先级：刚刚空闲时读到的框内文字 > 点进来时读到的基线 > 现读一次
            var idleFresh = (DateTimeOffset.Now - _idleFieldTextAt).TotalSeconds < 6;
            _typingBeforeText = idleFresh
                ? _idleFieldText ?? string.Empty
                : _fieldBaselineText;
            _baselineTrusted = _typingBeforeText is not null;
            _typingBeforeRead = _typingBeforeText is not null ? null : CaptureBeforeTextAsync();
            _fieldObserverTimer.Start();
        }

        _pendingTypingKeyCount++;
        if (input.Character is { } character && !char.IsControl(character))
        {
            _typingBuffer.Append(character);
        }

        step.KeyboardInputDetected = true;
        step.KeyCount = step.IsSensitiveInput ? null : _pendingTypingKeyCount;

        // 敲字过程中先用按键缓冲显示（英文/占位符与最终结果一致；中文输入法会在封口时被纠正成上屏文字）
        if (_typingBuffer.Length > 0)
        {
            step.InputText = _typingBuffer.ToString();
            step.TypedCharactersStored = true;
        }

        var title = _titleGenerator.GenerateWithReason(step);
        step.GeneratedTitle = title.Title;
        step.GeneratedTitleReason = title.Reason;
        step.UserTitle = step.GeneratedTitle;

        RefreshStepViews();
        if (!_typingScreenshotTaken)
        {
            _typingTimer.Stop();
            _typingTimer.Start();
        }
    }

    private static bool IsHotkeyEvent(KeyboardInputEventArgs input, string? hotkey)
    {
        return !string.IsNullOrWhiteSpace(hotkey)
            && (string.Equals(input.KeyName, hotkey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(input.ShortcutName, hotkey, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 这个按键是不是"本程序自己的开关键"（开录热键 / 注释键），按虚拟键码判断。
    /// 为什么需要它：可打印字符当热键时，钩子上报的是 Text 事件，KeyName 只有 "Text"，
    /// 用 <see cref="IsHotkeyEvent"/> 比字符串永远拦不住 ⇒ 反引号会被当成输入内容记进步骤。
    /// </summary>
    private bool IsHotkeyVirtualKey(KeyboardInputEventArgs input)
    {
        if (input.VkCode <= 0)
        {
            return false;
        }

        var note = string.IsNullOrWhiteSpace(_settings.NoteHotkey) ? "`" : _settings.NoteHotkey.Trim();
        var noteVk = HotkeyHook.ParseVirtualKey(note);
        if (noteVk is not null && input.VkCode == noteVk)
        {
            return true;
        }

        var mainVk = HotkeyHook.ParseVirtualKey(_settings.Hotkey);
        return mainVk is not null && input.VkCode == mainVk;
    }

    private RecordedStep CreateOrUpdateTextEntryStep()
    {
        var previous = Steps.LastOrDefault();
        if (previous is not null && previous.ActionType == StepActionType.TextEntry)
        {
            ApplyFocusedInputTarget(previous);
            return previous;
        }

        var step = CreateKeyboardActionStep(StepActionType.TextEntry, null, null);
        Steps.Add(step);
        RenumberSteps();
        RefreshRecordingStatus();
        return step;
    }

    private void ApplyFocusedInputTarget(RecordedStep step)
    {
        if (step.IsSensitiveInput)
        {
            return;
        }

        try
        {
            var focused = _uiAutomationService.GetFocusedElement();
            if (focused.IsEditable || focused.IsPassword)
            {
                step.InputTargetName = focused.UsefulElementFound ? focused.Name : step.InputTargetName;
                step.InputTargetControlType = focused.ControlType;
                step.IsSensitiveInput = focused.IsPassword;
                step.ElementName = focused.Name;
                step.AutomationId = focused.AutomationId;
                step.ControlType = focused.ControlType;
                step.ClassName = focused.ClassName;
                step.ElementBounds = focused.Bounds;
                step.UiAutomationSucceeded = focused.Quality != UiAutomationQuality.UiAutomationFailed;
                step.UiAutomationQuality = focused.Quality;
                step.UsefulElementFound = focused.UsefulElementFound;
                step.RawElementDebug = AppendDebug(step.RawElementDebug, "Focused element:", focused.RawElementDebug);
                step.ParentChainDebug = AppendDebug(step.ParentChainDebug, "Focused parent chain:", focused.ParentChainDebug);
            }
        }
        catch (Exception ex)
        {
            step.CaptureError = AppendError(step.CaptureError, $"Focused 界面元素识别失败：{ex.Message}");
        }
    }

    private RecordedStep CreateKeyboardActionStep(StepActionType actionType, string? specialKeyName, string? shortcutName)
    {
        var previous = Steps.LastOrDefault();
        var step = new RecordedStep
        {
            Index = Steps.Count + 1,
            ActionType = actionType,
            KeyboardInputDetected = true,
            KeyCount = actionType == StepActionType.TextEntry ? 0 : 1,
            SpecialKeyName = specialKeyName,
            ShortcutName = shortcutName,
            TypedCharactersStored = false,
            ScreenshotPath = previous?.ScreenshotPath,
            ScreenshotCaptured = previous?.ScreenshotCaptured == true,
            ClickX = previous?.ClickX ?? 0,
            ClickY = previous?.ClickY ?? 0,
            VirtualScreenBounds = GetVirtualScreenBounds(),
            ProcessDpiAwareness = _dpiAwarenessService.GetCurrentThreadAwareness(),
            WindowTitle = previous?.WindowTitle,
            ProcessName = previous?.ProcessName,
            ExecutablePath = previous?.ExecutablePath,
            WindowBounds = previous?.WindowBounds,
            InputTargetName = previous?.InputTargetName,
            InputTargetControlType = previous?.InputTargetControlType,
            IsSensitiveInput = previous?.IsSensitiveInput == true
        };

        if (actionType == StepActionType.TextEntry)
        {
            ApplyFocusedInputTarget(step);
        }

        try
        {
            var activeWindow = _activeWindowService.Capture();
            step.ActiveWindowHandle = activeWindow.Handle;
            step.WindowTitle = activeWindow.Title ?? step.WindowTitle;
            step.ProcessName = activeWindow.ProcessName ?? step.ProcessName;
            step.ExecutablePath = activeWindow.ExecutablePath ?? step.ExecutablePath;
            step.WindowBounds = activeWindow.Bounds ?? step.WindowBounds;
        }
        catch (Exception ex)
        {
            step.CaptureError = AppendError(step.CaptureError, $"窗口信息读取失败：{ex.Message}");
        }

        var title = _titleGenerator.GenerateWithReason(step);
        step.GeneratedTitle = title.Title;
        step.GeneratedTitleReason = title.Reason;
        step.UserTitle = step.GeneratedTitle;
        return step;
    }

    private async Task RefreshKeyboardActionScreenshotAsync(RecordedStep step)
    {
        await Task.Delay(250);
        ApplyFocusedInputTarget(step);
        await RefreshStepScreenshotAsync(step, "key", ScreenshotMarker.Keyboard);
        RefreshStepViews();
        UpdateSessionSummary();
    }

    private async Task RefreshStepScreenshotAsync(RecordedStep step, string suffix, ScreenshotMarker marker)
    {
        if (step.IsSensitiveInput)
        {
            return;
        }

        var captureX = step.ClickX;
        var captureY = step.ClickY;
        if (step.ElementBounds is { } bounds)
        {
            captureX = bounds.X + bounds.Width / 2;
            captureY = bounds.Y + bounds.Height / 2;
        }

        // 键盘动作：蓝圈要标"鼠标此刻真实停在哪"，因此用光标实际坐标而不是元素中心。
        if (marker == ScreenshotMarker.Keyboard)
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            captureX = cursor.X;
            captureY = cursor.Y;
        }

        try
        {
            var screenshot = await _screenshotService.CaptureAsync(GetSessionImagesDirectory(), $"step-{step.Index:000}-{suffix}.png", captureX, captureY, ScreenshotMode, marker);
            ApplyScreenshotResult(step, screenshot);
            step.ScreenshotCaptured = true;
        }
        catch (Exception ex)
        {
            step.ScreenshotCaptured = false;
            step.CaptureError = AppendError(step.CaptureError, $"键盘操作截图失败：{ex.Message}");
        }
    }

    /// <summary>敲字停顿后先补一张截图（封口由回车/退格/换动作触发，不靠停顿）。</summary>
    private async Task CapturePendingTypingScreenshotAsync()
    {
        _typingTimer.Stop();
        if (_pendingTypingStep is not { } step || _typingScreenshotTaken)
        {
            return;
        }

        _typingScreenshotTaken = true;
        await RefreshStepScreenshotAsync(step, "text", ScreenshotMarker.Keyboard);
    }

    private async Task FinalizePendingTypingAsync()
    {
        _typingTimer.Stop();
        if (_pendingTypingStep is { } step)
        {
            var typed = await ResolveTypedTextAsync();
            if (typed is not null)
            {
                step.InputText = string.IsNullOrWhiteSpace(typed) ? null : typed;
                step.TypedCharactersStored = !string.IsNullOrWhiteSpace(typed);
            }

            // 封口时重算标题：中文输入法下"输入 nihao"要变成"输入“你好”"。
            var title = _titleGenerator.GenerateWithReason(step);
            step.GeneratedTitle = title.Title;
            step.GeneratedTitleReason = title.Reason;
            step.UserTitle = step.GeneratedTitle;

            if (!_typingScreenshotTaken)
            {
                _typingScreenshotTaken = true;
                await RefreshStepScreenshotAsync(step, "text", ScreenshotMarker.Keyboard);
            }
        }

        _pendingTypingStep = null;
        _pendingTypingKeyCount = 0;
        _typingBuffer.Clear();
        _typingBeforeRead = null;
        _typingScreenshotTaken = false;
        _fieldObserverTimer.Stop();
        if (!string.IsNullOrEmpty(_observedFieldText))
        {
            _fieldBaselineText = _observedFieldText;
        }

        RefreshStepViews();
    }

    /// <summary>
    /// 得出这一段"真正上屏的文字"。
    /// ① 英文/数字直接敲 ⇒ 按键缓冲最准（读控件文本时字已上屏，diff 会少掉开头几个字）；
    /// ② 含中文等非 ASCII（输入法上屏）⇒ 用「输入前 / 输入后」控件全文的差异，这才是真正的上屏文字；
    /// ③ 读不到控件文本（自绘界面、游戏）⇒ 退回按键缓冲。
    /// </summary>
    private async Task<string?> ResolveTypedTextAsync()
    {
        var buffer = _typingBuffer.ToString();

        // 段前基线优先（点进来/空闲时读到的），没有才用"段开始时那次异步读取"的快照；
        // 异步读若还没完成就不再等——封口要快，不能让回车/热键卡住。
        string? before = _typingBeforeText;
        if (before is null && _typingBeforeRead is { IsCompleted: true })
        {
            try
            {
                before = _typingBeforeRead.Result;
            }
            catch (Exception)
            {
                before = null;
            }
        }

        var afterRead = await ReadFocusedTextAsync(1200).ConfigureAwait(true);
        var after = TypedTextDiff.NormalizeField(afterRead.IsField ? afterRead.Text : _observedFieldText);
        before = TypedTextDiff.NormalizeField(before);
        var diff = TypedTextDiff.ExtractInserted(before, after);
        LogTyped($"before={(before is null ? "null" : before.Length.ToString())}/{Short(before)} " +
                 $"readField={afterRead.IsField} after={(after is null ? "null" : after.Length.ToString())}/{Short(after)} " +
                 $"observed={(_observedFieldText is null ? "null" : _observedFieldText.Length.ToString())} " +
                 $"buffer={buffer.Length} diff={(diff is null ? "null" : diff.Length.ToString())} " +
                 $"diffHead={Short(diff)} bufferHead={Short(buffer)}");

        // 段前文本读得到、这次却没 diff 出东西：多半是输入法刚上屏还没落进控件，等一拍再读。
        if (string.IsNullOrEmpty(diff) && before is not null)
        {
            await Task.Delay(220).ConfigureAwait(true);
            var retryRead = await ReadFocusedTextAsync(1200).ConfigureAwait(true);
            var retry = retryRead.IsField ? retryRead.Text : _observedFieldText;
            diff = TypedTextDiff.ExtractInserted(before, retry) ?? diff;
        }

        // 基线没读到就别做 diff：否则会把"已经打上去的前半句"当成段前内容切掉
        // （实测：长句只记到「狂魔」两个字）。
        if (!_baselineTrusted
            && !string.IsNullOrEmpty(after)
            && ContainsNonAscii(after)
            && !ContainsNonAscii(buffer)
            && !TypedTextDiff.IsPlaceholder(after))
        {
            LogTyped("基线不可靠 → 以框内全文为准");
            return after.Trim();
        }

        if (!string.IsNullOrEmpty(diff) && (buffer.Length == 0 || ContainsNonAscii(diff)))
        {
            LogTyped("选择 diff");
            return diff.Trim();
        }

        // diff 为空但输入框里已经有中文、而按键缓冲里没有中文：
        // 说明"段前读数"没赶上（Chromium 读一次要一秒多），框里这些中文就是刚打上去的。
        if (!string.IsNullOrEmpty(after)
            && ContainsNonAscii(after)
            && !ContainsNonAscii(buffer)
            && !TypedTextDiff.IsPlaceholder(after))
        {
            LogTyped("选择 输入框全文");
            return after.Trim();
        }

        if (buffer.Length > 0)
        {
            LogTyped("选择 buffer");
            return buffer.Trim();
        }

        LogTyped("选择 diff 兜底");
        return string.IsNullOrEmpty(diff) ? null : diff.Trim();
    }

    private static string Short(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "-";
        }

        var head = value.Length <= 20 ? value : value[..20];
        return head.Replace("\n", " ").Replace("\r", " ");
    }

    private static bool ContainsNonAscii(string value)
    {
        foreach (var character in value)
        {
            if (character > 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>读段前全文并缓存一份（退格判断要用"段前长什么样"）。</summary>
    private async Task<string?> CaptureBeforeTextAsync()
    {
        var read = await ReadFocusedTextAsync().ConfigureAwait(true);
        // 只认"输入框里的字"：页面正文（浏览器整页文本）拿来 diff 只会得到垃圾
        _typingBeforeText = read.IsField ? read.Text : null;
        return _typingBeforeText;
    }

    /// <summary>
    /// 这次退格是不是删到了"这一段开始之前就存在"的文字（比如删掉上一句留下的内容）。
    /// 是 ⇒ 按"真实编辑"断句并记一步；否 ⇒ 只当作在改当前这句话。
    /// 读不到控件文本时一律按"改当前这句话"处理 —— 用户口径：宁可少记一步，也不要拆段。
    /// </summary>
    private async Task<bool> DeletedPreBurstTextAsync()
    {
        var before = _typingBeforeText;
        if (before is null)
        {
            return false;
        }

        var afterRead = await ReadFocusedTextAsync().ConfigureAwait(true);
        var after = afterRead.IsField ? afterRead.Text : null;
        if (after is null)
        {
            return false;
        }

        return TypedTextDiff.Normalize(after).Length < TypedTextDiff.Normalize(before).Length;
    }

    /// <summary>退格时把当前这段的缓冲内容去掉一个字，标题跟着更新。</summary>
    private void TrimPendingTypingBuffer()
    {
        if (_pendingTypingStep is not { } step)
        {
            return;
        }

        if (_typingBuffer.Length == 0)
        {
            return;
        }

        _typingBuffer.Length--;
        if (_typingBuffer.Length > 0)
        {
            step.InputText = _typingBuffer.ToString();
            step.TypedCharactersStored = true;
            var title = _titleGenerator.GenerateWithReason(step);
            step.GeneratedTitle = title.Title;
            step.GeneratedTitleReason = title.Reason;
            step.UserTitle = step.GeneratedTitle;
            RefreshStepViews();
        }
    }

    private static void LogTyped(string message)
    {
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_typed.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}\n");
        }
        catch (Exception)
        {
            // 日志失败不影响功能
        }
    }

    /// <summary>读文本的结果：Text＝读到的内容；IsField＝这段内容是不是"输入框里的字"（页面正文不算）。</summary>
    private readonly record struct FocusedTextRead(string? Text, bool IsField);

    /// <summary>读焦点控件全文（UIA）。超时上限可选：敲字途中要快，封口时可以多等一点。</summary>
    private async Task<FocusedTextRead> ReadFocusedTextAsync(int timeoutMs = 300)
    {
        var fallbackX = _lastClickScreenX;
        var fallbackY = _lastClickScreenY;
        try
        {
            var read = Task.Run(() =>
            {
                var text = _uiAutomationService.TryGetFocusedText(fallbackX, fallbackY, out var isField);
                return new FocusedTextRead(text, isField);
            });

            var finished = await Task.WhenAny(read, Task.Delay(timeoutMs)).ConfigureAwait(true);
            return finished == read ? await read.ConfigureAwait(true) : default;
        }
        catch (Exception)
        {
            return default;
        }
    }

    /// <summary>没在打字时看一眼输入框，把"此刻框里有什么"记成下一段的基线。</summary>
    private async Task PollIdleFieldTextAsync()
    {
        if (!_isRecording || _isPaused || _pendingTypingStep is not null || _idlePollInFlight)
        {
            return;
        }

        _idlePollInFlight = true;
        try
        {
            var read = await ReadFocusedTextAsync(500).ConfigureAwait(true);
            if (read.IsField)
            {
                _idleFieldText = TypedTextDiff.NormalizeField(read.Text) ?? string.Empty;
                _idleFieldTextAt = DateTimeOffset.Now;
            }
        }
        finally
        {
            _idlePollInFlight = false;
        }
    }

    /// <summary>点进输入框时读一次"框里已有的内容"，作为这一段输入的基线。</summary>
    private async Task RefreshFieldBaselineAsync()
    {
        if (_fieldBaselinePending)
        {
            return;
        }

        _fieldBaselinePending = true;
        try
        {
            var read = await ReadFocusedTextAsync(800).ConfigureAwait(true);
            if (read.IsField)
            {
                _fieldBaselineText = read.Text;
            }
        }
        finally
        {
            _fieldBaselinePending = false;
        }
    }

    /// <summary>打字过程中每 450ms 偷看一眼输入框：失焦之后就再也读不到了。</summary>
    private async Task ObserveFieldTextAsync()
    {
        _fieldObserverTimer.Stop();
        if (_pendingTypingStep is null || _fieldObserveInFlight)
        {
            return;
        }

        _fieldObserveInFlight = true;
        try
        {
            var read = await ReadFocusedTextAsync(600).ConfigureAwait(true);
            if (read.IsField && read.Text is not null)
            {
                _observedFieldText = read.Text;
            }
        }
        finally
        {
            _fieldObserveInFlight = false;
            if (_pendingTypingStep is not null)
            {
                _fieldObserverTimer.Start();
            }
        }
    }

    // ────────── 注释热键（F8）：暂停录制 → 置顶输入框 → 写进最近一步的注释 → 继续 ──────────

    private void StartNoteHotkeyHook()
    {
        var combo = string.IsNullOrWhiteSpace(_settings.NoteHotkey) ? "`" : _settings.NoteHotkey.Trim();
        try
        {
            _noteHotkeyHook = new HotkeyHook
            {
                Hotkey = combo,
                // 可打印字符当注释键时（默认的反引号 `，键帽常印「·」），录制期间直接"独占"它：
                // 按虚拟键码吞掉每一次按下，不区分修饰键、也不放过长按重复——
                // 否则目标程序里会时不时多出一个 ` 或 ·（用户实测反馈的漏字）。
                InterceptVirtualKey = HotkeyHook.ParseVirtualKey(combo),
            };

            // 只在"正在录制、且没在写注释、也没在改键"时独占；
            // 写注释时暂停录制（_isPaused），用户要在注释框里正常打反引号，不能被吞。
            _noteHotkeyHook.InterceptGate = () => _isRecording && !_isPaused && _noteWindow is null && !_capturingHotkey;
            _noteHotkeyHook.HotkeyPressed += NoteHotkey_HotkeyPressed;
            _noteHotkeyHook.Start();
        }
        catch (Exception)
        {
            // 装不上不影响录制主流程
            _noteHotkeyHook?.Dispose();
            _noteHotkeyHook = null;
        }
    }

    private static void LogNote(string message)
    {
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_note.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}\n");
        }
        catch (Exception)
        {
            // 日志失败不影响功能
        }
    }

    private void NoteHotkey_HotkeyPressed(object? sender, string combo)
    {
        if (!_isRecording || _isPaused || _capturingHotkey || _noteWindow is not null)
        {
            return;
        }

        _ = Dispatcher.InvokeAsync(async () => await ShowStepNoteAsync());
    }

    private async Task ShowStepNoteAsync()
    {
        if (!_isRecording || _isPaused || _noteWindow is not null || Steps.Count == 0)
        {
            return;
        }

        // 注释是写给"用户此刻看到的那一步"的：先记住目标，再把正在敲的这半句封口
        // （封口只会改写这一步的标题，不会换掉对象）。
        var target = Steps.LastOrDefault();
        if (target is null)
        {
            return;
        }

        LogNote($"F8 触发：目标=第 {target.Index} 步，待封口={_pendingTypingStep is not null}");
        await FinalizePendingTypingAsync();

        var previousForeground = NativeMethodsForApp.GetForegroundWindow();
        _isPaused = true;   // 写注释期间的按键不属于被录制的操作
        RefreshRecordingStatus();

        var window = new StepNoteWindow(target.Index, target.DisplayTitle, target.UserDescription);
        _noteWindow = window;
        window.Closed += (_, _) =>
        {
            _noteWindow = null;
            _noteWindowHandle = IntPtr.Zero;

            LogNote($"注释框关闭：已保存={window.Saved} 文本长度={(window.NoteText ?? string.Empty).Length}");
            if (window.Saved)
            {
                target.UserDescription = window.NoteText;
                RefreshStepViews();
                _ = SaveSessionAsync(showMessage: false);
            }

            _isPaused = false;
            RefreshRecordingStatus();

            if (previousForeground != IntPtr.Zero)
            {
                NativeMethodsForApp.SetForegroundWindow(previousForeground);
            }
        };

        try
        {
            window.Show();
            window.Activate();
            _noteWindowHandle = new WindowInteropHelper(window).Handle;
            NativeMethodsForApp.ForceForeground(_noteWindowHandle);
            window.FocusNoteBox();
            LogNote($"注释框已显示：handle={_noteWindowHandle} 前台={NativeMethodsForApp.GetForegroundWindow()}");
        }
        catch (Exception ex)
        {
            _noteWindow = null;
            _noteWindowHandle = IntPtr.Zero;
            _isPaused = false;
            RefreshRecordingStatus();
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_note.log"),
                    $"{DateTimeOffset.Now:O} 打开注释框失败：{ex}\n\n");
            }
            catch (Exception)
            {
                // 日志失败无能为力
            }
        }
    }

    /// <summary>停止流程的分步留痕：哪一步没走完，一眼能看出来。</summary>
    private static void LogStop(string message)
    {
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_stop.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}\n");
        }
        catch (Exception)
        {
            // 日志失败不影响停止
        }
    }

    private async Task StopRecordingAsync()
    {
        LogStop($"1 进入停止（步数={Steps.Count}）");
        _isRecording = false;
        _isPaused = false;
        await FinalizePendingTypingAsync();
        LogStop("2 待定型输入已收尾");
        _recordingStatusTimer.Stop();

        // 停止后彻底收尾：任何残留的定时器/捕获都可能在停止后继续操作界面或吃掉鼠标。
        _typingTimer.Stop();
        _idleFieldTimer.Stop();
        _scrollFlushTimer?.Stop();
        _scrollAggregator.Reset();
        _lastClickStep = null;
        _skipNextRelease = false;
        _gestureHadScroll = false;
        if (System.Windows.Input.Mouse.Captured is not null)
        {
            System.Windows.Input.Mouse.Capture(null);
        }

        StopHooks();
        HideRecordingTray();
        LogStop("3 钩子与托盘已收");
        await RemoveTrailingStopNoiseStepAsync();
        LogStop("4 尾部噪音已清理");

        // 记录"录制完成时刻"：存档列表按它排序，之后编辑步骤不会打乱顺序。
        _session.CompletedAt = DateTimeOffset.Now;

        ShowSessionEditor();
        LogStop("5 查看器已请求显示");
        await SaveSessionAsync(showMessage: false);
        LogStop("6 已保存");
    }

    internal async Task ExportMarkdownFromEditorAsync()
    {
        var options = new ExportOptionsWindow
        {
            Owner = _editorWindow
        };

        if (options.ShowDialog() != true)
        {
            return;
        }

        using var dialog = new WinForms.FolderBrowserDialog
        {
            Description = "选择生成文档的保存位置",
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() != WinForms.DialogResult.OK)
        {
            return;
        }

        try
        {
            SyncSessionOrder();
            _session.Title = GetCurrentSessionTitle();
            await SaveSessionAsync(showMessage: false);
            var result = await _markdownExporter.ExportAsync(_session, dialog.SelectedPath, options.SelectedFormats);
            new ExportResultWindow(result)
            {
                Owner = _editorWindow
            }.ShowDialog();
        }
        catch (Exception ex)
        {
            WinForms.MessageBox.Show($"导出失败：\n{ex.Message}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }

    internal async Task SaveSessionFromEditorAsync()
    {
        await SaveSessionAsync(showMessage: true);
    }

    internal async Task AutosaveSessionFromEditorAsync()
    {
        await SaveSessionAsync(showMessage: false, refreshStepViews: false);
    }

    private async void OpenPreviousSession_Click(object sender, RoutedEventArgs e)
    {
        await ShowSessionPickerAsync();
    }

    private async Task ShowSessionPickerAsync()
    {
        try
        {
            // 空会话目录的清理只在这里做：打开存档＝用户在看"资源"的那一瞬间，
            // 语义最贴切，且与录制主链路完全解耦（不在启动、不在录制、不在每步记录时跑）。
            CleanupOrphanSessionDirectories();

            _sessionPickerWindow ??= new SessionPickerWindow(this);
            await _sessionPickerWindow.RefreshSessionsAsync();

            // 已可见时只激活，不重复 Show：
            // 对已显示的窗口再调 Show() 会触发 IsVisibleChanged/重新布局，
            // 若此时还有别的窗口在抢前台，容易出现"界面刚出来就被重排一遍"的错乱。
            if (!_sessionPickerWindow.IsVisible)
            {
                _sessionPickerWindow.Show();
            }

            _sessionPickerWindow.Activate();
        }
        catch (Exception ex)
        {
            WinForms.MessageBox.Show($"无法打开录制存档：\n{ex.Message}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }

    internal async Task<IReadOnlyList<SessionSummary>> ListSavedSessionsAsync(bool sortByUpdated = false)
    {
        return await _sessionStore.ListSessionsAsync(sortByUpdated);
    }

    internal async Task OpenSavedSessionAsync(Guid sessionId)
    {
        var session = await _sessionStore.LoadSessionAsync(sessionId);
        if (session is null)
        {
            WinForms.MessageBox.Show("无法打开该录制记录，可能已被删除或记录文件损坏。", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
            return;
        }

        LoadSession(session);
        _sessionHasBegun = true;   // 从存档载入的会话有效，后续绝不能重置
        ShowSessionEditor();
    }

    internal async Task RenameSavedSessionAsync(Guid sessionId, string title)
    {
        await _sessionStore.RenameSessionAsync(sessionId, title);
    }

    /// <summary>
    /// 切换存档星标（收藏 / 锁定）。
    /// 只影响"删除时要不要二次确认"，不动步骤内容、不动排序时间。
    /// </summary>
    internal async Task SetSessionStarredAsync(Guid sessionId, bool isStarred)
    {
        await _sessionStore.SetStarredAsync(sessionId, isStarred);
    }

    internal async Task DeleteSavedSessionAsync(Guid sessionId)
    {
        await _sessionStore.DeleteSessionAsync(sessionId);
        if (_session.Id == sessionId)
        {
            StopHooks();
            _isRecording = false;
            _isPaused = false;
            _recordingStatusTimer.Stop();
            _typingTimer.Stop();
            _pendingTypingStep = null;
            _pendingTypingKeyCount = 0;
            ResetSession();
            RefreshRecordingStatus();
        }
    }

    internal void SessionPickerClosed(SessionPickerWindow pickerWindow)
    {
        if (_sessionPickerWindow == pickerWindow)
        {
            _sessionPickerWindow = null;
        }
    }

    internal async Task AddManualStepFromEditorAsync()
    {
        StepEditorOperations.AddManualStepAtEnd(Steps);
        SyncSessionOrder();
        await SaveSessionAsync(showMessage: false);
    }

    internal async Task InsertManualStepBelowFromEditorAsync(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        StepEditorOperations.InsertManualStepBelow(Steps, step);
        SyncSessionOrder();
        await SaveSessionAsync(showMessage: false);
    }

    internal async Task CaptureScreenshotForStepFromEditorAsync(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        _screenshotCaptureTargetStep = step;
        _editorWindow?.Hide();
        Show();
        Activate();
        await StartRecordingAsync();
    }

    internal async Task ImportScreenshotForStepFromEditorAsync(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择替换截图",
            Filter = "Image files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog(_editorWindow) != true)
        {
            return;
        }

        try
        {
            var image = LoadBitmapFrame(dialog.FileName);
            await ReplaceStepScreenshotAsync(step, image, "replacement");
        }
        catch (Exception ex)
        {
            WinForms.MessageBox.Show($"截图导入失败：\n{ex.Message}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }

    internal async Task PasteScreenshotForStepFromEditorAsync(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        try
        {
            if (!System.Windows.Clipboard.ContainsImage())
            {
                WinForms.MessageBox.Show("剪贴板里没有图片。", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
                return;
            }

            var image = System.Windows.Clipboard.GetImage();
            if (image is null)
            {
                WinForms.MessageBox.Show("剪贴板里没有图片。", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
                return;
            }

            image.Freeze();
            await ReplaceStepScreenshotAsync(step, image, "pasted");
        }
        catch (Exception ex)
        {
            WinForms.MessageBox.Show($"截图粘贴失败：\n{ex.Message}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }

    internal void DeleteStepFromEditor(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is RecordedStep step)
        {
            Steps.Remove(step);
            _session.Steps.Remove(step);
            RenumberSteps();
            UpdateSessionSummary();
            _ = SaveSessionAsync(showMessage: false);
        }
    }

    internal void MoveStepUpFromEditor(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        var index = Steps.IndexOf(step);
        if (index > 0)
        {
            Steps.Move(index, index - 1);
            SyncSessionOrder();
            _ = SaveSessionAsync(showMessage: false);
        }
    }

    internal void MoveStepDownFromEditor(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        var index = Steps.IndexOf(step);
        if (index >= 0 && index < Steps.Count - 1)
        {
            Steps.Move(index, index + 1);
            SyncSessionOrder();
            _ = SaveSessionAsync(showMessage: false);
        }
    }

    /// <summary>记录查看器相关异常，便于事后定位，同时不让异常冒泡导致进程崩溃。</summary>
    internal static void LogViewerCrash(Exception ex)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "opensteps_viewer_error.txt");
            File.AppendAllText(path, $"{DateTimeOffset.Now:O}\n{ex}\n\n");
        }
        catch
        {
            // 日志写不进去也不能影响主流程。
        }
    }

    internal void ViewScreenshotFromEditor(object sender, Action? onClosed = null)
    {
        if ((sender as FrameworkElement)?.DataContext is RecordedStep step)
        {
            ViewScreenshotByStep(step, onClosed);
        }
    }

    /// <summary>按数据对象打开查看器——悬停轮询只有 step 对象、没有控件 sender。</summary>
    internal void ViewScreenshotByStep(RecordedStep step, Action? onClosed = null)
    {
        if (string.IsNullOrWhiteSpace(step.EffectiveScreenshotPath)
            || !File.Exists(step.EffectiveScreenshotPath))
        {
            return;
        }

        try
        {
            var preview = new ScreenshotViewerWindow(
                step.EffectiveScreenshotPath,
                step.Index,
                (Window?)_editorWindow ?? this);
            // 非模态显示：悬停触发时若用 ShowDialog，计时器回调里启动模态循环
            // 会与编辑器的鼠标事件重入，是崩溃高发点。Show() 没有这个问题。
            preview.Closed += (_, _) => onClosed?.Invoke();
            preview.Show();
        }
        catch (Exception ex)
        {
            LogViewerCrash(ex);
        }
    }

    internal async Task EditScreenshotFromEditorAsync(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step
            || string.IsNullOrWhiteSpace(step.ScreenshotPath)
            || !File.Exists(step.ScreenshotPath))
        {
            WinForms.MessageBox.Show("此步骤没有原始截图。", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
            return;
        }

        try
        {
            var editor = new ScreenshotRedactionWindow(step.EffectiveScreenshotPath ?? step.ScreenshotPath, step.Redactions)
            {
                Owner = _editorWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };

            if (editor.ShowDialog() != true)
            {
                return;
            }

            if (editor.CropRequested)
            {
                await CropScreenshotForStepAsync(step);
                return;
            }

            var outputPath = GetEditedScreenshotPath(step);
            step.Redactions = [.. editor.Redactions];
            if (step.Redactions.Count == 0 && editor.Annotations.Count == 0)
            {
                if (editor.HasChanges || string.IsNullOrWhiteSpace(step.EditedScreenshotPath))
                {
                    step.EditedScreenshotPath = null;
                    step.EditedScreenshotRelativePath = null;
                }
            }
            else
            {
                var sourcePath = step.EffectiveScreenshotPath ?? step.ScreenshotPath;
                _redactionService.ApplyEdits(sourcePath, outputPath, step.Redactions, editor.Annotations);
                step.EditedScreenshotPath = outputPath;
                step.EditedScreenshotRelativePath = Path.Combine("images", Path.GetFileName(outputPath)).Replace('\\', '/');
            }

            RefreshStepViews();
            await SaveSessionAsync(showMessage: false);
        }
        catch (Exception ex)
        {
            WinForms.MessageBox.Show($"截图编辑失败：\n{ex.Message}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }

    private async Task ReplaceStepScreenshotAsync(RecordedStep step, BitmapSource source, string prefix)
    {
        var outputPath = GetReplacementScreenshotPath(step, prefix);
        using (var stream = File.Create(outputPath))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            encoder.Save(stream);
        }

        step.ScreenshotPath = outputPath;
        step.ScreenshotRelativePath = Path.Combine("images", Path.GetFileName(outputPath)).Replace('\\', '/');
        step.EditedScreenshotPath = null;
        step.EditedScreenshotRelativePath = null;
        step.Redactions.Clear();
        step.ScreenshotCaptured = true;
        step.ScreenshotWidth = source.PixelWidth;
        step.ScreenshotHeight = source.PixelHeight;
        step.ScreenshotError = null;

        RefreshStepViews();
        await SaveSessionAsync(showMessage: false);
    }

    private async Task CropScreenshotForStepAsync(RecordedStep step)
    {
        if (string.IsNullOrWhiteSpace(step.EffectiveScreenshotPath)
            || !File.Exists(step.EffectiveScreenshotPath))
        {
            WinForms.MessageBox.Show("此步骤没有可裁剪的截图。", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
            return;
        }

        try
        {
            var cropWindow = new CropWindow(step.EffectiveScreenshotPath)
            {
                Owner = _editorWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };

            if (cropWindow.ShowDialog() != true)
            {
                return;
            }

            var source = LoadBitmapFrame(step.EffectiveScreenshotPath);
            var cropRect = cropWindow.CropRect;
            if (cropRect.Width <= 0 || cropRect.Height <= 0)
            {
                WinForms.MessageBox.Show("选中的裁剪区域是空的。", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
                return;
            }

            var cropped = new CroppedBitmap(source, cropRect);
            var outputPath = GetCroppedScreenshotPath(step);
            using (var stream = File.Create(outputPath))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(cropped));
                encoder.Save(stream);
            }

            step.ScreenshotPath = outputPath;
            step.ScreenshotRelativePath = Path.Combine("images", Path.GetFileName(outputPath)).Replace('\\', '/');
            step.EditedScreenshotPath = null;
            step.EditedScreenshotRelativePath = null;
            step.Redactions.Clear();
            step.ScreenshotCaptured = true;
            step.ScreenshotWidth = cropped.PixelWidth;
            step.ScreenshotHeight = cropped.PixelHeight;

            RefreshStepViews();
            await SaveSessionAsync(showMessage: false);
        }
        catch (Exception ex)
        {
            WinForms.MessageBox.Show($"截图裁剪失败：\n{ex.Message}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }

    private async Task CaptureScreenshotForExistingStepAsync(RecordedStep step, int x, int y, CaptureTargetResolution resolution)
    {
        try
        {
            _screenshotCaptureTargetStep = null;
            _isRecording = false;
            _isPaused = false;
            _recordingStatusTimer.Stop();
            StopHooks();
            HideRecordingTray();

            step.ClickX = x;
            step.ClickY = y;
            step.VirtualScreenBounds = GetVirtualScreenBounds();
            step.ProcessDpiAwareness = _dpiAwarenessService.GetCurrentThreadAwareness();

            try
            {
                ApplyActiveWindowMetadata(step, resolution.TargetHwnd, x, y);
            }
            catch (Exception ex)
            {
                step.CaptureError = AppendError(step.CaptureError, $"窗口信息读取失败：{ex.Message}");
            }

            try
            {
                var element = _uiAutomationService.GetElementAt(x, y);
                step.UiAutomationSucceeded = element.Quality != UiAutomationQuality.UiAutomationFailed;
                step.UiAutomationQuality = element.Quality;
                step.UsefulElementFound = element.UsefulElementFound;
                step.RawElementDebug = element.RawElementDebug;
                step.ParentChainDebug = element.ParentChainDebug;
                step.CandidateElementsDebug = element.CandidateElementsDebug;
                if (element is not null)
                {
                    step.ElementName = element.Name;
                    step.AutomationId = element.AutomationId;
                    step.ControlType = element.ControlType;
                    step.ClassName = element.ClassName;
                    step.ElementBounds = element.Bounds;
                    step.ParentElementName = element.ParentName;
                    step.InputTargetName = element.IsEditable && element.UsefulElementFound ? element.Name : null;
                    step.InputTargetControlType = element.ControlType;
                    step.IsSensitiveInput = element.IsPassword;
                }
            }
            catch (Exception ex)
            {
                step.CaptureError = AppendError(step.CaptureError, $"界面元素识别失败：{ex.Message}");
            }

            var title = _titleGenerator.GenerateWithReason(step);
            step.GeneratedTitle = title.Title;
            step.GeneratedTitleReason = title.Reason;
            if (string.IsNullOrWhiteSpace(step.UserTitle) || step.UserTitle == "新步骤" || step.UserTitle == "手动步骤")
            {
                step.UserTitle = title.Title;
            }

            var screenshot = await _screenshotService.CaptureAsync(GetSessionImagesDirectory(), $"step-{step.Index:000}-manual.png", x, y, ScreenshotMode, resolution.TargetHwnd);
            ApplyScreenshotResult(step, screenshot);
            step.ScreenshotCaptured = true;
            SyncSessionOrder();
            await SaveSessionAsync(showMessage: false);
        }
        catch (Exception ex)
        {
            step.ScreenshotCaptured = false;
            step.CaptureError = AppendError(step.CaptureError, $"手动截图失败：{ex.Message}");
        }
        finally
        {
            _screenshotCaptureTargetStep = null;
            RefreshRecordingStatus();
            ShowSessionEditor();
        }
    }

    internal void SetSessionTitleFromEditor(string title)
    {
        _session.Title = title;
    }

    /// <summary>从编辑器返回录制存档列表（而不是回到录制器工具栏）。</summary>
    internal async Task BackToSavedSessionsFromEditorAsync()
    {
        await SaveSessionAsync(showMessage: false);

        // 关闭查看器（不是隐藏），但必须标记为"内部导航"：
        // 否则 EditorWindowClosed 会误判成用户退出而关掉主窗口，
        // 接着 Show() 主窗口就会抛异常（实测：只出现存档、主界面消失）。
        _switchingToPicker = true;
        try
        {
            _editorWindow?.Close();
        }
        catch (Exception)
        {
            // 关闭失败不阻塞返回
        }
        finally
        {
            _switchingToPicker = false;
        }

        // 恢复主界面：存档界面替代不了主界面里的「截图方式选择」与「单步截取」。
        // 注意顺序（K32）：先显示主界面、再显示存档并只 Activate 一次，
        // 不要再出现"激活 A 再激活 B"的连续前台切换。
        if (!_mainWindowClosed)
        {
            try
            {
                Show();
                // 必须刷新状态：主界面可能还停留在上次录制的 UI 上
                //（实测：0 步记录返回时，开始按钮显示成"暂停 + 停止"）。
                // 无论有没有记录，这里都走同一条路径，不因 Steps.Count 分叉。
                RefreshRecordingStatus();
            }
            catch (InvalidOperationException)
            {
                // 窗口在这一瞬间被关掉了：主界面回不来不是致命问题，存档照常打开
                _mainWindowClosed = true;
            }
        }

        await ShowSessionPickerAsync();
    }

    internal async Task ReturnToRecorderFromEditorAsync()
    {
        await SaveSessionAsync(showMessage: false);
        _editorWindow?.Hide();
        ResetSession();
        // 同上：不拉起主界面（唯一窗口原则）

        RefreshRecordingStatus();
    }

    /// <summary>
    /// 开始一次**全新录制**：先保存当前会话（防丢），再新建会话，然后开始录制。
    ///
    /// 为什么必须显式新建：`StartRecordingAsync` 内部的 `EnsureSession` 只要会话目录还在
    /// 就直接复用——从「录制存档」打开过某个会话后，那个目录一直存在，
    /// 于是"开始录制"会悄悄变成"接着上次那条继续录"。
    /// 只有「继续录制」这个按钮才是复用语义。
    /// </summary>
    private async Task BeginFreshRecordingAsync()
    {
        // 只有真的有步骤才保存：否则每次开录都会留下一条 0 步的空记录。
        if (Steps.Count > 0)
        {
            await SaveSessionAsync(showMessage: false);
        }

        ResetSession();
        // 显式新建后立刻标记"会话已开始"：否则 StartRecordingAsync 里的 EnsureSession
        // 看到 _sessionHasBegun=false 会**再 Reset 一次**，
        // 导致一次开录生成两个会话（实测 createdAt 相差 13 毫秒的两条记录）。
        _sessionHasBegun = true;
        await StartRecordingAsync();
    }

    /// <summary>从步骤查看界面发起"继续录制"：需要主界面在场（截图方式/单步截取在它上面）。</summary>
    internal async Task StartRecordingFromEditorAsync()
    {
        _editorWindow?.Hide();
        // 主界面可能已被用户关掉：此时 Show() 会抛「关闭窗口后无法设置可见性」，
        // 录制本身不依赖主界面（钩子在 MainWindow 里，窗口关了对象仍在），所以跳过显示即可。
        if (!_mainWindowClosed)
        {
            Show();
            Activate();
        }

        await StartRecordingAsync();
    }

    /// <summary>从步骤查看界面发起"全新录制"：先保存当前会话，再新建会话并开始录制。</summary>
    /// <summary>
    /// 触发录制的**唯一渠道**：无论从主界面按钮、存档按钮、查看器按钮，还是热键触发，
    /// 都先收起所有本程序窗口（查看器/存档真正关闭，主界面隐藏），
    /// 录制期间只留托盘，停止后自动弹出步骤查看器。
    ///
    /// 为什么必须统一：多个窗口并存时，各自的按钮会分别进入启动流程，
    /// 状态标志互相踩踏（历史上正是多窗口分支导致界面错乱与"一次开录两个会话"）。
    /// </summary>
    internal async Task StartRecordingUnifiedAsync()
    {
        if (_recordingTransition || _isRecording)
        {
            return;
        }

        _recordingTransition = true;
        _recordingStateChangedAt = DateTimeOffset.Now;
        try
        {
            await StartRecordingCoreAsync();
        }
        finally
        {
            _recordingTransition = false;
        }
    }

    /// <summary>启动内核（调用方负责互斥）：保存当前 → 收起所有窗口 → 新建会话 → 开录。</summary>
    private async Task StartRecordingCoreAsync()
    {
        if (Steps.Count > 0)
        {
            await SaveSessionAsync(showMessage: false);
        }

        // 收起所有本程序窗口：录制期间只保留托盘图标
        try
        {
            _editorWindow?.Close();
        }
        catch (Exception)
        {
            // 关闭失败不阻塞录制
        }

        try
        {
            _sessionPickerWindow?.Close();
        }
        catch (Exception)
        {
            // 同上
        }

        ResetSession();
        // 显式新建后立刻标记：避免 EnsureSession 再 Reset 一次（会产生两个会话）
        _sessionHasBegun = true;
        await StartRecordingAsync();

        // 兜底：开录失败（钩子装不上等）时上面已经把查看器收起了；若主界面又是关着的，
        // 此刻程序**一个窗口都没有** ⇒ WPF 按 OnLastWindowClose 直接把进程结束，
        // 用户看到的就是"按一下就没程序了"。这里把查看器重新打开，至少留住界面与错误提示。
        if (!_isRecording && _editorWindow is null && _mainWindowClosed)
        {
            ShowSessionEditor();
        }
    }

    /// <summary>
    /// 从「录制存档」界面直接开始一次全新录制（唯一窗口原则：不拉起主界面，
    /// 录制本身靠托盘提示，结束后自动弹出步骤查看器）。
    /// </summary>
    internal Task StartNewRecordingFromPickerAsync() => StartRecordingUnifiedAsync();

    internal Task StartNewRecordingFromEditorAsync() => StartRecordingUnifiedAsync();


    /// <summary>等待改键时按 Esc 取消。</summary>
    private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_capturingHotkey && e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            _cancelHotkeyCapture?.Invoke();
        }
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        // 先把关闭拦下来，等保存真正写完再关。
        // 原先的 async void 直接 await 保存：await 一让出控制权，窗口就关闭、进程就退出，
        // 保存可能只写了个开头（配合非原子写会直接损坏存档）。
        if (!_allowClose && Steps.Count > 0)
        {
            e.Cancel = true;          // 必须在第一个 await 之前设置

            if (_closingSaveStarted)
            {
                // 保存已在进行：继续拦着，等它完成后由那次流程调 Close()
                return;
            }

            _closingSaveStarted = true;
            try
            {
                await SaveSessionAsync(showMessage: false);
            }
            catch (Exception)
            {
                // 保存失败也要能关闭，不能把用户锁在程序里
            }
            finally
            {
                _allowClose = true;
                Close();              // 重新触发 Closing，这次会放行
            }
            return;
        }

        _mainWindowClosed = true;
        try
        {
            var stack = Environment.StackTrace;
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_close_trace.txt"),
                $"{DateTimeOffset.Now:O} 窗口被关闭，调用栈：\n{stack}\n\n");
        }
        catch
        {
            // 追踪日志失败不影响关闭流程。
        }
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_shell.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} 主界面关闭：查看器={( _editorWindow is null ? "无" : "有")} " +
                $"存档={(_sessionPickerWindow is null ? "无" : "有")}\n");
        }
        catch (Exception)
        {
            // 诊断日志失败不影响关闭
        }

        // ⚠️ 主界面关闭 ≠ 程序退出：查看器/存档还在时，用户仍要能按热键开录、看托盘状态。
        // 这里如果无条件拆钩子+托盘，就会出现"关了主界面之后 F9 失灵、托盘消失"（实测路径）。
        if (!_isRecording && _editorWindow is null && _sessionPickerWindow is null)
        {
            TeardownShell();
            // ShutdownMode 已改为 OnExplicitShutdown：没有别的窗口时必须自己叫停，
            // 否则进程会一直挂着（以前靠 OnLastWindowClose 自动结束，现在要显式做）。
            System.Windows.Application.Current?.Shutdown();
        }

        if (Steps.Count > 0)
        {
            try
            {
                await SaveSessionAsync(showMessage: false);
            }
            catch
            {
                // Closing should never be blocked by persistence failures.
            }
        }
    }

    /// <summary>
    /// 确保有一个"真的存在内容"的会话可用。
    ///
    /// 判据必须是**会话文件是否存在**，而不是目录是否存在：
    /// 目录可能在启动/预览时就被创建，用它判断会把「空壳目录」当成「已录过的会话」，
    /// 于是"开始录制"悄悄变成"接着上次那条继续录"（用户实测的真实现象）。
    /// </summary>
    private void EnsureSession()
    {
        // 会话已开始（录制中、已有步骤、或刚载入存档）⇒ 绝不重置。
        // 不能用「清单文件是否存在」判断：录制中清单还没写出，
        // 那样每记一步都会清空列表，导致十几个操作只剩最后一条。
        if (_sessionHasBegun)
        {
            return;
        }

        ResetSession();
        _sessionHasBegun = true;
    }

    private void ResetSession()
    {
        var sessionId = Guid.NewGuid();
        var sessionDirectory = Path.Combine(_sessionStore.RootDirectory, sessionId.ToString("N"));
        _session = new RecordingSession
        {
            Id = sessionId,
            Title = $"步骤记录 {DateTimeOffset.Now:M月d日 HH：mm}",
            SessionDirectory = sessionDirectory,
            OutputDirectory = sessionDirectory
        };

        // 刻意不在此处建目录：目录在真正需要（截图或保存）时自动创建。
        // 历史缺陷：启动即建目录 + EnsureSession 用"目录存在"判断会话有效
        // ⇒ 每次启动都留下一个空会话目录（实测 211 个目录中有 198 个是空的）。
        Steps.Clear();
        _sessionHasBegun = false;
        SetEditorTitle(_session.Title);
        UpdateSessionSummary();
    }

    private void LoadSession(RecordingSession session)
    {
        StopHooks();
        _isRecording = false;
        _isPaused = false;
        _session = session;
        Steps.Clear();
        foreach (var step in _session.Steps.OrderBy(step => step.Index))
        {
            Steps.Add(step);
        }

        RenumberSteps();
        SetEditorTitle(_session.Title);
        UpdateSessionSummary();
    }

    private string GetSessionImagesDirectory()
    {
        var sessionDirectory = string.IsNullOrWhiteSpace(_session.SessionDirectory)
            ? _session.OutputDirectory
            : _session.SessionDirectory;
        var imagesDirectory = Path.Combine(sessionDirectory, "images");
        Directory.CreateDirectory(imagesDirectory);
        return imagesDirectory;
    }

    private void ShowSessionEditor()
    {
        // 收尾阶段的任何异常都不能让"停止录制后没有界面"变成静默失败：
        // 这里整体兜住并留痕（历史上这一步抛过「关闭窗口后无法 Show/Hide」）。
        try
        {
            _editorWindow ??= new SessionEditorWindow(this);
            SetEditorTitle(_session.Title);
            UpdateSessionSummary();
            _editorWindow.RefreshSteps();
            _editorWindow.Show();
            _editorWindow.Activate();
            if (!_mainWindowClosed)
            {
                Hide();
            }
        }
        catch (Exception ex)
        {
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_view.log"),
                    $"{DateTimeOffset.Now:O} 打开查看器失败：主界面已关={_mainWindowClosed} 编辑器={(_editorWindow is null ? "空" : "有")}\n{ex}\n\n");
            }
            catch (Exception)
            {
                // 日志失败无能为力
            }
        }
    }

    internal void EditorWindowClosed(SessionEditorWindow editorWindow)
    {
        if (_editorWindow == editorWindow)
        {
            _editorWindow = null;
        }

        // 只有"用户主动关掉查看器"才顺带结束程序。
        // 以下情况关查看器都**不是**用户想退出：
        //   • 录制流程收起界面（_recordingTransition）
        //   • 从查看器切到存档（_switchingToPicker）——此处若关掉主窗口，
        //     紧接着的 Show() 会抛「关闭窗口后无法 Show」，表现为"只出现存档、主界面没回来"
        if (!_isRecording && !_recordingTransition && !_switchingToPicker)
        {
            TeardownShell();
            if (!_mainWindowClosed)
            {
                Close();   // 会再次进 Closing：那边判断"没有别的窗口"后显式 Shutdown
            }
            else
            {
                // 主界面早已关闭：这里就是最后一个窗口，显式退出（OnExplicitShutdown 下不会自动结束）
                System.Windows.Application.Current?.Shutdown();
            }
        }
    }

    private string GetCurrentSessionTitle()
    {
        return _editorWindow?.SessionTitle ?? _session.Title;
    }

    private void SetEditorTitle(string title)
    {
        if (_editorWindow is not null)
        {
            _editorWindow.SessionTitle = title;
        }
    }

    private void RefreshStepViews()
    {
        _editorWindow?.RefreshSteps();
    }

    private void RenumberSteps()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].Index = i + 1;
        }

        SyncSessionOrder();
        RefreshStepViews();
        RefreshRecordingStatus();
    }

    private async Task RemoveTrailingStopNoiseStepAsync()
    {
        await _captureLock.WaitAsync();
        try
        {
            var lastStep = Steps.LastOrDefault();
            if (lastStep is null || !IsTrailingStopNoiseStep(lastStep))
            {
                return;
            }

            Steps.Remove(lastStep);
            _session.Steps.Remove(lastStep);
            RenumberSteps();
        }
        finally
        {
            _captureLock.Release();
        }
    }

    private bool IsTrailingStopNoiseStep(RecordedStep step)
    {
        // ⚠️ 只对**指针类**步骤做"是否点到本程序/任务栏"的判定。
        // 键盘步骤是沿用上一步的坐标（它自己没有点击位置），而录制结束时注释框/查看器正好盖在
        // 屏幕中间——按坐标判就会把刚录的最后一步误判成"点了本程序"删掉（实测：最后那条
        // 「按下 Enter」连同挂在它上面的注释一起消失）。
        if (step.ActionType is StepActionType.Shortcut or StepActionType.SpecialKey or StepActionType.TextEntry)
        {
            return false;
        }

        var classification = _clickTargetClassifier.ClassifyPoint(step.ClickX, step.ClickY, GetOpenStepsWindowHandles()).Classification;
        if (classification is ClickClassification.OpenStepsWindow or ClickClassification.TaskbarOrShell)
        {
            return true;
        }

        var currentProcessName = Process.GetCurrentProcess().ProcessName;
        return string.Equals(step.ProcessName, currentProcessName, StringComparison.OrdinalIgnoreCase);
    }

    private void SyncSessionOrder(bool refreshStepViews = true)
    {
        _session.Steps.Clear();
        foreach (var step in Steps)
        {
            _session.Steps.Add(step);
        }

        for (var i = 0; i < _session.Steps.Count; i++)
        {
            _session.Steps[i].Index = i + 1;
        }

        if (refreshStepViews)
        {
            RefreshStepViews();
        }

        UpdateSessionSummary();
    }

    private void UpdateSessionSummary()
    {
        _editorWindow?.SetSummary($"已捕获 {Steps.Count} 步 - 本地录制文件夹：{_session.OutputDirectory}");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Steps)));
    }

    private void RefreshRecordingStatus()
    {
        if (StartRecordingButton is null)
        {
            return;
        }

        StartRecordingButton.Visibility = _isRecording ? Visibility.Collapsed : Visibility.Visible;
        PauseRecordingButton.Visibility = _isRecording ? Visibility.Visible : Visibility.Collapsed;
        StopRecordingButton.Visibility = _isRecording ? Visibility.Visible : Visibility.Collapsed;
        PauseRecordingButton.Content = _isPaused ? "\uE768" : "\uE769";
        PauseRecordingButton.ToolTip = _isPaused ? "继续录制" : "暂停录制";

        if (_isRecording)
        {
            var elapsed = DateTimeOffset.Now - _recordingStartedAt;
            var state = _isPaused ? "已暂停" : "录制中";
            var stepLabel = "步";
            RecordingStatusText.Text = $"{state} - {ScreenshotModeDisplayText} - {elapsed:mm\\:ss} - {Steps.Count} {stepLabel}";
            RecordingDot.Visibility = _isPaused ? Visibility.Collapsed : Visibility.Visible;
            UpdateTrayStatus(state, elapsed, stepLabel);
        }
        else
        {
            RecordingStatusText.Text = string.Empty;
            RecordingDot.Visibility = Visibility.Collapsed;
        }
    }

    private void EnsureTrayIcon()
    {
        if (_trayIcon is not null)
        {
            return;
        }

        var menu = new WinForms.ContextMenuStrip
        {
            ShowImageMargin = false
        };

        var stopItem = new WinForms.ToolStripMenuItem("停止录制");
        stopItem.Font = new System.Drawing.Font(stopItem.Font, System.Drawing.FontStyle.Bold);
        stopItem.Click += async (_, _) => await TrayStopRecordingAsync();
        menu.Items.Add(stopItem);

        _trayPauseItem = new WinForms.ToolStripMenuItem("暂停录制");
        _trayPauseItem.Click += (_, _) => TrayTogglePause();
        menu.Items.Add(_trayPauseItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var showItem = new WinForms.ToolStripMenuItem("显示录制器");
        showItem.Click += (_, _) => TrayShowRecorder();
        menu.Items.Add(showItem);

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "步骤记录器",
            ContextMenuStrip = menu,
            Visible = false
        };
        _trayIcon.DoubleClick += async (_, _) => await TrayStopRecordingAsync();
    }

    private void ShowRecordingTray()
    {
        EnsureTrayIcon();
        if (_trayIcon is null)
        {
            return;
        }

        _trayIcon.Visible = true;
        _trayIcon.Text = "步骤记录器 · 录制中";
        if (_trayPauseItem is not null)
        {
            _trayPauseItem.Text = "暂停录制";
        }

        try
        {
            _trayIcon.ShowBalloonTip(2200, "步骤记录器正在录制", "右键或双击托盘图标即可停止录制。", WinForms.ToolTipIcon.None);
        }
        catch
        {
            // Balloon tips are best-effort.
        }
    }

    private void HideRecordingTray()
    {
        if (_trayIcon is null)
        {
            return;
        }

        // 先关菜单再隐藏图标：托盘菜单是顶层弹出窗口，
        // 若在它显示期间隐藏图标，菜单可能成为"孤儿窗口"继续拦截鼠标点击。
        try
        {
            _trayIcon.ContextMenuStrip?.Close();
        }
        catch (Exception)
        {
            // 菜单关闭失败不影响隐藏
        }

        _trayIcon.Visible = false;
    }

    private void UpdateTrayStatus(string state, TimeSpan elapsed, string stepLabel)
    {
        if (_trayIcon is null)
        {
            return;
        }

        // NotifyIcon.Text is limited to 63 chars; keep it compact.
        var text = $"步骤记录器 · {state} {elapsed:mm\\:ss} · {Steps.Count} {stepLabel}";
        if (text.Length > 63)
        {
            text = text.Substring(0, 63);
        }

        _trayIcon.Text = text;

        if (_trayPauseItem is not null)
        {
            _trayPauseItem.Text = _isPaused ? "继续录制" : "暂停录制";
        }
    }

    private async Task TrayStopRecordingAsync()
    {
        if (!_isRecording)
        {
            return;
        }

        await Dispatcher.InvokeAsync(async () => await StopRecordingAsync());
    }

    private void TrayTogglePause()
    {
        if (!_isRecording)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            _isPaused = !_isPaused;
            RefreshRecordingStatus();
        });
    }

    private void TrayShowRecorder()
    {
        Dispatcher.Invoke(() =>
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
        });
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var extracted = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (extracted is not null)
                {
                    return extracted;
                }
            }
        }
        catch
        {
            // Fall through to system fallback.
        }

        return System.Drawing.SystemIcons.Application;
    }

    private async Task SaveSessionAsync(bool showMessage, bool refreshStepViews = true)
    {
        // 空会话不落盘：0 步的会话在存档里没有意义，还会显示成「0 个步骤」造成困惑。
        // 实测每次"开始→立刻停止"或"打开界面"都可能留下一条空记录。
        // 手动保存（showMessage=true）不拦，避免用户点保存却毫无反馈。
        if (Steps.Count == 0 && !showMessage)
        {
            return;
        }


        await _saveLock.WaitAsync();
        string path;
        try
        {
            SyncSessionOrder(refreshStepViews);
            _session.Title = GetCurrentSessionTitle();
            path = await _sessionStore.SaveAsync(_session);
            UpdateSessionSummary();
        }
        finally
        {
            _saveLock.Release();
        }

        if (showMessage)
        {
            WinForms.MessageBox.Show($"已保存到录制存档：\n{path}", "步骤记录器", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
        }
    }

    /// <summary>别的实例点了"再运行一次"：由本实例自己把还活着的那个窗口叫出来。</summary>
    private void OnExternalActivation()
    {
        // 优先叫"用户此刻真正在操作的那个窗口"：查看器 > 存档 > 主界面。
        // 直接 Show 主界面会把工具栏顶到前面，而他其实在看步骤——那属于打断。
        Window? target = _editorWindow as Window ?? _sessionPickerWindow;
        if (target is not null)
        {
            if (target.WindowState == WindowState.Minimized)
            {
                target.WindowState = WindowState.Normal;
            }

            target.Show();
            target.Activate();
            return;
        }

        if (_mainWindowClosed)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
    }

    /// <summary>拆掉"外壳级"资源（全局钩子 / 热键 / 托盘）。幂等：重复调用不会重复拆。</summary>
    private void TeardownShell()
    {
        if (_shellTornDown)
        {
            return;
        }

        _shellTornDown = true;
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_shell.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} 拆壳：查看器={(_editorWindow is null ? "无" : "有")} " +
                $"存档={(_sessionPickerWindow is null ? "无" : "有")} 录制中={_isRecording}\n{Environment.StackTrace}\n\n");
        }
        catch (Exception)
        {
            // 诊断日志失败不影响关闭
        }

        StopHooks();
        if (_hotkeyHook is not null)
        {
            _hotkeyHook.HotkeyPressed -= HotkeyHook_HotkeyPressed;
            _hotkeyHook.Dispose();
            _hotkeyHook = null;
        }

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    private void StopHooks()
    {
        try
        {
            if (_mouseHook is not null)
            {
                _mouseHook.ClickCaptured -= MouseHook_ClickCaptured;
                _mouseHook.ScrollCaptured -= MouseHook_ScrollCaptured;
                _mouseHook.LeftButtonPressed -= MouseHook_LeftButtonPressed;
                _mouseHook.LeftButtonReleased -= MouseHook_LeftButtonReleased;
                _mouseHook.Dispose();
            }
        }
        finally
        {
            _mouseHook = null;
        }

        try
        {
            if (_keyboardHook is not null)
            {
                _keyboardHook.KeyboardInputCaptured -= KeyboardHook_KeyboardInputCaptured;
                _keyboardHook.Dispose();
            }
        }
        finally
        {
            _keyboardHook = null;
        }

        try
        {
            if (_noteHotkeyHook is not null)
            {
                _noteHotkeyHook.HotkeyPressed -= NoteHotkey_HotkeyPressed;
                _noteHotkeyHook.Dispose();
            }
        }
        finally
        {
            _noteHotkeyHook = null;
        }
    }

    private bool ContainsMainWindowPoint(int x, int y)
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            return false;
        }

        var point = PointFromScreen(new System.Windows.Point(x, y));
        return point.X >= 0 && point.Y >= 0 && point.X <= ActualWidth && point.Y <= ActualHeight;
    }

    private IReadOnlySet<IntPtr> GetOpenStepsWindowHandles()
    {
        var handles = new HashSet<IntPtr>();
        foreach (Window window in System.Windows.Application.Current.Windows)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
            {
                handles.Add(handle);
            }
        }

        return handles;
    }

    private void ApplyActiveWindowMetadata(RecordedStep step, IntPtr targetHwnd, int x, int y)
    {
        var activeWindow = targetHwnd == IntPtr.Zero
            ? _activeWindowService.Capture()
            : _activeWindowService.Capture(targetHwnd);
        step.ActiveWindowHandle = activeWindow.Handle;
        step.WindowTitle = activeWindow.Title;
        step.ProcessName = activeWindow.ProcessName;
        step.ExecutablePath = activeWindow.ExecutablePath;
        step.WindowBounds = activeWindow.Bounds;
        step.ClickInsideActiveWindowBounds = ContainsBounds(activeWindow.Bounds, x, y);
    }

    private void PositionControllerBottomCenter()
    {
        var area = SystemParameters.WorkArea;
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : Height;
        Left = area.Left + Math.Max(0, (area.Width - width) / 2);
        Top = area.Bottom - height - 24;
    }

    private (int X, int Y) GetTestCapturePoint()
    {
        var area = WinForms.Screen.PrimaryScreen?.WorkingArea ?? WinForms.SystemInformation.WorkingArea;
        var candidates = new[]
        {
            (area.Left + area.Width / 2, area.Top + area.Height / 2),
            (area.Left + area.Width / 4, area.Top + area.Height / 2),
            (area.Left + area.Width * 3 / 4, area.Top + area.Height / 2),
            (area.Left + area.Width / 2, area.Top + area.Height / 4),
            (area.Left + area.Width / 2, area.Top + area.Height * 3 / 4)
        };

        foreach (var candidate in candidates)
        {
            if (!ContainsMainWindowPoint(candidate.Item1, candidate.Item2))
            {
                return candidate;
            }
        }

        return (area.Left + 20, area.Top + 20);
    }

    private bool ShouldIgnoreKeyboard()
    {
        var foreground = NativeMethodsForApp.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return false;
        }

        var mainHandle = new WindowInteropHelper(this).Handle;
        if (foreground == mainHandle)
        {
            return true;
        }

        // 注释框里的输入是"写给自己的备注"，不该被当成被录制的操作
        if (_noteWindowHandle != IntPtr.Zero && foreground == _noteWindowHandle)
        {
            return true;
        }

        return false;
    }
    private static ScreenBounds GetVirtualScreenBounds()
    {
        var bounds = WinForms.SystemInformation.VirtualScreen;
        return new ScreenBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    private static bool ContainsBounds(ScreenBounds? bounds, int x, int y)
    {
        return bounds is { } value
            && x >= value.X
            && y >= value.Y
            && x <= value.X + value.Width
            && y <= value.Y + value.Height;
    }

    private static void ApplyScreenshotResult(RecordedStep step, ScreenshotCaptureResult screenshot)
    {
        step.ScreenshotPath = screenshot.FilePath;
        step.ScreenshotRelativePath = null;
        step.EditedScreenshotPath = null;
        step.EditedScreenshotRelativePath = null;
        step.Redactions.Clear();
        step.ScreenshotCaptureMode = screenshot.CaptureMode;
        step.RequestedScreenshotMode = screenshot.RequestedScreenshotMode;
        step.ActualScreenshotMode = screenshot.ActualScreenshotMode;
        step.UsedScreenshotFallback = screenshot.UsedScreenshotFallback;
        step.ScreenshotError = screenshot.ScreenshotError;
        step.CapturedBoundsLeft = screenshot.CapturedBounds?.X;
        step.CapturedBoundsTop = screenshot.CapturedBounds?.Y;
        step.CapturedBoundsRight = screenshot.CapturedBounds is { } capturedBounds ? capturedBounds.X + capturedBounds.Width : null;
        step.CapturedBoundsBottom = screenshot.CapturedBounds is { } capturedBounds2 ? capturedBounds2.Y + capturedBounds2.Height : null;
        step.BoundsSource = screenshot.BoundsSource;
        step.GlobalClickX = screenshot.GlobalClickX;
        step.GlobalClickY = screenshot.GlobalClickY;
        step.HighlightX = screenshot.HighlightX;
        step.HighlightY = screenshot.HighlightY;
        step.HighlightWasInsideCapturedBounds = screenshot.HighlightWasInsideCapturedBounds;
        step.LocalClickX = screenshot.LocalClickX;
        step.LocalClickY = screenshot.LocalClickY;
        step.ScreenshotWidth = screenshot.ScreenshotWidth;
        step.ScreenshotHeight = screenshot.ScreenshotHeight;
        step.MonitorDeviceName = screenshot.Monitor?.DeviceName;
        step.MonitorIndex = screenshot.Monitor?.Index;
        step.MonitorBoundsLeft = screenshot.Monitor?.BoundsLeft;
        step.MonitorBoundsTop = screenshot.Monitor?.BoundsTop;
        step.MonitorBoundsRight = screenshot.Monitor?.BoundsRight;
        step.MonitorBoundsBottom = screenshot.Monitor?.BoundsBottom;
        step.MonitorWidth = screenshot.Monitor?.Width;
        step.MonitorHeight = screenshot.Monitor?.Height;
        step.IsPrimaryMonitor = screenshot.Monitor?.IsPrimary;
        step.MonitorDpiX = screenshot.Monitor?.DpiX;
        step.MonitorDpiY = screenshot.Monitor?.DpiY;
    }

    private static string GetEditedScreenshotPath(RecordedStep step)
    {
        var original = step.ScreenshotPath ?? $"step-{step.Index:000}.png";
        var directory = Path.GetDirectoryName(original) ?? ".";
        var name = Path.GetFileNameWithoutExtension(original);
        return Path.Combine(directory, $"{name}-annotated-{DateTimeOffset.Now:yyyyMMdd-HHmmssfff}.png");
    }

    private string GetReplacementScreenshotPath(RecordedStep step, string prefix)
    {
        var imagesDirectory = GetSessionImagesDirectory();
        var stepId = step.Id.ToString("N")[..8];
        return Path.Combine(imagesDirectory, $"{prefix}-{stepId}-{DateTimeOffset.Now:yyyyMMdd-HHmmssfff}.png");
    }

    private string GetCroppedScreenshotPath(RecordedStep step)
    {
        var imagesDirectory = GetSessionImagesDirectory();
        var baseName = $"step-{step.Index:000}";
        return Path.Combine(imagesDirectory, $"{baseName}-crop-{DateTimeOffset.Now:yyyyMMdd-HHmmssfff}.png");
    }

    private static BitmapFrame LoadBitmapFrame(string path)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();
        return BitmapFrame.Create(bitmap);
    }

    private static string AppendError(string? existing, string next)
    {
        return string.IsNullOrWhiteSpace(existing) ? next : $"{existing}; {next}";
    }

    private static string AppendDebug(string? existing, string label, string next)
    {
        if (string.IsNullOrWhiteSpace(next))
        {
            return existing ?? string.Empty;
        }

        var block = $"{label}{Environment.NewLine}{next}";
        return string.IsNullOrWhiteSpace(existing) ? block : $"{existing}{Environment.NewLine}{Environment.NewLine}{block}";
    }
}
