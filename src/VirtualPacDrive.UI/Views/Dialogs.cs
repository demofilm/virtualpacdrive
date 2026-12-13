using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using VirtualPacDrive.UI.Localization;

namespace VirtualPacDrive.UI.Views;

/// <summary>The few small question windows (OK / cancel, a line of text), built in code so they need no extra files.</summary>
internal static class Dialogs
{
    public static async Task<bool> ConfirmAsync(Window owner, string title, string message) =>
        await Show<bool>(owner, title, message, textBox: null, okText: Loc.T("dialog.ok"), cancelText: Loc.T("dialog.cancel")) is true;

    public static async Task MessageAsync(Window owner, string title, string message) =>
        await Show<bool>(owner, title, message, textBox: null, okText: Loc.T("dialog.ok"), cancelText: null);

    public static async Task<string?> PromptAsync(Window owner, string title, string message, string initial)
    {
        var box = new TextBox { Text = initial, MinWidth = 340, Margin = new Thickness(0, 10, 0, 0) };
        bool ok = await Show<bool>(owner, title, message, box, Loc.T("dialog.ok"), Loc.T("dialog.cancel")) is true;
        return ok ? box.Text ?? "" : null;
    }

    private static async Task<T?> Show<T>(Window owner, string title, string message, TextBox? textBox, string okText, string? cancelText)
    {
        var dialog = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            MinWidth = 380,
            MaxWidth = 560,
        };

        var ok = new Button { Content = okText, MinWidth = 90, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Classes.Add("primary");
        ok.Click += (_, _) => dialog.Close(true);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        if (cancelText is not null)
        {
            var cancel = new Button { Content = cancelText, MinWidth = 90, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => dialog.Close(false);
            buttons.Children.Add(cancel);
        }

        buttons.Children.Add(ok);

        var body = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 500 });
        if (textBox is not null)
        {
            body.Children.Add(textBox);
            dialog.Opened += (_, _) =>
            {
                textBox.Focus();
                textBox.SelectAll();
            };
            textBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    dialog.Close(true);
                    e.Handled = true;
                }
            };
        }

        body.Children.Add(buttons);
        dialog.Content = body;
        dialog.Background = (IBrush?)Application.Current?.FindResource("PanelBg") ?? Brushes.Black;

        if (!owner.IsVisible)
        {
            owner.Show();
        }

        return await dialog.ShowDialog<T?>(owner);
    }
}
