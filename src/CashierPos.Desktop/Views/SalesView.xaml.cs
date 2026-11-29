using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CashierPos.Desktop.ViewModels;

namespace CashierPos.Desktop.Views;

public partial class SalesView : UserControl
{
    public SalesView()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => FocusBarcode();

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is SalesViewModel oldVm) oldVm.FocusBarcode -= FocusBarcode;
        if (e.NewValue is SalesViewModel newVm) newVm.FocusBarcode += FocusBarcode;
    }

    /// <summary>Keeps the keyboard-wedge scanner typing into the barcode box after every click.</summary>
    private void FocusBarcode() =>
        Dispatcher.InvokeAsync(() =>
        {
            if (IsVisible && !(Keyboard.FocusedElement is TextBox tb && tb != BarcodeBox)) BarcodeBox.Focus();
        }, DispatcherPriority.Input);
}
