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
    private readonly DispatcherTimer _hoverTimer;
    private object? _hoverTarget;
    // 关闭查看器时鼠标停留的那张缩略图（按数据对象记录，控件重建不影响判断）
    private RecordedStep? _suppressHoverStep;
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
        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _hoverTimer.Tick += HoverTimer_Tick;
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

    private void ScreenshotThumb_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        // 查看器开着时的一切进入事件都是假事件（覆盖/控件重建所致），一律不触发。
        if (ScreenshotViewerWindow.IsOpen)
        {
            return;
        }
        // 刚关闭查看器且鼠标仍停留的那张图处于抑制态，
        // 必须等它真正被 MouseLeave 解除后才能再次触发。
        if (sender is FrameworkElement fe && fe.DataContext == _suppressHoverStep)
        {
            return;
        }
        _hoverTarget = sender;
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private void ScreenshotThumb_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverTimer.Stop();
        _hoverTarget = null;
        // 延迟一帧再评估鼠标位置——此刻命中测试可能正处于控件重建/窗口开关的过渡期。
        // 等系统稳定后：鼠标确实不在被抑制的那张图上，才解除抑制。
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            if (GetStepUnderMouse() != _suppressHoverStep)
            {
                _suppressHoverStep = null;
            }
        }));
    }

    private void HoverTimer_Tick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        var target = _hoverTarget;
        _hoverTarget = null;
        if (target is null || ScreenshotViewerWindow.IsOpen)
        {
            return;
        }
        _controller.ViewScreenshotFromEditor(target, OnViewerClosed);
    }

    /// <summary>查看器关闭后延迟一帧：鼠标停在哪张图上，就抑制哪张，防止退出即重弹。</summary>
    private void OnViewerClosed()
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _suppressHoverStep = GetStepUnderMouse();
        }));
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
        _controller.EditorWindowClosed(this);
    }
}
