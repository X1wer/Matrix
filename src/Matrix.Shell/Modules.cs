// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using Matrix.Common.Editing;
using Matrix.Common.Files;

namespace Matrix.Shell;

/// <summary>A kind of file a module can write: ".xlsx" and the key of its name.</summary>
/// <param name="Extension">With the dot, in lower case.</param>
/// <param name="NameKey">What it is called.</param>
/// <param name="CanProtect">Other programs know such a file with a password, too.</param>
public sealed record FileType(string Extension, string NameKey, bool CanProtect = false);

/// <summary>A document that is ready to be filled in: its id, its sign, and the keys of its name and of what it is for.</summary>
public sealed record DocumentTemplate(string Id, string Glyph, string NameKey, string TextKey);

/// <summary>
/// A kind of document this program can edit. The first module is the spreadsheet; a text editor, a database, slides and
/// a notebook can join later: each brings its own model, view and texts, and gets the window, the settings, undo buttons,
/// opening, safe saving and recovery from here.
/// </summary>
public interface IDocumentModule
{
    /// <summary>Name of the module's settings, for example "sheets".</summary>
    string Id { get; }

    /// <summary>Sign of the symbol font for the start page.</summary>
    string Glyph { get; }

    /// <summary>Key of the text of the button that starts a new document.</summary>
    string NewKey { get; }

    /// <summary>Extensions it opens, with the dot, in lower case.</summary>
    IReadOnlyList<string> Extensions { get; }

    IReadOnlyList<FileType> SaveTypes { get; }

    /// <summary>Reads a file; runs in the background. Throws <see cref="FileOpenException"/>.</summary>
    object Load(string path, byte[] content);

    /// <summary>Documents to begin with, besides the empty one.</summary>
    IReadOnlyList<DocumentTemplate> Templates { get; }

    /// <summary>Makes the content of a template; runs in the background.</summary>
    object LoadTemplate(DocumentTemplate template);

    /// <summary>
    /// The document with its view. "loaded" comes from <see cref="Load"/> or <see cref="LoadTemplate"/>; null means a new, empty one.
    /// </summary>
    IDocument Create(ShellViewModel shell, object? loaded, string? path);

    /// <summary>The module's part of the settings page; null when it has none.</summary>
    FrameworkElement? SettingsView(ShellHost host);
}

/// <summary>Something to say before a file is saved.</summary>
/// <param name="Title">The question.</param>
/// <param name="Text">Why it is asked.</param>
/// <param name="GoOn">The button that saves all the same.</param>
/// <param name="Safer">The button of the safer way, offered first: another name or kind of file. Null when there is none.</param>
/// <param name="SaferExtension">The kind of file the safer way uses.</param>
public sealed record SaveConcern(string Title, string Text, string GoOn, string? Safer = null, string? SaferExtension = null);

/// <summary>An open document: what the common window needs to know about it.</summary>
public interface IDocument
{
    IDocumentModule Module { get; }

    FrameworkElement View { get; }

    History History { get; }

    /// <summary>Nothing has been done to it yet, so another file may take its place.</summary>
    bool IsBlank { get; }

    /// <summary>The name offered for a file that has none yet, without extension.</summary>
    string SuggestedName { get; }

    /// <summary>Finishes typing in progress; false when what was typed cannot be accepted (the view says why).</summary>
    bool EndEditing();

    /// <summary>
    /// What the last entry has set off comes to its end first, whether it takes a moment or asks something: a macro that starts by itself. Before the document is written, printed or closed.
    /// </summary>
    Task SettleAsync() => Task.CompletedTask;

    /// <summary>What the user has to know before the document is written to this file, one after the other.</summary>
    IEnumerable<SaveConcern> ConcernsAbout(string path, bool isOwnFile);

    byte[] Write(string path);

    /// <summary>Reads what was written and compares it with the document; throws when something is different.</summary>
    void Verify(string path, byte[] written);

    void Saved(string path);

    /// <summary>
    /// A copy that holds everything, for recovery after a crash. The function makes it, which can take a while: it only reads and may
    /// run in the background, as long as the document stays as it is (<see cref="Common.Editing.History.Changing"/> tells when it does not).
    /// </summary>
    (string Extension, Func<byte[]> Content) RecoveryCopy(CancellationToken stop);

    /// <param name="pdf">The user wants a PDF, not paper.</param>
    void ShowPrintPage(bool pdf = false);

    /// <summary>A step is about to be undone, or done again (true); false when the document has something to ask first and goes on by itself.</summary>
    bool BeforeStep(bool forward) => true;

    /// <summary>Undoes a step, or does it again; null when there is none. A large document may have that done on another thread (<see cref="ShellViewModel.Aside"/>).</summary>
    Step? Step(bool forward) => forward ? History.Redo() : History.Undo();

    /// <summary>A step was undone or done again: shows the place where that happened.</summary>
    void ShowPlace(Step step);

    /// <summary>The document's page is in front again.</summary>
    void Activate();

    /// <summary>The user is about to close the document: what is still going on in it is brought to an end, so that it can be saved.</summary>
    void Closing()
    {
    }

    /// <summary>But then the user has stayed.</summary>
    void NotClosed()
    {
    }

    /// <summary>Windows is being shut down: what would go on for a while, or waits for an answer, is broken off and taken back.</summary>
    void Interrupt()
    {
    }

    void Closed();
}
