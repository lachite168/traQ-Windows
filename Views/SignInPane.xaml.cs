using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace TraQ.Windows.Views;

public sealed partial class SignInPane : UserControl
{
    internal event Action? SignInRequested;
    internal string ServerAddress => ServerInput.Text;
    internal string UserName => UserInput.Text;
    internal string Password => PasswordInput.Password;

    public SignInPane() => InitializeComponent();

    internal void SetBusy(bool busy)
    {
        SignInButton.IsEnabled = !busy;
        SignInProgress.IsActive = busy;
        if (busy)
        {
            SignInError.IsOpen = false;
        }
    }

    internal void ClearPassword() => PasswordInput.Password = "";

    internal void ShowError(string message)
    {
        SignInError.Message = message;
        SignInError.IsOpen = true;
    }

    private void SignIn_Click(object sender, RoutedEventArgs e) => SignInRequested?.Invoke();

    private void PasswordInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            SignInRequested?.Invoke();
        }
    }
}
