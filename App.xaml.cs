using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace MiniClaude;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length > 0)
        {
            int code = Cli.Run(e.Args);
            Shutdown(code);
            return;
        }

        _single = new Mutex(true, @"Local\MiniClaude.Pet", out bool first);
        if (!first)
        {
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, ex) => { Log.Write("UI error: " + ex.Exception); ex.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log.Write("fatal: " + ex.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log.Write("task error: " + ex.Exception); ex.SetObserved(); };

        System.Windows.Forms.Application.EnableVisualStyles();
        Log.Write("Mini Claude starting");
        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
