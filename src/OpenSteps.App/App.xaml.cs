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


    /// <summary>
    /// 单实例锁：同一时间只允许一个进程运行。
    /// 多实例会同时装低级鼠标/键盘钩子与托盘图标，互相抢事件、抢托盘，
    /// 表现为"录制时好时坏""托盘图标消失"等难以复现的现象。
    /// </summary>
    private static Mutex? _singleInstanceMutex;

    private const string SingleInstanceMutexName = "Local\\OpenSteps.StepRecorder.SingleInstance";

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string windowName);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>把已经在运行的那个实例的窗口拉到前台，让用户明白"程序已经开着"。</summary>
    private static void ActivateRunningInstance()
    {
        try
        {
            var handle = FindWindow(null, "步骤记录器");
            if (handle == IntPtr.Zero)
            {
                return;
            }

            ShowWindow(handle, 9);   // SW_RESTORE
            SetForegroundWindow(handle);
        }
        catch (Exception)
        {
            // 激活失败不影响"只保留一个实例"这个目标
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // 单实例检查要在任何窗口/钩子创建之前
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            ActivateRunningInstance();
            Shutdown();
            return;
        }

        // 刻意不设置 AppUserModelID：本程序是免安装单文件，没有带 AUMID 的开始菜单快捷方式，
        // 系统解析不到显示名时会把原始标识字符串直接显示出来（那串 .□□□0003000000… 乱码）。
        // 不设置时，通知标题取 exe 的文件说明（部署版本为「步骤记录器」）。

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

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch (Exception)
        {
            // 未持有锁时释放会抛，忽略
        }

        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
