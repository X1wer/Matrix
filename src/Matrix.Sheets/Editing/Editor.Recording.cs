// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What the edits tell the one who records them.</summary>
public sealed partial class Editor
{
    private Noted? _noted;
    private int _doing;

    /// <summary>Writes the edits down, while the user wants that.</summary>
    internal Recorder? Recorder { get; set; }

    /// <summary>
    /// An edit that is being recorded. Every public edit begins with one; the edits it is made of are not recorded for
    /// themselves. When the edit fails, nothing is.
    /// </summary>
    private sealed class Noted(Editor editor, MacroStep? step) : IDisposable
    {
        private readonly Step? _before = editor.Recorder?.Last;
        private bool _keep;

        /// <summary>It counts although it had nothing to do this time: another time it may have.</summary>
        public void Keep() => _keep = true;

        /// <summary>The edit was carried through (or has just begun).</summary>
        public void Set(bool done) => _keep = done;

        /// <summary>Adds what is only known afterwards, such as the name of a new sheet.</summary>
        public void Add<T>(Func<T, T> more) where T : MacroStep => step = step is T t ? more(t) : step;

        public void Dispose()
        {
            editor._noted = null;
            if (_keep && step is not null)
            {
                editor.Recorder?.Add(step, _before);
            }
        }
    }

    /// <summary>Describes an edit before it is done; null when nobody records, or when it is a part of another one.</summary>
    private Noted? Note(Sheet sheet, IReadOnlyList<Area> at, Func<MacroStep?> step)
    {
        if (Recorder is not { } recorder || _noted is not null || _doing > 0)
        {
            return null;
        }
        return _noted = new Noted(this, step() is { } s ? recorder.Complete(s, sheet, at) : null);
    }

    private Noted? Note(Sheet sheet, Area at, Func<MacroStep?> step) => Note(sheet, [at], step);

    /// <summary>The same about something that lies on the sheet; it is known by its name, so there may be only one of that name.</summary>
    private Noted? Note(Sheet sheet, Drawing drawing, Func<string, MacroStep> step) =>
        Note(sheet, [], () => drawing.Name.Length > 0 && Drawing.Of(sheet).Count(d => d.Name == drawing.Name) == 1 ? step(drawing.Name) : new SkippedStep("record.sameName"));

    /// <summary>Carries out an edit; <paramref name="where"/> is what undo and redo select again.</summary>
    private bool Do(string name, Sheet sheet, Area where, Action action, Drawing? drawing = null)
    {
        var places = _places ?? [where];
        _places = null;
        CheckMayWrite(sheet);
        var first = _doing == 0;
        var before = Recorder?.Last;
        if (first)
        {
            _noted?.Set(false);
            CheckTogether(name);
        }
        var ties = first ? new TieKeeper(this) : null;
        _doing++;
        bool changed;
        try
        {
            changed = Book.History.Run(name, () =>
            {
                var (forms, tables) = (FormsNow(), Book.Tables);
                var slicers = first ? SlicersNow() : null;
                using var sizes = first ? new SizeKeeper(this, sheet, places) : null;
                // An edit made of others is judged by what has become of it in the end.
                using var relations = first ? Book.Relations.Begin() : null;
                action();
                KeepTableHeaders(sheet);
                KeepTotals(sheet);
                KeepColumnFormulas(sheet, where);
                KeepForms(forms, tables);
                KeepSlicers(slicers);
                sizes?.Keep();
                ties?.Keep();
                KeepRelations(relations);
            }, new Place(sheet, where) { Drawing = drawing is null ? null : (drawing.Index, drawing.Name) });
        }
        catch
        {
            _toSay = null;
            throw;
        }
        finally
        {
            _doing--;
        }
        if (first)
        {
            _lies = (Book.Package, Book.History.Position, ties!.Now);
        }
        if (first && _toSay is { } say)
        {
            _toSay = null;
            Said?.Invoke(say.Key, say.Args);
        }
        if (first && _noted is not null)
        {
            _noted.Set(true);
        }
        else if (first && Recorder is { } recorder)
        {
            // Nothing the user does may be left out without a word.
            recorder.Add(recorder.Complete(new SkippedStep(name), sheet, []), before);
        }
        return changed;
    }

    /// <summary>Every edit comes by here: none may get into a workbook that is not its own, or that was only given for reading.</summary>
    private void CheckMayWrite(Sheet sheet)
    {
        if (IsOnlyRead)
        {
            throw new MacroRefusedException("macro.vba.onlyRead");
        }
        if (sheet.Book != Book)
        {
            throw new InvalidOperationException("The sheet belongs to another workbook.");
        }
    }

    /// <summary>A column as a recording names it.</summary>
    private ColumnRef RefOf(ListPlace list, int column) => new(column, list.Header && column < list.Area.Cols && Shown(list.Sheet, list.Area.Row1, list.Area.Col1 + column).Trim() is { Length: > 0 } name ? name : null);
}
