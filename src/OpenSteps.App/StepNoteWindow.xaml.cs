using System.Windows;
using System.Windows.Threading;

namespace OpenSteps.App;

/// <summary>
/// 录制中按 F8 弹出的置顶注释框：写下的内容会落到「最近一步」的注释里，
/// 关掉后录制继续。Enter 与 Esc 都算保存（用户口径：两个键都退出并保存）。
/// </summary>
public partial class StepNoteWindow : Window
{
    public StepNoteWindow(int stepIndex, string? stepTitle, string? existingNote)
    {
        InitializeComponent();
        Heading.Text = $"给第 {stepIndex} 步写注释";
        StepTitleText.Text = string.IsNullOrWhiteSpace(stepTitle) ? "（这一步还没有描述）" : stepTitle!.Trim();
        NoteBox.Text = existingNote?.Trim() ?? string.Empty;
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

    /// <summary>用户是否保存（点"保存"/Enter/Esc 都置 true；直接关窗口也走保存）。</summary>
    public bool Saved { get; private set; }

    public string NoteText => NoteBox.Text.Trim();

    public void FocusNoteBox()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            NoteBox.Focus();
            NoteBox.CaretIndex = NoteBox.Text.Length;
        });
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // 中文输入法开着时，Enter/Esc 会以 ImeProcessed 到达（e.Key 变成 ImeProcessed），
        // 必须看 ImeProcessedKey 才认得出真正的键——否则回车永远不会保存（实测踩过）。
        var key = e.Key == System.Windows.Input.Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            Commit();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Commit();

    private void Commit()
    {
        LogNote($"注释框 Commit：文本长度={NoteText.Length}");
        Saved = true;
        Close();
    }

    private void Window_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        try
        {
            DragMove();   // 无边框窗口：按住任意空白处可以拖走，免得挡住要看的界面
        }
        catch (InvalidOperationException)
        {
            // 鼠标已在别处松开时 DragMove 会抛，忽略即可
        }
    }
}
