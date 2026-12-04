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
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_crash.txt"),
                args.Exception.ToString() + "\n\n");
        };
        base.OnStartup(e);
    }
}

