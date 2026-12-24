// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Forms;

/// <summary>What kind of thing belongs into a field; it only decides how the field helps with filling it in.</summary>
public enum FieldKind { Text, Number, Date, Time }

/// <summary>Why something cannot be typed into a field.</summary>
public enum FieldLock
{
    None,

    /// <summary>The program works it out from the others.</summary>
    Calculated,

    Protected,
}

/// <summary>A field of the form.</summary>
/// <param name="Layout">How it is shown.</param>
/// <param name="Kind">What belongs into it.</param>
public sealed record FormField(FieldLayout Layout, FieldKind Kind)
{
    public string Name => Layout.Column;

    public string Label => Layout.Label.Length > 0 ? Layout.Label : Layout.Column;

    public bool IsHidden => Layout.IsHidden;

    /// <summary>The data have a rule with a list for it: that list is offered, whatever the form says.</summary>
    public bool HasRuleList { get; init; }

    /// <summary>It has to be filled in on every record.</summary>
    public bool IsRequired { get; init; }

    /// <summary>Other tables refer to the records by this field: it says which one is meant, but hardly what it is.</summary>
    public bool IsKey { get; init; }

    /// <summary>It says which record of another table belongs here: that is no name for this one.</summary>
    public bool IsLink { get; init; }

    /// <summary>What the maker of the data wants to be said about filling it in.</summary>
    public string Hint { get; init; } = "";

    /// <summary>What would be typed now: today's date, or the time. Empty for other kinds.</summary>
    public string Sample { get; init; } = "";
}

/// <summary>What stands in a field of a record.</summary>
/// <param name="Shown">As it is shown: "1 250 Ft".</param>
/// <param name="Typed">As it could be typed: "1250".</param>
public readonly record struct FieldValue(string Shown, string Typed, FieldLock Lock)
{
    public static readonly FieldValue Empty = new("", "", FieldLock.None);
}

/// <summary>What becomes of something typed that does not suit its field.</summary>
public enum ProblemLevel
{
    /// <summary>It was not taken.</summary>
    Stop,

    /// <summary>It was not taken, but it will be if the user wants it all the same.</summary>
    Ask,

    /// <summary>It was taken; the user should know.</summary>
    Tell,
}

/// <param name="Title">In a few words; may be empty.</param>
/// <param name="Text">What is wrong, in the user's language.</param>
public sealed record FieldProblem(ProblemLevel Level, string Title, string Text);

/// <summary>
/// Records behind a form: the rows of a table today, those of a database one day. The form knows nothing else about them.
/// Records are counted from 0; the number <see cref="Count"/> stands for one that has not been begun, and writing into it
/// makes it. Whatever is written can be taken back with <see cref="Step"/>.
/// </summary>
public interface IRecordSource
{
    /// <summary>What the records are of.</summary>
    string Name { get; }

    /// <summary>Another number whenever anything may be different from before.</summary>
    long Version { get; }

    int Count { get; }

    /// <summary>All fields in the order of the form, also those that are not shown.</summary>
    IReadOnlyList<FormField> Fields { get; }

    FieldValue Read(int record, int field);

    /// <summary>What is offered for a field; empty when it is just typed.</summary>
    IReadOnlyList<string> Choices(int record, int field);


    /// <summary>What stands in a field in all the records, each thing once; empty when that would be too much to choose from.</summary>
    IReadOnlyList<string> Values(int field);

    /// <summary>What is wrong with a field although nobody was told when it was filled in.</summary>
    FlawKind Flaw(int record, int field);

    /// <summary>The record a field refers to; null when the field refers to no other table.</summary>
    LinkedRecord? Linked(int record, int field);

    /// <summary>Which record of the other table something typed into a field would refer to; -1 when there is none, or the field refers to no table.</summary>
    int Meets(int field, string text);

    /// <summary>The records of other tables that refer to a record: one entry for each link, also when there are none.</summary>
    IReadOnlyList<RelatedRecords> Related(int record);

    /// <summary>Whether something else keeps the record out of sight, such as a filter.</summary>
    bool IsOutOfSight(int record);

    /// <summary>
    /// Puts something typed into a field. As long as nothing else happens and <see cref="Rest"/> is not called, all that is
    /// written into one record is a single step to take back.
    /// </summary>
    /// <param name="accept">What does not suit is wanted all the same.</param>
    /// <returns>Null when all is well.</returns>
    FieldProblem? Write(int record, int field, string text, bool accept);

    /// <summary>What is written from now on is a step of its own.</summary>
    void Rest();

    /// <returns>What stands in the way; null when it is gone.</returns>
    FieldProblem? Delete(int record);

    /// <summary>Somebody has changed how the form looks.</summary>
    bool IsArranged { get; }

    /// <summary>Changes how the form looks; null: back to how it began.</summary>
    FieldProblem? Arrange(IReadOnlyList<FieldLayout>? fields);

    /// <summary>The number of the last step anybody has done, on this form or elsewhere.</summary>
    long LastStep { get; }

    /// <summary>Whether there is something to take back (or to do again) that was done after a step. A page does not take back what was done where it cannot be seen.</summary>
    bool CanStep(bool forward, long after);

    /// <summary>Takes back the last step, or does it again.</summary>
    /// <returns>The record it was about, if it was about one.</returns>
    int? Step(bool forward, long after);
}
