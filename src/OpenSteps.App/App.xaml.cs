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

    private const string SingleInstanceMutexName = "Global\\OpenSteps.StepRecorder.SingleInstance";



    private static void LogSingleInstance(string message)
    {
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_instance.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}\n");
        }
        catch (Exception)
        {
            // 日志失败不影响启动
        }
    }

    /// <summary>查找同名的其他实例（含没有单实例锁的旧版本）。</summary>
    private static System.Diagnostics.Process? FindSiblingInstance()
    {
        // 单文件发布后进程名是 exe 文件名；开发/调试时是程序集名，两种都要查。
        string[] names = ["步骤记录器-中文版", "OpenSteps.App"];
        foreach (var name in names)
        {
            try
            {
                foreach (var process in System.Diagnostics.Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (process.Id == Environment.ProcessId)
                        {
                            continue;
                        }

                        // 只有"真的在运行"（有主窗口）才拦。
                        // 否则一个挂起/僵尸残留进程会让程序**永远无法启动**
                        // （实测遇到过：某进程连任务管理器都无法结束）。
                        var hasWindow = process.MainWindowHandle != IntPtr.Zero;
                        LogSingleInstance($"查名 {name}: Id={process.Id} 自身={Environment.ProcessId} 有窗口={hasWindow}");
                        if (hasWindow)
                        {
                            return process;
                        }
                    }
                    catch (Exception)
                    {
                        // 拿不到 Id 就当没有
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
            catch (Exception)
            {
                // 查询失败时按"没有其他实例"处理，不阻塞启动
            }
        }

        return null;
    }

    /// <summary>
    /// 请已经在运行的那个实例把它的窗口叫到前台。
    ///
    /// ⚠️ 不再用 `ShowWindow(SW_RESTORE)`：WPF 窗口被 Hide() 后，Win32 可见性与 WPF 的 IsVisible
    /// 是两套状态，外部强行 ShowWindow 只会显示一个**没有内容的透明窗口**（实测：native_visible
    /// 由 False 变 True 而 WPF 仍认为隐藏）。现在改为投递一条自定义消息，由已运行实例在 UI 线程
    /// 自己 Show()/Activate()，两套状态才会一致。
    /// </summary>
    private static void ActivateRunningInstance()
    {
        try
        {
            ExternalActivation.RequestActivation();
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

        // 进程名兜底：Mutex 只能约束"知道并检查它"的进程，
        // 旧版本程序里根本没有这把锁——它照样能启动，于是两套全局钩子抢同一个快捷键
        // （实测：按一次 F9 出现两个录制、两条通知、两个查看器）。
        // 这里按**进程名**再查一遍，连旧版本一起挡住。
        var sibling = FindSiblingInstance();
        if (sibling is not null)
        {
            // 不弹模态提示：把已有实例的窗口拉到前台就是最好的反馈。
            // 弹框会卡住第二个进程，用户还得再点一次确定。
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
        // 进程级兜底：UI 线程之外的异常不会被 DispatcherUnhandledException 捕获，
        // 那种情况表现为"直接闪退且没有任何日志"。这里把现场写下来。
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_fatal.txt"),
                    $"{DateTimeOffset.Now:O} 进程级未处理异常：\n{args.ExceptionObject}\n\n");
            }
            catch (Exception)
            {
                // 连日志都写不了就没办法了
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_fatal.txt"),
                    $"{DateTimeOffset.Now:O} 未观测的任务异常：\n{args.Exception}\n\n");
            }
            catch (Exception)
            {
                // 同上
            }

            args.SetObserved();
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
