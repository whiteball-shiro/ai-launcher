using System;
using System.Threading;
using System.Windows;
using AILauncher.Views;

[assembly: System.Reflection.AssemblyTitle("AI Launcher")]
[assembly: System.Reflection.AssemblyProduct("AI Launcher")]
[assembly: System.Reflection.AssemblyVersion("0.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.2.0.0")]

namespace AILauncher
{
    public partial class App : Application
    {
        private const string InstanceName = @"Local\AILauncher.8A4F2B1D.Instance";
        private const string WakeName = @"Local\AILauncher.8A4F2B1D.Wake";
        private Mutex _instance;
        private EventWaitHandle _wakeEvent;
        private RegisteredWaitHandle _wakeRegistration;
        private bool _ownsInstance;

        public static bool Demo { get; private set; }
        public static string ScreenshotOutputPath { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            Demo = Array.Exists(e.Args, a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
            for (int i = 0; i < e.Args.Length - 1; i++)
            {
                if (string.Equals(e.Args[i], "--screenshot", StringComparison.OrdinalIgnoreCase))
                {
                    ScreenshotOutputPath = e.Args[i + 1];
                    break;
                }
            }

            if (!Demo && string.IsNullOrEmpty(ScreenshotOutputPath))
            {
                _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeName);
                _instance = new Mutex(true, InstanceName, out _ownsInstance);
                if (!_ownsInstance)
                {
                    _wakeEvent.Set();
                    Shutdown();
                    return;
                }
            }

            base.OnStartup(e);
            var window = new MainWindow();
            MainWindow = window;
            window.Show();

            if (_wakeEvent != null)
            {
                _wakeRegistration = ThreadPool.RegisterWaitForSingleObject(_wakeEvent,
                    delegate
                    {
                        if (!Dispatcher.HasShutdownStarted)
                            Dispatcher.BeginInvoke(new Action(window.RestoreFromTray));
                    }, null, Timeout.Infinite, false);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_wakeRegistration != null)
                _wakeRegistration.Unregister(null);
            if (_wakeEvent != null)
                _wakeEvent.Dispose();
            if (_instance != null)
            {
                if (_ownsInstance)
                    _instance.ReleaseMutex();
                _instance.Dispose();
            }
            base.OnExit(e);
        }
    }
}
