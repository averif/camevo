using System.Windows;
using System.Windows.Threading;

namespace Spike.App;

public sealed partial class App : Application
{
    private Mutex? _singleInstance;
    private bool _ownsMutex;
    private SpikeHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\WheelConvt.Spike", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("The WheelConvt spike is already running.", "WheelConvt spike");
            Shutdown();
            return;
        }

        // Every crash path removes the hooks and the overlay first.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Crash(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => SpikeLog.Write("Unobserved task exception: " + SpikeLog.Describe(a.Exception));

        _host = new SpikeHost(Dispatcher);
        var window = new MainWindow(_host);
        MainWindow = window;
        window.Show();
        _host.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        if (_ownsMutex)
        {
            _singleInstance?.ReleaseMutex();
        }

        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Crash(e.Exception);
        e.Handled = true;
        Shutdown(1);
    }

    private void Crash(Exception? ex)
    {
        SpikeLog.Write("CRASH: " + SpikeLog.Describe(ex));
        _host?.Dispose();
    }
}
