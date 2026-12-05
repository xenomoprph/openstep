using System.Configuration;
using System.Data;
using System.Windows;

namespace OpenSteps.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    /// <summary>
    /// 声明本进程的应用标识。不设置时，Windows 通知（托盘气泡转成的系统通知）
    /// 会用一个自动生成的乱码标识当标题 —— 这就是截图里那串 ".□□□00030000…"。
    /// </summary>
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID("OpenSteps.StepRecorder");
        }
        catch
        {
            // 设置失败不影响主流程（只是通知标题会退化）
        }

        DispatcherUnhandledException += (_, args) =>
        {
            // 记录到日志用于排查，但不让界面线程的未处理异常直接结束进程：
            // 对用户而言"闪退"比"某个功能暂时失效"糟糕得多。
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_crash.txt"),
                args.Exception.ToString() + "\n\n");
            args.Handled = true;
        };
        base.OnStartup(e);
    }
}

