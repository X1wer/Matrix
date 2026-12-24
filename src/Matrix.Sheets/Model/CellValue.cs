// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Model;

public enum ValueKind : byte { Empty, Number, Text, Bool, Error }

/// <summary>The errors a formula can give. Circular exists only on the screen; Excel's files have no word for it.</summary>
public enum ErrorCode : byte { Null, Div0, Value, Ref, Name, Num, NA, GettingData, Spill, Calc, Blocked, Field, Connect, Unknown, Circular }

/// <summary>What a cell holds or a formula gives.</summary>
public readonly struct CellValue : IEquatable<CellValue>
{
    public static readonly CellValue Empty = default;
    public static readonly CellValue True = new(ValueKind.Bool, 1, null);
    public static readonly CellValue False = new(ValueKind.Bool, 0, null);
    public static readonly CellValue EmptyText = new(ValueKind.Text, 0, "");

    private readonly string? _text;
    private readonly double _number;

    private CellValue(ValueKind kind, double number, string? text)
    {
        Kind = kind;
        _number = number;
        _text = text;
    }

    public ValueKind Kind { get; }

    public double Number => _number;

    public string Text => _text ?? "";

    public bool Bool => _number != 0;

    public ErrorCode Error => (ErrorCode)(int)_number;

    public bool IsEmpty => Kind == ValueKind.Empty;

    public bool IsNumber => Kind == ValueKind.Number;

    public bool IsText => Kind == ValueKind.Text;

    public bool IsBool => Kind == ValueKind.Bool;

    public bool IsError => Kind == ValueKind.Error;

    public static CellValue Of(double n) => double.IsFinite(n) ? new(ValueKind.Number, n == 0 ? 0 : n, null) : Of(ErrorCode.Num);

    public static CellValue Of(string text) => new(ValueKind.Text, 0, text);

    public static CellValue Of(bool b) => b ? True : False;

    public static CellValue Of(ErrorCode e) => new(ValueKind.Error, (int)e, null);

    public static implicit operator CellValue(double n) => Of(n);

    public static implicit operator CellValue(string s) => Of(s);

    public static implicit operator CellValue(bool b) => Of(b);

    public static implicit operator CellValue(ErrorCode e) => Of(e);

    public bool Equals(CellValue other) => Kind == other.Kind && _number.Equals(other._number) && string.Equals(_text, other._text, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is CellValue v && Equals(v);

    public override int GetHashCode() => HashCode.Combine(Kind, _number, _text);

    public static bool operator ==(CellValue a, CellValue b) => a.Equals(b);

    public static bool operator !=(CellValue a, CellValue b) => !a.Equals(b);

    public override string ToString() => Kind switch
    {
        ValueKind.Number => _number.ToString("R", CultureInfo.InvariantCulture),
        ValueKind.Text => Text,
        ValueKind.Bool => Bool ? "TRUE" : "FALSE",
        ValueKind.Error => Errors.Name(Error),
        _ => "",
    };
}

/// <summary>The names of the errors: English in files, in the user's language on the screen.</summary>
public static class Errors
{
    private static readonly (ErrorCode Code, string En, string Hu)[] All =
    [
        (ErrorCode.Null, "#NULL!", "#NULLA!"),
        (ErrorCode.Div0, "#DIV/0!", "#ZÉRÓOSZTÓ!"),
        (ErrorCode.Value, "#VALUE!", "#ÉRTÉK!"),
        (ErrorCode.Ref, "#REF!", "#HIV!"),
        (ErrorCode.Name, "#NAME?", "#NÉV?"),
        (ErrorCode.Num, "#NUM!", "#SZÁM!"),
        (ErrorCode.NA, "#N/A", "#HIÁNYZIK"),
        (ErrorCode.GettingData, "#GETTING_DATA", "#GETTING_DATA"),
        (ErrorCode.Spill, "#SPILL!", "#KIBONTÁS!"),
        (ErrorCode.Calc, "#CALC!", "#SZÁMÍTÁS!"),
        (ErrorCode.Blocked, "#BLOCKED!", "#BLOKKOLVA!"),
        (ErrorCode.Field, "#FIELD!", "#MEZŐ!"),
        (ErrorCode.Connect, "#CONNECT!", "#CSATLAKOZÁS!"),
        (ErrorCode.Unknown, "#UNKNOWN!", "#ISMERETLEN!"),
        (ErrorCode.Circular, "#CIRCULAR!", "#KÖRKÖRÖS!"),
    ];

    public static string Name(ErrorCode e, bool hungarian = false) => hungarian ? All[(int)e].Hu : All[(int)e].En;

    public static bool TryParse(ReadOnlySpan<char> s, out ErrorCode code)
    {
        foreach (var (c, en, hu) in All)
        {
            if (s.Equals(en, StringComparison.OrdinalIgnoreCase) || s.Equals(hu, StringComparison.OrdinalIgnoreCase))
            {
                code = c;
                return true;
            }
        }
        code = ErrorCode.Value;
        return false;
    }

    /// <summary>The error at the start of a formula's rest; its length, or 0.</summary>
    public static int Match(ReadOnlySpan<char> s, out ErrorCode code)
    {
        foreach (var (c, en, hu) in All)
        {
            foreach (var name in (ReadOnlySpan<string>)[en, hu])
            {
                if (s.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    code = c;
                    return name.Length;
                }
            }
        }
        code = ErrorCode.Value;
        return 0;
    }
}
