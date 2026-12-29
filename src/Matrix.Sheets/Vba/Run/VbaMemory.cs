// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// What the variables of the modules hold when a macro is over: in Excel the next one finds it there. It is kept as long as the file is open and what starts by itself is allowed. Only
/// values are kept: numbers, texts, lists and types of the author's own that are made of them. For a thing (cells, a sheet, one of a class) it remembers that there was one, so that nobody
/// takes the place for empty.
/// </summary>
public sealed class VbaMemory
{
    private const long MostKept = 50_000_000;

    /// <summary>A value of a type of the author's own. Every macro makes these types anew, so it is kept without its type.</summary>
    private sealed record KeptRecord(string Sign, object?[] Fields);

    /// <summary>An array of such values.</summary>
    private sealed record KeptArray(string Sign, (int Low, int High)[] Bounds, bool IsFixed, object?[] Data);

    private readonly Dictionary<string, (VbaType Type, bool IsArray, object? Value)> _all = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _all.Count;

    /// <summary>After an error or "End" Excel forgets everything as well.</summary>
    public void Clear() => _all.Clear();

    /// <summary>Takes over what is in a variable when its macro is over.</summary>
    /// <param name="name">What it is called, with its module before it.</param>
    /// <param name="box">The variable.</param>
    /// <param name="size">How much has been kept so far.</param>
    /// <param name="hasEnds">There are things whose end is told at all: without them nobody misses it, however much there is.</param>
    internal void Keep(string name, VbaBox box, ref long size, bool hasEnds)
    {
        var value = box.Value;
        var isKept = value is VbaForgotten || value is VbaObject && value is not VbaForgotten && ((VbaObject)value).IsNothing;
        _all[name] = (box.Type, box.IsArray, isKept || TryKeep(value, ref size, out value) ? value : new VbaForgotten(name[(name.LastIndexOf('.') + 1)..]) { HasEnd = hasEnds && box.Value is { } was && VbaRunner.Matters(was) });
    }

    /// <summary>Puts it into the variable of the same name of the next macro.</summary>
    internal void GiveBack(string name, VbaBox box)
    {
        if (!_all.TryGetValue(name, out var kept) || kept.Type != box.Type || kept.IsArray != box.IsArray)
        {
            return;
        }
        switch (kept.Value)
        {
            case VbaObject and not VbaForgotten:
                box.Value = VbaObject.Nothing;
                break;
            case VbaArray list:
                box.Value = list.Clone(list.IsFixed);
                break;
            case KeptRecord or KeptArray:
                if (!TryGive(kept.Value, box))
                {
                    box.Value = new VbaForgotten(name[(name.LastIndexOf('.') + 1)..]);
                }
                break;
            default:
                box.Value = kept.Value;
                break;
        }
    }

    private static bool TryKeep(object? value, ref long size, out object? kept)
    {
        kept = value;
        size += value is string s ? 40 + s.Length * 2L : 24;
        if (size > MostKept)
        {
            return false;
        }
        switch (value)
        {
            case VbaRecord record:
                var fields = new object?[record.Fields.Count];
                for (var i = 0; i < fields.Length; i++)
                {
                    if (!TryKeep(record.Fields[i].Value, ref size, out fields[i]))
                    {
                        return false;
                    }
                }
                kept = new KeptRecord(SignOf(record.Shape), fields);
                return true;
            case VbaArray { Kind.Shape: { } shape } records:
                var all = new object?[records.Data.Length];
                for (var i = 0; i < all.Length; i++)
                {
                    // One that nobody has asked for is not even there.
                    if (records.Data[i] is { } one && !TryKeep(one, ref size, out all[i]))
                    {
                        return false;
                    }
                    size += 8;
                }
                kept = new KeptArray(SignOf(shape), records.Bounds, records.IsFixed, all);
                return size <= MostKept;
            case VbaArray list:
                foreach (var one in list.Data)
                {
                    if (!TryKeep(one, ref size, out var inside) || inside is KeptRecord or KeptArray)
                    {
                        return false;
                    }
                }
                return true;
            default:
                return value is not (VbaObject or VbaBox) || value is VbaObject and not VbaForgotten && ((VbaObject)value).IsNothing;
        }
    }

    private static bool TryGive(object? kept, VbaBox box)
    {
        switch (kept)
        {
            case KeptRecord record when box.Value is VbaRecord into:
                return TryFill(record, into);
            case KeptArray array when box is { IsArray: true, Kind.Shape: { } shape } && SignOf(shape) == array.Sign:
                var made = new VbaArray(box.Kind, array.Bounds, array.IsFixed);
                for (var i = 0; i < array.Data.Length; i++)
                {
                    if (array.Data[i] is KeptRecord one)
                    {
                        var filled = new VbaRecord(shape);
                        if (!TryFill(one, filled))
                        {
                            return false;
                        }
                        made.Data[i] = filled;
                    }
                }
                box.Value = made;
                return true;
            case KeptRecord or KeptArray:
                return false;
            default:
                box.Value = kept is VbaArray list ? list.Clone(list.IsFixed) : kept;
                return true;
        }
    }

    private static bool TryFill(KeptRecord record, VbaRecord into)
    {
        if (SignOf(into.Shape) != record.Sign)
        {
            return false;
        }
        for (var i = 0; i < record.Fields.Length; i++)
        {
            if (!TryGive(record.Fields[i], into.Fields[i]))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>What a type is made of, in words: two that say the same are the same.</summary>
    private static string SignOf(VbaShape shape)
    {
        var b = new StringBuilder();
        void Say(VbaShape of, int deep)
        {
            b.Append(of.Name).Append('(');
            foreach (var slot in deep < 60 ? of.Slots : [])
            {
                b.Append((int)slot.Type).Append(':').Append(slot.Kind.Length).Append(slot.Bounds is null ? "" : "[" + string.Join(",", slot.Bounds.Select(x => x.Low + "-" + x.High)) + "]");
                if (slot.Kind.Shape is { } inner)
                {
                    Say(inner, deep + 1);
                }
                b.Append(';');
            }
            b.Append(')');
        }
        Say(shape, 0);
        return b.ToString();
    }
}

/// <summary>There was a thing in a variable when the last macro was over. It is not there any more, and nothing else may be made of that than a word about it.</summary>
internal sealed class VbaForgotten(string name) : VbaObject
{
    /// <summary>Its end would have to be told as soon as nobody holds it any more, and there is nobody left to whom it could be told.</summary>
    public bool HasEnd { get; init; }

    public override VbaClass Class => throw Gone();

    public override bool IsNothing => throw Gone();

    public override bool IsSame(VbaObject other) => throw Gone();

    public Macros.MacroRefusedException Gone() => new("macro.vba.forgotten", name);
}
