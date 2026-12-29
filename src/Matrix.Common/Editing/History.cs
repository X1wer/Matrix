// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Editing;

/// <summary>One small, reversible change of a document.</summary>
public interface IChange
{
    void Redo();

    void Undo();
}

/// <summary>A change made of two actions.</summary>
public sealed class ActionChange(Action redo, Action undo) : IChange
{
    public void Redo() => redo();

    public void Undo() => undo();
}

/// <summary>What the user sees as one step: a name and its changes; <see cref="Before"/> and <see cref="After"/> hold the selection.</summary>
public sealed class Step(string name)
{
    public string Name { get; } = name;

    public List<IChange> Changes { get; } = [];

    public object? Before { get; set; }

    public object? After { get; set; }

    /// <summary>It was a long one: undoing it, or doing it again, will take long as well, whatever the document is like by then.</summary>
    public bool IsLong { get; set; }

    /// <summary>Different for every step of a document.</summary>
    public long Number { get; internal init; }

    /// <summary>False while it is undone.</summary>
    public bool IsDone { get; internal set; }
}

/// <summary>
/// Undo and redo for any kind of document. Everything that changes a document goes through <see cref="Do"/> inside a
/// <see cref="Run"/>; undoing plays the recorded changes back in reverse order, so no operation needs undo code of its own.
/// If an operation fails half way, what it has already changed is taken back.
/// </summary>
public sealed class History
{
    public const int MaxSteps = 200;

    private readonly LinkedList<Step> _undo = new();
    private readonly Stack<Step> _redo = new();
    private Step? _open;
    private Step? _group;
    private long _groupFrom;
    private long _nextNumber = 1;
    private int _depth;
    private int _groupSize;
    private int _openSize;

    /// <summary>The last change is one from before the step was added to: it is finished.</summary>
    private bool _isExtended;
    private long _position;
    private long _saved;
    private long _nextPosition = 1;
    private readonly Dictionary<Step, (long From, long To)> _positions = [];

    /// <summary>After every step, undo and redo.</summary>
    public event Action<Step>? Changed;

    /// <summary>Right before anything may change: whoever is reading the document in the background has to be out of it when this returns.</summary>
    public event Action? Changing;

    /// <summary>Something that is no step changes what others may be reading: results are worked out anew, for example.</summary>
    public void BeforeChanging()
    {
        _name = null;
        Changing?.Invoke();
    }

    /// <summary>After every <see cref="Run"/> and <see cref="Extend"/>, also when nothing has changed; and whether it was carried through.</summary>
    public event Action<Step, bool>? Finished;

    /// <summary>Asked right before a step is undone (false) or done again (true); when it says no, nothing happens.</summary>
    public Func<Step, bool, bool>? MayStep { get; set; }

    /// <summary>The step that would be done again (true) or undone (false) next.</summary>
    public Step? Next(bool forward) => forward ? _redo.TryPeek(out var next) ? next : null : _undo.Last?.Value;

    public bool CanUndo => _undo.Count > 0 && _open is null && _group is null;

    public bool CanRedo => _redo.Count > 0 && _open is null && _group is null;

    public string? UndoName => _undo.Last?.Value.Name;

    /// <summary>The number of the step the next undo takes back; 0 when there is none.</summary>
    public long UndoNumber => _undo.Last?.Value.Number ?? 0;

    /// <summary>The same for what is done again.</summary>
    public long RedoNumber => _redo.TryPeek(out var next) ? next.Number : 0;

    /// <summary>The highest number given so far: every step made from now on has a higher one.</summary>
    public long LastNumber => _nextNumber - 1;

    public string? RedoName => _redo.TryPeek(out var s) ? s.Name : null;

    public bool IsRunning => _open is not null || _group is not null;

    /// <summary>Several steps are being made into one (<see cref="StartGroup"/>).</summary>
    public bool IsGrouped => _group is not null;

    private volatile string? _name;

    /// <summary>What the step that is going on (or was the last one) is called. It may be asked for from another thread.</summary>
    public string? RunningName => _name;

    /// <summary>What a step has done is being taken back, because it was called off or could not be carried through. It may be asked for from another thread.</summary>
    public bool IsTakenBack { get => _isTakenBack; private set => _isTakenBack = value; }

    private volatile bool _isTakenBack;

    /// <summary>Whether the document differs from its last saved state (undoing back to it makes it clean again).</summary>
    public bool IsDirty => _position != _saved;

    public void MarkSaved() => _saved = _position;

    /// <summary>For a document that has never been in the file it shows (recovered work).</summary>
    public void MarkDirty() => _saved = -1;

    /// <summary>A number that is different for every different state of the document.</summary>
    public long Position => _position;

    public bool Run(string name, Action action, object? before = null)
    {
        if (_open is not null)
        {
            _depth++;
            try
            {
                action();
            }
            finally
            {
                _depth--;
            }
            return true;
        }
        _name = name;
        Changing?.Invoke();
        var step = new Step(name) { Before = before, Number = _nextNumber++ };
        _open = step;
        _openSize = 0;
        try
        {
            action();
            // The last moment to call it off: from here on it is carried through.
            StopSign.Shut();
        }
        catch
        {
            // Taking it back must not be broken off as well.
            using var pause = StopSign.Hold();
            IsTakenBack = true;
            try
            {
                for (var i = step.Changes.Count - 1; i >= 0; i--)
                {
                    step.Changes[i].Undo();
                }
                _open = null;
                if (step.Changes.Count > 0)
                {
                    Changed?.Invoke(step);
                }
                Finished?.Invoke(step, false);
            }
            finally
            {
                IsTakenBack = false;
            }
            throw;
        }
        _open = null;
        step.IsDone = true;
        if (step.Changes.Count == 0)
        {
            Finished?.Invoke(step, true);
            return false;
        }
        if (_group is { } group)
        {
            group.Changes.AddRange(step.Changes);
            _groupSize += _openSize;
            _position = _nextPosition++;
        }
        else
        {
            Keep(step, _position);
        }
        Changed?.Invoke(step);
        Finished?.Invoke(step, true);
        return true;
    }

    private void Keep(Step step, long from)
    {
        while (_redo.TryPop(out var dropped))
        {
            _positions.Remove(dropped);
        }
        _undo.AddLast(step);
        _positions[step] = (from, _nextPosition);
        _position = _nextPosition++;
        if (_undo.Count > MaxSteps)
        {
            _positions.Remove(_undo.First!.Value);
            _undo.RemoveFirst();
        }
    }

    // ---- Several steps in one ----

    /// <summary>
    /// From now on every <see cref="Run"/> is finished as ever, so that the next one finds its results, but all of them
    /// together become one step at <see cref="EndGroup"/>; <see cref="CancelGroup"/> takes them back as if nothing had been.
    /// </summary>
    public void StartGroup(string name, object? before = null)
    {
        if (IsRunning)
        {
            throw new InvalidOperationException("a step is still open");
        }
        _group = new Step(name) { Before = before, Number = _nextNumber++ };
        _groupSize = 0;
        _groupFrom = _position;
    }

    /// <summary>How many single changes have been made since <see cref="StartGroup"/>, by the step that is going on too; all of them are kept for undoing.</summary>
    public int GroupSize => (_group is null ? 0 : _groupSize) + (_open is null ? 0 : _openSize);

    /// <summary>
    /// The last change of the step that is going on. One that is still the last can take in the next one, if it is of the same kind,
    /// and says so with <see cref="Added"/>: a step can consist of millions of small changes.
    /// </summary>
    public IChange? Last => _open is { Changes: [.., var last] } && !_isExtended ? last : null;

    /// <summary>The last change has carried out one more, and keeps it with its own.</summary>
    public void Added() => _openSize++;

    /// <summary>Whether anything has changed.</summary>
    public bool EndGroup()
    {
        var group = _group ?? throw new InvalidOperationException("no group");
        _group = null;
        group.IsDone = true;
        if (group.Changes.Count == 0)
        {
            _position = _groupFrom;
            return false;
        }
        Keep(group, _groupFrom);
        Changed?.Invoke(group);
        return true;
    }

    /// <summary>Several steps were an answer to the same thing: for the user they are one. All that were made after another one are joined into the first of them; nothing in the document changes.</summary>
    /// <param name="since">The number of that other one (see <see cref="LastNumber"/>).</param>
    public void Join(long since)
    {
        if (IsRunning)
        {
            throw new InvalidOperationException("a step is still open");
        }
        while (_undo.Last is { Value: var last, Previous.Value: var first } && first.Number > since)
        {
            first.Changes.AddRange(last.Changes);
            first.After = last.After;
            first.IsLong |= last.IsLong;
            _positions[first] = (_positions[first].From, _positions[last].To);
            _positions.Remove(last);
            _undo.RemoveLast();
        }
    }

    /// <summary>Takes back all steps made after another one, as if they had never been: they cannot be done again either.</summary>
    public void TakeBack(long since)
    {
        if (IsRunning)
        {
            throw new InvalidOperationException("a step is still open");
        }
        while (_undo.Last?.Value is { } step && step.Number > since)
        {
            Changing?.Invoke();
            for (var i = step.Changes.Count - 1; i >= 0; i--)
            {
                step.Changes[i].Undo();
            }
            _undo.RemoveLast();
            step.IsDone = false;
            _position = _positions[step].From;
            _positions.Remove(step);
            Changed?.Invoke(step);
        }
    }

    public void CancelGroup()
    {
        var group = _group ?? throw new InvalidOperationException("no group");
        Changing?.Invoke();
        for (var i = group.Changes.Count - 1; i >= 0; i--)
        {
            group.Changes[i].Undo();
        }
        _group = null;
        _position = _groupFrom;
        if (group.Changes.Count > 0)
        {
            Changed?.Invoke(group);
        }
    }

    /// <summary>Adds to the step just finished, so that one undo takes back both.</summary>
    public void Extend(Action action)
    {
        if (IsRunning || _undo.Last is not { Value: var step })
        {
            throw new InvalidOperationException("no finished step to add to");
        }
        Changing?.Invoke();
        var before = step.Changes.Count;
        _open = step;
        _openSize = 0;
        _isExtended = before > 0;
        try
        {
            action();
            StopSign.Shut();
        }
        catch
        {
            using var pause = StopSign.Hold();
            var undone = step.Changes.Count > before;
            for (var i = step.Changes.Count - 1; i >= before; i--)
            {
                step.Changes[i].Undo();
            }
            step.Changes.RemoveRange(before, step.Changes.Count - before);
            _open = null;
            if (undone)
            {
                // The results have to follow again.
                Changed?.Invoke(step);
            }
            Finished?.Invoke(step, false);
            throw;
        }
        finally
        {
            _open = null;
            _isExtended = false;
        }
        if (step.Changes.Count > before)
        {
            while (_redo.TryPop(out var dropped))
            {
                _positions.Remove(dropped);
            }
            // The document is another one than it was, also when it was saved or kept in between.
            _positions[step] = (_positions[step].From, _nextPosition);
            _position = _nextPosition++;
            Changed?.Invoke(step);
        }
        Finished?.Invoke(step, true);
    }

    public void Do(IChange change)
    {
        if (_open is null)
        {
            throw new InvalidOperationException("a change outside of a step");
        }
        // Half a change could not be taken back: it is carried out in one piece.
        using (StopSign.Hold())
        {
            change.Redo();
        }
        _open.Changes.Add(change);
        _openSize++;
        _isExtended = false;
    }

    public void Do(Action redo, Action undo) => Do(new ActionChange(redo, undo));

    public Step? Undo()
    {
        if (!CanUndo || MayStep?.Invoke(_undo.Last!.Value, false) == false)
        {
            return null;
        }
        Changing?.Invoke();
        var step = _undo.Last!.Value;
        _undo.RemoveLast();
        for (var i = step.Changes.Count - 1; i >= 0; i--)
        {
            step.Changes[i].Undo();
        }
        step.IsDone = false;
        _redo.Push(step);
        _position = _positions[step].From;
        Changed?.Invoke(step);
        return step;
    }

    public Step? Redo()
    {
        if (!CanRedo || MayStep?.Invoke(_redo.Peek(), true) == false)
        {
            return null;
        }
        Changing?.Invoke();
        var step = _redo.Pop();
        foreach (var c in step.Changes)
        {
            c.Redo();
        }
        step.IsDone = true;
        _undo.AddLast(step);
        _position = _positions[step].To;
        Changed?.Invoke(step);
        return step;
    }
}
