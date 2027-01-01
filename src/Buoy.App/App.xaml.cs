using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.App.Windows;
using Buoy.Data;

namespace Buoy.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private AppController? _controller;
    private bool _showingError;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, "Buoy.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("小浮标已在运行，请在系统托盘查看。", "小浮标");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        try
        {
            BuoyPaths.Initialize();
            var database = new BuoyDatabase();
            database.Initialize();

            var repository = new BoardRepository(database);
            var itemRepository = new ItemRepository(database);
            var settingsRepository = new SettingsRepository(database);
            ThemeService.Initialize(settingsRepository);
            var viewModel = new BoardViewModel(repository, itemRepository, settingsRepository);
            var panel = new MainWindow(viewModel);
            var tray = new TrayService();

            // 边条还是桌宠由 AppController 按「驻留形态」决定
            _controller = new AppController(panel, viewModel, tray);
            _controller.Start();
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            new ErrorDialog("小浮标没能启动。请确认没有其他实例在运行，然后重试。", exception).ShowDialog();
            Shutdown();
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLogger.Write(e.Exception);
        e.Handled = true;

        if (_showingError)
        {
            return;
        }

        _showingError = true;
        try
        {
            new ErrorDialog(UserErrorText.For(e.Exception), e.Exception).ShowDialog();
        }
        finally
        {
            _showingError = false;
        }
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            CrashLogger.Write(exception);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();

        if (_ownsMutex)
        {
            _mutex?.ReleaseMutex();
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
