using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.UI.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) => _vm?.StartTimer();
    }

    public MainViewModel? ViewModel => _vm;

    /// <summary>Connects the window to the program's state (a window without a host is empty: the designer, a test).</summary>
    public void Attach(AppHost host)
    {
        _vm = new MainViewModel(host);
        DataContext = _vm;
        if (IsVisible)
        {
            _vm.StartTimer();
        }
    }

    public void Detach()
    {
        _vm?.Dispose();
        _vm = null;
        DataContext = null;
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        var editor = _vm.Deck.Editor;
        if (editor.Picking)
        {
            // The eyedropper: the pointer is over a colour somewhere else, Enter takes it. (The window keeps the keyboard focus
            // all the time because the mouse is only moved, never clicked.)
            if (e.Key is Key.Enter or Key.Return)
            {
                editor.ApplyPick();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                editor.CancelPick();
                e.Handled = true;
            }

            return;
        }

        // In the "press the key" box every key belongs to the box (F1 and Ctrl+Z included): it must be able to record them.
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is TextBox { Name: "KeyBox" })
        {
            return;
        }

        if (e.Key == Key.F1)
        {
            _vm.HelpCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control && _vm.IsDeckPage && focused is not TextBox)
        {
            _vm.Deck.Undo();
            e.Handled = true;
        }
    }
}
