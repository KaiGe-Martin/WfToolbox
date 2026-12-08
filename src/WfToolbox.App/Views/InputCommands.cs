using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

public static class InputCommands
{
    public static readonly RoutedUICommand Clear = new("清除输入", nameof(Clear), typeof(InputCommands));

    static InputCommands()
    {
        CommandManager.RegisterClassCommandBinding(typeof(TextBox), new CommandBinding(Clear,
            (sender, _) => ((TextBox)sender).Clear(),
            (sender, e) => e.CanExecute = sender is TextBox { IsReadOnly: false, Text.Length: > 0 }));
        CommandManager.RegisterClassCommandBinding(typeof(PasswordBox), new CommandBinding(Clear,
            (sender, _) => ((PasswordBox)sender).Clear(),
            (sender, e) =>
            {
                using var password = ((PasswordBox)sender).SecurePassword;
                e.CanExecute = password.Length > 0;
            }));
        EventManager.RegisterClassHandler(typeof(TextBox), TextBox.TextChangedEvent,
            new TextChangedEventHandler((_, _) => CommandManager.InvalidateRequerySuggested()));
        EventManager.RegisterClassHandler(typeof(PasswordBox), PasswordBox.PasswordChangedEvent,
            new RoutedEventHandler((_, _) => CommandManager.InvalidateRequerySuggested()));
    }
}
