# Structure

The long-term aim is one program with several modules (spreadsheet, later text, database, presentation, notebook).
Everything that is not about spreadsheets is therefore kept apart. `tools/check_project.py` enforces the directions.

| Project | Knows | Holds |
|---|---|---|
| `Matrix.Common` | nothing else | texts in two languages, settings, safe file replacement, recovery store, undo history, the reader of the manual |
| `Matrix.Sheets` | Common | workbook model, formulas, number formats, xlsx/csv reading and writing; no windows |
| `Matrix.Shell` | Common | window, menu, settings page, dialogs, themes and styles, opening/saving/closing, recovery page |
| `Matrix.Sheets.UI` | all above | the sheet surface, ribbon, side panels, printing |
| `Matrix.App` | all above | the program file: puts the modules into the shell; the window test |

A new module implements the module interface of `Matrix.Shell` (load bytes, make a document, give a view) and is added
in `Matrix.App/App.xaml.cs`. No project references a package; the tests use the Open XML SDK as an independent judge.

## Changes and undo

Cells are immutable. Every change is an `IChange` made with `History.Do` inside `History.Run`, so every step can be
undone, and the recalculation is driven by the history. `History.Extend` adds to the step just finished (a column that
grows because a number does not fit is undone together with the number); the document has a new `Position` after it, so
what was added after saving counts as not saved.

Changes of cells that follow each other on one sheet are kept together in `CellChanges` (blocks of rows, columns, old and new cells):
sorting a million rows makes a few objects instead of millions. `RowChanges` does the same for rows that a filter hides. `History.Last` tells which change can still take in more, and
`History.Added` counts the small ones, so the limits of macros mean what they meant before.

## Large files

A sheet of a million rows is kept in about 700 MB, opened with a peak of about 1.1 GB. What makes that possible:

- **Cells** are 40 bytes; rows of the same shape share the list of their columns (`CellStore`); formulas that say the same
  share one tree (`Formula`), whose addresses are relative.
- **Reading.** `PartContent` unpacks a part when it is asked for and keeps the large ones packed. `SheetScanner` goes through the bytes of a
  sheet that is written in the usual way, with no `XmlReader` in between. Whatever is not quite usual (`UnusualSheetException`) is
  read the slow and thorough way instead; `ScannerTests` hold the two against each other, with damaged sheets, too. It must never
  accept what `XmlReader` would refuse.
- **Writing** goes straight into the package, a row at a time. The check after it (`XlsxReader.Compare`, `SheetCheck`) reads the file
  row by row beside the open workbook, without making a second one of it.
- **Working out.** `KnownRange` keeps the values of an area that several formulas ask for, and finds rows with an index from the third
  question on; the `Calculator` drops it when one of its cells changes. `QuickTests` compare it with going through the list: the
  same numbers to 15 digits, the same texts in the language of the workbook. An area thousands of formulas add up is
  marked as changed once in a round.
- **What does not matter is not worked out.** New looks of a cell change no result (`Calculator.CellChanged`), and the hidden name of a filter
  is no reason to build the network of formulas anew (`Workbook.SetNames`).
- **Searching.** For plain letters `QuickFind` compares texts directly, and passes over numbers whose format shows only digits; everything
  else goes through the comparison that knows all languages. `QuickTests` hold the two against each other.
- **The recovery copy** is made on another thread from the immutable cells. The next change stops it (`History.Changing`), and it begins again
  later; after three times the change waits for it. What changes results outside of a step calls `History.BeforeChanging` first.

`dev.sh big` (outside this repository) or the environment variable `MATRIX_BIG=<folder>` runs the measurements in `BigFiles.cs` with a
million rows; without it they are skipped.

## Keeping what is not known

- The package is kept as it was read: every part as bytes. Saving writes only what the edits touched.
- A sheet that was not edited is written back byte for byte. In an edited sheet the cells, rows, columns, merged ranges,
  views and filter are rewritten; every other element is kept in its place, with its unknown attributes.
- Inserting and deleting rows or columns also moves the references in the kept parts (charts, tables, conditional
  formats, validation, names, pivot sources); a change that would break one of them is refused with the reason. So is one that
  would move cells away from under a formula this program cannot read (`Editor.CheckReadable`): its text stays as it is, and would mean other cells.
- What a filter hides is not meant by what is done to the rows around it: clearing, filling, typing into many cells, colouring and
  deleting rows go through `Editor.WithoutFiltered`. **A new command that empties or takes out rows has to do so as well.**
- `calcChain.xml` is dropped: Excel rebuilds it. Formulas with functions unknown here keep the result stored by Excel.
- Things that would be lost, a digital signature and the "strict" variant are found on opening as *concerns*; saving
  then asks first and offers a copy.

## Colouring rules (conditional formatting)

- The rules live in the sheet's XML, in both of Excel's forms (`conditionalFormatting` and its newer `x14` one among the
  extensions). `FormatRule` reads one rule, `SheetRules` works out the look of a cell (`Sheet.Rules.At`, `Sheet.LookAt`).
  Only cells that are asked for are worked out; what needs the whole range is worked out once. Both are kept until
  `Calculator.Version` changes. A new `Sheet.Xml` means new rule objects.
- `RuleEdit` changes the rules on a copy of the XML; `Editor.Rules` has the commands, and makes rules go along with copied,
  filled and moved cells. A bar is described in both forms, and the two are kept together. A rule that looks at another
  sheet is written in the newer form, the only one in which Excel has them.
- Kinds that are not known stay in the file and are not drawn; opening such a file says so.
- Numeric comparisons made here are written as `AND(ISNUMBER(C4),C4>5)`: in Excel's own kind a heading would be larger than
  any number. `FormatRule.Compared` recognises both.
- Drawing is in `CellPainter` and `PaneDrawer`, so paper shows the same as the screen. On dark sheets bars are mixed
  towards the paper until the text over them is readable.

## Lists and input rules (data validation)

- They live in the sheet's XML too, in both forms (`dataValidations` and the `x14` one). `CellCheck` reads one, `SheetChecks`
  answers what a cell offers (`Offered`), whether a value fits, and which cells are wrong. Results are kept until
  `Calculator.Version` changes. In the file `showDropDown="1"` means that the arrow is *hidden*.
- `CheckEdit` changes a copy of the XML; `Editor.Checks` has the commands. `Editor.SetInput` throws `CheckFailedException`
  before anything is changed, and the view model stops, asks or tells; `accept: true` writes the value all the same.
- What cannot be worked out stops nobody: an empty source, a limit that is an error, a function unknown here.
- Pasting, filling and replacing do not check. A copied cell takes its rule along; a cell without one leaves the rule of the
  target alone, unlike Excel, so that pasting does not quietly remove a list.
- The list of choices (`CellEditor.Choices`) is on the canvas `Over` of `WorkbookView`, not inside the grid: at 250% the grid
  is only about a hundred units high.

## Window, ribbon and panels

- `WorkbookView.Arrange` decides what is seen. Narrow (below 820 units: a small window or large letters) the panel covers the
  sheet; low (below 520) the ribbon is folded, an open tab hides the formula bar, and a panel takes the height of all bars.
  Everything is in units of the text size, so 250% on a laptop is a window of about 540 × 290.
- A panel for which cells are selected is an `IPicksCells`: while `IsPicking`, `PickBar` takes the place of a panel that covers
  the sheet. Enter in the sheet ends it, Escape ends it without taking the cells; neither closes the panel.
- A panel must not lose what is typed into it. It hears `PlaceChanged`, `SheetChanged` and, a little later, `ContentChanged`;
  rules and checks are read anew after every change of the sheet's settings, so compare them with `IsSame`, never by reference.
  `CellsFormPanel` (rules, checks) stays with its own sheet while another one is looked at.
- The buttons of the ribbon are not focusable, so a click leaves the keyboard in the sheet. F6 (`NextPart`) makes them so until
  the keyboard leaves them; `KeyWalk` does the same for the bars at the top and the bottom. Buttons with a state are `StateButton`s:
  only the document says whether they are lit. Others that open something are `OpenButton`s: in a plain `ToggleButton` a screen reader
  turns the mark over without a click, and nothing happens.
- What a `DropButton` opens belongs to the part of the window its button is in (`KeyWalk.Holds`), though it is a window of its own.
- `Ribbon.Adapt` leaves out the labels of the small buttons where that saves a row; hints and names for screen readers stay.
- A field that gets the keyboard comes into sight with the words above it (`OnPanelScroll`).
- In the tightest windows the sums of the selection take the place of the zoom (`ArrangeBottom`), so that the name of the sheet in
  front can always be read.

## Screen readers

`SheetGrid` draws its cells itself, so there are no controls for them. `SheetGrid.Speech.cs` makes automation peers instead: one for
the grid (`GridPeer`) and one for each cell, head, picture and button that is asked for (`PartPeer`, known by its `PartKey`). They hold nothing but
the place, and answer from the sheet. The keyboard is always on the grid; `EventsSource` of its peer is the peer of the active cell, so
a screen reader hears of the cell. `WorkbookViewModel.SpokenCell` puts together what is said. The window test asks about all of this from another
thread, through Windows, as a screen reader does; `Speaks` and `ByKeys` go through every tab, panel and page.

## The manual

`docs/MANUAL.md` and `docs/MANUAL.hu.md` are what is read on the web and in the program: `HelpText` reads the part of Markdown they use, and
`HelpPage` shows it. The notices are read in the same way. `HelpTests` hold them to their word: both languages have the same parts, a
button is called what they call it, their formulas, dates and macros work. A label changed in the texts has to be changed there, too.

## Tables

- A table is its XML part (`TableInfo`: name, area, columns, filter, totals, style); the same record with other XML replaces it at
  every change, so look one up by its `Part`. One made here has no part in the package until it is saved: `XlsxWriter.WithTables`
  adds it, at every save anew, because writing changes nothing in the workbook.
- `TableStyles` holds the looks: Excel's built-in ones, worked out from the colours of the theme, and those a file brings.
  `Sheet.TableLooks` says what a style gives to a cell, `Sheet.BaseLook` is the cell's own format over that, and the colouring
  rules come on top (`Sheet.LookAt`). Whatever draws or measures a cell must use one of these, not `StyleAt`. Stripes are counted
  by the rows that can be seen.
- `Editor.Tables` has the commands. After every step `Editor.Do` lets the table follow its cells: headers (always texts, never
  twice the same), totals, and the formula noted for a column.
- Growing: `GrowthFor` decides for what is typed, `GrowFor` for what is pasted or filled. `FillNew` gives new rows the formats,
  formulas, rules and checks of their neighbour; `Stretch` widens references to a whole column of the list (charts, names, lists
  to choose from), but not running totals inside it.
- Rows inside a table: `RowEdit` takes whole rows when nothing stands beside the table, otherwise only the cells in its columns
  (`StructureEdit.Within`, `Workbook.ShiftCells`); what would be torn apart by that is refused.
- A formula may say `[@Price]` while it is typed; in the workbook and in the file it always has the table's name (`Named`).
- Letters on a coloured background are made dark or light by contrast, which differs from Excel on yellow and grey on purpose.

## Forms

Three layers, so that the database module can use the upper two as they are:

- `Matrix.Shell/Forms` shows: `RecordPage` (one record), `SearchPage`, `FieldsPage` (how the form looks). They know `IRecordSource` and
  nothing about tables or cells.
- `Matrix.Common/Forms` thinks: `RecordSession` goes through the records and takes what is typed, field by field; `RecordSearch` reads
  all of them once, a few milliseconds at a time, and searches texts without accents and capitals (`PlainText`, letter for letter, so
  that what is found can be marked in the original); `FormLayout` says how a form looks. No windows, tested without one.
- **A module with records implements `IRecordSource`**: fields with their kinds, reading and writing one field, deleting, choices,
  undo. `TableRecords` in `Matrix.Sheets/Forms` does it for a table. It finds its table by the `Part` and reads everything anew when
  `Version` changes.

Rules worth knowing:

- Everything is written with the ordinary commands of `Editor`, so input rules, protection, recordings and formulas work as in the
  cells. What is filled in on one record is one step (`History.Extend`) until another one is shown (`Rest`).
- From a form only what was done on it can be undone or done again (`RecordSession.Resume`, `History.LastNumber`): a step from before
  could take the table away from under it, and one from the form of another table would change what nobody sees.
- A problem has a level: `Stop` (stays in the field with the reason), `Ask` (stays there with the button "Keep it anyway"), `Tell` (taken, and said).
- Empty rows at the end of a table are not records; a new record goes into the first of them, or else the table grows.
- `FormStore` keeps the layouts in a custom XML part (`OwnPart`, which the recordings use as well). A layout is only written when
  something differs from the plain columns, and the part goes with the last one. `FormLayout.For` fits it to the columns there are
  now, by name and then by id; `Editor.KeepForms` lets it follow renamed, copied and removed tables after every step.
- Texts that change while they are shown are marked with `Live.Setting`, not with the property of WPF, which alone tells screen readers nothing.
- A page can keep the user from leaving (`IPage.MayLeave`) and use Esc for itself first (`IPage.Escape`). In the window test the window
  is never active, so pages ask for `IsFocused` and not for the keyboard focus.

## Linked tables

- `TableRelations` (Common) is the description: links from one column to one column of another table, and what a column asks for
  (filled in, not repeated). `RelationStore` keeps it in a custom XML part (`OwnPart`), with whatever a newer version wrote there.
- `Workbook.Relations` finds the tables and columns that are meant, by the names and then by the numbers. What cannot be found
  stays in the file and does nothing. It keeps a count of every value of the columns concerned (`KeyColumn`), which follows each
  cell that is written; only moved cells and new results of formulas make it count anew.
- `Editor.Do` asks at the *end* of the outermost edit (`KeepRelations`): nothing twice, renamed codes taken along, nothing deleted
  that is referred to, nothing emptied that is required. So every way of changing cells is covered, also macros, and what is
  right in the end is right. `Relations.Begin` remembers what the counts were. Undoing goes past `Do` and is never refused.
- A link also makes an ordinary list to choose from (`CheckDraft`), so Excel has it, and typing is checked where all typing is.
  `KeepChoices` keeps its range as long as the user has not put a list of their own in its place.
- `TableLink`s follow tables that are renamed, copied (`CopyRelations`) and made plain (`DropRelations`), like forms do.
- `LinkAdvice` guesses which columns belong together, `LinkReport` says how well they do.
- On the form `RecordPage` opens another one for the linked record (`Next`). A form that is open already is gone back to.
- `Editor.Ask` answers a `RecordQuery`, `Editor.AddQuery` puts the answer onto a new sheet.
- What a database module would use of all this: [DATABASE.md](DATABASE.md).

## Money and lists

- *Groups* (`Outline`, `Editor.Outline`) are what the file has: a level on each row or column, "hidden", and "collapsed" on the row
  that sums the group up. `Sheet.RowOutline` works the groups out of that. `SheetGrid.Outline` draws them left of the row numbers
  and above the letters; the strips are part of `_rowHead` and `_colHead`, so everything else on the surface moves by itself.
  A filter and a group may both hide a row: `FilterHides` keeps the two apart.
- *Lists*: `Editor.ListAt` finds the list around a cell, without a title above it and a row of totals below it. The panels
  (`ListPanel`) use it again after every change; a part of a list that is selected is never taken for the list, for its rows would be
  torn apart.
- *Subtotals* are rows with `SUBTOTAL` formulas, as Excel makes them, so they are recognised in files, too (`SubtotalRows`). Adding
  replaces those there are. `StructureEdit.Each` puts in or takes out many single rows in one step; references are widened or
  narrowed once. Sorting, making a table and removing repeated rows are refused while there are subtotals.
- *Totals by category* are worked out twice: `Summarize` for the panel, and as `SUMIFS` formulas by `AddSummary`. Where texts look
  like numbers ("007" and 7), which `SUMIFS` takes for the same, an exact `SUMPRODUCT` is written instead.
- *Text files*: `TextImport` keeps the bytes and guesses an `ImportPlan`; `Cells(plan)` makes the cells. `Csv.Read` uses the same
  guess, so opening and importing understand a file alike. A column is a date or a number only if all the rows looked at are; codes with zeros in
  front, long numbers and telephone numbers stay texts. `ImportPanel` has no preview of its own: the sheet is the preview, and all
  its changes extend one step. `TextSource.Position` tells whether anything else has been done since.
- *Templates* (`Matrix.Sheets/Templates`) are built with the editor's own commands and then written and read once, so they are
  ordinary workbooks with nothing to undo. `IDocumentModule.Templates` offers them to the start page. Their tables have empty rows
  ready; the formulas give an empty text for those.

## Notes, links and pictures

- They are not modelled a second time. An edit changes a clone of the package (`OoxmlPackage.Clone`) and puts it in place of the
  old one (`Workbook.SetPackage`), which is all that undo needs. `Sheet.Notes`, `Sheet.Links` and `Drawing.Of` read the parts
  again when the package (or the sheet's XML) is another one.
- A sheet that has never been saved gets its part when it needs one (`Editor.HomePart`); so a new workbook with a note has a package.
- `Editor.Notes`: a note is its `comment` element, its box in the old drawing (`Vml`, handled as text because it is not always
  proper XML) and, for conversations, the elements of `threadedComments`. New notes carry no author: names go wherever the file goes.
- `Editor.Links`: `LinkTarget` is the only gate to the outside. It lets http, https and mailto through, and nothing that could be
  read in two ways (user names in an address, invisible characters, backslashes, attachments). `WindowsOpener` looks once more.
  What cannot be opened is still shown, kept and copied. `Link_…` texts always name the real target, whatever the tooltip says.
- `Editor.Pictures`: a `Drawing` is known by its number among the anchors of the sheet. `DrawingRoom` (UI) turns places at normal
  size into cells and offsets and back; moving counts only the difference from the screen, so nothing slips by rounding.
- Parts nothing leads to any more are removed (`Unlink` compares what can be reached before and after).

## Charts

- `Matrix.Sheets/Charts` knows nothing about windows, so all of it can be tested with worked-out numbers. The steps:
  `Chart.Of` reads the chart part (null for a kind that is not drawn) → `ChartData.Of` takes the values from the cells, or from
  what the file remembers when the cells are in another file → `ChartLayout.Of` gives a `ChartPicture`: shapes with their
  places, and `Hits`, the places of the values → `ChartPainter` (UI) draws it. Screen, enlarged view and paper use the same.
- `ChartScale` divides an axis by the rule in Microsoft's KB 214075, so the limits are those of Excel. The layout is our own: a manual
  layout in the file is not followed, letters are never smaller than 9 points, and labels that would cover each other are left
  out. `ChartLayout` gets the measuring of texts as a function; tests give one with letters of a fixed size.
- `ChartInfo` (UI) keeps the data until `Calculator.Version` changes, `ChartPainter` keeps the drawing until data, size or zoom
  changes; scrolling only moves it.
- Colours are those of the file. On a dark sheet white becomes the sheet, pale grounds become dark, marks are made lighter up to a
  contrast of 3:1 and letters up to 4.5:1. Slices, and bars without a border, are kept apart by a thin line in the colour of the ground.
- `ChartCache` brings the copy of the values inside the chart part up to date on saving, and touches a chart only if a value
  is different. Whole columns, other files and switched-off series are left as they are.
- `Chart.IsFlattened` and `Chart.HasMore` say that something is drawn differently or not at all; opening such a file tells so.
- A chart sheet is a sheet without cells: `WorkbookViewModel.SheetChart` is shown in the place of the grid, and it is printed on one page.
- Making and changing: `ChartEdit` works on a copy of the chart's XML and touches only what an edit is about, so elements it does
  not know stay; every element goes to its place in the order of the schema (`Add`, `Put`, `Say`, `Reshape`). `Editor.Charts.cs`
  puts the copy into a cloned package, which is one step to undo.
- `ChartSource` is the block of cells a chart is made of: headings, names, series, direction. `Editor.ChartSourceFor` finds it from
  a selection, `ChartSource.Of` from the addresses in a chart (null when they are not one block), `ChartForm` is a kind to choose.
- The kinds in the panels are sketches: `Editor.SketchChart(…, bare: true)` makes the XML of a chart without putting it into the
  workbook, and `ChartSample` draws it. Going along the kinds with the arrow keys always starts from the chart as it was, so
  nothing is lost on the way and one undo takes all of it back (`ChartPanel.Choose`).
- `Editor.Place.Drawing` tells which drawing a step was about: undoing chooses it again instead of going to the cell below it.
- `ChartImage.Png` draws a chart on white, whatever the theme is, for files and the clipboard.
- Sparklines: `Sheet.Sparks` reads them from the extensions of the sheet, `SparkPicture.Of` gives the same shapes as a chart has, and
  `PaneDrawer` draws them under the texts of the cells. They are only shown; the file keeps them.

## Pivot tables

They are real ones: `pivotTable` (the definition), `pivotCacheDefinition` and `pivotCacheRecords` (a copy of the data), an entry
under `pivotCaches` in the workbook, and ordinary cells with the results.

- `Sheet.Pivots` reads the definitions from the package (`PivotTable`); `PivotLooks` gives the colours of their style to the drawer.
- `PivotSetup.Read` turns a definition into what this program can do. It knows a list of settings and values; anything else ends in
  `EditRefusedException` with a reason (`pivot.cannot.…`). A setting nobody thought of is refused, not passed over.
- `PivotCase.Of` is the second guard: the table is worked out from the *old* copy of the data, and every cell must come out as it
  stands on the sheet. It also learns the words of the table ("Grand Total" in any language) and its formats on the way. Only then may
  it be refreshed. So a table that is read wrongly is left alone instead of being spoiled.
- `PivotData` holds columns of different values and rows of numbers into them, from the list (`From`) or from the file (`FromCache`).
  `PivotLayout` works out rows, columns, totals and results; `PivotEntries` puts new items among the old ones; `PivotGroup` makes
  months, quarters and years.
- `PivotWriter` writes the parts. A known table keeps every attribute, extension and format that still means something; refreshing
  one whose list has not changed gives the same XML, but for the date (`RefreshingWithoutAChangeWritesTheSame`).
- `Editor.Pivots`: `AddPivot`, `RefreshPivot`, `ChangePivot`, `DeletePivot`, `MakePivotPlain`. Tables that share a cache are refreshed
  together; changing one gives it a cache of its own. Nothing outside the table is ever overwritten (`CheckPlace`); what stands
  beside its filters or in the row under them is not a part of it (`PivotTable.Has`, not `Full`). A chart that shows
  exactly its items grows with it.
- Cells of a pivot table cannot be changed (`Editor.CheckPivots`); clearing all of it deletes it. It is refreshed only when asked to:
  `IsPivotOld` compares the list with the copy, and `WorkbookViewModel.Pivots` shows the bar above the sheet.
- New ones say `refreshOnLoad`, so another program works them out by itself when it opens the file.

## Recordings

- A recording is a list of `MacroStep`s: a name (`do`) and its data, one kind for everything `Editor` changes. Nothing else can be in
  one, and `Player` has only the `Editor` of one workbook, so a recording cannot reach files, programs or the network.
- Every public edit begins with `Note(…)`, which describes it *before* it is done; the edits it is made of are not recorded for
  themselves. An edit without one becomes a `SkippedStep`, and the user is told. **A new edit needs a `Note` and a step**, with its
  text in `StepText` and the part of `MacroStep` that lists the kinds.
- `Recorder` goes along with undo and redo. It also notes the lists around (`KnownList`): played again, places that reach to the end
  of a list reach to its new end (`FreshCells.Follow`). What the steps themselves have put beside a list does not count as a part of
  it (`FreshCells`).
- `Player.Next` does one step, so the window stays alive (`ShellViewModel.InPiecesAsync`) and Escape can stop it. All of it lies
  between `History.StartGroup` and `EndGroup`: one step to undo. A failure or a stop is `CancelGroup`, and nothing has happened.
  `MostChanges` keeps it from filling the memory.
- `RecordingStore` keeps them as JSON in a custom XML part. By the documentation of Microsoft, Office keeps such parts and does
  nothing with them (not tried with Excel itself). What is read is checked by `IsSound`; a recording that is not understood stays in the file and is never played.
- `Recording.Digest` is what the user has agreed to (`SheetsModule.Trusts`, in the settings of this computer). Anything changed
  elsewhere has another digest, and the question comes again.
- A button is an ordinary shape with a text; its name holds the number of the recording. It has no macro, so other programs show it
  and do nothing.

## Macros

- `Macros/Language`: `MacroReader` takes the text apart, line by line, into `MacroStatement`s; `MacroRunner` does them one after the
  other. Both languages of `MacroWords` always work; the language a macro was begun in only says how its formulas are written (`;`
  and `1,5`, or `,` and `1.5`). Reading changes nothing and never stops at a mistake: all of them are listed, each with its line.
- **The fence.** A statement can only call a method of `MacroRunner`, and that has only the `Editor` and the functions of the cells.
  There is no command, function or object that names a file, an address, a program or anything of .NET. `MacroFence` also refuses
  formulas that would reach out in *another* program (`WEBSERVICE`, links, other workbooks, unknown functions), also through a
  defined name, a sheet that is not there (`other.xlsx!name`) or a recording it plays. While a macro or a recording is at work,
  `Editor.IsFenced` is on, and every formula is looked at once more right before it gets into the workbook (`Editor.CheckFence`),
  as it is going to stand there. **A new function or command that reaches anything but the workbook must not be callable from
  here**; `MacroFenceTests` goes through all of them and through what the runner calls.
- What a macro works out goes into a cell as a value (`Editor.SetValues`): a text beginning with `=` stays a text. Only `formula`
  writes formulas, and those are put together from the parsed tree, not from text.
- **Limits.** `MacroLimits`: steps, time, time of one statement, memory, changes. `WorkGuard` watches the thread while a macro
  works: **a function with a loop of its own calls `WorkGuard.Tick`, and one that takes much memory at once calls `Need`.**
  Everything that walks a formula has to stand one that is a thousand levels deep (`Parser.MaxHeight`).
- `B{row}` (`PlaceNode`) and `{name}!A1` (`OnSheetNode`) exist in macros only; `Rewriter` turns them into plain references before a
  formula is written.
- Running is one step to undo, in pieces, like playing. A macro is kept beside the recordings (`RecordingStore`), right or wrong, and
  its `Digest` is agreed to in the same way; the recordings it plays count too, which is why their names stand in it as they are.
- `Writing/MacroPage` is the editor; `CodeBox` draws the coloured letters over a `TextBox` whose own are transparent, so typing,
  selecting, undoing and screen readers are those of Windows. All it keeps while the page is open is one step (`History.Extend`).
- A trial is an ordinary run with a bar above the sheet (`WorkbookViewModel.Written`); taking it back is an undo. It is over as
  soon as `History.Position` is another one.
- A new command needs: words in `MacroWords`, a reader and a method of the runner, an example in `MacroExamples` (a test looks for
  every command there), and its text in both languages.

## Macros of Excel (VBA)

- They are read here; running them is the next chapter, and nothing in this one can do it. `xl/vbaProject.bin` itself is one of the
  parts that are kept as they are; nothing here writes it.
- `CompoundFile` (Common) opens the compound file, `VbaStreams` unpacks what is in it (MS-OVBA), `VbaProject` puts the modules
  together. All three take every number in the file for a lie until it is checked: chains are walked with a limit, sizes are what is
  really there, and there are upper bounds for modules, letters and procedures (`VbaProject.Max…`). Nothing is thrown out of `VbaProject.Read`; what could
  not be read is said (`IsWhole`, `IsUnreadable`).
- `VbaLexer` makes statements of the text, for the colours (`VbaScanner`), for the list of procedures and for `VbaAnalyzer`. It is made
  for texts that do not follow the rules, too.
- `VbaAnalyzer` goes through the texts twice: for names, then for calls. **When it cannot be sure, it errs towards the warning.** A name of
  the author's own hides a call only where it does so in Excel; nothing between `#If` and `#End If` hides anything; a text put together
  from pieces is followed as far as it is certain. `VbaTests.NamesThatHideNothing` holds the ways to deceive it that are known: a new one
  belongs there first.
- `VbaWords` is what it knows: a word, what it has to do with (`VbaAct`), how much there is to think about (`VbaWeight`) and, for what is
  suspicious, why (`VbaReason`). A new reason or act needs its texts in both languages (`FAMILIES` in `check_strings.py`).
- `VbaStarts` finds the macros of buttons in the drawings, the old drawings (VML), the controls and the ribbon of the file. What
  starts by itself and reaches out of the workbook is suspicious, through however many procedures (`FollowStarts`).
- `VbaReport.Of(Workbook)` is made once for a package, in the background while the file is opened. `Writing/VbaPage` shows it.
- The samples of the tests are made by `VbaSample`, which writes such projects itself; no foreign file is used. The compound files are
  also written and read by Windows' own functions, to compare.

## Running macros of Excel

`Vba/Run` is an interpreter of its own for the common part of the language. Neither Excel nor a script host of Windows is ever called.

- The way: `VbaParser` makes a tree of every procedure that can be come to, `VbaCompiler` checks it and makes simple instructions
  (`VbaOp`), `VbaRunner` does them on a stack of its own, a slice of time at a time, so the window goes on living and a macro that
  calls itself without end cannot break the program.
- **`VbaClasses` is the fence.** What a macro can name at all stands in these lists, member by member, each with the function that does
  it. Nothing is looked up by reflection, there is no `CreateObject`, `Declare`, `Open`, `Shell`, `SendKeys`, `Application.Run`, `Evaluate`
  or `CallByName`. A new member gets into a list only when it can do nothing outside of the open workbook.
- **All or nothing, before the start.** `VbaProgram.Read` never throws and never runs anything; its `Problems` are the reasons why the
  macro cannot run: a call that is not known, one that reaches out (told as such), a statement that is not supported. With one of them
  `VbaRunner` cannot be made. When only at run time it turns out what a variable holds, an unknown member stops the macro, and all is
  taken back; `On Error` cannot catch that, nor a limit.
- Formulas a macro writes go the way of typed ones, after `VbaFormulas` has looked at them: what would fetch something from outside is
  refused. A formula put together from pieces is looked at when it is written.
- The user agrees to one macro as it is: `VbaProgram.Digest` is made of its name and all texts of the project, for it may call any of
  them. It stands in the settings with those of the recordings (`SheetsModule.Trust`), and `Distrust` takes it out. Nothing starts by
  itself, no events are raised.
- `MacroLimits` and `WorkGuard` hold for these as well as for the macros of this program. Everything is one group of the history: `Finish`
  makes one step of it, `Cancel` (stopped, failed, a limit) takes it back.
- **One statement can ask for endless work**, and steps do not count that. So whatever goes round in a member calls `WorkGuard.Tick`,
  whatever makes something large calls `Need` before it (`Room`, `Long` in `VbaClasses.Library`), every cell and row that is changed
  counts (`Workbook.Put`, `PutRow`), a range has at most `VbaRange.MostAreas` pieces, arrays at most 60 levels, and texts are looked for
  with `VbaSearch`, whose time does not grow with one length times the other. What is worked out before the user has agreed to anything
  (constants, sizes of arrays) has limits of its own in the compiler. A new member with a loop belongs into
  `VbaStrainTests.OneStatementCannotFreezeOrKill`.
- A member Excel has and this program does not stops the macro even after `On Error Resume Next` (`VbaRunner.Absent`): passed over, it
  would lead the macro another way than in Excel. Only `Collection` and `Err` are known as a whole and give error 438.
- `MsgBox` and `InputBox` make a `VbaQuestion`; the runner waits, and `WorkbookViewModel.AnswerAsync` puts it to the user within a
  window that says which macro is speaking and can always stop it.
- What an error does in Excel it does here, by its number (`VbaErrors`), and values keep their kinds (Integer, Long, Currency, Date…), for
  macros count on both. Where the result could differ from that of Excel without anybody noticing, it is refused instead.
- `Drawing.Macro` is the macro of a shape, a picture or an old button ("Developer" tab). Only files with a VBA project have such ones.
- Tests: `VbaRunTests` (the language), `VbaCellsTests` (cells and sheets), `VbaFenceTests` (what is refused, odd values for every
  member, broken texts, limits), `VbaStrainTests` (endless work in one statement), `VbaFileTests` (files and buttons), part t of the window test. **A new way to get out belongs into
  `VbaFenceTests` first.**

## Clipboard

- `IClipboard` gives and takes text, HTML and a picture; tests use `TestClipboard` and never touch the real one. What would lie
  on the real one is made and read by static methods of `WindowsClipboard`, which can be tested without it.
- `ClipboardHtml` is the envelope of Windows (byte offsets), `HtmlTable` reads and writes the table. The reader has a tokenizer of
  its own with limits; it knows texts, numbers and simple formats only. A text is never taken for a formula.
- Order when pasting: what was copied here, then HTML with a table, then plain text, then a picture.

## Some cells put in or taken out

- `StructureEdit.Within` says in which columns (or rows) cells move. `Tears` finds what would be torn (merged cells, tables,
  filters): refused. Lists of cells such as colouring rules are split instead (`Split`). References follow as with whole rows.

- Cutting takes along everything that names the cells: `Editor.Clipboard.MoveSources` for charts, pivot tables, sparklines and the
  formulas tables keep for new rows.

## Saving

Whatever comes in (clipboard, damaged files), `OoxmlPackage.Proper` leaves out the characters no XML can hold when a part is
written: one of them anywhere must never keep a workbook from being saved.

`XlsxWriter.Write` makes the bytes, `Verify` reads them back and compares every cell with the open workbook,
`SafeFile` writes them next to the target, flushes, and replaces the file in one step. The first overwrite of a file puts
its original aside. The recovery store writes changed documents regularly, with the id and start time of the process. When Windows shuts down nobody can be asked, so a window closed that way leaves its
copy there (`MainWindow.OnClosing`, `ShellViewModel.WindowClosed`).

## Looks

`Appearance` puts colours, text size, weight and symbol size among the program's own resources. A view that uses
`Styles.xaml` gets its own copy of everything in it, and a nearer copy wins: a value the settings change must therefore
never be defined there.

## Tests

- `dotnet test Matrix.slnx`: formulas (with results computed independently), formats, editing, random edits against a
  simple model, damaged packages, preservation compared with the Open XML SDK validator.
- Window test: `Matrix.exe --data-dir <empty folder> --ui-test [--part a]` drives the real window with generated
  files (parts a to v, x and y, side by side if wanted; d measures speed and runs alone; w needs a file of a million rows), writes `report.txt` and pictures into `<folder>\ui-test`. It never takes the focus
  (`MATRIX_NO_ACTIVATE=1`) and touches nothing outside that folder.
- `tools/check_strings.py`, `tools/check_project.py`: texts and promises.
