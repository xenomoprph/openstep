using System.ComponentModel;
using OpenSteps.Core.Models;
using System.Windows;
using System.Windows.Controls;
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
        InitializeComponent();
        _openedAt = DateTime.UtcNow;
        DataContext = controller;
        Closing += SessionEditorWindow_Closing;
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
        StepsList.Items.Refresh();
        var hasSteps = _controller.Steps.Count > 0;
        EmptyState.Visibility = hasSteps ? Visibility.Collapsed : Visibility.Visible;
        StepsList.Visibility = hasSteps ? Visibility.Visible : Visibility.Collapsed;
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
