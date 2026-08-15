using System.Windows;
using HardcoreRollback.App.ViewModels;
using HardcoreRollback.App.Views;
using HardcoreRollback.Core.Services;
using HardcoreRollback.Core.State;

namespace HardcoreRollback.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private AppServices? _services;

    public App()
    {
        // Surface any unhandled exception instead of dying silently (this is a data-safety tool).
        DispatcherUnhandledException += (s, e) =>
        {
            HandleException("UI 线程未处理异常", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            HandleException("AppDomain 未处理异常", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            HandleException("后台任务未处理异常", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // Single-instance per Windows user (§19.1).
            _mutex = new Mutex(initiallyOwned: true, name: "HardcoreRollback_SingleInstance", out bool createdNew);
            if (!createdNew)
            {
                MessageBox.Show("HardcoreRollback 已在运行。", "HardcoreRollback",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            AppPaths.EnsureCreated();
            new SecretService().CleanupStaleTempFiles();

            string? resticPath = null;
            try { resticPath = AppPaths.ResticExecutable(); } catch { /* ignore */ }

            ResticService? restic = null;
            if (resticPath is not null)
            {
                try { restic = new ResticService(resticPath); }
                catch (Exception ex) { AppLogger.Error("初始化 restic 失败。", ex); }
            }

            var registry = new WorldOperationStateRegistry();
            RestoreService? restore = restic is null ? null : new RestoreService(restic, registry);
            RetentionService? retention = restic is null ? null : new RetentionService(restic);
            BackupScheduler? scheduler = restic is null || retention is null
                ? null
                : new BackupScheduler(restic, new HistoryStore(), new ProfileStore(), retention, registry);

            _services = new AppServices
            {
                Restic = restic,
                Restore = restore,
                Scheduler = scheduler,
            };

            var vm = new MainViewModel(_services);
            var window = new MainWindow { DataContext = vm };
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            HandleException("启动失败", ex);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Scheduler?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    private static void HandleException(string context, Exception? ex)
    {
        if (ex is null) return;

        try { AppLogger.Error($"{context}。", ex); }
        catch { /* logging must not throw */ }

        try
        {
            MessageBox.Show($"{context}：\n\n{ex}", "HardcoreRollback 错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { /* last resort */ }
    }
}
