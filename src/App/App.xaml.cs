using System.Windows;
using System.Windows.Threading;
using WheelConvt.App.Logging;
using WheelConvt.App.Resources;
using WheelConvt.Core.Settings;

namespace WheelConvt.App;

/// <summary>Single-instance tray app. Every crash path removes the hooks and kills the workers first.</summary>
public sealed partial class App : Application
{
    private readonly AppLog _log = new();
    private Mutex? _singleInstance;
    private bool _ownsMutex;
    private AppHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--self-test"))
        {
            // Install check: no hooks, no tray, no single-instance lock; just the sandboxed converter.
            var ok = await SelfTest.RunAsync(_log, Path.Combine(AppContext.BaseDirectory, "WheelConvt.Worker.exe"),
                e.Args.Contains("--require-media"), CancellationToken.None);
            Shutdown(ok ? 0 : 1);
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\WheelConvt.App", out _ownsMutex);
        if (!_ownsMutex)
        {
            if (!e.Args.Contains("--background"))
            {
                MessageBox.Show(Strings.AlreadyRunning, Strings.AppName);
            }

            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Crash(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => _log.Error("unobserved task exception: " + AppLog.Describe(a.Exception));

        try
        {
            _host = new AppHost(Dispatcher, _log, new SettingsStore(SettingsStore.DefaultPath));
            _host.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            _log.Error("startup failed: " + AppLog.Describe(ex));
            _host?.Dispose();
            MessageBox.Show(Strings.StartupFailed, Strings.AppName);
            Shutdown(1);
        }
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
        _log.Error("crash: " + AppLog.Describe(ex));
        _host?.Dispose();
    }
}
