// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Vba.Run;

/// <summary>What a place can hold, as it was said when it was declared.</summary>
/// <param name="Type">Its type.</param>
/// <param name="Class">For things: which ones; null when all of them.</param>
/// <param name="Shape">For several values under one name: which.</param>
/// <param name="Length">For a text that is always as long; 0 otherwise.</param>
internal sealed record VbaKind(VbaType Type, VbaClass? Class = null, VbaShape? Shape = null, int Length = 0)
{
    private static readonly VbaKind[] Plain = [.. Enum.GetValues<VbaType>().Select(t => new VbaKind(t))];

    public static implicit operator VbaKind(VbaType type) => Plain[(int)type];

    /// <summary>What is in it before anything was put there.</summary>
    public object? Empty() => Type == VbaType.Record ? new VbaRecord(Shape!) : Length > 0 ? new string('\0', Length) : VbaConvert.Default(Type);

    /// <summary>A value in the form it has in such a place.</summary>
    public object? Fit(VbaConvert convert, object? value)
    {
        var made = convert.To(value, Type);
        return Length > 0 && made is string s ? s.Length >= Length ? s[..Length] : s.PadRight(Length) : made;
    }

    public bool Takes(VbaObject thing) => thing.IsNothing || Class is null || Class == thing.Class || thing.Class is VbaUserClass c && c.Interfaces.Contains(Class)
        || Class == VbaClasses.Control && thing is VbaWidget || Class == VbaClasses.UserForm && thing is VbaInstance { Window: not null };
}

/// <summary>"Type … End Type": which values stand under one name.</summary>
internal sealed class VbaShape(string name)
{
    private readonly Dictionary<string, int> _at = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>More places than this one of them cannot have, with those inside of it.</summary>
    public const long MostPlaces = 1_000_000;

    public string Name { get; } = name;

    public List<VbaSlot> Slots { get; } = [];

    /// <summary>Places in all, also those of the ones inside.</summary>
    public long Places { get; private set; } = 1;

    public bool Add(string field, VbaSlot slot)
    {
        Slots.Add(slot);
        long inside = slot.Kind.Shape?.Places ?? 1;
        Places += slot.Bounds is null ? inside : slot.Bounds.Aggregate(1L, (n, b) => Math.Min(n * ((long)b.High - b.Low + 1), MostPlaces)) + inside;
        return _at.TryAdd(field, Slots.Count - 1);
    }

    public int IndexOf(string field) => _at.GetValueOrDefault(field, -1);
}

/// <summary>Several values under one name. It is a value itself: whoever gets it gets a copy.</summary>
internal sealed class VbaRecord
{
    private readonly VbaBox[] _fields;

    public VbaRecord(VbaShape shape)
    {
        Shape = shape;
        WorkGuard.Need(shape.Places * 40);
        WorkGuard.Tick((int)Math.Min(shape.Places, 4096));
        _fields = [.. shape.Slots.Select(s => s.Make())];
    }

    public VbaShape Shape { get; }

    public IReadOnlyList<VbaBox> Fields => _fields;

    public VbaRecord Clone()
    {
        var made = new VbaRecord(Shape);
        made.Fill(this);
        return made;
    }

    /// <summary>Takes over what is in another one; its places stay the same ones, for somebody may be holding them.</summary>
    public void Fill(VbaRecord other)
    {
        if (other.Shape != Shape)
        {
            throw new VbaError(13);
        }
        for (var i = 0; i < _fields.Length && other != this; i++)
        {
            if (other._fields[i].Value is VbaRecord inner)
            {
                ((VbaRecord)_fields[i].Value!).Fill(inner);
            }
            else
            {
                _fields[i].Value = other._fields[i].Value is VbaArray array ? array.Clone(array.IsFixed) : other._fields[i].Value;
            }
        }
    }
}

/// <summary>Where a member of a class is: the numbers of its procedures, or of its variable; -1 for what is not there.</summary>
internal sealed class VbaUserMember
{
    public int Field { get; set; } = -1;

    public int Get { get; set; } = -1;

    public int Let { get; set; } = -1;

    public int Set { get; set; } = -1;
}

/// <summary>A class the author of the macros has written. What it has is not looked up in the lists of <see cref="VbaClasses"/>, but among its own procedures.</summary>
internal sealed class VbaUserClass(string name) : VbaClass(name)
{
    /// <summary>The variables each thing of it has.</summary>
    public List<VbaSlot> Slots { get; } = [];

    /// <summary>What can be asked for from outside, as far as the macro does so. Members of another class it stands for: "Class_Member".</summary>
    public Dictionary<string, VbaUserMember> Asked { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The classes it stands for as well ("Implements").</summary>
    public HashSet<VbaClass> Interfaces { get; } = [];

    /// <summary>Its procedures for the beginning and the end of one; -1 when there are none.</summary>
    public int Initialize { get; set; } = -1;

    public int Terminate { get; set; } = -1;

    public string? DefaultMember { get; init; }

    public string? EachMember { get; init; }

    /// <summary>For a window: how it looks when it is loaded.</summary>
    public Forms.VbaForm? Window { get; init; }

    /// <summary>For a window: its procedures for what happens on it, "Button1" and "Click" to a number; the window itself is called "UserForm" there.</summary>
    public Dictionary<(string Control, string Event), int> Told { get; } = new(new Pairs());

    private sealed class Pairs : IEqualityComparer<(string, string)>
    {
        public bool Equals((string, string) x, (string, string) y) => StringComparer.OrdinalIgnoreCase.Equals(x.Item1, y.Item1) && StringComparer.OrdinalIgnoreCase.Equals(x.Item2, y.Item2);

        public int GetHashCode((string, string) x) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(x.Item1), StringComparer.OrdinalIgnoreCase.GetHashCode(x.Item2));
    }
}

/// <summary>Something that tells what happens to it, to variables "WithEvents".</summary>
internal interface IVbaTeller
{
    /// <summary>Those who hear what it tells, in the order they have begun to.</summary>
    List<VbaEar> Heard { get; }
}

/// <summary>A thing of a class of the macros.</summary>
internal sealed class VbaInstance(VbaUserClass of) : VbaObject, IVbaTeller
{
    /// <summary>For a window: what stands on it.</summary>
    public Forms.LiveForm? Window { get; set; }

    private readonly List<VbaBox> _fields = [];

    public override VbaClass Class => of;

    public VbaUserClass Of => of;

    public List<VbaEar> Heard { get; } = [];

    /// <summary>Its end has been told to it.</summary>
    public bool HasEnded { get; set; }

    /// <summary>What it holds, in the order in which its variables stand in the text.</summary>
    public IEnumerable<object?> Held => _fields.Zip(of.Slots).OrderBy(f => f.Second.Rank).Select(f => f.First.Value);

    public VbaBox Field(int number)
    {
        while (_fields.Count <= number)
        {
            _fields.Add(of.Slots[_fields.Count].Make(this));
        }
        return _fields[number];
    }
}

/// <summary>A variable "WithEvents": while a thing is in it, its owner hears what that thing tells.</summary>
internal sealed class VbaEar(VbaKind kind, VbaInstance? owner, Dictionary<string, int> hears) : VbaBox(kind)
{
    /// <summary>Null for one of an ordinary module, which is always there.</summary>
    public VbaInstance? Owner => owner;

    public Dictionary<string, int> Hears => hears;

    public override object? Value
    {
        get => base.Value;
        set
        {
            (base.Value as IVbaTeller)?.Heard.Remove(this);
            base.Value = value;
            (value as IVbaTeller)?.Heard.Add(this);
        }
    }
}

/// <summary>What "For Each" goes through, on its way: "NewEnum" of a class gives one.</summary>
internal sealed class VbaSequence(VbaObject of) : VbaObject
{
    public static readonly VbaClass Kind = new("IUnknown");

    public override VbaClass Class => Kind;

    public VbaObject Of => of;

    public override IEnumerator<object?>? Each(VbaRunner runner) => of.Each(runner);
}

/// <summary>What a loop holds while it goes round.</summary>
internal sealed record VbaRound(object? Of, IEnumerator<object?> Rest);

/// <summary>Something is being told, to one after the other.</summary>
internal sealed class VbaNews(IVbaTeller from, string name, object?[] given)
{
    private readonly List<VbaEar> _left = [.. from.Heard];

    public object?[] Given => given;

    /// <summary>The next one who hears it, and still does.</summary>
    public (VbaEar Ear, int Routine)? Next(Func<VbaEar, bool> isThere)
    {
        while (_left.Count > 0)
        {
            var ear = _left[0];
            _left.RemoveAt(0);
            if (from.Heard.Contains(ear) && ear.Hears.TryGetValue(name, out var routine) && isThere(ear))
            {
                return (ear, routine);
            }
        }
        return null;
    }
}

/// <summary>What a member of a class of the macros is asked for.</summary>
/// <param name="As">The class the variable was declared for; null when only the thing itself tells which it is.</param>
/// <param name="Name">The member; empty for the one that is meant when none is named.</param>
/// <param name="Access">Get for a value or a call; Let and Set with the value as the last one on the stack.</param>
/// <param name="Names">The names of the values, as far as they have some.</param>
internal sealed record VbaAsked(VbaUserClass? As, string Name, VbaAccess Access, string?[]? Names = null);
