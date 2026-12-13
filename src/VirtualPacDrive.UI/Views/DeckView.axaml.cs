using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VirtualPacDrive.UI.ViewModels;

namespace VirtualPacDrive.UI.Views;

public partial class DeckView : UserControl
{
    public DeckView() => InitializeComponent();

    private DeckViewModel? Vm => DataContext as DeckViewModel;

    // A click on a key: select it (edit), or press it (play). The pointer is captured, so the "up" always arrives, even when the
    // mouse leaves the key while the button is down.
    private void OnCellPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: KeyCellViewModel cell } control && e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
        {
            e.Pointer.Capture(control);
            Vm?.PointerOnCell(cell.Slot, down: true);
            e.Handled = true;
        }
    }

    private void OnCellReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is Control { DataContext: KeyCellViewModel cell })
        {
            Vm?.PointerOnCell(cell.Slot, down: false);
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void OnCellCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (sender is Control { DataContext: KeyCellViewModel cell })
        {
            Vm?.PointerOnCell(cell.Slot, down: false);
        }
    }

    private void OnTemplateClick(object? sender, RoutedEventArgs e) =>
        this.FindControl<Button>("NewButton")?.Flyout?.Hide();

    private void OnNameLostFocus(object? sender, RoutedEventArgs e) => Vm?.CommitName();

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Vm?.CommitName();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && Vm is { } vm)
        {
            vm.ProfileNameEdit = vm.Engine.ActiveProfile.Name;
            e.Handled = true;
        }
    }
}
