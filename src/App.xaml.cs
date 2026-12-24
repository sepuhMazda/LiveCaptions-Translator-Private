using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.utils;

namespace LiveCaptionsTranslator
{
    public partial class App : Application
    {
        private static Mutex? _instanceMutex;
        private static bool _ownsInstance;

        public App()
        {
            TouchScrollHelper.Register();
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _instanceMutex = new Mutex(true, @"Local\LiveCaptionsTranslator_SingleInstance", out bool createdNew);
            if (!createdNew)
            {
                TryFocusExistingWindow();
                AppError.ShowMessage(
                    AppError.Localize("Loc.Error.AlreadyRunning",
                        "LiveCaptions Translator is already running. If the window is hidden or elevated, close \"LiveCaptionsTranslator\" and \"LiveCaptions\" in Task Manager and try again."),
                    icon: MessageBoxImage.Information);
                Shutdown(0);
                return;
            }
            _ownsInstance = true;

            LocalizationManager.ApplyLanguage(Translator.Setting?.UILanguage);
            ThemeManager.ApplyTheme(
                Translator.Setting?.AppTheme ?? Utils.AppThemeMode.System,
                Translator.Setting?.UseSystemAccent ?? true);
            Translator.InitializeLanguageSyncOnStartup();
            if (Translator.Setting is { HasUnbackedUpLoadFailure: false })
                Translator.Setting.Save();
            string touchDevices = string.Join(",", Tablet.TabletDevices.Cast<TabletDevice>().Select(d => d.Type));
            AppError.LogInfo("App.Startup",
                $"Started ({AppError.BuildRuntimeSnapshot()}) | OS={Environment.OSVersion.Version} | Touch={Tablet.TabletDevices.Count}({touchDevices})");

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            mainWindow.Show();

            _ = Translator.BeginInitializeLiveCaptionsAsync();
            Task.Run(() => Translator.SyncLoop());
            Task.Run(() => Translator.TranslateLoop());
            Task.Run(() => Translator.DisplayLoop());
            if (Translator.IsAudioPipelineActive)
                Task.Run(() => Translator.SyncTwoWayPipeline());
        }

        private static void TryFocusExistingWindow()
        {
            try
            {
                int currentId = Environment.ProcessId;
                foreach (var proc in Process.GetProcessesByName("LiveCaptionsTranslator"))
                {
                    using (proc)
                    {
                        if (proc.Id != currentId && proc.MainWindowHandle != nint.Zero)
                        {
                            WindowsAPI.ShowWindow(proc.MainWindowHandle, WindowsAPI.SW_RESTORE);
                            WindowsAPI.SetForegroundWindow(proc.MainWindowHandle);
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Ignore if existing instance runs at higher privileges (UIPI).
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (MainWindow != null && MainWindow.IsLoaded)
            {
                AppError.NotifyOperator("UI", e.Exception, showSnackbar: true);
                e.Handled = true;
                return;
            }

            AppError.ShowFatal("UI.Startup", e.Exception);
            e.Handled = true;
            Shutdown(1);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is not Exception ex)
                return;

            string logPath = AppError.Log("AppDomain.Unhandled", ex);
            if (e.IsTerminating)
                AppError.ShowMessage(AppError.FormatUserMessage(ex), logPath, MessageBoxImage.Error);
        }

        private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            AppError.Log("Task.Unobserved", e.Exception);
            e.SetObserved();
        }

        private static void OnProcessExit(object? sender, EventArgs e)
        {
            if (!_ownsInstance)
                return;

            models.Setting.FlushPendingSave();
            Translator.ShutdownTwoWayPipeline();

            if (Translator.Window != null)
            {
                LiveCaptionsHandler.RestoreLiveCaptions(Translator.Window);
                LiveCaptionsHandler.KillLiveCaptions(Translator.Window);
            }

            try
            {
                _instanceMutex?.ReleaseMutex();
            }
            catch
            {
            }
            _instanceMutex?.Dispose();
        }
    }
}
