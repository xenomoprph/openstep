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
    private RecordedStep? _suppressHoverStep;
    private bool _suppressNextPoll;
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
        InitializeComponent();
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

    /// <summary>每 100ms 判定一次：鼠标在哪张缩略图上、停留了多久、是否需要抑制。</summary>
    private void HoverPoll_Tick(object? sender, EventArgs e)
    {
        // 查看器开着时不做任何判定（避免在覆盖期间累积候选）。
        if (ScreenshotViewerWindow.IsOpen)
        {
            _hoverCandidate = null;
            return;
        }

        // 刚关闭查看器：等这一轮（窗口已彻底消失）再确定要抑制哪张图。
        if (_suppressNextPoll)
        {
            _suppressNextPoll = false;
            _suppressHoverStep = GetStepUnderMouse();
            _hoverCandidate = null;
            return;
        }

        var step = GetStepUnderMouse();
        if (step is null)
        {
            _hoverCandidate = null;
            return;
        }

        // 抑制解除的唯一条件：鼠标已经不在被抑制的那张图上了。
        if (_suppressHoverStep is not null && !ReferenceEquals(step, _suppressHoverStep))
        {
            _suppressHoverStep = null;
        }

        if (ReferenceEquals(step, _suppressHoverStep))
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
            _controller.ViewScreenshotByStep(step, OnViewerClosed);
        }
    }

    private const double HoverDelayMs = 400;

    /// <summary>查看器关闭（Esc / 右键 / 点遮罩 / 任何方式）：下一个轮询再抑制鼠标下的那张图。</summary>
    private void OnViewerClosed()
    {
        _suppressNextPoll = true;
        _hoverCandidate = null;
    }

    /// <summary>沿视觉树向上找鼠标所在元素的数据对象（控件重建不影响这个判断）。</summary>
    private static RecordedStep? GetStepUnderMouse()
    {
        var dep = System.Windows.Input.Mouse.DirectlyOver as System.Windows.DependencyObject;
        while (dep is not null)
        {
            if (dep is System.Windows.FrameworkElement fe && fe.DataContext is RecordedStep step)
            {
                return step;
            }
            dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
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
