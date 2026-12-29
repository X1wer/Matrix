// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Forms;

/// <summary>A field on the form as it is filled in.</summary>
public sealed class RecordEntry(int index, FormField field)
{
    private string _text = "";

    /// <summary>Its number among all fields.</summary>
    public int Index { get; } = index;

    public FormField Field { get; internal set; } = field;

    public FieldValue Value { get; internal set; }

    /// <summary>What is being typed; until then what stands there.</summary>
    public string Text
    {
        get => IsTouched ? _text : Value.Typed;
        set
        {
            value = value.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (value == Text)
            {
                return;
            }
            _text = value;
            IsTouched = value != Value.Typed;
            Problem = null;
        }
    }

    /// <summary>Something else was typed than what stands there.</summary>
    public bool IsTouched { get; private set; }

    /// <summary>Why what was typed has not been taken.</summary>
    public FieldProblem? Problem { get; internal set; }

    /// <summary>What was typed is forgotten.</summary>
    public void Forget() => (_text, IsTouched, Problem) = ("", false, null);
}

/// <summary>
/// One goes through the records of a source with this, one at a time, and fills them in. It has no window: the page of the form
/// shows what is here. What is typed gets into the source field by field, so that whatever is calculated from it follows.
/// </summary>
public sealed class RecordSession
{
    private long _version = -1;
    private (int Field, string Text)? _given;
    private bool _isBegun;

    public RecordSession(IRecordSource source, int record = 0)
    {
        Source = source;
        _since = _left = source.LastStep;
        Record = Math.Clamp(record, 0, source.Count);
        Refresh();
    }

    public IRecordSource Source { get; }

    /// <summary>The record that is shown; the number of all records when it is a new one.</summary>
    public int Record { get; private set; }

    public bool IsNew => Record >= Source.Count;

    /// <summary>The fields that are shown. They stay the same objects as long as the form is the same.</summary>
    public IReadOnlyList<RecordEntry> Entries { get; private set; } = [];

    /// <summary>Another record is shown, or something else stands in it.</summary>
    public event Action? Changed;

    /// <summary>Reads everything that may be different by now. What is being typed stays.</summary>
    public void Refresh(bool force = false)
    {
        if (!force && Source.Version == _version)
        {
            return;
        }
        _version = Source.Version;
        Record = Math.Clamp(Record, 0, Source.Count);
        var fields = Source.Fields;
        var shown = Enumerable.Range(0, fields.Count).Where(i => !fields[i].IsHidden).ToList();
        if (shown.Count == Entries.Count && shown.Zip(Entries).All(x => x.First == x.Second.Index && fields[x.First].Name == x.Second.Field.Name))
        {
            foreach (var e in Entries)
            {
                e.Field = fields[e.Index];
            }
        }
        else
        {
            Entries = [.. shown.Select(i => new RecordEntry(i, fields[i]))];
        }
        ReadValues();
    }

    /// <summary>What stands in the record that is shown, to know it again; null for a new one.</summary>
    public (IReadOnlyList<string> Values, int Count)? Mark() => IsNew ? null : (ValuesOf(Record), Source.Count);

    private string[] ValuesOf(int record) => [.. Enumerable.Range(0, Source.Fields.Count).Select(i => Source.Read(record, i).Typed)];

    /// <summary>
    /// Somebody else has changed the records: one may be gone, or all in another order. Shows the same one again wherever it is by now, with what stands in it now.
    /// </summary>
    /// <param name="mark">What stood in it before.</param>
    /// <returns>False when it is not there any more, and another one is shown.</returns>
    public bool Follow((IReadOnlyList<string> Values, int Count)? mark)
    {
        const int MostLookedAt = 20_000;
        if (mark is not var (values, count))
        {
            Refresh(force: true);
            return true;
        }
        // A running number or balance is another one as soon as a record further up is gone: what is worked out says nothing about whose it is, unless there is nothing else.
        var own = Enumerable.Range(0, values.Count).Select(i => i < Source.Fields.Count && Source.Read(Source.Count, i).Lock != FieldLock.Calculated && (Record >= Source.Count || Source.Read(Record, i).Lock != FieldLock.Calculated)).ToArray();
        if (values.Where((v, i) => own[i] && v.Length > 0).Any())
        {
            values = [.. values.Select((v, i) => own[i] ? v : "")];
        }
        var all = values.Count(m => m.Length > 0);
        // The first thing that stands in it is what it is called by: a number, a name.
        var name = values.ToList().FindIndex(v => v.Length > 0);
        (bool Name, int Same) Like(int record) => ValuesOf(record) is var now && now.Length == values.Count ? (name >= 0 && now[name] == values[name], now.Zip(values).Count(v => v.First == v.Second && v.First.Length > 0)) : default;
        var (best, like) = (Record, Record < Source.Count ? Like(Record) : default);
        // One field that was filled in by whoever has changed them does not make it another record; but where there are fewer than before, it may be the very one that is gone.
        var isFewer = Source.Count < count;
        bool IsSame((bool Name, int Same) x) => x.Same == all || !isFewer && x.Name && x.Same >= all - 1;
        for (var i = 1; !IsSame(like) && i <= MostLookedAt && (Record - i >= 0 || Record + i < Source.Count); i++)
        {
            foreach (var r in (int[])[Record - i, Record + i])
            {
                if (r >= 0 && r < Source.Count && Like(r) is var other && other.CompareTo(like) > 0)
                {
                    (best, like) = (r, other);
                }
            }
        }
        var isFound = all == 0 || IsSame(like) || !isFewer && (like.Name && IsOnly(name, values[name]) || best == Record && like.Same >= all - 1);
        var typed = Entries.Where(e => e.IsTouched).Select(e => (e.Index, e.Text, e.Problem)).ToList();
        if (isFound && best != Record)
        {
            Go(best);
            // What is typed and was not taken belongs to the record, wherever that is.
            foreach (var (index, text, problem) in typed)
            {
                if (Entries.FirstOrDefault(e => e.Index == index) is { } entry)
                {
                    entry.Text = text;
                    entry.Problem = entry.IsTouched ? problem : null;
                }
            }
            Changed?.Invoke();
            return true;
        }
        if (!isFound)
        {
            // It must not get into somebody else's.
            foreach (var e in Entries)
            {
                e.Forget();
            }
        }
        Refresh(force: true);
        return isFound;

        bool IsOnly(int field, string value) => Enumerable.Range(0, Math.Min(Source.Count, MostLookedAt)).Count(r => Source.Read(r, field).Typed == value) == 1;
    }

    private void ReadValues()
    {
        foreach (var e in Entries)
        {
            e.Value = Source.Read(Record, e.Index);
            if (_given is { } given && given.Field == e.Index && IsNew && e.Value.Lock == FieldLock.None)
            {
                e.Value = new FieldValue(given.Text, given.Text, FieldLock.None);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Takes what was typed into a field.</summary>
    /// <returns>What is to be said about it. With <see cref="ProblemLevel.Tell"/> it has been taken, otherwise not.</returns>
    public FieldProblem? Take(RecordEntry entry, bool accept = false)
    {
        if (!entry.IsTouched)
        {
            return null;
        }
        var wasNew = IsNew;
        var problem = Source.Write(Record, entry.Index, entry.Text, accept);
        if (problem is null or { Level: ProblemLevel.Tell })
        {
            if (_given?.Field == entry.Index)
            {
                // The user wants something else there. (What is refused changes nothing: it is still going to be the one given.)
                _given = null;
            }
            _isBegun |= wasNew && !IsNew;
            if (_given is { } given && !IsNew)
            {
                _given = null;
                problem = Source.Write(Record, given.Field, given.Text, accept: true) is { } other ? other with { Level = ProblemLevel.Tell } : problem;
            }
            entry.Forget();
            Refresh(force: true);
        }
        else
        {
            entry.Problem = problem;
            Changed?.Invoke();
        }
        return problem;
    }

    /// <summary>Something else than what was typed is wrong with a field.</summary>
    public void Blame(RecordEntry entry, FieldProblem problem)
    {
        entry.Problem = problem;
        Changed?.Invoke();
    }

    /// <summary>The first field with something in it that has not been taken.</summary>
    public RecordEntry? Open => Entries.FirstOrDefault(e => e.IsTouched);

    /// <summary>
    /// The first field that still has to be filled in on a record that was begun here just now. Older ones are left alone: it
    /// is not this user's fault, and not the moment to put it right.
    /// </summary>
    public RecordEntry? Missing => _isBegun && !IsNew ? Entries.FirstOrDefault(e => e.Field.IsRequired && e.Value.Lock == FieldLock.None && Source.Flaw(Record, e.Index) == FlawKind.Missing) : null;

    /// <summary>Goes to another record. What was typed and not taken is forgotten.</summary>
    public void Go(int record)
    {
        (_given, _isBegun) = (null, false);
        foreach (var e in Entries)
        {
            e.Forget();
        }
        Source.Rest();
        Record = Math.Clamp(record, 0, Source.Count);
        _version = -1;
        Refresh();
    }

    /// <summary>An empty one to fill in; it gets among the others with the first thing typed into it.</summary>
    public void New() => Go(Source.Count);

    /// <summary>An empty one that belongs to a record of another table: that field is filled in by itself, but only once something else is typed.</summary>
    public void New(int field, string text)
    {
        New();
        _given = (field, text);
        Refresh(force: true);
    }

    /// <returns>What stands in the way; null when it is gone, and the next one is shown.</returns>
    public FieldProblem? Delete()
    {
        if (IsNew)
        {
            Go(Record);
            return null;
        }
        if (Source.Delete(Record) is { } problem)
        {
            return problem;
        }
        // After the last one there is no next one.
        Go(Math.Min(Record, Math.Max(0, Source.Count - 1)));
        return null;
    }

    private long _since = -1;
    private long _left = -1;

    /// <summary>The form goes out of sight.</summary>
    public void Rest() => _left = Source.LastStep;

    /// <summary>
    /// The form is to be seen again. What was done meanwhile on another one (the customer of an invoice, or how the form looks)
    /// is not taken back from here: nobody would see what has changed.
    /// </summary>
    public void Resume()
    {
        if (Source.LastStep is var last && last != _left)
        {
            _since = last;
        }
    }

    public bool CanStep(bool forward) => Source.CanStep(forward, _since);

    public bool Step(bool forward)
    {
        if (!CanStep(forward))
        {
            return false;
        }
        Go(Source.Step(forward, _since) ?? Record);
        return true;
    }

    /// <summary>What something in a field that refers to another table stands for: the name of the customer with that number. Empty when there is nothing to say.</summary>
    public static string MeaningOf(IRecordSource source, int field, string text) =>
        source.Meets(field, text) is >= 0 and var record && source.Linked(source.Count, field) is { } linked ? TitleOf(linked.Source, record, named: true) : "";

    /// <summary>What a record is called in lists and questions: the first text in it that is no mere code, or else the first thing.</summary>
    /// <param name="source">The records.</param>
    /// <param name="record">The one.</param>
    /// <param name="named">Only what says more than the field others refer to it by; otherwise nothing.</param>
    public static string TitleOf(IRecordSource source, int record, bool named = false)
    {
        var fields = source.Fields;
        string? first = null, code = null;
        for (var i = 0; i < fields.Count; i++)
        {
            if (!fields[i].IsHidden && source.Read(record, i).Shown is var shown && !string.IsNullOrWhiteSpace(shown))
            {
                if (fields[i].Kind == FieldKind.Text && !fields[i].IsLink && shown.Any(char.IsLetter))
                {
                    if (!fields[i].IsKey)
                    {
                        return FieldLayout.OneLine(shown);
                    }
                    code ??= shown;
                }
                first ??= shown;
            }
        }
        return named ? "" : FieldLayout.OneLine(code ?? first ?? "");
    }
}
