# The interface for a database module

**There is no database module yet.** This describes what one would be handed and what it would have to bring, so that the
forms, the links between tables and the queries made for the spreadsheet can serve it without being written again. Names
in the first two parts are in the code today; the part "What is still missing" is a proposal and nothing more.

## What is there

| Piece | Where | What the module does with it |
|---|---|---|
| `IDocumentModule`, `IDocument` | `Matrix.Shell/Modules.cs` | implements them: load, view, write, verify, recovery copy. Window, menu, settings, safe saving and undo buttons come from the shell |
| `History`, `IChange` | `Matrix.Common/Editing` | every edit is a step of the history; that is what the undo buttons work on |
| `IRecordSource` | `Matrix.Common/Forms` | implements it once for each table, and gets the form, the search page and the settings of the form |
| `RecordSession`, `RecordSearch`, `RecordPage`, `SearchPage`, `FieldsPage` | `Matrix.Common/Forms`, `Matrix.Shell/Forms` | uses them as they are; they know nothing about cells |
| `TableRelations`, `TableLink`, `ColumnRule`, `ColumnKey` | `Matrix.Common/Forms/TableRelations.cs` | the description of links and rules, with its XML; how it is enforced is up to the module |
| `RecordQuery`, `QueryCondition`, `QueryField` | `Matrix.Common/Forms/RecordQuery.cs` | the question as data; the module answers it |

`Matrix.Common` and `Matrix.Shell` do not know `Matrix.Sheets`; a database module must not need it either. The projects
would be `Matrix.Data` (model, no windows) and `Matrix.Data.UI`, beside `Matrix.Sheets` and `Matrix.Sheets.UI`, and
`tools/check_project.py` gets their directions.

## What a table has to promise (`IRecordSource`)

The comments in the code say what each member does. What is easy to get wrong:

- **Numbers of records.** Records count from 0 and follow each other in the order they are shown. The number `Count` is the
  one not begun yet: reading it gives empty fields (locked ones say so), writing into it makes it.
- **`Version`** changes whenever anything may look different, also through another table. The form reads again only then.
- **Writing is field by field.** What is written on one record is one step (`History.Extend`) until `Rest` is called.
  `Write` never throws for something the user can put right: it returns a `FieldProblem` in the user's language.
- **Undo from a form** reaches only what was done on that form (`LastStep`, `CanStep`, `Step`): not what was done before it was opened, or
  meanwhile on the form of another table.
- **The same table is the same object.** `Linked` and `Related` have to return the very source an open form works with,
  whichever way one got there. `RecordPage` looks for it among the open forms; otherwise customer → invoice → customer
  would pile up. `TableRecords` keeps a dictionary for that, shared by all sources that came from one another.
- **`Linked(record, field)`** is null only when the field refers to no table. With nothing found `Record` is -1; the source
  is still needed, for the button that adds what is missing.
- **`Meets(field, text)`** is asked with every letter that is typed. It needs an index, not a search.
- **`Related(record)`** has one entry for each link that leads here, also when nothing refers to the record, in an order
  that stays. `Key` is empty when the record cannot be referred to yet; then no new one is offered.
- **`Flaw`** tells about what is there already, never about what is being typed.
- **`FormField.IsKey`** marks the field others refer to, **`IsLink`** one that refers to another table: titles prefer a name to
  such codes.

## What links and rules mean

The spreadsheet does it in `Editor.Relations.cs`, `Relations.cs` and `KeyColumn.cs`; the same has to be true in a database,
or a table would behave differently after moving there:

1. A link goes from one column to one column of one table. The column referred to holds everything once. A column has one
   link at most; a table may refer to itself.
2. Keys are compared as text without surrounding spaces and capitals; numbers with 15 digits, and the number 12 is the text
   "12". "0012" is something else. Nothing filled in is no key: it refers to nothing and repeats nothing.
3. **What counts is the state after the whole step.** Replacing a code on both sides at once, or deleting a customer together
   with the invoices, is fine.
4. What is referred to cannot be deleted while `Protects` is set. Without it the rows that lose their partner are counted
   and that is said.
5. A code that gets another value takes those who refer along, through several tables, in the same step.
6. *Required* refuses emptying, and the form does not let go of a record begun there until it is filled in. *Unique* refuses
   a second one. Neither is held against what was there before the rule: that is shown as a flaw and hinders nothing else.
7. Undoing is never refused.

A database would refuse at the end of a transaction what the spreadsheet refuses at the end of `Editor.Do`.

## Queries

`RecordQuery` has the columns to be seen, the conditions, and whether one of them is enough. `QueryField.Through` names the
column whose link is followed, one level deep: `("Town", Through: "Customer")`. The rules of comparing are in
`Editor.Query.cs` and `QueryTests`: numbers and dates as typed in the user's language, texts without capitals, `*` and `?`
stand for themselves, "begins with" and its like look at what is shown. A row whose link leads nowhere has empty values
there. The answer is a list of record numbers; what becomes of it (a new sheet here, a list on the screen there) is the
module's business.

## What is still missing

Only when there is a second module will it be clear what the two have in common. A first proposal, **not in the code**:

```csharp
/// A document that consists of tables. The workbook could implement it as well.
public interface IRecordStore
{
    IReadOnlyList<IRecordSource> Tables { get; }
    TableRelations Relations { get; }

    // Each of these is one step of the history; a problem is returned, not thrown.
    FieldProblem? SetLink(TableLink link);
    FieldProblem? RemoveLink(TableLink link);
    FieldProblem? SetRule(ColumnRule rule);

    IReadOnlyList<int> Ask(IRecordSource table, RecordQuery query);
}
```

With it the panels "Links and rules" and "Query" could move from `Matrix.Sheets.UI` to the shell. Today they talk to
`Editor` and mark cells, so only their logic is worth moving, not the marking.

A module would also need, and nothing here prepares it:

- a designer for tables: names, kinds and order of fields (the spreadsheet takes the kinds from the cells);
- lists that load page by page. `IRecordSource` answers at once and from memory; 50 000 records are fine, a million are not;
- a way in and out of workbooks: a table with its links, rules and form becomes a table there, and a query a sheet here.
  Kinds would be guessed as `TableRecords.FieldOf` does it, and what does not fit is listed, never dropped quietly.

## To be decided by the user before it is begun

- **Where the data are kept.** SQLite is the obvious choice, but it would be the first library that is not our own, so the
  rule "no packages" would have to be given up for it. The alternative is a file of our own that is read as a whole, which
  is simple and safe up to about 100 000 records. Existing Access files cannot be read without a driver from Microsoft.
- Whether anything is needed that linked tables in a workbook cannot do. For a few thousand rows and one user they do the same.
- Whether several people have to work in it at once. Then none of the above is enough.
