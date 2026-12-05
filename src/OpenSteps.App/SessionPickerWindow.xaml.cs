using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenSteps.Core.Models;
using WinForms = System.Windows.Forms;

namespace OpenSteps.App;

public partial class SessionPickerWindow : Window, INotifyPropertyChanged
{
    private readonly MainWindow _controller;
    private int _sessionGridColumns = 1;

    public SessionPickerWindow(MainWindow controller)
    {
        _controller = controller;
        Sessions = [];
        InitializeComponent();
        DataContext = this;
        Loaded += async (_, _) => await RefreshSessionsAsync();
        Closed += (_, _) => _controller.SessionPickerClosed(this);

        // 重新可见时自动刷新：录制结束会产生新会话，而本窗口只是被挡在后面、
        // 并未关闭，不刷新就会一直显示打开时的旧列表。
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible)
            {
                await RefreshSessionsAsync();
            }
        };
    }

    public ObservableCollection<SessionSummary> Sessions { get; }

    public int SessionGridColumns
    {
        get => _sessionGridColumns;
        private set
        {
            if (_sessionGridColumns == value)
            {
                return;
            }

            _sessionGridColumns = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>false＝按录制完成时刻（默认，编辑不影响顺序）；true＝按最后修改时间。</summary>
    private bool _sortByUpdated;

    /// <summary>直接开始一次全新录制（不经过主界面，避免多窗口并存）。</summary>
    private async void StartNewRecording_Click(object sender, RoutedEventArgs e)
    {
        // 不要在这里 Close()：启动内核会统一关闭所有窗口，
        // 自己先关会造成"关两次"+ 回调里刷新已销毁窗口（实测这一路径会闪退）。
        await _controller.StartNewRecordingFromPickerAsync();
    }

    private async void ToggleSort_Click(object sender, RoutedEventArgs e)
    {
        _sortByUpdated = !_sortByUpdated;
        SortModeText.Text = _sortByUpdated ? "按修改时间" : "按录制时间";
        await RefreshSessionsAsync();
    }

    public async Task RefreshSessionsAsync()
    {
        Sessions.Clear();
        foreach (var session in await _controller.ListSavedSessionsAsync(_sortByUpdated))
        {
            Sessions.Add(session);
        }

        SessionGridColumns = Math.Clamp(Sessions.Count, 1, 3);
        EmptyText.Visibility = Sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_controller.SessionsRootDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = _controller.SessionsRootDirectory,
            UseShellExecute = true
        });
    }

    private async void SessionCard_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FindAncestor<System.Windows.Controls.Button>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        await OpenSessionFromElementAsync(sender as FrameworkElement);
    }

    private async Task OpenSessionFromElementAsync(FrameworkElement? element)
    {
        if (element?.DataContext is not SessionSummary summary)
        {
            return;
        }

        await _controller.OpenSavedSessionAsync(summary.Id);
        Close();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SessionSummary summary)
        {
            return;
        }

        // 只有"加过星标"的条目才二次确认：星标的语义就是"这一条别误删"。
        // 未加星标的点一下即删 —— 清理几十条旧存档时不会被确认框拦住几十次。
        if (summary.IsStarred)
        {
            var result = WinForms.MessageBox.Show(
                $"“{summary.Title}”已加星标。\n\n确定删除吗？这会从本机删除该存档文件夹，且无法恢复。",
                "删除已加星标的存档",
                WinForms.MessageBoxButtons.YesNo,
                WinForms.MessageBoxIcon.Warning);
            if (result != WinForms.DialogResult.Yes)
            {
                return;
            }
        }

        await _controller.DeleteSavedSessionAsync(summary.Id);
        await RefreshSessionsAsync();
    }

    /// <summary>
    /// 切换星标。先改内存摘要让界面立刻变色，再落盘；
    /// 写盘失败则回滚内存值——不能让界面显示"已收藏"而磁盘里其实没记下来。
    /// </summary>
    private async void ToggleStar_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SessionSummary summary)
        {
            return;
        }

        var next = !summary.IsStarred;
        summary.IsStarred = next;

        try
        {
            await _controller.SetSessionStarredAsync(summary.Id, next);
        }
        catch (Exception)
        {
            summary.IsStarred = !next;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeSafe.GetParentSafe(current);
        }

        return null;
    }
}
