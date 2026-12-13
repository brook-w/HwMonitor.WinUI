using Microsoft.UI.Xaml;

namespace HwMonitor;

public partial class App : Application
{
    private MainWindow? window;
    private EventWaitHandle? signal;
    private RegisteredWaitHandle? listener;
    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Environment.GetCommandLineArgs().Contains("--ene-render"))
        {
            Environment.ExitCode = Task.Run(MaxsunLighting.Render).GetAwaiter().GetResult();
            Exit();
            return;
        }
        signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HwMonitor.OpenWindow", out bool first);
        if (!first)
        {
            signal.Set();
            signal.Dispose();
            Exit();
            return;
        }
        window = new MainWindow();
        var queue = window.DispatcherQueue;
        listener = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
            queue.TryEnqueue(window.ShowMonitor), null, Timeout.Infinite, false);
        window.Closed += (_, _) =>
        {
            listener.Unregister(null);
            signal.Dispose();
        };
        window.Activate();
    }
}
