using System.Windows;
using System.Windows.Controls;
using CashierPos.Desktop.ViewModels;

namespace CashierPos.Desktop.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => UserNameBox.Focus();

    // WPF does not allow binding PasswordBox.Password, so pass it to the view model here.
    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel vm) vm.Password = PasswordBox.Password;
    }
}
