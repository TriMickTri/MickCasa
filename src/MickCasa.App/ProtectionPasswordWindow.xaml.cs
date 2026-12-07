using System.Windows;
using MickCasa.Catalog;

namespace MickCasa.App;

public partial class ProtectionPasswordWindow : Window
{
    private readonly bool create;

    public ProtectionPasswordWindow(bool create)
    {
        using var trace = CodeTrace.Enter();
        this.create = create;
        InitializeComponent();
        Title = create ? "Set protected folders password" : "Unlock protected folders";
        ConfirmButton.Content = create ? "Set password" : "Unlock";
        Confirmation.Visibility = create ? Visibility.Visible : Visibility.Collapsed;
    }

    internal string Password { get; private set; } = "";

    private void Confirm(object sender, RoutedEventArgs e)
    {
        using var trace = CodeTrace.Enter();
        string password = PasswordInput.Password;
        if (password.Length == 0)
        {
            Validation.Text = "Enter a password.";
            return;
        }
        if (create && password != RepeatInput.Password)
        {
            Validation.Text = "The passwords do not match.";
            return;
        }
        Password = password;
        PasswordInput.Clear();
        RepeatInput.Clear();
        DialogResult = true;
    }
}
