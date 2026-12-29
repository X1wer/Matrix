# Structure

The long-term aim is one program with several modules (spreadsheet, later text, database, presentation, notebook).
Everything that is not about spreadsheets is therefore kept apart. `tools/check_project.py` enforces the directions.

| Project | Knows | Holds |
|---|---|---|
| `Matrix.Common` | nothing else | texts in two languages, settings, safe file replacement, recovery store, undo history, the reader of the manual |
| `Matrix.Sheets` | Common | workbook model, formulas, number formats, xlsx/csv reading and writing, reading of old xls, binary xlsb, ods, XML workbooks and web pages; no windows |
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

## What takes long

The window never stops for longer than about half a second. Everything that can take longer is done on another thread, and the window goes on meanwhile.

- **`ShellViewModel.Aside`** changes a document on another thread and comes back when that is done, as if it had been done where it was called: for 0.4 s
  (`Patience`; 1 s for what was typed, so that nobody loses a letter) the window just waits, then it goes on in a message loop of its own, with the notice (`Busy`), the seconds
  and the button to call it off. Nothing that calls an edit had to become asynchronous for that.
- **The document belongs to one thread.** `Workbook.Hold` gives it away, `ShellViewModel.IsAway` says so on the thread of the window. Whatever could look at it from there by itself (drawing, clocks,
  screen readers, `CanExecute`) asks for that first and puts it off with `WhenBack`; the picture of the sheet stays as it was. Its buttons are not asked whether they can be pressed (`RelayCommand.Hold`); those of other
  windows are, if their commands were made after `RelayCommand.MadeFor`.
  Debug builds keep watch: `Workbook.Seen` is called by everything that reads (`Cells`, `Xml`, `Tables`, `Package`…), and **every part of the window test fails when somebody has looked
  at a workbook another thread was changing**, and says who.
- **`WorkbookViewModel.Work`** decides: in small workbooks edits are done where they always were. `Workbook.IsLarge`, much that is selected or about to be written, and an edit that took long
  before (`_isSlow`, `Step.IsLong`) lead to the other thread. `Do` uses it for every edit, `Enter` for typing, `IDocument.Step` for undo and redo, `TableRecords.Around` for forms, `FindOut` for the questions of panels.
- **Nothing goes aside while a question, a window of a macro or a macro is open** (`MayGoAside`): they go on by themselves, and would change the workbook in the middle of it. When a question of a panel is
  called off, nothing else the panel was about to do is begun (`_isOff`).
- **An edit given to `Do` must not touch the window**: what it has to show goes into `OnScreen`, which runs when the document is back; what it needs of the window (places, the clipboard) is looked up before.
  `here: true` keeps an edit on the thread of the window: only for what has to do with the clipboard or a picture.
- **Calling off (`StopSign`)**: whoever works for long calls `WorkGuard.Tick` (or `StopSign.Look`), which throws `CalledOffException` when the user wants to stop; `History.Run` takes back what the step
  has done. A single change (`History.Do`) and the working out of formulas are never broken off in the middle (`StopSign.Hold`), because half of them could not be taken back. A cache that is
  filled by going through cells is kept only when it is complete: the exception may come in the middle. When a step
  is finished, `Shut` ends the possibility: the results that are worked out then would have to be worked out once more. What was asked before that is never lost, even if somebody in between
  has swallowed the exception. Undoing itself cannot be called off.
- **Saving and opening** only read: they can be called off until the new file is complete and checked. Then the sign is shut, and `SafeFile` replaces the old file in one step.
- Recordings and macros are played piece by piece; in large workbooks the pieces are done on the other thread as well (`InPiecesAsync`, `aside`), and the user is heard between two of them.
- `CallOffTests` call every kind of edit off at the places where it asks (at a sample of them where there are very many), and compare the workbook with what it was; the long random test does it with every other step.
  `MATRIX_ASIDE=1` sends every edit of the window test to the other thread, `MATRIX_ASIDE=2` also lets the window go on during each of them, however short: the second is the hardest test there is
  for anything new that reads a workbook.

- **Keys pressed before the notice is there** (`KeysAhead`) are kept and given to the window afterwards, in their order, if everything went well. Easy to get wrong, for they must do what they would have done, and nothing
  else: they come after the command that was waited for (priority `Input`), with nothing held down but what was, a key that has done something writes no letter, and Tab and the space bar need what only real keys get from
  WPF. When something was called off or asks a question, too many came, or the user is in another window by then, they are dropped, and the user is told (`Keys_Lost`). Part Q of the window test.

`dev.sh big` (outside this repository) or the environment variable `MATRIX_BIG=<folder>` runs the measurements in `BigFiles.cs` with a
million rows; without it they are skipped.

## When the picture of the window is lost

WPF draws on a thread of its own. When that one ends (`UCEERR_RENDERTHREADFAILURE`: a driver, a display that went away, no memory for it), the process goes on, but nothing it shows ever changes again, and there is no way
to bring it back. `LostPicture` notices it, from the error where there is one, and by asking every five seconds where there is none. Then `ShellHost.PutBy` puts by everything that is not saved, as the automatic copies do, the
program starts itself anew (`--after <process> --times <n>`), opens the files that were open and the copies, and says what has happened. The second time it draws without the graphics card, and after that it gives up with a
message of Windows. The same `PutBy` runs when Windows is shut down. A window that hangs in the driver without any error cannot be helped from inside; there the last automatic copy is what is left. In `--ui-test` nothing is
started (`StartsAnew`), and part L sends nonsense to the drawing thread to end it. Should the thread of the windows never come to putting the work by, a clock starts the program anew after 20 seconds, with what the automatic
copies hold (`GiveUpWaiting`).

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
- **Formulas in rules have a time limit** (`RuleTimes`), for they are worked out while the sheet is drawn, where nothing can be called off: 2 s for one cell, 5 s for one rule, 8 s for all of them between two pauses of the
  drawing (`Rest`). A rule that is given up is left out until the next recalculation by hand (F9, `Forgive`), the panel and the printing say so (`Rules_Slow`, `Print_SlowRules`), and with every one that is given up the others get
  less. Input rules are asked the same way (`SheetChecks.IsSlow`). A formula that has to be measured there runs under a `StopSign` that can stop it.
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
  sheet; low (below 520) the ribbon is folded, an open tab hides the formula bar, and a panel takes the height of all bars. In the lowest
  windows (below 300) the notice about the file hides the formula bar as well, until it is closed or something is typed. In the very lowest (`Tiny`, below 240) the formula bar is there only while something is typed, is wrong, or
  is asked for with F5 or F6, and the bar at the bottom makes room for notices: rows of the sheet come first.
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
- What is pressed in a panel often takes itself away, or its list is made anew. Windows gives the keyboard to the window then, where no key does anything: `KeyKeeper` puts it back on the same thing, or on what stands nearest.
- Enter in a field does what the panel is for (`DefaultCommand`); a field with a button of its own under it says so with `OnEnter.Command`.
- While something is pulled with the mouse (`SheetGrid.IsPulling`), keys do nothing but Escape, which puts it back; the window asks the sheet first, whatever panel is open.
- In the tightest windows the sums of the selection take the place of the zoom (`ArrangeBottom`), so that the name of the sheet in
  front can always be read.

## Views: parts, pages, the whole screen

- **What the file says** is read and written in one place, `SheetWindow` (`Matrix.Sheets/Model`): the kind of view (`ViewKind`), a cut (`WindowCut`), what is frozen, what each part shows, and the zoom of each view. `Sheet.Cut`,
  `ViewAs`, `FrozenFrom`, `ScrolledTo` ask it; `Editor.CutWindow`, `LookAt`, `Freeze` and `MoveBreak` change it, each as one step. Scrolling, selection and zoom are no steps: `SheetPlace` keeps them while the workbook is
  open, and `SheetPlace.AsView` hands them to the writer (`Sheet.LastView`).
- **Measured with Excel 2024**, and not to be put right from memory: a cut is given in twentieths of a point *of the screen*, from the edge of the window, with Excel's own row numbers and column letters (`HeadsOf`), so it depends on
  the zoom; here it is kept at 100%, and the same rows stay above it. `topLeftCell` of the view belongs to the first part, that of the pane to the last. Frozen rows begin with the first row *that is seen*, not with row 1.
  `zoomScale` is the zoom of the view that is shown; `zoomScaleSheetLayoutView` is 60 where nothing is said. With frozen rows Excel does not show `pageLayout` at all, so `LookAt` lets them go, and the window
  freezes them again afterwards. `Samples/views-by-excel.zip` has Excel's own files (`ViewTests`).
- **One layout for all** (`SheetGrid.Parts.cs`): in each direction (`Way`) there are one or two *parts* (frozen and the rest, or before and after a cut), and in a part one *run* of rows, or one for every sheet of paper in
  sight. Where a run of rows meets one of columns is a `Pane`, and everything that draws, or asks what is under the mouse, goes through the panes. So a row may be there twice: never look for one with
  `Find(x => x.Index == row)`, but ask `Way.At` or `Nearest` for a place, and `RectOf` for a cell (the part that has the keyboard comes first).
- `SheetPlace.Top` and `Left` are those of the part that has the keyboard; `First(rows, part)` and `ScrollPart` name one. The bar between the parts (`CutBar`) lies on the sheet and has its buttons; while it is dragged only the
  layout follows, the step is made when it is let go.
- **Pages on the screen are the printed ones.** `WorkbookViewModel.EdgesOf` divides the sheet with `SheetPages`; `SheetPages.ForScreen` gives a `PaperPlan` with the same bands of rows and columns, which goes on after the last
  printed page. The sizes are those of paper (`Metrics.IsExact`: not on whole pixels, or what is lost by that would add up over a page; whoever lays out puts each edge on a pixel). The window test holds
  the corners of every page against `SheetPages.CornersOn` (parts `{` and `&` of it are about the views).
- Moving a break further away than the paper allows makes the sheet smaller, as Excel does it (`SheetPages.ScaleFor`); breaks it is moved over are gone. In a direction that is fitted to a number of pages nothing can be moved.
  With titles that are repeated Excel makes it a little smaller than need be, because it leaves room for them on the first page as well, where they are not repeated; here it stays larger. Excel divides
  the file into the same pages as we do (32 cases, 2026-12-28).
- **Nobody works where he sees nothing.** A cell may be on none of the sheets of paper (only a print area is shown), or before rows that were frozen while the sheet was scrolled: `SheetGrid.IsNowhere`. The keys go through
  `Reach` to a cell that can be seen; `WorkbookViewModel.IsOutOfSight` refuses typing, pasting and deleting for a cell one has got to by its name, or that a file has left active. A new command that writes into
  the active cell without the cell editor has to ask it, too.
- Print areas that share only some of their rows (or columns) with each other cannot be laid out as paper, because a row would have to be in two places (`SheetPages.IsRagged`): the usual view is shown, with the reason above it.
- A file may hide all rows it does not name (`zeroHeight`): go through rows with `SheetGrid.Lines`, or a million of them are asked for their height at every movement of the mouse.
- Dividing a sheet takes time: above 60,000 rows the usual view is shown whatever the file asks for, and the file keeps its word. A cut has nothing to do with the length of a list.
- **The whole screen** (`MainWindow.CoverScreen`): the window loses its frame and gets the bounds of its monitor. It is not maximized, because Windows would bring it to the front. The bar at the top stays, with the way
  out as its first button. Escape goes to whatever is open first; only what nobody has used leads out.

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

## Several sheets together, and added up

- **`Editor.OnEach`** does an edit to the sheet in front and to all that are worked on together (`Editor.Together`), one after the other, inside one `History.Run`: one step to undo, and when one of them refuses, all of it is taken
  back (`EditRefusedException.On` names the sheet, because the user does not see it).
- A panel only opens while sheets are together when it says `WorksTogether`; so nobody fills in something that is refused in the end. Another one that is open is entered
  and closed when they come together if what is set there counts at once (`IsEntered`); a form that waits for its button has to be finished or closed first, or what is in it would be gone without a word.
- **Everything else is refused meanwhile.** `Editor.Do` asks `CheckTogether`: an edit that has not come through `OnEach` would reach one sheet only, and nobody would notice. So a new command is safe by itself; whoever wants
  it for several sheets lets it go through `WorkbookViewModel.DoEach`, or through `ReplaceOnEach` when content may be lost. What asks or opens something first says `IsOnlyForOne` at its beginning. Only recordings and macros are kept
  in the workbook all the same (`IsOfTheBook`), and `WithinTogether` lets through what belongs to an edit of all of them (columns that grow) or names its sheets itself (printing).
- **Nothing unseen is lost without a question.** `OtherContentIn` and `OtherContentUnder` find what the other sheets hold where it differs from the one in front; the same labels everywhere are no loss. The question comes before the edit,
  with the names, cells and contents, and the first answer is the one that loses nothing. `Loses` tells what an edit takes: contents, notes, the first of merged cells it writes into, rows a filter hides as well. What a filter hides on the sheet in front stays there but not
  on the others, so it is no "same content"; what one hides on another sheet stays there and is not named. Whole rows are only deleted where the filters hide the same ones (`CheckRowsAlike`). Nothing gets under cells that are merged on another sheet only (`IsCovered`): sums would count it. The
  answers are kept with the text that is being typed (`EditSession.ForAll`, `Unchecked`), so that two questions about it do not take turns for ever; a yes for one cell is none for the whole selection. A cell that was only opened (`EditSession.IsOpened`) and left as it was writes nothing to the others, unlike in Excel.
- **The bar** (`TogetherBar`) is told by `TellTogether` with every change of place or content. The places of sheets that are together follow each other (`SheetPlace.Follow`). Going to another sheet, Escape and the button end it;
  pointing at cells of another sheet while a formula is typed does not. A protected or hidden sheet cannot be one of them, also when it becomes so by undoing (`KeepTogether`).
- Nothing of it is in the file: `XlsxWriter` marks one sheet as selected, whatever the file had, because Excel would open the others together with it.
- **`SUM(January:March!B4)`** goes along when rows, columns or cells are moved in the same way on every sheet from the first to the last, and stays when only some of them change: measured in Excel (`together.ps1`). `Restructure` notes
  each shift (`_shifts`), and the last sheet carries those references along (`_spans`, the parameter `over` of `Rewriter.Follow`).
- **`Editor.Gather`** works out what adding up sheets gives (`Gathered`) before anything is written: the panel shows the beginning of it, and the warnings. *By place* it takes what stands in the same cell; texts and days are
  labels, running numbers and codes left of the names and all that stands in a row of heads are kept, years included, and `Shifted` counts the rows and columns whose names differ. *By labels* it looks for the lists with names on every sheet (`ListsWithLabels`), without title, totals
  and subtotals, takes those that are alike (`ListsAlike`: the longest one need not be the same kind everywhere) and tells of the others, and puts new names behind the one they follow on their own sheet (`NamesInOrder`). Whatever does not count (texts,
  numbers entered as texts, days among amounts, rows of totals, rows whose name is an error) is said, and so is a single number at the top that may be a year or an amount (`YearAt`). A row that adds up the others on one sheet is known by its name on all of them (`Totals`).
- **Its formulas name every sheet by itself**, never January:March!B4, because that goes on meaning B4 when a row is put in on one sheet, and is wrong without a word. By labels they are `SUMIF` and `COUNTIFS` over whole columns, so that new rows are seen;
  a name that stands elsewhere in the column as well is looked for in the cells of the list only, without the rows that do not count (`Pieces`), and one that means something else in a condition (`a*`, `>5`, `007`) is compared exactly by an array formula. Those never name a table:
  in one of a single row its column is one cell, and the comparison a plain FALSE, which counts as 0. With a day among the amounts there are no formulas at all, because they would pass over that cell also when it has been put right. Excel's own
  Consolidate loses `a*`. The formulas give what the finished numbers give, errors included; where they would be slow (`IsSlow`), they are refused. `GatherTests` holds
  formulas, finished numbers and sums worked out from what the lists were made of against each other, with lists put together at random.

## Filters, sorting, filling

Everything here is measured with Excel 2024, not taken from a description: the macros `lists-*` in `Samples/macros-by-excel.zip` (some 3,000 lines) and the workbook
`Samples/filters-by-excel.xlsx` (every kind of filter Excel makes, `FilterTests`). What differs on purpose is written down in `differs.txt` there, and below.

- **A choice** (`FilterChoice`) is texts and days, up to two conditions, the largest or smallest so many (`TopChoice`), a period (`DayPeriod`) or a colour (`ColorChoice`). `Editor.SetFilter` writes
  it as Excel does, `FilterChoiceOf` reads it back for the panel, `Conditions` makes a test of a row out of what the *file* says. So a filter made in Excel, by this program or by a macro goes the same way.
- **What moves along is written beside it** (`SetLimits`): the smallest number shown, the average, the first day and the one after the last. Only filtering again (`Refilter`) works it out anew; the
  rows of a file are never changed by opening it. Neither other columns nor hidden rows have a say in it.
- **Colours** are those of the cell and of the colouring rules, not the stripes of a table; a pattern is neither a colour nor none. `Rgb.IsLike` allows for the last digits, in which tints and scales are
  rounded differently in Excel. In the file the colour stands in "fgColor" of a look, the colour of *letters*, too (`StyleTable.AddFilterLook`).
- **A day** is only what is shown as one (`PivotData.IsDateFormat`): the same number in another format is none for years, months and periods. Weeks begin with Sunday, as Excel has it.
- "Equal" in a filter means the text that is shown, "not equal" and the others the value (`RuleTest`); for macros `VbaRunner.Filter` turns "equal" into chosen texts. The panel compares by value, on
  purpose: who types 5 wants to find 5.00.
- The area ends with the last row that is written (`Apply` never hides rows below it) and grows with its list (`Grown`).
- **Sorting** (`SortedLines`): each key gives every line a value or a rank (its place in an order of words, or whether it has the colour). Empty cells are last in every order. Hidden rows and columns stay where
  they are, whoever has hidden them. Formulas look at their own row afterwards; references to other rows stay with the cells they meant, where Excel lets them slip.
- Texts are compared without hyphens and apostrophes first (`Eval.CompareText`), in formulas as well. The order of other signs is that of .NET, which differs from Excel in `(`, `#`, `_`.
- **Filling** (`FillSeries`): the given cells are taken in runs of the same kind, each of which goes on by itself. "Working days", "months", "years" move the first of several days on and keep the others at their distance;
  what cannot go on is repeated. English names of days and months go on in every language, on purpose.
- Recordings only write down what is not usual (nullable properties of `SortBy`, `PasteStep`, `FillStep`): an old recording keeps its `Digest`, and the user is not asked again.
- **Lists of the user's own** belong to the program (`SheetsSettings.FillLists`); `Editor.OwnLists` has them for filling. A recording takes the one list along that it went on in (`FillStep.Words`), so it does the same elsewhere.

### Filling by example

- `ExampleFill` looks for one rule that explains every example of a column. A rule is a row of pieces: words that are always the same (`SamePiece`), or a part of another cell of the row (`TakenPiece`: which cell, what of it, from
  where to where, in which letters). A place is found by words, letters, digits, signs or a count, from the front or the back (`Cut`).
- Each kind of piece has a price, and the cheapest rule that fits all examples wins; the prices are set so that the 30 examples Excel was asked about come out as there, or better (`ExampleFillTests`). It is told in words before anything is
  written (`ExampleWords`).
- When no rule fits all of them, the first row is taken for a heading. Rows without an answer stay empty and are counted. What an earlier filling has put there is no example as long as it is unchanged (`filled`): so a corrected row teaches it.

### Spelling

- `ISpelling` is asked for the wrong places of a text and for suggestions. `WindowsSpelling` asks the spelling service of Windows (`ISpellCheckerFactory`) and **only asks**: nothing is ever added to the dictionary of the user, and nothing is
  installed. Which languages there are depends on the language features of Windows; without one the panel says where the user can add it. Words that are "always right" are kept in the settings of this program.
- `SpellWalk` goes from one wrong word to the next in cells, notes and shapes, a little at a time (`Piece`), so that the window stays alive. Each text is looked at when it is reached: changes made meanwhile do no harm. A corrected text stays a text
  (`Editor.WriteWords`).
- **The lines under wrong words** never make anybody wait. `SpellWatch` (one for the program) asks the dictionary on a thread of its own, which has checkers of its own: asked from the thread of a window, Windows takes five times as long. Whoever draws asks
  `Known`, and hands over what is not known yet with `Want`; that replaces what the same one wanted before, so a fast ride through a million rows leaves no queue. `Learned` tells when there is more. The worker gets texts only and never sees a workbook.
- In the grid the lines are a layer of their own between the cells and what lies on them (`SheetGrid.Words.cs`), so they can come later without the cells being drawn again. `PaneDrawer.KeepsTexts` keeps the texts as they were laid out; `CellPainter.MarkWords`
  lays the lines out under them, whether they are wrapped, turned, merged or have raised letters, once for each drawn text. After a few milliseconds the rest waits until the user rests (`Share`, `_rest`), so a sheet full of wrong words scrolls as fast as any other. The grid only draws them
  again when one of the texts it has asked about is known, not at every key somebody types. Paper and PDF use the same drawer without that, so no line can get there.
- In boxes for typing `WordLines` lies in the template (`PART_Words`) and draws when the box has been given somebody to ask (`WordLines.Help`, `WordHelp`): the box in the cell, the bar above, notes, the words of a shape. It asks line by line. The word at the
  caret is not finished and has no line yet.
- `WordRules` decides which unknown words get a line: not names (a capital in the middle of a sentence, or two capitals in a row; not so in German), codes, addresses, abbreviations, words of two letters. F7 asks about names as well. When more than half of the words seen
  on a sheet are unknown, it is in another language (`LooksForeign`) and has no lines at all. Cells that cannot be changed have none either.
- **Automatic correction** (`AutoCorrect`) knows a short list of slips for Hungarian and English, the replacements of the user, and two capitals at the beginning of a word if a dictionary confirms both that this is wrong and that the other is right. It only takes words made of letters
  that stand by themselves. `Editor.CorrectionFor` leaves everything alone that is not a plain text in its cell, that has a check, or that would become a number or a day; only what was typed now counts, not what was there before.
- It is a step of its own right after the typing (`Editor.AutoCorrectStep`), so taking it back leaves what was typed. The window hears of every such step that is undone and never corrects those words again (`SheetsSettings.LeftWords`); done again, they are wanted after all.
  The same goes for typing the word again into the corrected cell or note (whole words only: going on with "Kov" → "Kovács" is no complaint), and for the menu of the cell. A correction is known by the very `Cell` it has made, so nothing is offered for another cell that comes to its place.
  Sheets that are together are left alone.
- Whoever types words in a language without a dictionary is told once (`SheetsSettings.ToldMissing`, `WordsBar`).
- Tests of the window use `TestSpelling`, a small dictionary of their own, and so do not depend on the languages of the computer (`UiTest.Words.cs`). The unit tests compile `Spelling.cs` and `SpellWatch.cs` themselves.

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

## Protection

- `SheetLock` is what a file says about the protection of a sheet: whether it is on, whether it has a password, and what it lets through (`Permissions`). In the file most
  of them are told by what is forbidden, and what is left out does not mean the same for all of them (`SheetLock.Names`).
- **Every edit asks `Editor.Locks`**, and nothing else decides: `CheckOpen` (nothing is let through), `CheckMay` (one of the permissions lets it through), `CheckLines` (rows and columns), `HasLocked`
  (a locked cell among them). `LocksOf` is for what puts whole cells somewhere, pasting and filling: on a protected sheet a cell stays as locked as it was, and keeps its looks where those may not be changed.
  What Excel lets through was asked of Excel, sixty things under fourteen permissions: `Samples/protection-by-excel.txt`, with the differences told in `SheetLockTests`.
- `PasswordSum` makes and checks passwords: SHA-512 with salt and 100,000 rounds as Excel writes it, and the sums of 16 bits of old files, whose letters are those of the code page of Windows. A sum
  this program cannot check (`PasswordAnswer.Unknown`) keeps the sheet shut. The password itself is written down nowhere: a recording gets a `SkippedStep`, the history has only the sums.
- **Undo is no way around a password.** `History.MayStep` asks `Workbook.LocksInWay` whether a step would leave a protection with a password off, or with another one; where the step begins and where it ends is
  what counts, so a macro that opens a sheet and shuts it again can be undone (`Editor.Again` gives the same password the same sum). The window then asks for the password (`UnlockPanel`, `Workbook.StepWith`).
- The formula of a hidden cell is told by nobody: not in the formula bar, not by FORMULATEXT, a copy, a search or a macro.
- It is no encryption, and the panel says so. `lockStructure` of the workbook goes the same way (`CheckStructure`). Ranges with a password of their own stay shut.
- For macros of Excel `Protect … UserInterfaceOnly:=True` sets `Sheet.IsOpenToMacros`, which only counts while a macro runs (`Editor.IsFenced`) and is never saved. What a protection refuses is error 1004,
  and a macro may catch it. Excel lets a macro put a new password in place of one it does not know; here it cannot.

## Loans and bonds

- `Finance` has the functions for loans, `Bonds` those for securities. Both were measured with Excel, some 44,000 formulas with odd ones among them; `Samples/finance-by-excel.txt` keeps 2,491 of them for
  the tests. What Excel does and its description does not say is in the code where it is done: how days are counted at the ends of months, the long first period of ODDFPRICE, ACCRINT with FALSE.
- Payments are worked out with `Growth` and `Log1`, which keep their digits for the smallest rates. Whatever looks for a rate goes through `Root` (`Falling` for yields): Newton first, then the
  nearest place where the sign changes, closed in on by halves. They always end. Where Excel gives up with #NUM! there may be a result here; `finance.py` outside of this repository lists the differences.
- The kinds of arguments of the old analysis functions are their own: `p` and `q` in a signature (no ranges, no booleans, a missing one is #N/A), `o` may be missing.

## Where a number comes from, what it should be, names

- `Calculator.Trials`: `UsersOf` asks the network of formulas who reads a cell; `Try` (`WhatIf`) works out what some cells would show if others held something else, and puts everything back to the last digit.
- `FormulaTrace` finds the cells a formula reads (`Sources`), those that read it (`Users`), where an error begins (`OriginOfError`) and the typed numbers a result depends on (`Inputs`).
- `FormulaSteps` works a formula out as on paper. Each part is given to the same `Eval` that works out the cell and is replaced by its result (`KnownNode`), so the last step is what the cell shows;
  `ExcelFunctionTests` compares the two for every sample. `Printer.Print` tells where the part stands in the text.
- `GoalSearch` makes one try per `Next`, so the window can stop it between any two (`Shell.InPiecesAsync`); it ends after 600 tries or a minute. Nothing is in the workbook until `Editor.SetGoal`.
- `Editor.SetName` makes and changes names for anything. Renaming goes through `Rewriter.RenameNames` in every formula, rule, check, chart and pivot source; the names LET and LAMBDA give themselves are left
  alone. A name must not be worked out from itself, and must be good for a Hungarian Excel as well (S, O and S1O1 are what R, C and R1C1 are elsewhere).
- **Of a hidden formula nothing is told here either**: `Editor.StepsOf` refuses, `SourcesOf` is empty, `UsersOf`, `InputsOf` and `UsesOfNames` leave it out, also of their counts, and the panels say that hidden
  formulas are left out. A new question about formulas belongs into `Editor.Goal.cs`, beside these, and never goes to `FormulaTrace` from the window.
- `FollowPanel` is what the two panels share that go from cell to cell (`TracePanel`, `StepsPanel`): the way back, and the marks on the sheet (`ITraces`, drawn by `SheetGrid.Traces`). `TakesCellsPanel` is for
  panels with places to be filled with cells; where the panel covers the sheet, the sheet comes to the front meanwhile. `CellWords` finds what the user calls a cell.

### Cases, "what if" tables, forecasts

- **Everything here is asked first and done later.** `Editor.LookAtCase`, `CompareCases`, `Matters`, `LookAhead` change nothing (`LongRunTests` compares the workbook before and after each question); the panels show what
  they say, and only a button leads to `ShowCase`, `MakeWhatIfTable`, `MakeForecast`. Each of those is one step of the history.
- Cases (`SheetCases`, `Editor.Cases`) live in the `scenarios` of the sheet, where Excel has them. Excel writes the values as they would be typed on the computer it runs on (`0,03` on a Hungarian one) without saying so;
  `SheetCases.ValueOf` takes both signs, `TextOf` writes the one of this computer. A case never brings a formula into a sheet, and never replaces one unless it is told to (Excel does so without a word). When no case has
  the numbers that are about to go, `ShowCase` keeps them in one called "Original numbers" in the same step (`Before`: all of them the first time, later those no case knows); what cannot be kept, because that case has another
  number for the cell already or the value would not come back as it was, is said before.
- A "what if" table is Excel's data table: a `Formula` of the kind `DataTable` in the first result, with the tree `TABLE(row input, column input)`, which nobody can type and no formula can call (`DataTables`). In the file it
  is attributes only; with a text in the element Excel takes the file for damaged. Its results are a block like those of an array formula, and the values and formulas in its head belong to it: rows may not be put in between,
  and it is moved, sorted around and deleted as a whole.
- `Calculator` works these tables out last (`_late`, `WorkOutTables`), when nothing else waits, with `Try` for each value: the cells that change never show another number, not even for a moment. During a trial tables keep the
  results they have, as in Excel, and are not marked as old. All of them together get two seconds after a change (`MostForTables`); what is not done by then keeps its old numbers, says so (`Formula.IsBehind`,
  `SuspectKind.Behind`, which cannot be silenced; in the file as `ca="1"`, which counts in files of this program only, because Excel writes it on tables that are all right) and is worked out when somebody asks for it (`Editor.CatchUpTables`, the button in the panels, F9), which can be called off between two values. A table whose head depends on
  its own results shows the error of a circle. All tables of a round are worked out first and shown afterwards: a trial forgets whatever waits to be passed on. `Follow` goes from some cells to everything that reads them; the
  search for circles, `ReadsTables` and `Reads` (a new table must not stand where its own result would add it up) are made of it, never of a walk backwards through a long list.
- `Forecasts.cs` has FORECAST.ETS and its kin. Excel says "AAA exponential smoothing" and no more; how it chooses its weights was worked out from about 2,500 lists it was asked about (`Samples/forecast-by-excel.txt` keeps
  387). The rules are in the comments of `Smoothing`: a fixed list of weights, the first state, the lists that are too short, the straight line for lists that go up and down too much, months by the calendar. Of 2,498 lists
  that were compared, 5 differ, all of them on the edge of the rule for the straight line. **The length of a season that is left out is guessed otherwise than Excel does in a third of the 281 lists that were measured**, so `MakeForecast` always
  writes it into its formulas.

### Lists that functions give, groups, texts in XML

- **An empty cell stays empty in a list.** `CellValue.Empty` goes through every function that hands cells on, and becomes 0 only where a cell shows it (`Calculator.Publish`), as in Excel. What each function makes of it was asked of Excel
  (`Samples/lists-by-excel.txt`); a list with a single item is another thing than a value (`Val.IsListed`), and some functions tell them apart.
- **Functions given by name** (`GROUPBY(A2:A9,C2:C9,SUM)`): `GivenFunctions.In` turns the name into a `FunctionNode` when it is typed, only where a function is wanted and only if nothing in the workbook has that name. In files it is
  `_xleta.SUM`. `Eval.Invoke` calls it like a LAMBDA.
- **GROUPBY and PIVOTBY** (`Grouping`) follow Microsoft's description. No Excel that knows them could be asked, and the description leaves things open; `GroupingWay` names those, and `LearnGroupings` looks at what stands in a file that is
  opened: the way that gives the stored results is taken for the workbook, and where none does, the results of Excel stay (`Formula.KeepsLast`, `SuspectKind.Kept`) until the user asks for ours (`Editor.WorkOutHere`). A workbook with
  one of the newest functions is saved so that Excel takes its results as they are (`XlsxWriter.SayWhoCalculated`: no `fullCalcOnLoad`, and the three marks without which Excel works everything out all the same): one that does not know
  them would put `#NAME?` in the place of all results. Whatever has fallen behind here, and every volatile formula, gets the sign `ca` there (`Formula.IsLeftToExcel`). In our own files `ca` before `aca` says that the results are those
  of Excel, the other way round that they are ours (`GroupingsLoaded`). A stored error is neither learnt from nor kept.
- **What takes long** (GROUPBY, PIVOTBY and FILTERXML; `Calculator.Watched`) has a `WorkGuard` of its own. On the way of an edit it gets `MostAtOnce` (0.3 seconds; the window sets it), then it is broken off, keeps its old result and is marked
  (`Formula.IsGivenUp`, `SuspectKind.Slow`); the window goes on with it on the side (`WorkbookViewModel.GoOnWithFormulas`): without a limit for a formula that has no result yet, `MostForTables` for one that has. After that no change tries it
  again until somebody asks (`CatchUpTables`, F9), or every number typed would wait for it. The guard is for that one formula: while it waits for another one, which INDIRECT has led it to, it looks away (`WorkGuard.Pause` in `Compute`),
  or the other one would be broken off in its place and left with an error. In a trial (a "what if" table) being broken off ends the trial.
- Results nobody here can work out (an unknown function, `KeepsLast`) are never thrown away: when something else needs their cells they are put aside (`Formula.Aside`) and come back when there is room (`Calculator.Stay`).
- **FILTERXML** (`XmlFilter`) reads the text in the cell and nothing else: `DtdProcessing.Prohibit`, no resolver, limits for the length, the depth and the path, and a counting navigator, because an XPath of a few signs can go through a document
  a million times; a step counts for more with a long path, and a deep path has a stack of its own (`WorkGuard.OnOwnStack`, where guard and stop sign go along). `XmlFilterTests` listens at the address the texts name; `MacroFenceTests.NothingAFormulaCallsLeadsOut` goes through everything a formula can call and finds no way to a file or the network. In macros it stays refused.
- `Complex.cs`, `Bessel.cs`: the digits are those of Excel, which means its polynomials (Abramowitz and Stegun, with the slips Excel has in them) and its own sine, cosine and tangent (`OldTrig`: the kernels of fdlibm after a reduction
  with a π of 66 bits), which SIN, COS and TAN use as well.
- `ExcelFiles` samples (`*-by-excel.txt`) hold what Excel gave; `local-tools` has the scripts that ask it. A name in `FunctionTable.Newer` that is missing makes Excel show `#NAME?`: `FilesOfNewFunctionsForExcel` writes every function there is.

### Cells that look like a slip

- `SheetSuspects` (`Sheet.Suspects`) says of a cell what may be wrong with it: one `Suspect`, or null. Only cells that are asked for are looked at (the visible ones at every drawing), and the answers are kept until
  `Calculator.Version` changes. The kinds are those of Excel, but the rules are stricter: **it rather says nothing than something that is not true.** Excel marks codes such as 0012, a year above its column and the sum of a
  quarter; here none of the templates and none of the 31,000 cells of the samples made by Excel has a mark (`SuspectTests.HardlyAnythingIsMarkedWhereNothingIsWrong`; a new rule has to leave that as it is).
- An error is only marked where it begins. A formula is only held against its neighbours where at least three of them are alike, and a sum in the middle of a column is no exception from it. A text that looks like a number counts where a
  formula adds it up (`AddsUp`) or real numbers stand around it. Of hidden formulas nothing is told.
- `Editor.SetQuiet` writes what the user has called all right into `ignoredErrors`, as Excel does; typing something else into the cell takes it out again (`HearAgain`), and rows put in move it like every other `sqref`. Excel may show a
  mark again after working out everything on opening.
- What can be read in two ways is not marked: 1.500 where the comma is the decimal sign, (12), 12E3. A mistake of a thousand times the amount is worse than a text that stays one.
- Nothing is changed but by a button: `Editor.ProposalFor` says what would stand there and what it would give, and the panel then calls the ordinary `SetInput`, or `MakeNumbers` for texts.

### Formulas in place of their results

`WorkbookViewModel.ShowsFormulas` is a way to look at the workbook and nothing else: `CellPainter.Instead` gives the text (only the window's painter has it, paper never), `Metrics.Wider` the least width of a column meanwhile, and what lies
on the sheet is not drawn (`SheetGrid.Pictures`). `showFormulas` in a file stays there and is not followed. The width of a column cannot be set by its edge then: what is seen is not what it is.

### Other workbooks

- A file that reads other workbooks keeps the values it had from them last, in `xl/externalLinks`. `Workbook.Others` holds these (`OtherBook`), and `Eval` works formulas out with them like with cells of a sheet; `Calculator.Others` knows which formulas
  read others (`Outside`), and what they ask for (`WishesOf`).
- **A value that was never read must not look like an empty cell.** An `OtherBook` therefore knows which cells have been asked for (`Cover`); an area that was not, and that does not have something in every cell (`HasAll`), has no answer
  (`Eval.Keep`), and the formula keeps its last result, or has an error when it has none. After opening a file `LearnOthers` works out every such formula and compares: where that gives the result that stands in the file, what the formula asks
  for counts as read. Where it does not, the result stays (`Formula.KeepsLast`) until every workbook the formula reads has been read again, and the file is not taken at its word for formulas that could not be tried. Sheets with `refreshError` are
  never taken at their word. `IsFresh` says that a workbook has been read since; that is not saved.
- Two functions want more than what is asked for: SUMIF adds as many cells as it tests (`Wishes` and `Filtered` know), and SUBTOTAL leaves out hidden rows and other subtotals, which no file tells of others (`IsEven`; `OtherReading` notes where there
  are some, and then the last result stays). OFFSET, INDIRECT, CELL, FORMULATEXT and a range put together of two places always keep it.
- A result that stays although something beside it has changed (`Formula.IsBehind`) is written with `ca="1"`: then Excel works it out.
- For the same reason `Formula.Copy` (filling, pasting) takes no result along, unlike `With` (moving).
- **Nothing below the window can open the other file.** `OtherReading.Take` gets a workbook that somebody else has loaded and takes values out of it; `Editor.SetOther` puts them into the package and is refused while a macro or a recording is at work.
  Undoing it brings back every result as it was (`OthersNow`, `OthersBack`), also those only Excel can work out.
- **Which file may be touched is decided by `LocalPlaces.Find`**, before anything is opened: first by the text of the address (web, network, devices, hidden signs), then by what Windows has the letter for (only disks and CDs of this computer pass),
  then folder by folder, and links on the way are read, not followed. `IDisk` has the only two questions that are asked, and `LocalDisk` (Shell) asks them so that nothing leaves the computer; files that are only in a cloud are left alone, too.
  `LocalPlaceTests` notes every question. `OthersPanel` shows the path, finds it once more when the button is pressed, and reads it only if it is still the same.
- `FormulaSyntax.BookShown` and `BookMeant` put names in place of numbers where people read and write: `[Prices.xlsx]Sheet1!A1` for `[1]Sheet1!A1`. A number the file does not have is refused, because Excel takes the file for damaged then.
- Charts can read other workbooks as well: `OtherReading` asks for their cells, too, and `ChartData.FromCells` gets them from `Others`.
- Addresses that say no folder begin at `Workbook.HomeFolder`, which stays what it was when the workbook is saved elsewhere; the addresses in the new file are changed then (`LocalPlaces.Moved`).
- Saving does not ask Excel to work out everything when there are other workbooks (`fullCalcOnLoad`): SUMIF and its like give an error there while the other one is shut.
- `Samples/links-by-excel.zip` has a workbook with forty such formulas, and what Excel makes of them with the other one shut, and open and changed.
- Tests: `OtherBookTests` (also with links and with files to read that are damaged at random), `LocalPlaceTests`, `SuspectTests`; all three edits take part in `CallOffTests` and most in `LongRunTests`; part `#` of the window test, whose sixth and seventh piece
  read files, and look at places in the network without a single question being asked.

## Letters, named styles, check boxes

- A text whose letters look different has its runs in `CellExtra.Rich`, as the file has them, and `RichText` is the only one that reads and writes them. The rules are Excel's: the first run without a look of its
  own looks like the cell, a later one like the ordinary font of the workbook, and the font of the cell is that of its first letter. `RichText.Typed` keeps the looks of the letters that are still there after typing.
- What changes a cell with a format (`Restyled`) or a text (`WithLettersOf`) goes through `Editor.Letters`; a new edit that writes cells has to do so, too.
- `RaisedText` (UI) lays out a line with letters above or below it, because `FormattedText` cannot; `TextMaker.LineHeight` gives rows the room Excel gives them.
- A named style is an entry of `cellStyleXfs`, and a format tells which one it is made of (`xfId`). A style speaks of some groups only (number, font, fill…). Applying it (`StyleTable.Named`) takes those over
  and leaves the rest; a format says `applyX` where it differs from its style, and only the others follow when the style changes. `BuiltInCellStyles` has Excel's own 47, as Excel 2024 writes them.
- A check box is a format (`CellStyle.IsBox`) on a cell with TRUE or FALSE, as in Microsoft 365; the file says it in `featurePropertyBag.xml` (`BoxMarks`). Excel 2024 shows the words and keeps the part, which was tried;
  how Microsoft 365 behaves could not be tried, only the form of the file is known.

## Charts

- `Matrix.Sheets/Charts` knows nothing about windows, so all of it can be tested with worked-out numbers. The steps:
  `Chart.Of` reads the chart part (null for a kind that is not drawn) → `ChartData.Of` takes the values from the cells, or from
  what the file remembers when the cells are in another file → `ChartLayout.Of` gives a `ChartPicture`: shapes with their
  places, and `Hits`, the places of the values → `ChartPainter` (UI) draws it. Screen, enlarged view and paper use the same.
- `ChartScale` divides an axis by the rule in Microsoft's KB 214075, so the limits are those of Excel. The layout is our own: a manual
  layout in the file is not followed, letters are never smaller than 9 points, and labels that would cover each other are left
  out. `ChartLayout` gets the measuring of texts as a function; tests give one with letters of a fixed size. An axis that lies has as many
  lines as in Excel (`Fit`, measured); one that stands has fewer when the picture is low, because Excel lets its numbers touch.
- There are two languages for charts in a workbook. The older one (`c:`) is read by `Chart.cs` and changed by `ChartEdit`; waterfalls,
  histograms, treemaps, sunbursts, funnels and boxes are written in the newer one (`cx:`, "chartex"), read by `Chart.Newer.cs` into the same model and changed by `NewerChartEdit`.
  `IChartEdit` is what the two have in common, and `ChartForm.IsNewer` tells which one a kind needs; going from one to the other makes the chart
  anew at the same place (`Editor.RemakeChart`). **Excel refuses the whole workbook when a newer chart has no parts for its style and
  colours**, so `NewerChartEdit.Beside` writes small ones. **Without a `dataPoint` with a fill in the style part, Excel draws the marks without
  any colour, and without a run (`a:r`) in the `txPr` of the title it shows no title** (both measured). A funnel needs `Requires="cx2"`, the others `cx1`. The size of a step stands in an attribute (`binSize val=`), whatever the
  validator of the Open XML SDK says.
- `ChartSteps` counts the steps of a histogram, `TrendFit` works out trend lines (least squares by a QR decomposition), both by the rules
  measured with Excel. A trend line takes part in the limits of its axis, and asks for places beyond the names when it goes on.
- Columns, lines, areas and points can stand in one chart, and bars with lines and areas, with a second pair of axes (`ChartEdit.Series.cs`). Lines among lying
  bars always have axes of their own, for they go from the left to the right. Points among columns take their places from the axis of names (1 is the middle
  of the first one, `Rails.AtNumber`). When one of two axes of values is switched off, all series go by one scale, as in Excel. Radars and pies among columns are not drawn.
- What came with 0.4.0: `ChartSpread` (the quarters of boxes, exclusive or inclusive, outliers beyond 1.5 times the middle half), `ChartTree` (which names belong
  together: a blank name goes on with the group above, numbers of the parts are those of `cx:dataPt`), `ErrorBars` (deviations around the average of the series,
  percents with the sign of the value), `ChartLayout.Table` (the table below; `ChartPicture.HasNoRoomForTable` when it could not be read), `.Tree`, `.Surface`, `.Parts`.
  The newer kinds hold no copy of their numbers; `Editor.DeleteSheet` gives them one before their cells go (`NewerChartEdit.Remember`).
  All rules are measured with Excel, and `MoreChartTests` holds them against `Samples/more-charts-by-excel.zip` (made by `excel/charts.ps1`, lengths by `chart-measure.py`).
- **Stock charts need their columns in the order of Excel**, or it refuses to make one; `ChartSource.Prices` finds the order by the headings, and the chart gets them in it.
- `Chart.Kept` lists what of a chart nobody can change here, `Editor.LostBetween` compares a chart before and after an edit and lists what is gone; the panel tells both. A number is never cut off
  to fit (`Tiles`, `TableOf`): it stands there as a whole or not at all.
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
- Copying (`Editor.ChartCopy.cs`): `CopyPart` copies a chart part with everything it leans on (`CopyContent`), and `Resettle` turns the references
  to the old sheet into those to the new one when a whole sheet is copied. `ChartClip` is what the clipboard keeps; other programs get the picture.
- Sparklines: `Sheet.Sparks` reads them from the extensions of the sheet, `SparkPicture.Of` gives the same shapes as a chart has, and
  `PaneDrawer` draws them under the texts of the cells. `SparkEdit` writes them, `Editor.Sparks.cs` makes, changes, deletes and copies them.
- Tests: `ExcelChartTests` holds charts made by Excel (`Samples/charts-by-excel.zip`) against what Excel says of their axes, steps and trend
  lines; `ChartDamageTests` breaks descriptions at random (`MATRIX_LONG=<seed>x<rounds>`): whatever comes, nothing may stop the drawing.

## Shapes

- `Matrix.Sheets/Shapes` knows nothing about windows. `ShapePicture.Of` reads the shapes of a sheet into `ShapePart`s (groups have children), `ShapeLooks` their filling, lines, shadow and words with what theme and style say, and
  `ShapeGeometry` gives the outlines in a box of a certain size. `ShapePainter` (UI) draws them; screen, paper, PDF and the picture for the clipboard use the same.
- **The outlines are our own** (`ShapePresets`, a small language of points and arcs; a text of the program, because a macro must not come near anything that opens files, which `VbaFenceTests` and `MacroFenceTests` hold), measured against the PDF files of Excel 2024: `ShapeExcelTests` holds 364 of them (every kind in two sizes, with other handles) to half a point.
  What points and arcs cannot say (gears, arrows bent into a circle) are the words `gear:` and `round:` of that language. Ways of the file's own (`custGeom`) are worked out by its formulas; one that does not
  say what it is measured in counts in the measure of the shape (`ShapeGeometry.Measured`: the lines of Excel's organization charts are such).
- Measured as well: words that do not fit are left out line by line, and those that stay are centred by themselves (the first line is always there); the box of a shape lies across when it is turned by 45 to 135 degrees; tints and passages between two colours are worked out in linear light, those of several colours are not; heads of arrows and dashes grow with the
  line; words are not mirrored. `ExcelFilesTests.ShapesMadeHere` writes every kind and many looks for Excel to draw; its pages and ours were laid beside each other.
- **A file may say anything.** Every number is bounded where it is read, the painter bounds sizes and the number of dashes, a drawing that crosses itself too often (`ShapeTangle`, estimated from pairs of strokes) gets a box with its name, and `ShapeDamageTests` breaks descriptions at random (`MATRIX_LONG=<seed>x<rounds>`). Nothing is fetched or opened: pictures come from
  the package only, a link is followed after a question, a macro as any other.
- Changing: `ShapeEdit` touches only what an edit is about (`ShapeDress`: null means as it was) and puts every element in its place in the order of the schema. `Editor.Shapes.cs` has the commands, each one step to undo and to record.
- **A line is a `cxnSp`, everything else an `sp`** (`ShapeKinds.IsLine`). Excel refuses the whole workbook when the two are mixed up, or when it finds the preset `lineInv`; `flowChartConnector` is no line, whatever its name says.
- A copy leaves links and macros behind. A shape that shows a cell (`textlink`) follows the cell when rows are put in; there is no sheet name in it when it is its own sheet.

### Lines tied to shapes

- A line says by numbers what it is tied to (`stCxn`, `endCxn`: the number of the shape, and which of its places). Where the places of each kind are stands in `ShapePresets` behind `sites:` when they are not the four middles
  (`TieTests`, against `sites-by-excel.txt`). `PlacedShape.Sites` gives them where they are seen, turned and mirrored, also in a group, each with the way out of the shape.
- Rows without a height of their own grow with what stands in them, and nobody says so: `SizeKeeper` measures the rows of an edit before and after it, as far as there are drawings.
- **One place looks after all lines**: `TieKeeper` (`Editor.Ties.cs`) stands around every edit (`Editor.Do`). It compares where the tied shapes were and are, and lets the lines follow in the same step: whatever moved them, a hand, a macro, rows
  that were put in or hidden, another kind of shape, an ungrouped group. A line whose shapes have not moved is not touched, however another program has drawn it. A shape that is gone leaves its line where it is, with a loose end.
  Moved by itself, a line lets go (`LetGo`), and that is said. A line in a group lets go of what is outside of it as soon as one of them moves: Excel stretches the group then.
  In a group that is stretched the line is stretched as well and not laid anew, so it may end beside an arrow or a turned shape until that is moved by itself. Excel does the same, to the dot (`stretch-*.xlsx` and `stretch.txt` in `drawings-by-excel.zip`).
- `LineRoute` works out the way of a line with corners or a curve like Excel: 140 of 160 measured ones are the same (`routes-by-excel.txt`), the rest are as good. Bends somebody has pulled about by hand stay as long as the line goes the same way.
- `ILayout.BoxesOf`/`PlacesOf` say where drawings lie. With a window it is the window's; without one `PlainLayout` works it out from the widths and heights in the file. Both do all drawings at once: one by one a sheet with
  thousands of lines took minutes.
- In the window: `TieTargets`, `ConnectPanel`, and in `SheetGrid.Objects` the ends that snap to places while they are dragged.

### Groups

- `Editor.Groups.cs`. Putting together and taking apart moves nothing: the box of a group is what is seen of its members, their own frames are counted in its measure (`chOff`/`chExt` begin as the same box), and taken apart each gets the box in which it was seen,
  its turn and its mirrors put together with those of the group. `GroupTests` compares with groups Excel has taken apart (`drawings-by-excel.zip`).
- What cannot be in one, or not come apart without a loss, is refused with the reason (`WhyNotGrouped`, `WhyNotUngrouped`): buttons, macros and links could not be pressed any more; the shadow of a whole group nobody could give to its parts.
- Several drawings are chosen in `TogetherShapesPanel` only (`Marked`); everything else in the program knows one chosen drawing.

### Diagrams of words, and icons

- **A diagram is an ordinary group of shapes**, so every program shows it as it is. Its name says what it was made of (`MatrixDiagram:<kind>:<colours>:<size>-<letters it was made with>:<number>`; it changes with the form, so `Editor.IsSameName` tells whether two names mean the same one), and the names of its parts where each stands in the list (`MatrixItem:1.2`). The list is read back from the shapes (`Diagram.Read`):
  nothing is kept twice, and what somebody has changed in Excel counts. When something is in it that does not belong there, it is not a diagram any more but a group (`refused.diagramOther`).
- **What somebody has changed by hand stays.** When a diagram is laid out anew, each shape is compared with what the program itself would have made of it (`Diagram.Model`: `Now` and `Usual`); only what is the same goes along with the new form: colours, edges, letters, the side they stand on, a
  link, a description, the cell a box shows. A box keeps its number as well, so lines from outside stay tied to it. Samples: `words.xlsx`, which Excel has saved again, in `drawings-by-excel.zip`.
- `DiagramText` is the list as it is typed; `Read` and `Write` are each other's opposite (`DiagramTests`). `DiagramLayout` lays it out with the largest letters there is room for, from 28 down to 14 points, and lets the diagram grow when there is none, downwards first. It has no letters to measure (it must work without a window) and rather takes too much:
  the window test looks whether any word is cut off or cut in two. Laid out again in the box it has got, a diagram comes out the same.
- Letters on a coloured box are black or white, whichever has the contrast (4.5 at the least) with the colours of the workbook.
- Icons are shapes with ways of their own (`custGeom`), drawn by `icons.py` outside of this repository into `ShapeIcons.cs`; nothing of them comes from elsewhere.
- **Diagrams Excel has made (SmartArt)** are never written to. Excel keeps a drawing beside the words, and that is shown, in the room it was laid out in (`ShapePicture.Laid`); a diagram within that drawing is not looked for, it may mean itself. `Diagram.WordsOf` reads the words, for a diagram of our own beside it. `SmartArtTests` holds their files byte for byte.
- Part `]` of the window test. `DrawingFilesTests` writes all of it for the installed Excel and reads what Excel has saved again; a script outside of this repository compares place, turn, words and ties of every shape.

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
  `PivotLayout` works out rows, columns, totals and results; `PivotEntries` puts new items among the old ones; `PivotGroup` puts items
  together: days by unit or by sevens, numbers by ranges, or any by hand (`Parts`).
- `PivotLayout` in short. The names of several values are a level among the fields (`PivotSetup.Axis`), down or across. Rows and columns are
  trees of `PivotNode`s; `Collect` goes through the data and adds every value into all pairs of nodes, `Raw` reads a result, `Shown` holds
  it against others (parts, running totals, ranks: `Chain` keeps the results of one line of items). Filters (`PivotFilter`) work one after
  the other: one by result marks nodes as out and the data is gone through once more. Calculated items are worked out for every combination
  of all other items and added as if the data had such rows (`Sums.Extra`); calculated fields are worked out from sums (`PivotFormula`).
- Colours by value: the rules stand on the sheet (`pivot="1"`), the definition says for which cells of the table; the number of the rule
  ties them. `PivotColours` checks that, and moves the rules; `RuleEdit.TellPivots` passes new numbers on to the definition.
- Every rule of the layout was measured with Excel 2024: about 300 tables, each refreshed by both after the same changes. A choice of them is in
  `tests/Matrix.Tests/Samples` (`PivotExcelTests`). Known to differ on purpose: a new item goes to its place in a list that is in order,
  where Excel puts it at the end; rules laid over a table by hand stay as they are, where Excel takes them off its results.
- Not done: merged labels, filters side by side, data from outside the file, totals of its own kind beside calculated
  fields, items named by their place (`Field[1]`), new calculated items.
- **A plan says everything** (`PivotPlan`, `Editor.PivotPlans.cs`). `PlanOf` reads a table into one and gives null, with the reason, only for what cannot be said at all; what the panel has no choice for is in
  the plan as "it stays" (`KeepsOrder`, `KeepsFilters`, `PivotAsk.Base`, `ValuesAt`). `Draft` works a plan out: `Stock` decides which fields the copy of the data gets (the columns of the list; beside them
  what is put together by hand or calculated, whether shown or not; what slicers and other tables need), then come items, values, orders and filters. `Arrange` does it to a table: an uncommon one is first tried
  with the plan it has, and must come out as a refresh would leave it; afterwards the new table has to be understood again, or everything is taken back.
- **Groups by hand and calculated fields** (`Editor.PivotParts.cs`) are a `PivotChange`: the table is taken as if it had been like that before (`PivotCase.With`), and then arranged. `Places` tells where items went
  whose groups are others now, for formats and orders name them by place; the edited `PivotCase` has the new places already (filters above the table, what results are held against, orders). Tables that share the copy of the data because of a slicer
  go through it together: what another one shows or a slicer chooses from cannot be taken away. A column is put together by hand or by month and range, never both, in all of them. Items beside a group are days
  where they are days (`PivotCase.FormatOf`), a group none of whose items has a row goes on being listed, without the mark of the file for that, as Excel has it.
- **Formulas of calculated fields** (`PivotFormula.Typed`) are read in the language of the user, names of columns as they are, and written the way of a file. Which functions Excel takes there was tried one by one.
- **What Excel does not work out properly** when it comes together is listed in `PivotSetup.Oddities`; a new arrangement with one of these is refused, a table that has come with it is not. How that is found out:
  `excel/arranged.sh` (the tables of Excel, arranged in 18 ways), `excel/grid.sh` (new ones, every choice with every other), `excel/random.sh` (the last states of `PivotWalkTests`: forty steps at random) and
  `excel/cases.sh` (single questions, `PivotTablesOfCases`) let Excel refresh what was written here, and no cell may change. What is known to differ: the order of lines with equal results; the largest or smallest
  of texts in the last column; calculated fields with an error in one of their cells, when they stand on each other or are shown as parts of something (Excel shows the error of another cell); places among averages of a column of texts the table is arranged by; a closed outer group beside groups by hand, left-out items, only the largest and results one below the other, all at once (Excel shows lines without data then); innermost totals together with items that have no data.
- **The order of items** is that of Excel (`PivotEntries.ItemOrder`): numbers, texts, true and false, errors, days, nothing; the other way round it is the very same backwards.
- **A group put together by hand has two entries at least**, or Excel forgets the whole field when it refreshes; `Regroup` takes one apart that is left with a single one.
- **Months in the place of the column, years beside it** (`Stock`): the smallest units stand in the field of the column itself, or Excel takes the file for damaged. Where a calculated field uses the column, all of
  them stand beside it, because Excel takes 0 for a column that is put together in its own place.
- `PivotWriter` writes the parts. A known table keeps every attribute, extension and format that still means something; refreshing
  one whose list has not changed gives the same XML, but for the date (`RefreshingWithoutAChangeWritesTheSame`).
- `Editor.Pivots`: `AddPivot`, `RefreshPivot`, `FoldPivot`, `DeletePivot`, `MakePivotPlain`. Folding works with the copy of the
  data in the file, so it never changes a number. Tables that share a cache are refreshed
  together; changing one gives it a cache of its own. Nothing outside the table is ever overwritten (`CheckPlace`); what stands
  beside its filters or in the row under them is not a part of it (`PivotTable.Has`, not `Full`). An ordinary chart that shows
  exactly its items grows with it; what is really tied to the table is told of below.
- Cells of a pivot table cannot be changed (`Editor.CheckPivots`); clearing all of it deletes it. It is refreshed only when asked to:
  `IsPivotOld` compares the list with the copy, and `WorkbookViewModel.Pivots` shows the bar above the sheet.
- New ones do not say `refreshOnLoad`: they are complete, and Excel works out the same numbers. While refreshing on opening, Excel 2024 broke down now and then,
  with its own tables, too.

### Charts of pivot tables

- **Tied is a chart whose `c:pivotSource` names a table** (`ChartEdit.TieOf`, `TableOf`; `Chart.IsTied`, `Chart.Pivot`). It never reads cells: series, names and numbers come from the table that has been worked out
  (`PivotPoints`), and stand in the chart as remembered values. Everything that works with a tied chart begins with `ChartEdit.Current(space, sheet)`: the same object when there is nothing to do, otherwise a
  copy brought up to date. So a file of Excel stays as it is to the byte until something changes. One written in another
  language keeps its words for days, true and false and the only result (`KeepWords`, `PivotPoints.MayName`) until its table is worked out anew.
- **What Excel puts into it** (measured with 171 charts, `excel/pivot-charts.ps1`): only items, no subtotals, grand totals or empty lines, though the addresses span them; names always as texts, outer levels only at the first point of a
  group; a folded group is one point; levels folded away as a whole are left out; a series is called by its levels joined with " - ", or "Total" in the language of the program when there is only one; errors and texts
  are `#N/A`; days in names are short and without spaces; hidden rows and columns are there; 255 series at most. When everything is filtered away one point of nothing is left.
- **The tie breaks silently in Excel** when file, sheet or table in `[book.xlsx]Sheet!Table` is not exactly right (any file name will do, but there must be one): then it shows its old numbers for ever. `RenameSheet` passes the
  new name on (`RenameTies`), copies of a sheet get their own (`SettleTie`), and `TableOf` finds a tie that is broken already by the addresses of the chart.
- **Whatever rewrites a table rewrites its charts in the same step** (`Editor.Rewrite` → `FitCharts`), wherever they lie. `PivotPoints.Follow` tells by `PivotEnd.Key` which series and point went where, so colours, labels, trend lines and
  axes belong to what they show. What is not shown now is remembered in the definition of the table (`chartFormats`, `TellLooks`, `Recall`), as Excel does; the number `c:fmtId` tells the charts of one table apart. For that reason
  `TellTable` has to run before the chart is put into the package.
- **Without its table** a chart becomes an ordinary one (`Untie`): with its last numbers when the table is deleted, with the cells when they stay. Not possible, in Excel either: scatter, bubbles, stock, and the
  newer kinds (`CanShowPivot`).
- **A table that is not understood** keeps its chart untouched, and the panel tells the reason. A new chart of such a table is an ordinary one of its cells, and the panel says that, too.
- **The buttons** (`LeversOf`, `ItemsOf`, `ChoosePivot`): one for each field the table is arranged by. Choosing works like a slicer, with the data of the last refresh, so it needs no list; where a slicer goes by the same field, all of its tables
  and the slicer itself go along. `LeverBar` puts them into a strip of their own under the picture, never over a number; not on paper and not in saved pictures. In the file they are the buttons of Excel
  (`c14:pivotOptions`), so taking them off here takes them off there. Panel: `PivotChoicePanel`; enlarged and on chart sheets: `LeverRow`.
  `ChoosePivotAt` takes places, because two times of one day may be called alike; the tables of a slicer are matched by the numbers of the items in their common data, because each may show them in a format of its own.
- A table that grows under its own chart moves it aside in the same step (`WorkbookViewModel.MakeWay`), on whichever sheet, unless the chart lay on the table before. `Editor.TakeStood` tells which tables have been worked out since it was asked last,
  and where they were. The recorder does not hear of it: it happens by itself again.
- **What is known of a table is kept** as long as its definition, its data and the slicers are the same parts of the package (`PivotTable.GoesOnIn`), so moving a picture beside a long table costs nothing. The formats of its cells can change without
  any of these: `PivotTable.Dress` is a number for them, looked at once after each step; when it is another one, the case and the pictures of its charts are made anew.
- **Nothing left** (filters, and no totals): the table has no lines, `rowItems` and `colItems` are left out as Excel does it, and the chart keeps its series without points (`Empty`), so that they are the same ones when something comes back.
- Tests: `PivotChartTests`; `PivotChartExcelTests` with charts of Excel in the repository; charts take part in `PivotWalkTests`; `ExcelPivotChartTests` with the installed Excel (what it made, what it makes of it after a change,
  what it says of ours); part `~` of the window test.

## Slicers and timelines

- `Matrix.Sheets/Slicers`: `Workbook.Slicers` reads them from the package (`BookSlicers`): a `SlicerCache` says what is filtered and what is chosen, a `Slicer` is a
  window on a sheet; where that lies says the `Drawing` of the same name (`Drawing.Slicer`). Like pivot tables they are read again when the package is another one.
- **On a table** a slicer is only another face of the table's filter: `Editor.SliceItems` works its items out of the cells and the conditions, `Editor.Slice` calls `SetFilter`.
- **On pivot tables** it hides items of a field (`PivotEntry.Hidden`), and a timeline is a filter by whole days (`PivotFilter.Days`). Both also work on a field the table does not
  show; `PivotSetup.OnlySliced` lets that count only while a slicer or timeline belongs to the field, because Excel leaves the marks in the file when one is deleted.
  `Resliced` works the tables out again from the copy of the data in the file, so a press never refreshes anything. `TellSlicers` writes down, after every rewriting of a pivot
  table, what is chosen and which items have data under the other filters (`PivotLayout.HasData`; those that choose by results do not count, as in Excel).
- **One for several pivot tables** needs one copy of the data: `ShareCache` puts tables of the same list together. Months and ranges get fields of their own beside the
  columns then, so that one table can show days and another one months. `ChangePivot` goes back to the others in the same way. A timeline needs the days themselves, so a
  table whose days were put together in their own field goes through it, too.
- `Editor.SlicerWindows` makes the parts: cache, window, frame in the drawing with a box for older programs, entries among the extensions of workbook and sheet, a name `#N/A`
  that reserves the name. `KeepSlicers` runs after every edit: a slicer goes with the last thing it filters, its cache with its last window. New kinds of edits need nothing for that.
- **Tables under one slicer always leave out the same**, or its picture would be false for one of them, and a table that shows something else than its definition says is never refreshed again. So `Agreed`
  makes them agree after a refresh (new items), `ChangePivot` hands on what was chosen in the panel, `CheckAlone` allows one slicer for a column, and what a slicer has left out of a column that is not shown comes
  back when the slicer goes (`Freed`): deleted, gone with its sheet (`KeepSlicers`), or left behind by a copy of the sheet (`CopyPivots`).
- `SizeKeeper`: what is anchored "oneCell" keeps its size when rows under it are hidden or resized in an edit. The file only knows its corners in cells, so the lower one is
  moved; `ILayout` (from the window) knows how large rows and columns are. Without it a slicer would shrink with the rows it hides.
- `SlicerPicture` says where everything is in a window, for drawing (`SlicerPainter`), pressing (`SheetGrid.Slicers`) and screen readers alike. `SlicerState` is what is not in the file:
  how far it is scrolled, and whether several are being chosen.
- Measured with Excel 2024 like the pivot tables: about 90 slicers and timelines, each with clicks and with a changed list. A choice is in `Samples/slicers-by-excel.xlsx`
  (`SlicerExcelTests`). Different on purpose: ranges stand in their own order, where Excel sorts them as texts; a filter set by a condition ("over 4") marks what it lets through, where
  Excel marks nothing; with several to choose, the first press chooses one instead of leaving it out; which entries have no data is told under a timeline over months as well.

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

### Windows of macros (UserForms)

- `Vba/Forms`: `VbaFormReader` reads the look of a window out of its storage in the project (MS-OFORMS), `VbaForm` and `VbaControl` hold it. Nothing of
  it is made or run; controls of other programs are only named. Every number is checked, and what does not fit makes the window "not whole" (`IsWhole`),
  never the project: its texts are read all the same.
- A block there is a mask that says which values are there, then these values, each at a place its size divides, then texts and sizes. What is **not** there has a
  usual value, and those are measured, not taken from the description: `excel.sh forms` makes windows with Excel and writes down what Excel says about every control
  ("*.seen.txt"), and `ExcelFilesTests.FormsAreReadAsExcelSaysTheyAre` compares. The sample `forms-by-excel.zip` keeps some of them for the tests without Excel.
  Surprises: the columns of a list stand in the file from the last to the first; texts of tabs count letters, all others bytes; the order of pages is the last
  thing in the stream "x"; a page is only marked as seen when it is in front.
- `Writing/FormPicture` draws a window (with `DrawingContext`: there is nothing on it to press), `Writing/FormLook` puts the list of what is on it below,
  and `VbaPage.ShowParts` decides what there is room for. The room inside of frames and pages is that of Excel, measured as well (`FormPicture.Inside`).
- Tests: `VbaFormTests` (samples of Excel, pictures, lies and damage), `FormSample` writes what Excel cannot be made to write from outside, part 3 of the window test. How they run is told below.

### Names of fonts

For Windows the name of a font can be a place, `\\server\share\#Name`, and it would fetch the font from there. A name out of a file therefore only gets to WPF through
`FontNames` (`Family`, `Source`), which lets nothing but plain names through. Never put one into a `FontFamily` yourself.

## Running macros of Excel

`Vba/Run` is an interpreter of its own for the common part of the language. Neither Excel nor a script host of Windows is ever called.

- **What the author makes himself.** `Type` is a `VbaRecord`, a value: it is copied when it is assigned, `VbaCompiler` knows its places before anything runs
  (`PlaceOf`), and it never gets into a Variant. A class is a `VbaUserClass`, a thing of it a `VbaInstance` with its own variables. A member of one is not called
  directly, for its procedure has to run on the stack of `VbaRunner`: `VbaOp.Ask` with a `VbaAsked` begins it. When the compiler does not know what a variable
  holds (Object, Variant), the same instruction finds out while the macro runs, and goes on to the lists of `VbaClasses` when it is a thing of Excel.
  A member is compiled when two things come together, a class of which things are made and a member that is asked for (`Creates`, `Asks`, `Answer`), so what no macro
  uses cannot keep one from running, and everything that could be come to is looked at before the start.
- **The end of a thing.** Excel tells a thing its end (`Class_Terminate`) as soon as nobody holds it, and one that is gone hears no events. There are no counts here:
  when something was let go of, `VbaRunner.Classes` looks from the variables which things can still be reached, and of the others who holds whom (`Gone`), for
  those that hold each other are never gone in Excel. This is only done when a class has such a procedure, or things tell each other something. An error in such a
  procedure, or in one that hears an event, stops the macro: nobody has called it, so nobody could deal with it.
- **Told apart on purpose:** a `Static` variable in the macro that is started would remember its last run in Excel, and here it cannot: the macro does not start
  (`macro.vba.static`). A window that could not be read as a whole, or has a control of another program on it, keeps a macro from starting
  (`macro.vba.form`, `macro.vba.control`). A class whose own value would be needed in the middle of an expression
  (`VB_UserMemId = 0`, without parentheses) stops the macro.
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
  them. It stands in the settings with those of the recordings (`SheetsModule.Trust`), and `Distrust` takes it out. That is
  for macros the user starts; those that start by themselves have an agreement of their own (see below).
- `MacroLimits` and `WorkGuard` hold for these as well as for the macros of this program. Everything is one group of the history: `Finish`
  makes one step of it, `Cancel` (stopped, failed, a limit) takes it back. With a window it is one for everything the user does (see below).
- **One statement can ask for endless work**, and steps do not count that. So whatever goes round in a member calls `WorkGuard.Tick`,
  whatever makes something large calls `Need` before it (`Room`, `Long` in `VbaClasses.Library`), every cell and row that is changed
  counts (`Workbook.Put`, `PutRow`), a range has at most `VbaRange.MostAreas` pieces, arrays at most 60 levels, and texts are looked for
  with `VbaSearch`, whose time does not grow with one length times the other. What is worked out before the user has agreed to anything
  (constants, sizes of arrays) has limits of its own in the compiler. A new member with a loop belongs into
  `VbaStrainTests.OneStatementCannotFreezeOrKill`.
- A member Excel has and this program does not stops the macro even after `On Error Resume Next` (`VbaRunner.Absent`): passed over, it
  would lead the macro another way than in Excel. Only `Collection` and `Err` are known as a whole and give error 438.
- `x(n) = value` works out the value first and then the place, as Excel does; the value waits at the bottom of the stack until `VbaOp.Fetch` brings it up.
- `MsgBox` and `InputBox` make a `VbaQuestion`; the runner waits, and `WorkbookViewModel.AnswerAsync` puts it to the user within a
  window that says which macro is speaking and can always stop it.
- What an error does in Excel it does here, by its number (`VbaErrors`), and values keep their kinds (Integer, Long, Currency, Date…), for
  macros count on both. Where the result could differ from that of Excel without anybody noticing, it is refused instead.
- **Measured, not read somewhere.** `MacrosSayWhatTheySayInExcel` runs 330 modules with 50,000 expressions whose results Excel has given (`Samples/macros-by-excel.zip`, made by the tool `macros.sh`): every
  operator with every pair of kinds, conversions, texts, days, `Format`, and what macros do with cells. `differs.txt` in it holds the lines where this program says something else on purpose. Surprises:
  small numbers are written out (0,00001), `Null` beside a text that is no number is an error, a day in a text follows rules of its own (`VbaDayText`), `Format` is not the format of a cell
  (`VbaFormat.Numbers`), `WorksheetFunction.Text` speaks English in every Excel, a text put into a cell is read in the American way, and the format of a cell decides whether `Value` is a Date or a
  Currency (`VbaCellFormats`).
- What a protection refuses (`EditRefusedException.IsOfProtection`) is error 1004 for a macro, for Excel says the same; other refusals of this program cannot be caught.
- **Different on purpose:** the words of an error are Hungarian in a Hungarian workbook, `Chr` and `Asc` follow the language of the workbook and not that of Windows, a column that was never sized grows until a number
  fits, so `Text` is no "####", and sums are worked out with 64 bits where Excel has 80 (0.1 + 0.2 - 0.3).
- `Drawing.Macro` is the macro of a shape, a picture or an old button ("Developer" tab). Only files with a VBA project have such ones.
- Tests: `ExcelMacroTests` (what Excel says), `VbaDayTextTests` (days in texts, against the function of Windows), `VbaRunTests` (the language), `VbaClassTests` (types, classes, events, ends, `GoSub`), `VbaCellsTests` (cells and sheets), `VbaFenceTests` (what is refused, odd values for every
  member, broken texts, limits), `VbaMoreFenceTests` (the same for charts, shapes, pivot tables, paper, other workbooks and what starts by itself), `VbaStrainTests` (endless work in one statement), `VbaFileTests` (files and buttons),
  part t of the window test. **A new way to get out belongs into `VbaFenceTests` first.**

### What starts by itself

- **Only what is in `VbaSelfStarts` with a moment ever does**: `Workbook_Open` and `Auto_Open` (`VbaMoment.Opening`), `Worksheet_Change` and `Workbook_SheetChange` (`VbaMoment.Change`). Everything else Excel would start (closing,
  saving, printing, another cell, calculating…) has none and is listed for the user as such. So nothing with a `Cancel` can be in the way of saving or closing. Finding them out runs nothing, but it is done when a file is opened, before anybody has agreed to
  anything, so all of them together may use `MostSpent` procedures and `VbaReading.MostForAll` statements; the others say that they use too many, or take too long. It is counted, not timed: whether a macro runs
  must not depend on how busy the computer is. `VbaReading` reads each procedure once, however many call it. A new moment needs a place in the question
  (`WorkbookViewModel.StartsText`) and in `VbaMoreFenceTests.OnlyWhatWasAgreedToEverRuns`.
- **The agreement is for one opening of the file** (`WorkbookViewModel.Agreed`), and is written down nowhere. It holds for the texts that were asked about (`VbaSelfStarts.Digest`). Before it `Editor.WhenTold` is null, and a macro the
  user starts is compiled without listeners: there is no way an event could be raised. Nobody is asked when a file is opened; the bar above the sheet offers it.
- **Which edits count** was measured in Excel and stands in `Editor.HowTold`, by the name of the step: a new kind of step tells nothing until it is put there. Clearing counts where nothing was, typing the same again does, sorting, merging,
  looks, notes, undoing and whatever is in a group of steps (recordings, macros, several sheets together) do not. A pivot table tells all of itself, as it is afterwards.
- **Who waits for whom.** `SettleAsync` runs them with the priority of a normal message, so before the next key; for a second (`ShellViewModel.Waiting`) nothing is shown and no key is lost, then there is a notice with a button to
  stop. Saving, closing and printing wait for it and then go on by themselves (`ShellViewModel.SettledAsync`). An edit (`WorkbookViewModel.Do`) comes after it as well, for the macro has to find the cells where they were: a quick one is
  through at once, otherwise the command is put off and begun anew (`ShellViewModel.PutOff`). `EndEditing` only ends the typing: when Windows is shut down there is no time for more. Undoing right after an entry drops what it would
  have started.
- **One edit is one `Series`,** however many cells it has changed and macros it starts (up to a thousand after "replace all"): one step to undo (`History.Join`), one notice, taken back as a whole when one of them cannot go on
  (`History.TakeBack`), also in other workbooks. What the user has entered is a step of its own and always stays.
- With the form of a table in front they run as well; `RecordSession.Follow` finds the record again when a macro has moved it, and says so when it is gone.
- Inside a macro `VbaRunner.Changed` raises the event right after the statement, the sheet first, then the workbook, on the stack of the runner (`Perform`), so time, steps and "Cancel" hold for it as well. **Changes that set off one another
  end after 60 levels** (`macro.vba.again`); two such macros made Excel itself break down.
- `VbaMemory` keeps the variables of the modules from one macro to the next while the agreement lasts, as Excel does; only values (numbers, texts, lists, the author's own types). For a cell, a sheet or another thing it remembers that there was one (`VbaForgotten`), and reading it
  stops the macro instead of taking it for `Nothing`; putting something else into it is all right. `EnableEvents = False` stays, too, and the user is told.

### Other workbooks

- `Workbooks("name")` and `Windows("name")` are the only ways (`VbaRunner.BookNamed`): no number, no `Count`, no `For Each`, no path. For a name that is not its own the runner stops with a `VbaWish`, and somebody has to answer with `Give`
  (for reading, or for changing as well) or `HasNone` (error 9). `WorkbookViewModel.LendAsync` asks the user, by the name of the workbook, once as long as both are open. **Who has agreed to the macros of one file has not given away what is
  open beside it.** When no such workbook is open nobody is asked, and the macro only learns what the user lets it.
- `VbaBook` is a workbook a macro has: its editor, its place, whether it may be changed. Every thing knows its workbook (`VbaObject.On`), and `Enter`/`Leave` make that the one that is worked with (`Hand`) for one member. What belongs to no workbook
  works with the one in front.
- What was lent stays with the macros of one `Series` and is given back when that is over, whatever has ended it (`GiveBack`).
- For reading only means `Editor.IsOnlyRead`: `Editor.Do`, through which every edit goes, refuses. Each workbook has a group of its own history, so each gets one step; whatever ends the macro takes back all of them (`CancelGroups`).
- Formulas never point from one to the other. Copying takes values, looks and formulas that mean the same there; a formula that names a sheet, a name or a table stops the macro (`macro.vba.across`), where Excel would link the files. Cutting
  across is not supported.
- The macros of the other workbook do not start; the user is told so. Its window is covered meanwhile (`LentCover`), and the macro can be stopped from there. Whoever is typing there is waited for
  (`IsInUse`), and while a file is being chosen (`ShellHost.IsPicking`) or something else is going on there, the macro does not get it. Nothing is written into a file while a macro has the workbook.
- Tests: `VbaStartTests`, `ToldTests`, `VbaBookTests`, parts }, ), ( and [ of the window test.

### Copying in macros

What ends copying in Excel was measured, statement by statement (`last-copy-*` in `macros-by-excel.zip`), and `VbaRunner.ForgetClip` is called for exactly that: clearing, sorting, merging, filling, grouping, other looks but not colours,
calculating, page settings. Writing into cells does not. `Insert` puts copied cells in between only once, and not after they were pasted (`_canBePutIn`); in the middle of what was copied it is error 1004, before anything has moved.

### Charts, shapes, pivot tables and paper in macros

- They go through the same edits as the panels (`Editor.EditChart`, `SetTraits`, `AddPivot`, `ChangePivot`, `SetPage`…), so files, undoing and protection are the same. `VbaDrawn` finds its drawing by its number in the file each time, in a group as well (`InGroups`): so a variable goes on meaning its shape when that is grouped and ungrouped, as in Excel.
- **A pivot table is put together piece by piece in Excel**, and shows its fields before it has a value. Here there is only a plan until then (`VbaPivot.IsWaiting`), whose list and place move with the cells; one that is still waiting at the end stops the macro (`macro.vba.pivotEmpty`).
  Excel arranges what it remembers of a list; here the list is read again, so a list that has changed since stops the macro as well (`macro.vba.pivotOld`) until it is refreshed.
- Not known, and said so: charts with depth, `ChartStyle`, the newer charts in `AddChart2`, reading a limit an axis has chosen itself, `Duplicate`, shadows and depth of shapes, SmartArt, changing a shape while it is in a group, `ConnectionSiteCount` (a name `VbaMoreFenceTests` does not let in), `CalculatedFields.Add`, anything with a picture out of a file, printing and exporting.
- Measured with Excel like the rest: "charts-*", "shapes-*", "pivots-*", "pages-*" and "events-*" in `macros-by-excel.zip`. Different on purpose, or not worth more: which rows and columns `SetSourceData` takes for headings is seen from what is in them, a
  margin below zero is refused, a line chart without series says 4.

### Windows at work

- **Who does what.** `VbaForm` is the look out of the file and never changes. `LiveForm` with its `LiveControl`s is a window a macro has loaded: how everything is just
  now. `VbaWidget` is a control as a thing of the macros, `VbaClasses.Forms` holds what it has, `VbaRunner.Forms` what happens and in which order. None of
  them knows how a window is shown. `Matrix.Sheets.UI/Writing/FormStage` is the window as the user sees it, `FormBody` the controls on it, `FormParts.xaml` their looks.
- **A window is a class** with a thing of its own (`VbaUserClass.Window`, `VbaInstance.Window`): `Vevo.Show` takes the standing one, `New Vevo` makes another. Procedures like
  `ok_Click` are found when the macro is compiled (`VbaUserClass.Told`); one for something that is not told here, or that takes something else than Excel gives, keeps the macro
  from starting (`VbaFormEvents`).
- **What goes on in steps.** Between two statements a window may have to tell several procedures one after the other, and each of them may change what comes next. So such a thing is
  written as an iterator that hands over whom to tell (`IEnumerable<Told>`), and `Perform` puts it on the stack `_acts` with the depth of the frames it belongs to. `Ready` is asked before every
  instruction: it goes on with what is on top, then with the statement `Show` waits in (`_waits`), and says `IsListening` when it is up to the user.
- **The user** does something with `Press`, `Write`, `Choose`, `Step`, `Enter`, `Escape`, `Close`… Each says whether it was the right moment (`Say`); nothing else
  comes in from outside. `FormStage.Act` does it, lets the runner work for a moment, and only then looks at what is different (`LiveControl.Version`), so that what is seen is always what the
  macro has.
- **Somebody may type faster than a macro works.** What takes longer than a moment (`FormStage.Patience`) goes on in slices, and keys pressed meanwhile are kept (`_later`) and come to the
  macro afterwards, in their order. The same press again (Enter, Esc) is only one, a press of the mouse does not count, and what is typed after that is dropped, for it was meant for
  another place. A question of the macro ends it, too. A macro with `DoEvents` is asked in its pauses only (`HasPaused`), so there a press of a button waits as well (`PressOn`): "Cancel" beside a
  long piece of work must not depend on the right moment.
- **A macro that takes long over a key** (`KeyDown`, `KeyPress`) has the last word all the same: `Decide` puts what comes of the key in front of everything typed after it, and `Repeat` waits until it is known.
- **Every turn of the user is a step of the history** (`Rest`), and gets the limits of steps and time anew: a window may be open for hours. What is held in memory counts from the start of the macro (`NextGuard`). What fails or is stopped later takes back
  only the turn it was in (`HasKept`, `HasJustKept`), and the user is told so before the first start (`VbaForm_Ask`) and at the end.
- **Measured, not read somewhere.** `excel.sh host` puts Excel's own controls (FM20.DLL) into a window nobody sees and uses them: no Excel, no macro. `measured.txt` beside it
  is what came out, and `VbaWindowTests` expects the same. Surprises: somebody in a frame hears nothing when the keyboard leaves the frame, and is told late that its change counts; a box that is ticked
  counts at once, with `BeforeUpdate` and `AfterUpdate` behind `Click`; `True` becomes "-1" in a list; `Value` is written as in America in every language; numbers in a list that was
  given as an array are never found.
- **Measured in Excel itself**, with macros that use windows of their own (tool `forms-run`, sample `windows-by-excel.txt`, `WindowsSpeakInTheOrderOfExcel`): the first `Enter` comes before `Activate`.
  `Activate` waits until the windows have a turn (`TakesTurn`: `DoEvents`, or before it is up to the user), so a window that is shown without waiting hears it behind the next statements, and one that
  comes to the front again behind the procedure that has opened the other. `Unload` tells `QueryClose`, what counts from now on, `Exit` and `Terminate` at once, also in the middle of `Unload Me`.
  A control hears `Change` before the next statement when its cell was changed, the one bound last first (`Following`). What a macro puts into a control gets into its cell only with the
  next turn (`StoreLater`), and before anybody is asked with `BeforeUpdate`.
- **Refused:** a window that is asked for something after its end. Excel itself breaks down there.
- **Different on purpose:** a word in a box is not completed again after letters were deleted; words and pictures with a macro can be reached with Tab, after everything else; Enter
  in a list with a macro for a double click means one, when there is no button for Enter; the window can be made larger and always stopped (F6 leads to its buttons, Esc stops while the
  macro is at work).
- **`ICover`**: the shell shows whatever lies in `ShellViewModel.Cover` over the document and under its questions. While it is there no command of the document can be used, and closing the window of the
  program stops the macro first.
- The fence is the same. `Controls.Add` only knows the names of the ordinary controls, a picture can only come from another one on a window, and what is typed into a box bound to a cell is looked at like
  everything a macro writes. The look counts for the permission, too (`VbaForm.Mark` in `Digest`): a button with other words on it is another macro.
- Tests: `VbaWindowTests` (orders and values), `VbaWindowFenceTests` (ways out, odd values for every member, a user who does anything with procedures that do anything; `MATRIX_LONG=seeds x rounds`),
  `VbaWindowStrainTests` (endless work), part 4 of the window test. A new kind of control needs a place in all of them.

## Printing and PDF

- `PageSettings` (`Matrix.Sheets/Editing/Editor.Page.cs`) is everything the file says about printing a sheet, read and written in one place; `PageBreaks` are the breaks set
  by hand. `HeaderCode` turns Excel's signs ("&C&P / &N") into pieces and into words for people ("[Page] / [Pages]"), and back. Several print areas, and rows and columns
  repeated together, are a union without brackets: only `DefinedName.From` allows that. `PaperParts` reads what only paper needs from the old drawings: notes that are always shown,
  and pictures of the header.
- `Printing/SheetPages` divides one sheet into pages and draws them with `PaneDrawer`; `BookPages` puts sheets one after the other and counts through. The rules are measured
  with Excel, not taken from a description: a break set by hand does not count in a direction that is fitted to a number of pages; the scale is a whole percent; "first" is
  the first page of all that is printed, "even" goes by the place, not by the number; the header is written in the font of the workbook.
- **Pages end where Excel ends them** (`PaperRatio`): on paper a column is as many digits wide as the file says, in digits of a 600 dpi printer (47 dots for Calibri 11), and
  the usual row is the line of the font there and 8 dots; the other rows follow in the same proportion. With `TextMaker.Fine` above 1 the measures of `Metrics` are those of paper.
  Tried with 27 fonts and sizes and 70 workbooks: cells lie at most about a point from where Excel puts them (a few fonts, such as Segoe UI, up to one row on a page).
- `Matrix.Shell/Pdf` writes PDF files without a library. `PdfCanvas` walks through what WPF has drawn (`VisualTreeHelper.GetDrawing`), so the preview, the paper and the PDF are the
  same drawing. Text goes in as text: `GlyphTypeface.ComputeSubset` gives the letters that are used, under their old numbers, and `ToUnicode` says what they mean. A font that
  must not be taken along, or that is of the other kind (CFF), is drawn as shapes. Photographs go in as they are, without what the camera wrote into them. What the format has no
  word for (`Picture`) goes in as a picture. A document is written page by page into a `NewFile`, which gets its name only when it is complete.
- `IPrinting` sends the pages to a printer, each with the ticket of its own paper; in test mode they go into an XPS file the same way.
- **Blank pages at the end** are left out as in Excel (`SheetPages.LeaveOutBlankEnd`), in the order of printing, when neither a print area nor titles say otherwise; hidden rows and columns at the end count for nothing. Different on
  purpose: here they are left out as well when the sheet is fitted to pages, or notes stand at the end, and white cells do not count as something to see. Measured with 73 workbooks (`excel/ends`, outside this repository).
- The window test (part `5`) lets Windows draw the PDF and lays it over the printed page. `MATRIX_PRINT=<folder>` with part `0` makes PDFs of all workbooks of a folder.

## Clipboard

- `IClipboard` gives and takes text, HTML and a picture; tests use `TestClipboard` and never touch the real one. What would lie
  on the real one is made and read by static methods of `WindowsClipboard`, which can be tested without it.
- `ClipboardHtml` is the envelope of Windows (byte offsets), `HtmlTable` reads and writes the table. The reader has a tokenizer of
  its own with limits; it knows texts, numbers and simple formats only. A text is never taken for a formula.
- A chart or shape that was copied or cut is followed as long as it is there (`FollowShared`): it is pasted as it is by then. Once it is deleted, only a copy is left, which takes nothing away.
- Order when pasting: what was copied here, then HTML with a table, then plain text, then a picture.

- `PasteHow` is everything that can be said about pasting: what (`PasteWhat`), a sum with what is there (`PasteSum`), empty cells left out, turned over, as links. `LookFor` says which look a cell gets.
  `PasteSums` makes a number of two numbers and a formula of anything with a formula, "=(B1*2)+5"; texts, TRUE and errors that were typed leave alone what is there. Measured like the lists.
- A single cell pasted into many of a filtered list only gets into the rows that can be seen; `OverHidden` is for `PasteSpecial` of macros, which does it differently in Excel.
- Cut cells can only be moved as a whole (`IsSpecial` is refused). Dragging the frame of the selection (`Zone.Frame`, `Drag.Move` in `SheetGrid.Input`) is a cut or a copy without the clipboard
  (`WorkbookViewModel.MoveCellsAsync`); a press there without a movement counts as one on the cell.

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

## Old workbooks (xls)

- `Files/Old` reads what Excel 97 to 2003 wrote (BIFF8, MS-XLS), and nothing writes it. **It makes the parts of a new workbook in memory, and
  `XlsxReader` reads those.** So there is one model, everything works as with an xlsx, and what is saved is what has been seen. Whatever is
  written there has to be something Excel takes: the validator does not see all of it (see "Tried with Excel itself").
- `OldWorkbook` is the way in: `IsOne` goes by the content, not by the name of the file; `Convert` puts the package together (theme, names, other
  workbooks, macros, properties). `SheetsModule.Load` asks it first.
- `RecordReader` goes through the records. What does not fit into one goes on in CONTINUE records, which it joins; a text that goes on there says
  anew how wide its letters are. It never reads outside of the stream; a record that is too short ends in `ShortRecordException`, and the
  rest of the file is read all the same ("damaged" is listed).
- `OldBook` has what stands before the sheets, `OldSheet` one sheet (cells and settings, `.Rules`: colouring, input rules, filters, tables, `.Objects`:
  notes, links, pictures), `OldLooks` makes the styles, `OldPictures` unpacks the pictures.
- `OldFormula` turns the tokens of a formula into its text; `OldFunctions` has the numbers of the functions. References to the end of the old,
  smaller sheet (65,536 rows, 256 columns) become whole columns and rows, as Excel makes them. What cannot be said (null) leaves the last
  result in the cell and is counted (`Workbook.LostFormulas`). Functions of the old add-in stand there by the name they had in the language of
  that Excel: `AddInName` knows English and Hungarian.
- Excel 2007 and later write exact colours, more rules and tables into records of their own beside the old ones. The colours count only as long as a sum
  over all formats fits (`OldLook.Sum`): an older program may have changed the file since.
- **`Workbook.Lost` names what does not come along** (keys `Old_…`): the notice above the sheet and the question before the first saving list it. A new kind of
  record that is passed over has to `Lose` something, unless nobody would miss it.
- A drawing longer than a record goes on in CONTINUE records behind the objects and texts between its parts (`MoreOfDrawing`). Names that are cells on the larger new sheet (`TAX2010`) get a "_" in front, as in
  Excel (`OldBook.Rename`). Sheets that lie over each other in the stream are a trap (`HaveRead`).
- Macros: the folder `_VBA_PROJECT_CUR` becomes a compound file of its own, `vbaProject.bin`, with the same streams.
- `OldLock` (Common) opens encrypted ones: RC4 with the cryptography of Windows, the RC4 of Excel 97, and the oldest kind (XOR). `ProtectedFile` hides the
  difference. Excel also encrypts a workbook whose *structure* is protected, with the password everybody knows.
- `OldSample` (tests) writes such files record by record. With `MATRIX_EXCEL` set, `ExcelFilesTests.OldWorkbooksGoIntoNewOnes` converts those Excel has made, and they are
  held against Excel's own conversion.

## Binary workbooks (xlsb)

- `Files/Binary` reads them (BIFF12, MS-XLSB), and nothing writes them. The file is the same package as that of an xlsx, but its sheets, styles, texts, tables, notes and pivot
  tables are lists of records. As with old workbooks, **each of these parts becomes the one of an xlsx in memory, and `XlsxReader` reads that**; charts, pictures, macros and all other
  XML parts are taken as they are. The records follow the elements of an xlsx nearly one to one, so the numbers of styles, texts and relationships stay the same.
- `BinaryWorkbook` is the way in (`XlsxReader.Read` hands a package over whose main part is binary). `Conversion` first chooses the parts that are taken along, then converts what others
  depend on (styles, texts, names of tables, other workbooks, pivot tables), then the rest, and at last puts the new package together. A part that is dropped is dropped before
  anything can point to it: `Leads` answers whether a relationship still leads somewhere. Tables are converted before the sheets for the same reason.
- `BinaryPart` goes through the records of a part. `BinaryBook` has what the workbook says about itself and what the numbers in formulas stand for, `BinaryLooks` the styles, `BinarySheet`
  one sheet (cells, written while they are read; `.Settings`; `.Rules`), `BinaryFilters` filters and sorting wherever they stand, `BinaryTables` the small parts, `BinaryPivots` pivot tables.
- Formulas have the same tokens as those of old workbooks, with more room for rows, columns and numbers: `OldFormula` reads both (`isBinary`).
- **A pivot table with anything unknown in it is left out as a whole** (`UnknownPivotException`), with its slicers and their frames in the drawing; its cells stay. Elsewhere an unknown record is
  passed over and `Lost` names it ("newer").
- Whatever number comes from the file is checked before it is written: a style, a text or a field that is not there makes Excel refuse the whole file. The test with damaged files
  (`DamagedOnesOpenOrSayWhyNot`; `MATRIX_LONG=<seed>x<rounds>` for a longer one) found most of these places.
- Lengths and orders that the description of the format does not tell clearly were taken from what Excel writes. `BinarySample` (tests) writes such files record by record. With `MATRIX_EXCEL`
  set, `ExcelFilesTests.BinaryWorkbooksGoIntoNewOnes` converts those Excel has made; they are held against Excel's own conversion, element by element and by what Excel sees in them.

## Files of other programs (web pages, XML, OpenDocument, texts called xls)

- `ForeignFile.Open` is the way in for every file: **what is in it counts, not its name**. `SheetsModule.Load` only says whether the name is that of a text file; then only what is certainly something else
  is taken for that. `Workbook.Source` keeps what it was; `IsOld` means that such a file is never written. When a file of the user is called .xlsx and is something else, `ConcernsAbout` asks before it is written over.
- **Nothing is fetched and no other file is opened**, whatever a file names: XML goes through `OoxmlPackage.Reader` (no document type, no resolver), a page is only taken apart as text, a picture of a document has to lie in the file
  (`OpenReading.Picture`). Links are taken over only when they lead to the web or to a mail address, and are only opened after a question. `ForeignTests.NothingIsFetchedFromAnywhere` has somebody listen at the address these files name.
- `NewBook`, `NewSheet` and `NewLooks` put the parts of a new workbook together; the readers of OpenDocument and XML hand them cells, looks and settings, and `XlsxReader` opens the result, as with old workbooks. The limits are
  here: cells in all and cells that are only said to be repeated (a row a million times in a few letters), letters of formulas, sheets, styles. `NewBook.Formula` is the only way for a formula: it lets nothing through that Excel could
  not read, that leads to another workbook, or that has a function only the other program knows. `NewSheet.Fitting` keeps array formulas apart, and `Apart` merged cells; both go through the sheet from the top with `Lanes`, so that hundreds of thousands of areas cost no more than looking at each once. What is left out is counted, and its last result stays.
- `SpreadsheetXml` reads the XML workbooks of Excel 2003, row by row. References are written by numbers there (`VbaFormulas.Plain`).
- `OpenDocument` reads ods, and fods as a single file: once for the names of the sheets and what stands beside them, once for the rows. `OpenStyles` has the looks (one behind another) and turns number formats into codes, `OpenFormula` turns
  OpenFormula into the way of Excel, `OpenSheet` reads a sheet. The colouring rules of LibreOffice (`calcext`) win over those that hang on the styles of cells, which say the same for others. LibreOffice cannot be
  tried here; its files are written by hand in the tests, after its documentation.
- `WebPage` reads pages through `HtmlTable.ReadFile` and archives (`Mime`), and hands them to `TextImport`, which asks and guesses the same as for a text file: a page is one whose columns are given. Tables that stand in cells of others
  are taken out of them (`HtmlTable.LayOut`): such an outer table only makes the layout of the page. `Dressed` puts the look and the exact number of a cell over what was read of its text. The clipboard goes on using `HtmlTable.Read`.
- `ForeignExcelTests` hold nine files Excel has saved in these formats against what it sees in them itself. With `MATRIX_EXCEL` set, `ExcelFilesTests.ForeignFilesGoIntoNewOnes` converts a folder of them. Longer runs with damaged files:
  `MATRIX_LONG=<seed>x<rounds>` with `ForeignTests.Damaged…`.

## Files with a password

- `ProtectedFile` (Common) is MS-OFFCRYPTO: reading "agile" (Office 2010 and later) and "standard" (Office 2007), writing what Office writes
  today (AES-256, SHA-512, 100 000 rounds). `CompoundWriter` makes the container around it, `CompoundFile` reads it. The modules
  know nothing of all this: `ShellViewModel` unlocks the bytes before `IDocumentModule.Load` and locks them after `IDocument.Write` and
  `Verify`. `FileType.CanProtect` says which kinds of files can have a password.
- **Nothing gets onto the disk open.** Recovery copies are locked with `_password`, or with `_passwordOnDisk` as long as the file still has
  one though the user has taken it away; setting a password removes the open copy at once. `SafeFile.KeepOriginal` locks an open
  original when the new file is locked. Whatever writes a document in a new way has to ask for the password as well.
- **The password is held in memory only.** It is no part of a record (those write out what they hold), a message, an exception or a log;
  part z of the window test looks for it in every file the program has written.
- What is written is unlocked again and compared before the old file is replaced.
- A file can ask for up to ten million rounds: `IsSlow` shows a button to stop it. More are refused, and so is every number that does not
  fit the file. `VelvetSweatshop` is what Office uses when nobody has chosen a password; such files open without a question.
- `SecretField` is the field for passwords (dots or letters, and a warning about Caps Lock).

## Tried with Excel itself

The tests never start Excel. With `MATRIX_EXCEL=<folder>` set, `ExcelFiles` opens and saves the workbooks Excel has made (`made`, `locked`), and
`PreservationTests.AssertValid` puts every file a test has written into `written`; a script outside of this repository lets Excel open them all and
compares what it sees. What Excel would have to repair, the validator of the Open XML SDK often lets pass:

- an error other than `#N/A` among the numbers of a chart (`ChartCache`);
- the filter of a sheet over a table (`Editor.ToggleFilter`, `ResizeTable`);
- a plain number, date or TRUE in the row of totals of a table, where only words and formulas may stand (`Editor.KeepTotals` makes `=12` of it);
- `#SPILL!` and the other newer errors in the data of a pivot table (`PivotData.Known`);
- the name of a slicer called differently, or gone (`Editor.IsOfSlicer`);
- numbers beside dates in one column of a pivot table's data, when both are described (`PivotWriter`; `PivotTests.MixedColumnsAreDescribedAsExcelDescribesThem` has Excel's own words);
- a shape described as a line, or a line as a shape, and the preset `lineInv` (`ShapeKinds`);
- **a number format it does not take** (`0 kg`, a fifth part, digits beside a date): `FormatRules` holds the rules, found by trying 13,000 codes. `Editor.SetStyle` lets no other one through, what the user types gets
  quotation marks round its words first (`FromUser`), and a file an earlier version has saved with one is put right when it is read (`IsDamaged`, `Healed`). A format from anywhere else has to pass there, too;
- a name or a sheet that looks like a reference of the other style (`C3PO`, `R2D2`): names like that are refused, sheets stand in apostrophes (`Printer.NeedsQuotes`);
- formulas that can be read but break a rule of Excel: **`ExcelRules` holds them all**, found by asking Excel about every function with every kind of
  argument. `Typed.Read` asks it, so everything that is typed goes through it, macros too.

`ExcelFunctionTests` holds more than 600 results Excel has given for formulas at the edges (odd arguments, too large ones, texts among numbers); `Samples/functions-by-excel.txt` has them, and a script outside of
this repository asks for more. Different on purpose: in Hungarian "1.5" is a number and not 5 January, and a few impossibly large arguments give a result instead of an error.

A crash of Excel in these trials says little by itself: it breaks down at random with files of its own, too, when it is driven quickly. Try such a file many times, and
one of Excel's beside it.

## Looks

`Appearance` puts colours, text size, weight and symbol size among the program's own resources. A view that uses
`Styles.xaml` gets its own copy of everything in it, and a nearer copy wins: a value the settings change must therefore
never be defined there.

## Tests

- `dotnet test Matrix.slnx`: formulas (with results computed independently), formats, editing, random edits against a
  simple model, damaged packages, preservation compared with the Open XML SDK validator.
- Window test: `Matrix.exe --data-dir <empty folder> --ui-test [--part a]` drives the real window with generated
  files (parts a to v, x to z, 1 to 9, +, @, =, !, %, _, ~, #, `,`, ^, ;, -, {, &, }, ), (, [, ], L, P, Q, R and W, side by side if wanted; a large letter with a number is one piece of it; d measures speed and runs alone; w needs a file of a million rows), writes `report.txt` and pictures into `<folder>\ui-test`. It never takes the focus
  (`MATRIX_NO_ACTIVATE=1`) and touches nothing outside that folder. Its windows must not be on the screen of somebody who is working: started on the ordinary desktop it ends at once with 3 and says why, before any window is there
  (`TestDesktop`); it has to be started on a desktop of its own, or with `MATRIX_SHOW=1` when somebody wants to watch.
  The first line of the report names the desktop; a window that is put away from outside is told of there as well, and comes back.
- **Press what the user presses.** A test that sets the property behind a list never sees what the list itself does: choosing another line in the panel of subtotals ended the whole program for four versions, and every test
  was content. Part P of the window test goes through the lists and menus with keys and clicks, and with a number as its piece (`MATRIX_UI_ONLY=<seed>`) it presses anything it finds, takes back every second step and compares
  the workbook, to the last part of the file. A setter that raises its own list again has to ask first whether anything has changed; one that takes its own list away waits until the click is over (`StyleRow.Chosen`).
- The long random test (`LongRunTests`, `LongRunMore`): `MATRIX_LONG=<seeds>x<steps>`, `MATRIX_LONG_STARTS=1` begins with old, binary and foreign files as well, `MATRIX_LONG_MOVES=1` plays recordings on other sheets and from
  other cells, `MATRIX_LONG_KEEP=<folder>` keeps every file that is saved on the way, for Excel to open.
- `tools/check_strings.py`, `tools/check_project.py`: texts and promises.
- `tools/build-release.ps1` makes a release only of what is committed; `-Trial` makes a package to try out of the files as they are.
