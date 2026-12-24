// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Forms;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>The forms of tables: how they look is kept in the file, and it goes along with whatever happens to the tables.</summary>
public sealed partial class Editor
{
    /// <summary>Changes how the form of a table looks; null: back to how it began.</summary>
    /// <param name="table">The table.</param>
    /// <param name="fields">All fields in their order.</param>
    public void SetForm(TableInfo table, IReadOnlyList<FieldLayout>? fields)
    {
        var old = Book.FormOf(table);
        // As it began: the columns in their order and nothing else to say.
        var form = fields is null ? null : new FormLayout(table.Name, table.Id, [.. fields.Select(f => f.Tidy())]).After(table.Name, table.Id, table.NumberedColumns);
        if (form is not null && form.Fields.All(f => f.IsPlain) && form.Fields.Select(f => f.Column).SequenceEqual(table.Columns))
        {
            form = null;
        }
        if (Equals(old, form))
        {
            return;
        }
        Do("undo.form", table.Sheet, table.Area with { Row2 = table.Area.Row1 }, () =>
        {
            HomePart(table.Sheet);
            PutForm(old?.Table, form);
        });
    }

    private void PutForm(string? table, FormLayout? form)
    {
        var package = Book.Package!.Clone();
        FormStore.Put(package, table, form);
        Book.SetPackage(package);
    }

    /// <summary>The tables that have a form of their own, before something is done with them; null when none has.</summary>
    private List<(string Part, FormLayout Form)>? FormsNow() => Book.Forms.Count == 0 ? null : [.. from t in Book.Tables let form = Book.FormOf(t) where form is not null select (t.Part, form)];

    /// <summary>Another name of a table or a column gets into its form, too; with a table that is gone its form goes.</summary>
    private void KeepForms(List<(string Part, FormLayout Form)>? before, IReadOnlyList<TableInfo> tables)
    {
        if (before is null || ReferenceEquals(tables, Book.Tables))
        {
            return;
        }
        foreach (var (part, form) in before)
        {
            var t = Book.Tables.FirstOrDefault(t => t.Part == part);
            if (t is null)
            {
                if (Book.Forms.Any(f => f.Table == form.Table))
                {
                    PutForm(form.Table, null);
                }
            }
            else if (form.After(t.Name, t.Id, t.NumberedColumns) is var now && !now.Equals(form) && !Equals(Book.FormOf(t), now))
            {
                PutForm(form.Table, now);
            }
        }
    }
}
