using System.Windows;
using System.Windows.Threading;
using CashierPos.Desktop.Mvvm;
using CashierPos.Desktop.Services;
using CashierPos.Desktop.ViewModels;
using CashierPos.Desktop.Wpf;

namespace CashierPos.Desktop;

public partial class App : System.Windows.Application
{
    private AppServices? services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        Ui.Context = SynchronizationContext.Current;

        var dialogs = new DialogService();
        AsyncRelayCommand.Errors = ex => dialogs.Error(ErrorText.Describe(ex));

        try
        {
            services = await AppServices.CreateAsync(dialogs, config => new PrintService(config, dialogs));
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "CashierPos", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var window = new MainWindow { DataContext = new MainViewModel(services) };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        services?.Dispose();
        base.OnExit(e);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(ErrorText.Describe(e.Exception), "CashierPos", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
