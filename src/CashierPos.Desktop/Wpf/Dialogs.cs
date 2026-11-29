using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Enums;

namespace CashierPos.Desktop.Wpf;

public sealed class DialogService : IDialogService
{
    private static Window? Owner => System.Windows.Application.Current?.MainWindow is { IsVisible: true } w ? w : null;

    private static MessageBoxOptions Options => Loc.Instance.IsRightToLeft
        ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
        : MessageBoxOptions.None;

    public string? Prompt(string title, string message, string initial = "", bool password = false)
    {
        var window = new PromptWindow(title, message, initial, password) { Owner = Owner };
        return window.ShowDialog() == true ? window.Value : null;
    }

    public IReadOnlyList<PaymentInput>? Payment(decimal total)
    {
        var window = new PaymentWindow(total) { Owner = Owner };
        return window.ShowDialog() == true ? window.Payments : null;
    }

    public bool Confirm(string message) =>
        MessageBox.Show(message, Loc.T("App.Title"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No, Options) == MessageBoxResult.Yes;

    public void Info(string message) =>
        MessageBox.Show(message, Loc.T("App.Title"), MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, Options);

    public void Error(string message) =>
        MessageBox.Show(message, Loc.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, Options);
}

internal static class DialogLayout
{
    public static void Prepare(Window window, string title)
    {
        window.Title = title;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.ResizeMode = ResizeMode.NoResize;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.ShowInTaskbar = false;
        window.FontFamily = new FontFamily("Segoe UI");
        window.FontSize = 16;
        window.FlowDirection = Loc.Instance.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }

    public static Button Button(string text, bool primary = false)
    {
        var button = new Button { Content = text, MinWidth = 110 };
        if (primary && System.Windows.Application.Current?.TryFindResource("PrimaryButton") is Style style) button.Style = style;
        return button;
    }
}

/// <summary>One-line input: quantity, note, discount %, coupon, manager PIN…</summary>
public sealed class PromptWindow : Window
{
    private readonly TextBox? text;
    private readonly PasswordBox? secret;

    public string Value => secret?.Password ?? text?.Text ?? "";

    public PromptWindow(string title, string message, string initial, bool password)
    {
        DialogLayout.Prepare(this, title);

        var panel = new StackPanel { Margin = new Thickness(18), MinWidth = 380 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(4, 0, 4, 8) });

        if (password)
        {
            secret = new PasswordBox();
            panel.Children.Add(secret);
        }
        else
        {
            text = new TextBox { Text = initial };
            panel.Children.Add(text);
        }

        var ok = DialogLayout.Button(Loc.T("Common.Ok"), primary: true);
        ok.IsDefault = true;
        ok.Click += (_, _) => DialogResult = true;
        var cancel = DialogLayout.Button(Loc.T("Common.Cancel"));
        cancel.IsCancel = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) =>
        {
            if (secret is not null) secret.Focus();
            else if (text is not null) { text.Focus(); text.SelectAll(); }
        };
    }
}

/// <summary>Payment screen: cash, card and wallet amounts (split payment), quick cash buttons and the change to give back.</summary>
public sealed class PaymentWindow : Window
{
    private readonly decimal total;
    private readonly TextBox cash = new();
    private readonly TextBox card = new() { Text = "" };
    private readonly TextBox wallet = new() { Text = "" };
    private readonly TextBlock summary = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 12, 4, 4) };
    private readonly TextBlock warning = new() { Foreground = Brushes.Firebrick, Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
    private readonly Button confirm;

    public IReadOnlyList<PaymentInput> Payments { get; private set; } = [];

    public PaymentWindow(decimal total)
    {
        this.total = total;
        DialogLayout.Prepare(this, Loc.T("Pay.Title"));

        var panel = new StackPanel { Margin = new Thickness(20), MinWidth = 440 };
        panel.Children.Add(new TextBlock { Text = Loc.T("Pay.Due"), Foreground = Brushes.Gray, Margin = new Thickness(4, 0, 4, 0) });
        panel.Children.Add(new TextBlock { Text = total.ToString("N2"), FontSize = 40, FontWeight = FontWeights.Bold, Margin = new Thickness(4, 0, 4, 10) });

        AddField(panel, Loc.T("Pay.Cash"), cash);

        var quick = new WrapPanel();
        var exact = new Button { Content = Loc.T("Pay.Exact") };
        exact.Click += (_, _) => { cash.Text = Math.Max(total - Parse(card) - Parse(wallet), 0m).ToString("0.00", CultureInfo.CurrentCulture); };
        quick.Children.Add(exact);
        foreach (var note in new[] { 50m, 100m, 200m, 500m })
        {
            var b = new Button { Content = note.ToString("N0") };
            b.Click += (_, _) => cash.Text = (Parse(cash) + note).ToString("0.00", CultureInfo.CurrentCulture);
            quick.Children.Add(b);
        }
        panel.Children.Add(quick);

        AddField(panel, Loc.T("Pay.Card"), card);
        AddField(panel, Loc.T("Pay.Wallet"), wallet);
        panel.Children.Add(summary);
        panel.Children.Add(warning);

        confirm = DialogLayout.Button(Loc.T("Pay.Confirm"), primary: true);
        confirm.IsDefault = true;
        confirm.MinHeight = 52;
        confirm.Click += (_, _) => Accept();
        var cancel = DialogLayout.Button(Loc.T("Common.Cancel"));
        cancel.IsCancel = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        cash.Text = total.ToString("0.00", CultureInfo.CurrentCulture);
        foreach (var box in new[] { cash, card, wallet }) box.TextChanged += (_, _) => Update();
        Update();
        Loaded += (_, _) => { cash.Focus(); cash.SelectAll(); };
    }

    private static void AddField(Panel panel, string label, TextBox box)
    {
        panel.Children.Add(new TextBlock { Text = label, Foreground = Brushes.Gray, Margin = new Thickness(4, 8, 4, 0) });
        box.FontSize = 22;
        box.MinWidth = 380;
        panel.Children.Add(box);
    }

    private static decimal Parse(TextBox box)
    {
        var t = box.Text.Trim();
        if (t.Length == 0) return 0m;
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.CurrentCulture, out var v)
               || decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out v)
            ? v
            : -1m;
    }

    private void Update()
    {
        var c = Parse(cash);
        var k = Parse(card);
        var w = Parse(wallet);
        var invalid = c < 0 || k < 0 || w < 0;
        var paid = Math.Max(c, 0) + Math.Max(k, 0) + Math.Max(w, 0);
        var nonCashTooMuch = k + w > total;

        summary.Text = paid >= total
            ? $"{Loc.T("Pay.Change")}: {paid - total:N2}"
            : $"{Loc.T("Pay.Remaining")}: {total - paid:N2}";
        warning.Text = invalid ? Loc.T("Error.InvalidAmount") : nonCashTooMuch ? Loc.T("Pay.NonCashTooMuch") : "";
        confirm.IsEnabled = !invalid && !nonCashTooMuch && paid >= total;
    }

    private void Accept()
    {
        var list = new List<PaymentInput>();
        if (Parse(card) > 0) list.Add(new PaymentInput(PaymentMethod.Card, Parse(card)));
        if (Parse(wallet) > 0) list.Add(new PaymentInput(PaymentMethod.Wallet, Parse(wallet)));
        if (Parse(cash) > 0) list.Add(new PaymentInput(PaymentMethod.Cash, Parse(cash)));
        Payments = list;
        DialogResult = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }
}
