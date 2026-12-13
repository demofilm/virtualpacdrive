using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.UI.ViewModels;

/// <summary>The little bit of MVVM plumbing the window needs: change notification.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Stores the value and tells the window. False (and no notification) when nothing changed.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Everything about this object may have changed (a language switch).</summary>
    protected void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

/// <summary>A button that runs a method.</summary>
public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter)
    {
        try
        {
            execute(parameter);
        }
        catch (Exception ex)
        {
            Log.Error("A button failed", ex);
            Failure.Report(ex);
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>A button that runs an async method (and cannot be pressed twice while it runs).</summary>
public sealed class AsyncCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    private bool _running;

    public event EventHandler? CanExecuteChanged;

    public AsyncCommand(Func<Task> execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public bool CanExecute(object? parameter) => !_running && (canExecute?.Invoke(parameter) ?? true);

    public void Execute(object? parameter) => _ = RunAsync(parameter);

    /// <summary>Runs the command and finishes when it is done. The window does not wait for it; the tests do.</summary>
    public async Task RunAsync(object? parameter = null)
    {
        if (_running)
        {
            return;
        }

        _running = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await execute(parameter);
        }
        catch (Exception ex)
        {
            Log.Error("A button failed", ex);
            Failure.Report(ex);
        }
        finally
        {
            _running = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>Where unexpected errors from buttons end up: the window shows them in its status bar.</summary>
public static class Failure
{
    public static event Action<Exception>? Reported;

    public static void Report(Exception ex) => Reported?.Invoke(ex);
}
