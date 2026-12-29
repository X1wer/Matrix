// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>What a variable can be made for.</summary>
internal enum VbaType : byte { Variant, Boolean, Byte, Integer, Long, LongLong, Single, Double, Currency, Decimal, Date, String, Object, Record }

// A value of a macro is what the types of .NET give: null (nothing in it), bool, byte, short, int, long, float, double, decimal, string,
// and what they do not have.

/// <summary>A day and a time: the number of days since 30 December 1899.</summary>
internal readonly record struct VbaDate(double Days);

/// <summary>An amount with four digits after the point.</summary>
internal readonly record struct VbaCurrency(decimal Amount);

/// <summary>"Null": not known.</summary>
internal sealed class VbaNull
{
    public static readonly VbaNull Value = new();
}

/// <summary>An argument that was left out.</summary>
internal sealed class VbaMissing
{
    public static readonly VbaMissing Value = new();
}

/// <summary>An error as a value, as it stands in a cell.</summary>
internal readonly record struct VbaErrorValue(int Number)
{
    private static readonly (int Number, ErrorCode Code)[] InCells =
    [
        (2000, ErrorCode.Null), (2007, ErrorCode.Div0), (2015, ErrorCode.Value), (2023, ErrorCode.Ref), (2029, ErrorCode.Name), (2036, ErrorCode.Num), (2042, ErrorCode.NA), (2043, ErrorCode.GettingData),
        (2045, ErrorCode.Spill), (2046, ErrorCode.Connect), (2047, ErrorCode.Blocked), (2048, ErrorCode.Unknown), (2049, ErrorCode.Field), (2050, ErrorCode.Calc),
    ];

    public static VbaErrorValue Of(ErrorCode code) => new(InCells.FirstOrDefault(e => e.Code == code) is { Number: > 0 } e ? e.Number : 2015);

    /// <summary>What it is in a cell.</summary>
    public ErrorCode Code
    {
        get
        {
            foreach (var (number, code) in InCells)
            {
                if (number == Number)
                {
                    return code;
                }
            }
            return ErrorCode.Value;
        }
    }
}

/// <summary>A thing with members: cells, a sheet, a collection. "Nothing" is one without any.</summary>
internal abstract class VbaObject
{
    public static readonly VbaObject Nothing = new NothingObject();

    /// <summary>What it can do; everything else is refused.</summary>
    public abstract VbaClass Class { get; }

    public virtual bool IsNothing => false;

    /// <summary>The workbook it belongs to; null when it belongs to none.</summary>
    public virtual Model.Workbook? On => null;

    /// <summary>"Is": sheets are the same whoever has asked for them, cells are not.</summary>
    public virtual bool IsSame(VbaObject other) => ReferenceEquals(this, other);

    /// <summary>What "For Each" goes through; null when that is not possible.</summary>
    public virtual IEnumerator<object?>? Each(VbaRunner runner) => null;

    private sealed class NothingObject : VbaObject
    {
        public override VbaClass Class => VbaClasses.Nothing;

        public override bool IsNothing => true;
    }
}

/// <summary>A place for a value: a variable, or something that is changed like one.</summary>
internal class VbaBox(VbaKind kind)
{
    private object? _value;

    public VbaKind Kind { get; } = kind;

    public VbaType Type => Kind.Type;

    /// <summary>It is an array with places of this kind.</summary>
    public bool IsArray { get; init; }

    /// <summary>"As New": whenever there is nothing in it, a new one of these is made.</summary>
    public VbaClass? NewOf { get; init; }

    /// <summary>The value, already of the right type.</summary>
    public virtual object? Value
    {
        get => _value;
        set => _value = value;
    }
}

/// <summary>A place in an array that a procedure was given to change.</summary>
internal sealed class VbaElementBox(VbaArray array, int at) : VbaBox(array.Kind)
{
    public VbaArray Array => array;

    public override object? Value
    {
        // While it is held, the array may have become smaller.
        get => at < array.Data.Length ? array.At(at) : throw new VbaError(9);
        set
        {
            if (at >= array.Data.Length)
            {
                throw new VbaError(9);
            }
            array.Put(at, value);
        }
    }
}

/// <summary>An array; the first number changes fastest, as VBA keeps it.</summary>
internal sealed class VbaArray
{
    /// <summary>Places in all, of one array.</summary>
    public const long Most = 50_000_000;

    /// <summary>So many arrays can be inside of each other.</summary>
    private const int MostDeep = 60;

    public VbaArray(VbaKind kind, (int Low, int High)[] bounds, bool isFixed = false)
    {
        (Kind, Bounds, IsFixed) = (kind, bounds, isFixed);
        Data = new object?[Count(bounds)];
    }

    private VbaArray(VbaArray other, object?[] data, bool isFixed)
    {
        (Kind, Bounds, Data, IsFixed, _depth) = (other.Kind, other.Bounds, data, isFixed, other._depth);
        MayHold = other.MayHold;
    }

    /// <summary>How many arrays are inside of each other here, at the most.</summary>
    private int _depth = 1;

    /// <summary>A list of values of any kind.</summary>
    public static VbaArray Of(IReadOnlyList<object?> values, int from)
    {
        var list = new VbaArray(VbaType.Variant, [(from, from + values.Count - 1)]);
        for (var i = 0; i < values.Count; i++)
        {
            list.Data[i] = values[i];
        }
        return list;
    }

    public VbaKind Kind { get; }

    public VbaType Type => Kind.Type;

    /// <summary>There may be things in it, or arrays; in one with the values of many cells there are none, and nobody has to look.</summary>
    public bool MayHold { get; private set; }

    /// <summary>From and to, for each of its dimensions; none before the first "ReDim".</summary>
    public (int Low, int High)[] Bounds { get; private set; }

    /// <summary>Null for a place nothing was put into.</summary>
    public object?[] Data { get; private set; }

    /// <summary>It was declared with its size, and cannot get another one.</summary>
    public bool IsFixed { get; }

    private static long Count((int Low, int High)[] bounds)
    {
        if (bounds.Length == 0)
        {
            return 0;
        }
        long n = 1;
        foreach (var (low, high) in bounds)
        {
            // From 0 to -1: nothing in it. Excel does not make such ones with ReDim either.
            if (high < low - 1L)
            {
                throw new VbaError(9);
            }
            n *= (long)high - low + 1;
            if (n > Most)
            {
                throw new VbaError(7);
            }
        }
        WorkGuard.Need(n * 8);
        return n;
    }

    /// <summary>What is in a place. Several values under one name are made there when they are asked for: what is put into them has to stay.</summary>
    public object? At(int index) => Data[index] ?? (Type == VbaType.Record ? Made(index) : Kind.Empty());

    private object? Made(int index)
    {
        Put(index, Kind.Empty());
        return Data[index];
    }

    /// <summary>Puts something of the right type into a place; an array among them has to be a copy of its own.</summary>
    public void Put(int index, object? value)
    {
        MayHold |= value is VbaObject or VbaArray or VbaRecord;
        if (value is VbaArray inner)
        {
            _depth = inner._depth < MostDeep ? Math.Max(_depth, inner._depth + 1) : throw new VbaError(7);
        }
        Data[index] = value;
    }

    /// <summary>Where the place with these numbers is.</summary>
    public int IndexOf(ReadOnlySpan<int> at)
    {
        if (at.Length != Bounds.Length || at.Length == 0)
        {
            throw new VbaError(9);
        }
        long index = 0, size = 1;
        for (var i = 0; i < at.Length; i++)
        {
            var (low, high) = Bounds[i];
            if (at[i] < low || at[i] > high)
            {
                throw new VbaError(9);
            }
            index += (at[i] - (long)low) * size;
            size *= (long)high - low + 1;
        }
        return (int)index;
    }

    public VbaArray Clone(bool isFixed = false)
    {
        WorkGuard.Need(Data.Length * 8L);
        // Two arrays in each of two, and so on: even small ones become very many.
        WorkGuard.Tick(16 + Data.Length / 16);
        var data = (object?[])Data.Clone();
        for (var i = 0; (_depth > 1 || Type == VbaType.Record) && i < data.Length; i++)
        {
            data[i] = data[i] switch { VbaArray inner => inner.Clone(), VbaRecord r => r.Clone(), var other => other };
        }
        return new VbaArray(this, data, isFixed);
    }

    /// <summary>Takes over what is in another one of the same shape; the places stay the same ones.</summary>
    public void Fill(VbaArray other, VbaConvert convert)
    {
        MayHold |= other.MayHold;
        for (var i = 0; i < Data.Length; i++)
        {
            Data[i] = other.At(i) switch { VbaRecord r => r.Clone(), var one => Kind.Fit(convert, one) };
        }
    }

    public void Clear() => Array.Clear(Data);

    /// <summary>Another size: what is in it goes, or stays when only the last dimension changes.</summary>
    public void Resize((int Low, int High)[] bounds, bool keep)
    {
        if (!keep || Bounds.Length == 0)
        {
            Data = new object?[Count(bounds)];
            Bounds = bounds;
            return;
        }
        if (bounds.Length != Bounds.Length || !bounds.AsSpan(0, bounds.Length - 1).SequenceEqual(Bounds.AsSpan(0, bounds.Length - 1)) || bounds[^1].Low != Bounds[^1].Low)
        {
            throw new VbaError(9);
        }
        var data = Data;
        Array.Resize(ref data, (int)Count(bounds));
        WorkGuard.Tick(data.Length / 16);
        (Data, Bounds) = (data, bounds);
    }
}

/// <summary>An error of the kind a macro can catch with "On Error". Everything else ends it.</summary>
internal sealed class VbaError(int number, string? text = null) : Exception("error " + number)
{
    public int Number { get; } = number;

    /// <summary>What it is about; the usual words for its number when there is nothing more to say.</summary>
    public string? Text { get; } = text;

    public string? From { get; init; }
}
