using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.UI.Views;

public partial class KeyEditorView : UserControl
{
    public KeyEditorView()
    {
        InitializeComponent();

        // A tunnelling handler: it sees the key before the text box does, which would swallow arrows, Home, Delete ... for itself.
        this.FindControl<TextBox>("KeyBox")?.AddHandler(KeyDownEvent, OnKeyBoxKeyDown, RoutingStrategies.Tunnel);
    }

    private KeyEditorViewModel? Vm => DataContext as KeyEditorViewModel;

    // A colour or a ready-made button was clicked.
    private void OnApplyPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: IApplyItem item })
        {
            item.Apply.Execute(null);
            e.Handled = true;
        }
    }

    private void OnKeyBoxGotFocus(object? sender, RoutedEventArgs e) => Vm?.BeginCapture();

    private void OnKeyBoxLostFocus(object? sender, RoutedEventArgs e) => Vm?.EndCapture();

    // The box is a "press the key you mean" field: every key is taken (Tab and arrows included), not typed.
    private void OnKeyBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is { } vm && vm.Capture(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
        }
    }
}
