using System.Windows;
using System.Windows.Media;

namespace ShotForge.Tests;

/// <summary>
/// WPF allows one <see cref="Application"/> per process, and the app's windows need the shared theme (Theme.xaml).
/// This starts one on a dedicated UI thread and lets tests run work on it.
/// </summary>
internal static class WpfHost
{
    private static readonly Lazy<Application> Instance = new(Start);

    private static Application Start()
    {
        Application? created = null;
        using var ready = new ManualResetEventSlim();

        var thread = new Thread(() =>
        {
            // A plain Application, NOT ShotForge.App.App: constructing the real one makes WPF run its OnStartup once the
            // dispatcher starts, which would create a tray icon and register the user's real hotkeys inside the test process.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/ShotForge;component/Theme.xaml", UriKind.Absolute),
            });
            created = app;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        })
        { IsBackground = true, Name = "WPF test host" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        ready.Wait();
        return created!;
    }

    public static T Run<T>(Func<T> work) => Instance.Value.Dispatcher.Invoke(work);

    public static void Run(Action work) => Instance.Value.Dispatcher.Invoke(work);

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (T nested in Descendants<T>(child)) yield return nested;
        }
    }
}
