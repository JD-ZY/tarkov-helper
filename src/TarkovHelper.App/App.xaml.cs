using System.IO;
using System.Windows;
using TarkovHelper.Core;

namespace TarkovHelper.App;

public partial class App : Application
{
    // Only one copy at a time: two would both save progress and fight over
    // the screen capture. Opening it again brings the first one forward.
    private const string InstanceName = "TarkovHelper-JD-ZY";
    private Mutex? _instance;
    private EventWaitHandle? _wasOpenedAgain;

    public App()
    {
        // Something going wrong on one page shouldn't close the app in the
        // middle of a raid, but it should leave a trace.
        DispatcherUnhandledException += (_, e) =>
        {
            AppLog.Write("Unexpected problem", e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) => AppLog.Write("Unexpected problem in the background", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Write("The app has to close", e.ExceptionObject as Exception);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // "--data <folder>" keeps everything somewhere else, for trying out a
        // build without touching the player's own progress.
        var custom = Array.IndexOf(e.Args, "--data") is var at and >= 0 && at + 1 < e.Args.Length ? e.Args[at + 1] : null;
        var folder = custom ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TarkovHelper");
        AppLog.FilePath = Path.Combine(folder, "app.log");

        _wasOpenedAgain = new EventWaitHandle(false, EventResetMode.AutoReset, $"{InstanceName}-show");
        _instance = new Mutex(true, InstanceName, out var isFirst);
        if (!isFirst)
        {
            _wasOpenedAgain.Set();
            Shutdown();
            return;
        }

        var window = new MainWindow(folder, watchInput: true);
        MainWindow = window;
        ThreadPool.RegisterWaitForSingleObject(
            _wasOpenedAgain, (_, _) => Dispatcher.InvokeAsync(window.ComeForward), null, Timeout.Infinite, executeOnlyOnce: false);
        window.Show();
    }
}
