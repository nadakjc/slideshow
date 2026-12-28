using System.IO;
using System.Windows;

namespace SlideShow;

public partial class App : Application
{
    /// <summary>
    /// SlideShow.exe [--play] [--data folder] [files, folders or a .slideshow list]
    /// --play starts immediately; --data keeps settings in the given folder.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SlideShow");
        var play = false;
        var paths = new List<string>();
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i] == "--play") play = true;
            else if (e.Args[i] == "--data" && i + 1 < e.Args.Length) data = Path.GetFullPath(e.Args[++i]);
            else paths.Add(e.Args[i]);
        }

        Log.Open(Path.Combine(data, "log.txt"));
        Log.Write($"start {typeof(App).Assembly.GetName().Version} {Environment.OSVersion}");
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write("fatal " + a.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write("task-error " + a.Exception); a.SetObserved(); };
        DispatcherUnhandledException += (_, a) =>
        {
            Log.Write("ui-error " + a.Exception);
            a.Handled = true;
            MessageBox.Show("문제가 발생했습니다.\n" + a.Exception.Message, "SlideShow", MessageBoxButton.OK, MessageBoxImage.Warning);
        };

        _ = Vlc.Warm();
        var window = new MainWindow(data);
        MainWindow = window;
        window.Show();
        window.OpenFromCommandLine(paths, play);
    }
}
