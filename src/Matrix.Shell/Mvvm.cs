// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Matrix.Shell;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }
        field = value;
        Raise(name);
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null)
    {
        Tell(name);
        RequeryCommands();
    }

    protected void RaiseAll()
    {
        Tell(string.Empty);
        RequeryCommands();
    }

    /// <summary>Deeper than any honest change goes, and far from the end of the stack.</summary>
    private const int Deepest = 40;

    [ThreadStatic]
    private static int s_depth;

    [ThreadStatic]
    private static bool s_isCut;

    /// <summary>For tests: something went round in a circle, and this is where it was cut.</summary>
    public static event Action<string>? Circled;

    /// <summary>
    /// A list that is filled anew tells what stays chosen in it as if somebody had chosen it. When that changes something again, there is no end: the stack runs over, and the program is gone with everything in it, for no
    /// handler can catch that. So a circle is cut here: nothing more is told until all of them have come back.
    /// </summary>
    private void Tell(string? name)
    {
        if (s_isCut || PropertyChanged is not { } heard)
        {
            return;
        }
        if (s_depth >= Deepest)
        {
            s_isCut = true;
            Circled?.Invoke($"{GetType().Name}.{name}");
            return;
        }
        s_depth++;
        try
        {
            heard(this, new PropertyChangedEventArgs(name));
        }
        finally
        {
            if (--s_depth == 0)
            {
                s_isCut = false;
            }
        }
    }

    /// <summary>
    /// Buttons re-check whether they are enabled. WPF does this by itself only after keyboard or mouse input, so a
    /// button whose state depends on data loaded in the background would stay grey until the next click.
    /// </summary>
    private static void RequeryCommands()
    {
        if (System.Windows.Application.Current?.Dispatcher.CheckAccess() == true)
        {
            CommandManager.InvalidateRequerySuggested();
        }
    }
}

public sealed class RelayCommand : ICommand
{
    /// <summary>Documents that another thread is changing at the moment: whether a button can be pressed must not be read out of one.</summary>
    private static int s_held;

    /// <summary>The window whose commands are being made.</summary>
    private static ShellViewModel? s_owner;

    private readonly ShellViewModel? _owner = s_owner;

    private readonly Action<object?> _run;
    private readonly Func<object?, bool>? _can;
    private bool _could = true;

    /// <summary>Until <see cref="LetGo"/> the buttons stay as they are; what was asked for is asked again afterwards.</summary>
    internal static void Hold() => s_held++;

    internal static void LetGo()
    {
        s_held--;
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// The commands made next, in the same go, belong to this window: they are not held back while another one is at work. Those nobody has said anything about are held back
    /// with whichever window is, to be on the safe side.
    /// </summary>
    public static void MadeFor(ShellViewModel shell)
    {
        if (s_owner is null)
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => s_owner = null);
        }
        s_owner = shell;
    }

    internal static ShellViewModel? Owner => s_owner;

    internal static bool IsHeldFor(ShellViewModel? owner) => s_held > 0 && owner is not { IsAway: false };

    public RelayCommand(Action run, Func<bool>? can = null)
        : this(_ => run(), can is null ? null : _ => can())
    {
    }

    public RelayCommand(Action<object?> run, Func<object?, bool>? can = null)
    {
        _run = run;
        _can = can;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => IsHeldFor(_owner) ? _could : _could = _can?.Invoke(parameter) ?? true;

    public void Execute(object? parameter)
    {
        if (_owner is null)
        {
            _run(parameter);
        }
        else
        {
            _owner.Carry(() => _run(parameter));
        }
    }
}

/// <summary>A command running an async action; it cannot run twice at the same time.</summary>
public sealed class AsyncCommand : ICommand
{
    private readonly Func<object?, Task> _run;
    private readonly Func<object?, bool>? _can;
    private bool _running;

    public AsyncCommand(Func<Task> run, Func<bool>? can = null)
        : this(_ => run(), can is null ? null : _ => can())
    {
    }

    public AsyncCommand(Func<object?, Task> run, Func<object?, bool>? can = null)
    {
        _run = run;
        _can = can;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => !_running && (RelayCommand.IsHeldFor(_owner) ? _could : _could = _can?.Invoke(parameter) ?? true);

    private readonly ShellViewModel? _owner = RelayCommand.Owner;
    private bool _could = true;

    public async void Execute(object? parameter)
    {
        if (_running)
        {
            return;
        }
        _running = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await _run(parameter);
        }
        catch (Exception e)
        {
            ShellHost.ReportUnexpected(e);
        }
        finally
        {
            _running = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
