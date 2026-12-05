using System.ComponentModel;
using OpenSteps.Core.Models;
using OpenSteps.Core.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using System.Windows.Threading;

namespace OpenSteps.App;

public partial class SessionEditorWindow : Window
{
    private readonly MainWindow _controller;
    private readonly DispatcherTimer _autosaveTimer;
    private readonly DispatcherTimer _hoverPoll;
    private RecordedStep? _hoverCandidate;
    private DateTime _hoverSince;
    // 关闭查看器时鼠标停留的那张缩略图（按数据对象记录，控件重建不影响判断）
    private bool _suppressNextPoll;

    /// <summary>
    /// 悬停触发资格（武装态）：鼠标必须先在缩略图之外（被判定为"不在任何图上"）才允许触发。
    /// 这样三类误触发全部挡住：① 编辑器刚打开时鼠标恰好停在图上
    /// ② 查看器刚关闭、鼠标仍在原图上 ③ 任何窗口开关导致的假事件。
    /// </summary>
    private bool _hoverArmed;

    /// <summary>
    /// 窗口打开时刻。用于挡住"双击存档卡片打开编辑器"时，
    /// 第二次点击的抬起落在新窗口缩略图上被误判为单击的情况。
    /// </summary>
    private DateTime _openedAt;
    private bool _updatingTitle;

    // ────────── 任务分段：悬浮提示 / 悬浮目录 / 改名 ──────────

    /// <summary>悬浮到数字徽章后延迟多久出提示（毫秒）。</summary>
    private const int TaskHintDelayMs = 400;

    private readonly DispatcherTimer _taskHintTimer;

    /// <summary>悬浮目录重建的合并节流：滚动时每帧重建按钮代价太高。</summary>
    private readonly DispatcherTimer _taskDockTimer;

    private FrameworkElement? _hintAnchor;
    private RecordedStep? _hintStep;

    /// <summary>提示出现时鼠标在窗口内的位置：用来判断"是否开始移动了"。</summary>
    private Point _hintShownAt;

    /// <summary>悬浮目录当前内容签名（步骤 Id 串）。相同就不重建，避免按钮反复创建/销毁。</summary>
    private string _taskDockSignature = string.Empty;

    private RecordedStep? _editingTaskStep;

    /// <summary>进入编辑前的任务名，Esc 时回滚用。</summary>
    private string? _editingTaskTitleBackup;

    /// <summary>提交中标志：避免 Refresh 引起的 LostKeyboardFocus 递归提交。</summary>
    private bool _committingTaskTitle;

    public SessionEditorWindow(MainWindow controller)
    {
        _controller = controller;
        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _autosaveTimer.Tick += async (_, _) =>
        {
            _autosaveTimer.Stop();
            await _controller.AutosaveSessionFromEditorAsync();
        };
        // 悬停判定改为轮询：不依赖 MouseEnter/MouseLeave——查看器全屏窗口开关会让
        // 系统重新派发进入/离开事件（假事件），事件驱动方案在这里必然出现
        // "退出后立刻重弹"。轮询只看"鼠标此刻在哪、停留多久"，免疫事件时序。
        _hoverPoll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _hoverPoll.Tick += HoverPoll_Tick;
        _hoverPoll.Start();   // ⚠️ 必须启动：此前漏了这一行，导致巡检从未运行、悬停完全失效

        _taskHintTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TaskHintDelayMs) };
        _taskHintTimer.Tick += TaskHintTimer_Tick;

        _taskDockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _taskDockTimer.Tick += (_, _) =>
        {
            _taskDockTimer.Stop();
            UpdateTaskDock();
        };

        InitializeComponent();
        _openedAt = DateTime.UtcNow;
        DataContext = controller;
        Closing += SessionEditorWindow_Closing;
        ExternalActivation.Hook(this, OnExternalActivationRequested);

        // 虚拟化列表的内部 ScrollViewer 才是滚动真源； routed 事件挂 AddHandler 才能拿到
        StepsList.AddHandler(ScrollViewer.ScrollChangedEvent,
            new ScrollChangedEventHandler((_, _) => ScheduleTaskDockUpdate()));
    }

    public string SessionTitle
    {
        get => SessionTitleBox.Text;
        set
        {
            _updatingTitle = true;
            SessionTitleBox.Text = value;
            _updatingTitle = false;
        }
    }

    public void SetSummary(string summary)
    {
    }

    public void RefreshSteps()
    {
        // 分段派生字段（所属任务名/颜色）必须跟着步骤重建，否则界面读到旧值（族 F1）
        TaskSegmenter.Stamp(_controller.Steps);
        StepsList.Items.Refresh();
        var hasSteps = _controller.Steps.Count > 0;
        EmptyState.Visibility = hasSteps ? Visibility.Collapsed : Visibility.Visible;
        StepsList.Visibility = hasSteps ? Visibility.Visible : Visibility.Collapsed;
        ScheduleTaskDockUpdate();
    }

    // ────────── 任务分段：交互入口 ──────────

    /// <summary>
    /// 左键：设为任务起点；双击：设为起点并进入改名。
    /// 双击时第一下已经把起点建好，所以这里"激活"是幂等的（已激活不重复激活，见 SetTaskStart）。
    /// </summary>
    private void StepBadge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            SetTaskStart(step, true);
            BeginTaskTitleEdit(step);
        }
        else
        {
            SetTaskStart(step, true);
        }

        HideTaskHint();
        e.Handled = true;
    }

    /// <summary>右键：取消任务起点（这一段并入上一个任务）。未激活的数字右键不做任何事。</summary>
    private void StepBadge_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step || !step.IsTaskStart)
        {
            return;
        }

        SetTaskStart(step, false);
        HideTaskHint();
        e.Handled = true;
    }

    private void StepBadge_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not FrameworkElement anchor || anchor.DataContext is not RecordedStep step)
        {
            return;
        }

        _hintAnchor = anchor;
        _hintStep = step;
        _taskHintTimer.Stop();
        _taskHintTimer.Start();
    }

    private void StepBadge_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _taskHintTimer.Stop();
        HideTaskHint();
    }

    /// <summary>提示只在"悬停不动"时存在：鼠标一开始移动就收起（用户明确要求的行为）。</summary>
    private void Window_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (TaskHintPanel is null || TaskHintPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (Math.Abs(position.X - _hintShownAt.X) + Math.Abs(position.Y - _hintShownAt.Y) > 3)
        {
            HideTaskHint();
        }
    }

    private void TaskHintTimer_Tick(object? sender, EventArgs e)
    {
        _taskHintTimer.Stop();
        if (_hintAnchor is null || _hintStep is null || !_hintAnchor.IsMouseOver)
        {
            return;
        }

        var (title, body) = BuildTaskHint(_hintStep);
        TaskHintTitle.Text = title;
        TaskHintBody.Text = body;

        // 位置直接按"徽章在窗口里的相对坐标"算：右移一个徽章宽再留 10px
        try
        {
            var origin = _hintAnchor.TransformToAncestor(this).Transform(new Point(0, 0));
            TaskHintPanel.Margin = new Thickness(origin.X + _hintAnchor.ActualWidth + 10, Math.Max(8, origin.Y - 6), 0, 0);
            TaskHintPanel.Visibility = Visibility.Visible;
        }
        catch (Exception)
        {
            return;   // 徽章已被回收（滚动）⇒ 本轮不显示
        }
        _hintShownAt = Mouse.GetPosition(this);
    }

    private void HideTaskHint()
    {
        if (TaskHintPanel is not null)
        {
            TaskHintPanel.Visibility = Visibility.Collapsed;
        }

        _hintAnchor = null;
        _hintStep = null;
    }

    private (string Title, string Body) BuildTaskHint(RecordedStep step)
    {
        if (step.IsTaskStart)
        {
            var segment = TaskSegmenter.Build(_controller.Steps)
                .FirstOrDefault(s => !s.IsUnassigned && s.StartIndex == step.Index);
            var name = string.IsNullOrWhiteSpace(step.TaskTitle) ? "未命名任务" : step.TaskTitle!.Trim();
            var title = segment is null
                ? $"任务：{name}"
                : segment.StartIndex == segment.EndIndex
                    ? $"任务：{name} · 步骤 {segment.StartIndex}"
                    : $"任务：{name} · 步骤 {segment.StartIndex}–{segment.EndIndex}";
            return (title, "双击：重命名\n右键：取消起点（并入上一个任务）");
        }

        return ($"第 {step.Index} 步 · 还不是任务起点", "左键：设为任务起点\n双击：设为起点并命名");
    }

    /// <summary>开启/关闭任务起点。颜色取"还没被占用的色号"——纯随机在 4~5 个任务时很容易撞色。</summary>
    private void SetTaskStart(RecordedStep step, bool on)
    {
        if (step.IsTaskStart == on)
        {
            return;
        }

        if (on)
        {
            var used = new HashSet<int>();
            foreach (var other in _controller.Steps)
            {
                if (other.IsTaskStart && other.TaskColorIndex >= 0 && other.TaskColorIndex < TaskSegmenter.PaletteSize)
                {
                    used.Add(other.TaskColorIndex);
                }
            }

            if (step.TaskColorIndex < 0
                || step.TaskColorIndex >= TaskSegmenter.PaletteSize
                || used.Contains(step.TaskColorIndex))
            {
                step.TaskColorIndex = TaskSegmenter.NextFreeColorIndex(_controller.Steps);
            }
        }

        step.IsTaskStart = on;
        RefreshTaskView();
    }

    private void RefreshTaskView()
    {
        TaskSegmenter.Stamp(_controller.Steps);
        StepsList.Items.Refresh();
        ScheduleTaskDockUpdate();
        if (IsLoaded)
        {
            ScheduleAutosave();
        }
    }

    // ────────── 任务改名（在步骤卡片顶部就地编辑） ──────────

    private void BeginTaskTitleEdit(RecordedStep step)
    {
        foreach (var other in _controller.Steps)
        {
            other.IsTaskTitleEditing = false;
        }

        _editingTaskStep = step;
        _editingTaskTitleBackup = step.TaskTitle;
        step.IsTaskTitleEditing = true;
        StepsList.Items.Refresh();

        // 容器可能还没实例化（虚拟化）：先滚到可见，再在生成的模板里找输入框并聚焦
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                StepsList.ScrollIntoView(step);
                StepsList.UpdateLayout();
                var box = FindTaskTitleEditor(StepsList);
                if (box is not null)
                {
                    box.Focus();
                    box.SelectAll();
                }
            }
            catch (Exception)
            {
                // 拿不到焦点不算致命：用户再双击一次即可
            }
        }), DispatcherPriority.Loaded);
    }

    private void TaskTitleEditor_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            CommitTaskTitleEdit(step, keepEdit: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CommitTaskTitleEdit(step, keepEdit: false);
            e.Handled = true;
        }
    }

    private void TaskTitleEditor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step || !step.IsTaskTitleEditing)
        {
            return;
        }

        CommitTaskTitleEdit(step, keepEdit: true);
    }

    private void CommitTaskTitleEdit(RecordedStep step, bool keepEdit)
    {
        if (_committingTaskTitle)
        {
            return;
        }

        _committingTaskTitle = true;
        try
        {
            if (!keepEdit)
            {
                step.TaskTitle = _editingTaskTitleBackup;   // Esc：回滚到进入编辑前的名字
            }

            step.TaskTitle = string.IsNullOrWhiteSpace(step.TaskTitle) ? null : step.TaskTitle!.Trim();
            step.IsTaskTitleEditing = false;
            _editingTaskStep = null;
            _editingTaskTitleBackup = null;
            TaskSegmenter.Stamp(_controller.Steps);
            StepsList.Items.Refresh();
            ScheduleTaskDockUpdate();
            if (IsLoaded)
            {
                ScheduleAutosave();
            }
        }
        finally
        {
            _committingTaskTitle = false;
        }
    }

    // ────────── 悬浮目录（任务起点滚出视口后钉在左栏） ──────────

    private void ScheduleTaskDockUpdate()
    {
        if (!IsLoaded)
        {
            return;
        }

        _taskDockTimer.Stop();
        _taskDockTimer.Start();
    }

    /// <summary>
    /// 判断"哪些任务起点已经滚出视口顶部"。
    /// 虚拟化下不能靠像素估算：先找**第一个已实例化的项**，它之前的项必然已经滚过去了；
    /// 已实例化的项再用相对视口的 Y 坐标判定（超过顶部 8px 算滚过）。
    /// </summary>
    private void UpdateTaskDock()
    {
        if (TaskDock is null)
        {
            return;
        }

        var passed = new List<RecordedStep>();
        var scrollViewer = FindVisualChild<ScrollViewer>(StepsList);
        if (scrollViewer is not null && StepsList.Items.Count > 0)
        {
            var firstRealized = -1;
            for (var i = 0; i < StepsList.Items.Count; i++)
            {
                if (StepsList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement)
                {
                    firstRealized = i;
                    break;
                }
            }

            if (firstRealized >= 0)
            {
                for (var i = 0; i < _controller.Steps.Count; i++)
                {
                    var step = _controller.Steps[i];
                    if (!step.IsTaskStart)
                    {
                        continue;
                    }

                    if (i < firstRealized)
                    {
                        passed.Add(step);
                        continue;
                    }

                    if (StepsList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
                    {
                        continue;
                    }

                    try
                    {
                        var y = container.TransformToAncestor(scrollViewer).Transform(new Point(0, 0)).Y;
                        if (y < -8)
                        {
                            passed.Add(step);
                        }
                    }
                    catch (Exception)
                    {
                        // 容器正在被回收等瞬态情形：本轮跳过，下一轮再判
                    }
                }
            }
        }

        var signature = string.Join(",", passed.Select(step => step.Id));
        if (signature == _taskDockSignature)
        {
            return;
        }

        _taskDockSignature = signature;
        TaskDock.Children.Clear();

        foreach (var step in passed)
        {
            var task = step;
            var button = new Button
            {
                Style = (Style)FindResource("TaskDockButton"),
                Background = TaskPalette.Fill(step.TaskColorIndex),
                BorderBrush = TaskPalette.Accent(step.TaskColorIndex),
                Content = step.Index,
                ToolTip = string.IsNullOrWhiteSpace(step.TaskTitle)
                    ? $"任务起点 · 第 {step.Index} 步"
                    : $"{step.TaskTitle!.Trim()} · 第 {step.Index} 步",
                Tag = step
            };
            button.Click += (_, _) => JumpToStep(task);
            TaskDock.Children.Add(button);
        }
    }

    private void JumpToStep(RecordedStep step)
    {
        StepsList.ScrollIntoView(step);
        ScheduleTaskDockUpdate();
    }

    private static TextBox? FindTaskTitleEditor(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox box && box.Tag as string == "TaskTitleEditor" && box.IsVisible)
            {
                return box;
            }

            if (FindTaskTitleEditor(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindVisualChild<T>(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private async void BackToRecorder_Click(object sender, RoutedEventArgs e)
    {
        await _controller.BackToSavedSessionsFromEditorAsync();
    }

    /// <summary>
    /// 点击标题框之外的任何地方 → 结束标题编辑（失焦即触发保存）。
    /// WPF 里点空白区域不会自动移走键盘焦点，所以必须显式处理。
    /// </summary>
    private void Window_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!SessionTitleBox.IsKeyboardFocusWithin)
        {
            return;
        }
        if (e.OriginalSource is System.Windows.DependencyObject src && IsWithin(src, SessionTitleBox))
        {
            return;   // 点在标题框内部：继续编辑
        }
        System.Windows.Input.Keyboard.ClearFocus();   // 触发 LostFocus → 保存
    }

    private static bool IsWithin(System.Windows.DependencyObject? node, System.Windows.DependencyObject ancestor)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, ancestor))
            {
                return true;
            }
            node = VisualTreeSafe.GetParentSafe(node);
        }
        return false;
    }

    private async void StartNewRecording_Click(object sender, RoutedEventArgs e)
    {
        await _controller.StartNewRecordingFromEditorAsync();
    }

    private async void RecordMore_Click(object sender, RoutedEventArgs e)
    {
        await _controller.StartRecordingFromEditorAsync();
    }

    private async void SaveSession_Click(object sender, RoutedEventArgs e)
    {
        await _controller.SaveSessionFromEditorAsync();
    }

    private async void ExportMarkdown_Click(object sender, RoutedEventArgs e)
    {
        await _controller.ExportMarkdownFromEditorAsync();
    }

    /// <summary>每 100ms 判定一次：鼠标在哪张缩略图上、停留了多久、是否已有触发资格。</summary>
    private void HoverPoll_Tick(object? sender, EventArgs e)
    {
        try
        {
            HoverPollCore();
        }
        catch (Exception)
        {
            // 巡检是后台定时任务，任何异常都不该让整个应用退出；
            // 出现异常时只丢弃本轮判定，下一轮继续。
            _hoverCandidate = null;
            _hoverArmed = false;
        }
    }

    private void HoverPollCore()
    {
        // 第一段：查看器开着时只认窗口状态，鼠标判定一律暂停。
        if (ScreenshotViewerWindow.IsOpen)
        {
            _hoverCandidate = null;
            _hoverArmed = false;
            return;
        }

        // 第二段：窗口刚关闭 → 做一次"交接判定"，据此刻鼠标位置决定是否恢复触发资格。
        if (_suppressNextPoll)
        {
            _suppressNextPoll = false;
            _hoverCandidate = null;
            _hoverArmed = GetStepUnderMouse() is null;   // 鼠标不在图上 ⇒ 恢复资格；仍在图上 ⇒ 保持刹车
            return;
        }

        var step = GetStepUnderMouse();
        if (step is null)
        {
            // 鼠标离开所有缩略图 ⇒ 恢复触发资格（下次进入即走正常悬停）
            _hoverArmed = true;
            _hoverCandidate = null;
            return;
        }

        // 仍在同一张图上且尚未恢复资格 ⇒ 不触发（这就是"退出后不重弹"的实现点）
        if (!_hoverArmed)
        {
            _hoverCandidate = null;
            return;
        }

        if (!ReferenceEquals(step, _hoverCandidate))
        {
            _hoverCandidate = step;
            _hoverSince = DateTime.UtcNow;
            return;
        }

        if ((DateTime.UtcNow - _hoverSince).TotalMilliseconds >= HoverDelayMs)
        {
            _hoverCandidate = null;
            _hoverArmed = false;
            _controller.ViewScreenshotByStep(step, OnViewerClosed);
        }
    }

    private const double HoverDelayMs = 400;

    /// <summary>
    /// 单击缩略图：明确要查看，立即打开（不等悬停延迟），并清掉刹车。
    /// 这是"退出后鼠标仍在图上"时唯一能再次打开的入口。
    /// </summary>
    private void ScreenshotThumb_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ScreenshotViewerWindow.IsOpen)
        {
            return;
        }
        // 防抖：窗口刚打开的瞬间收到点击＝跨窗口误击中（双击存档卡片的尾巴），忽略。
        if ((DateTime.UtcNow - _openedAt).TotalMilliseconds < 500)
        {
            return;
        }
        if ((sender as FrameworkElement)?.DataContext is not RecordedStep step)
        {
            return;
        }

        _hoverCandidate = null;
        _hoverArmed = false;
        _controller.ViewScreenshotByStep(step, OnViewerClosed);
        e.Handled = true;
    }

    /// <summary>查看器关闭（Esc / 右键 / 点遮罩 / 任何方式）：下一个轮询再抑制鼠标下的那张图。</summary>
    /// <summary>别的实例点了"再运行一次"：把查看器叫到前台（主界面已关时这是用户唯一能操作的界面）。</summary>
    private void OnExternalActivationRequested()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
    }

    private void OnViewerClosed()
    {
        _suppressNextPoll = true;
        _hoverCandidate = null;
    }

    /// <summary>
    /// 鼠标是否正停在某张截图缩略图上——只认带 Tag="ScreenshotThumb" 的那个边框。
    /// 不能只认"DataContext 是步骤"：整张步骤卡片（含标题、按钮、正文）的数据对象都是步骤，
    /// 那样鼠标停在卡片文字区也会被判成"在图上"，导致误触发。
    /// </summary>
    private static RecordedStep? GetStepUnderMouse()
    {
        var dep = System.Windows.Input.Mouse.DirectlyOver as System.Windows.DependencyObject;
        while (dep is not null)
        {
            if (dep is System.Windows.FrameworkElement fe
                && fe.Tag as string == "ScreenshotThumb"
                && fe.DataContext is RecordedStep step)
            {
                return step;
            }
            dep = VisualTreeSafe.GetParentSafe(dep);
        }
        return null;
    }

    private async void EditScreenshot_Click(object sender, RoutedEventArgs e)
    {
        await _controller.EditScreenshotFromEditorAsync(sender);
    }

    private async void CaptureStepScreenshot_Click(object sender, RoutedEventArgs e)
    {
        await _controller.CaptureScreenshotForStepFromEditorAsync(sender);
    }

    private async void ImportScreenshot_Click(object sender, RoutedEventArgs e)
    {
        await _controller.ImportScreenshotForStepFromEditorAsync(sender);
    }

    private async void PasteScreenshot_Click(object sender, RoutedEventArgs e)
    {
        await _controller.PasteScreenshotForStepFromEditorAsync(sender);
    }

    private void MoveStepUp_Click(object sender, RoutedEventArgs e)
    {
        _controller.MoveStepUpFromEditor(sender);
    }

    private async void InsertManualStepBelow_Click(object sender, RoutedEventArgs e)
    {
        await _controller.InsertManualStepBelowFromEditorAsync(sender);
    }

    private void MoveStepDown_Click(object sender, RoutedEventArgs e)
    {
        _controller.MoveStepDownFromEditor(sender);
    }

    private void DeleteStep_Click(object sender, RoutedEventArgs e)
    {
        _controller.DeleteStepFromEditor(sender);
    }

    private void SessionTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_updatingTitle)
        {
            _controller.SetSessionTitleFromEditor(SessionTitleBox.Text);
            ScheduleAutosave();
        }
    }

    private void StepTextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
        {
            ScheduleAutosave();
        }
    }

    private void ScheduleAutosave()
    {
        _autosaveTimer.Stop();
        _autosaveTimer.Start();
    }

    private async void TextEdit_LostFocus(object sender, RoutedEventArgs e)
    {
        _autosaveTimer.Stop();
        await _controller.AutosaveSessionFromEditorAsync();
    }

    private void SessionEditorWindow_Closing(object? sender, CancelEventArgs e)
    {
        _autosaveTimer.Stop();
        _hoverPoll.Stop();
        _controller.EditorWindowClosed(this);
    }
}
