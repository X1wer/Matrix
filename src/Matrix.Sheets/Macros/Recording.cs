// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>Where a recording is played.</summary>
public enum PlayWhere
{
    /// <summary>On the sheet in front, in the same cells.</summary>
    OpenSheet,

    /// <summary>On the sheet in front, beginning at the selected cell.</summary>
    FromCell,

    /// <summary>On the sheet it was recorded on, whichever is in front.</summary>
    SamePlace,
}

/// <summary>Steps recorded one after the other, to be done again with one press.</summary>
public sealed record Recording
{
    public const int MaxSteps = 5000;
    public const int MaxName = 60;

    /// <summary>As much as a file may bring along of one: more can only be meant badly.</summary>
    public const int MaxText = 16_000_000;

    [JsonIgnore]
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    [JsonIgnore]
    public string Name { get; init; } = "";

    public PlayWhere Where { get; init; }

    /// <summary>The sheet the first step was done on. What was done there is done on the sheet in front.</summary>
    public string Home { get; init; } = "";

    /// <summary>The cell of the first step: the selected cell takes its place when the recording begins there.</summary>
    public CellPos Start { get; init; }

    /// <summary>The numbers of the sheets in the file, by which they are found when they have another name now.</summary>
    public IReadOnlyDictionary<string, int> Sheets { get; init; } = new Dictionary<string, int>();

    public IReadOnlyList<MacroStep> Steps { get; init; } = [];

    /// <summary>The sheet a step speaks of: the one of that name, or the one that had it when the steps were recorded.</summary>
    public Sheet? FindSheet(Workbook book, string name) => book.FindSheet(name) ?? (Sheets.TryGetValue(name, out var id) ? book.Sheets.FirstOrDefault(s => s.SheetId == id) : null);

    // ---- As text ----

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        IgnoreReadOnlyProperties = true,
        IncludeFields = true,
        MaxDepth = 32,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { LetNullsOut } },
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement, UnicodeRanges.LatinExtendedA),
        Converters = { new AreaText(), new CellText(), new ColorText(), new EnumTexts() },
    };

    /// <summary>What is null is not written; everything else has to be there.</summary>
    private static void LetNullsOut(JsonTypeInfo type)
    {
        foreach (var p in type.Properties.Where(p => p.AssociatedParameter is { IsNullable: true }))
        {
            p.IsRequired = false;
        }
    }

    public string ToText() => JsonSerializer.Serialize(this, Json);

    /// <summary>
    /// Reads what <see cref="ToText"/> has written. Null when there is anything in it this program does not know or that
    /// cannot be: half a recording would do something else than its author wanted.
    /// </summary>
    public static Recording? FromText(string text, string id, string name)
    {
        if (text.Length > MaxText || id.Length is 0 or > 100)
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<Recording>(text, Json) is { } r && r with { Id = id, Name = name } is var read && read.IsSound() ? read : null;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException or InvalidOperationException or FormatException or NullReferenceException)
        {
            // The reader lets a null through where the type has a constructor and the property is not a part of it; looking
            // whether everything is sound then stumbles over it.
            return null;
        }
    }

    private bool IsSound() => Home.Length is > 0 and <= 31 && Steps.Count is > 0 and <= MaxSteps && Sheets.Count <= 10_000 && Enum.IsDefined(Where) && Steps.All(s => s is not null && s.IsSound());

    /// <summary>
    /// Tells one content from another: a recording the user has agreed to is known by this, and any change of what it does
    /// gives another one. The name does not matter.
    /// </summary>
    public string Digest => DigestOf(ToText());

    internal static string DigestOf(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>"B2:C5", as people know it.</summary>
    private sealed class AreaText : JsonConverter<Area>
    {
        public override Area Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => A1.TryRange(reader.GetString() ?? "", out var a) ? a : throw new JsonException("not an area");

        public override void Write(Utf8JsonWriter writer, Area value, JsonSerializerOptions options) => writer.WriteStringValue(A1.Range(value));
    }

    private sealed class CellText : JsonConverter<CellPos>
    {
        public override CellPos Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => A1.TryCell(reader.GetString() ?? "", out var row, out var col) ? new CellPos(row, col) : throw new JsonException("not a cell");

        public override void Write(Utf8JsonWriter writer, CellPos value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }

    private sealed class ColorText : JsonConverter<Rgb>
    {
        public override Rgb Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.GetString() is { Length: 6 } s && s.All(char.IsAsciiHexDigit) ? new Rgb(Convert.ToInt32(s, 16)) : throw new JsonException("not a colour");

        public override void Write(Utf8JsonWriter writer, Rgb value, JsonSerializerOptions options) => writer.WriteStringValue(value.Hex);
    }

    /// <summary>Kinds by their names only: a number, or two names at once, would give something that does not exist.</summary>
    private sealed class EnumTexts : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => type.IsEnum;

        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) => (JsonConverter)Activator.CreateInstance(typeof(One<>).MakeGenericType(type))!;

        private sealed class One<T> : JsonConverter<T> where T : struct, Enum
        {
            private static readonly Dictionary<string, T> Known = Enum.GetValues<T>().ToDictionary(v => v.ToString(), StringComparer.Ordinal);

            public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Known.TryGetValue(reader.GetString() ?? "", out var v) ? v : throw new JsonException("not known");

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
        }
    }
}
