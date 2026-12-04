using System.Configuration;
using System.Data;
using System.Windows;

namespace OpenSteps.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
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

