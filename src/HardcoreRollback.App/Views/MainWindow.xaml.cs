using System.Windows;
using HardcoreRollback.App.ViewModels;

namespace HardcoreRollback.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    // Window navigation is a view concern; the business logic lives in the ViewModels.
    private void ViewHistory_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.CurrentProfile is null) return;

        var history = new HistoryViewModel(vm.Services, vm.CurrentProfile);
        var window = new HistoryWindow { DataContext = history, Owner = this };
        window.ShowDialog();
    }
}
