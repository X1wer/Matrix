# Mátrix – a spreadsheet program for Windows

[Magyar változat](README.md)

A spreadsheet with large buttons and adjustable text, without installation. It opens, edits and saves Excel files (xlsx,
xlsm) and does not need Microsoft Office. In Hungarian and English.

> **Download:** on the [releases page](https://github.com/X1wer/Matrix/releases/latest)
> (`Matrix-<version>-Windows-x64-portable.zip`, with its checksum in the `SHA256SUMS` file). After unpacking, `Matrix.exe`
> starts without installation.
>
> **State: 0.3.** Tried with Excel 2024: its files opened and saved here, those made here opened there. Older versions of Excel have not
> been tried, so keep a copy of files that matter (the program puts one aside by itself before it overwrites a file for the first
> time).

## What it does

- **Files:** opens and saves xlsx, xlsm, xltx, xltm; csv, tsv, txt; opens the binary xlsb, the old xls (Excel 97–2003), the ods of LibreOffice, and the web pages, XML and text files banks hand out as "xls", and saves them as a new xlsx. Several windows, several sheets.
- **A password for a file:** it opens files with a password made by Excel, and saves them so that Excel opens them with the same
  password (AES-256). A password is set, changed and removed in the Menu. The program's own copies get the same password.
- **Cells:** typing in the cell or in the formula bar; font, size, colour, fill, borders, alignment, wrapping, rotation,
  merging; number formats (currency, date, percentage and so on); sizes of rows and columns, hiding.
- **Looks inside a cell:** a single word or letter of a text can be bold, coloured, struck through, above or below the line (m², H₂O).
  Ready-made cell styles with one press ("Good", "Bad", "Heading 1"), and styles of your own.
- **Check boxes in cells:** a list to tick off with a click or the space bar; formulas count with them as TRUE and FALSE.
- **Protection against changes by mistake:** you say which cells can be written into and what else can be done, the others stay locked. It can have a
  password; Excel understands it in the same way. It is no encryption: that is what the password of the file is for. The order and names of the
  sheets can be locked, too.
- **Formulas:** more than 400 functions, by their Hungarian and English names, offered and explained while typing; array
  formulas, references to other sheets; loans, bonds, treasury bills and depreciation, too, measured with Excel.
- **Where does this number come from?** Arrows and a list show what a cell is worked out from and what builds on it; for errors also where
  they arise and what they mean. A formula can be followed step by step.
- **Goal:** you say what the result should be, and the program finds what another number has to be for that.
- **Names** for cells, numbers and formulas; when one is renamed, every formula follows.
- **Ready-made ones:** a monthly budget, income and expenses, bills and due dates, an inventory and an address list wait on the
  start page. Their formulas are there; just fill them in.
- **Lists:** sorting, filter, find and replace, series filled by dragging, frozen headings. Filter by colour, by period (this month, last year) and by
  size (the largest 10), dates by years and months as well; sort by colour, in an order of your own, and columns, too.
- **Flash fill:** beside "John Smith" you type "Smith", press Ctrl+E, and the other rows get the last name as well. It shows how it has
  understood the example, and learns from a row you correct. The names of the family or the shops can become a fill list of your own.
- **Spelling (F7):** goes through the words of the sheet and of its shapes, with large buttons. It uses the dictionary of Windows; if there is none
  for a language, it says where one can be added. It downloads nothing itself.
- **Copying, moving:** cells can be pulled to another place with the mouse; when pasting, a number can be added to those that are there,
  multiply them, or follow the original as a link.
- **Totals with one click:** click into your list and press "Totals" on the Data tab: you see the sum, the average and the
  count, and how much there is in each category, month or year. It can be put on a new sheet as well, made of formulas.
- **Pivot tables:** click into your list and press "Pivot table" on the Insert tab. Choose what to group by (dates by week, month, quarter
  or year as well, numbers in ranges) and what to work out: sum, count, average, smallest or largest. Results can be shown as a percentage
  of everything, added up from line to line, against the one before or as a rank, and you can ask for the largest ones only. You see at
  once what it will look like, and it can be rearranged and filtered at any time; its groups fold with − and + buttons. It goes on a new
  sheet or beside the list. It is saved as a real pivot table. When the data has changed, a note at the top of the sheet says so, and one
  button refreshes it, with the new rows of the list.
- **Pivot tables that are there already:** those in files are shown with their colours. One whose every setting is understood can be
  refreshed and rearranged, those with calculated fields, groups by hand or by ranges, special filters, totals of other kinds or colours by
  value among them; for the others the program says why not, and keeps them unchanged.
- **Slicers and timelines:** large buttons beside a table or a pivot table: one click on "Market", and only the rows of the market are shown.
  For a pivot table there can be a row of months as well, on which a period is drawn with the mouse, and one slicer can filter several pivot
  tables. Those made in Excel work here, and those made here work in Excel.
- **Subtotals and groups:** a row with its total is put under every group, and the groups fold up and out with the − and + signs
  at the edge of the sheet. When the subtotals are removed, the rows of the list are left. Rows and columns can also be
  grouped by hand (Alt+Shift+→).
- **Repeated rows:** finds and frames the rows that are repeated, removes them, or makes a copy without them. You say which
  columns to look at.
- **Splitting text:** one column becomes several, for example a name becomes first name and surname. The result is shown
  beforehand, and what stands beside it is not overwritten.
- **Reading text files (csv, txt):** a bank statement, for example. The separator, accented letters, dates and numbers are
  recognised, and zeros in front are kept. If something is not right after all, it can be set column by column, and the sheet
  shows at once what comes of it.
- **Tables:** click into your list and press "Table" (Ctrl+T): it gets coloured stripes and filter buttons. Type below or
  beside it and it grows by itself; its formulas, colours and rules go into the new row, and totals that refer to it follow.
  A row of totals can be switched on, and you choose for each column what it shows: sum, average, count, largest, smallest.
  Eight looks in seven colours. New rows can be put in while everything beside the table stays where it is. Tables in Excel
  files look and work the same way.
- **A form for a table:** "Form" shows one row of the table as a page of its own in large letters: one person, one page. "Next" and
  "Previous" turn the pages, "New" gives an empty one, and "Delete" asks first. What you type gets into the table at once, and every
  step can be undone. There is a "Today" button beside dates and a list to choose from where the same things come back again;
  fields that are calculated are filled in by the program. Under "Set up" the fields can be put in another order, given other
  labels and lists, or hidden; the table itself does not change.
- **A search page:** type into a single field, and the whole table is searched: names, towns, numbers, dates. Accents and capitals do
  not matter, and there can be several words. What is found opens as a form.
- **Tables that belong together:** one customer, many invoices. With "Links" you say that the column "Customer" of the invoices chooses
  from the customers; mostly the program finds that out, and you only press the button. From then on the customer is chosen from a
  list and cannot be mistyped, and a customer with invoices cannot be deleted. When you change the code of a customer, it changes on
  the invoices, too. The form says whose code it is and opens that customer with one press; there you see the invoices, and can add
  a new one. For each column you can ask that it is always filled in, or that nothing is repeated. What is wrong already is framed.
- **Query:** "show those where the town is Pécs and the amount at least 1000". Conditions can be about the linked table as well. You
  see at once how many there are, and the result gets onto a new sheet.
- **Colour by rule:** the program colours what you ask for by itself, and follows when the cells change: "make red what is
  over 10,000", dates gone by, repeated values, the largest ones, colour scales, bars, icons, or a formula of your own. In
  three steps: where, when, and how it should look. Such rules in Excel files (conditional formatting) are shown as well.
- **Lists to choose from and input rules:** an arrow beside the cell opens a list (Alt+↓ too), which narrows while you type.
  Type the list in, or take it from cells of the sheet. You can also say what may be entered: a number, date, time, length of
  text or a formula of your own; for wrong data the program stops you, asks, or only tells you. "Mark wrong data" shows what
  does not fit. Such rules in Excel files (data validation) work as well.
- **Notes on cells:** Shift+F2, and you can write; there is nothing to save. A red triangle in the corner of the cell marks
  it, and the text appears when the mouse is over the cell. Conversations written in Excel (several comments on one cell) can
  be read and deleted.
- **Links:** a cell can lead to a web page, an e-mail address or another place in the workbook (Ctrl+K). Ctrl + click opens
  it. Before an address outside, the program always shows the whole address and asks; it never starts files or programs,
  whatever the workbook says.
- **Pictures:** from a file or the clipboard; drag them with the mouse and size them by their corners, or use the buttons of
  the panel "Pictures, shapes". They can have a description for screen readers.
- **Shapes, arrows, text boxes:** 40 kinds, with words on them; colour, letters, line and arrow heads can be set, they can be turned and
  mirrored, and laid in front of or behind each other. The end of an arrow is simply pulled to where it should point. Shapes made in Excel are
  shown as well, with passages of colour, shadows and groups; on paper and in a PDF as on the screen.
- **Making a chart:** click into a list and press "Chart" on the Insert tab (or Alt+F1). Three steps: what it shows, what it
  looks like, what it is called. Small pictures show every kind with your own numbers. Everything can be changed later: the
  kind, the title, the data, the colours, the legend, the titles and the limits of the axes.
- **Seventeen kinds of charts:** besides the usual ones waterfalls (what made a total larger and what made it smaller), histograms
  (how many there are of which size), bubbles, radars, and columns with a line, with numbers of its own on the right if needed.
- **Trend lines:** six kinds, which can go on into the future and tell their equation and how exact they are. They come out as in Excel.
- **Copying a chart:** Ctrl+C, Ctrl+X and Ctrl+V take it along as a chart in a workbook, and as a picture into a letter or a document; it
  can be saved as a PNG picture, too. When a sheet is copied, its charts come along and show the numbers of the copy.
- **Charts in files:** column, bar, line, area, pie, ring, scatter, bubble and radar charts, waterfalls and histograms are shown on the
  sheet and on paper, follow
  the cells, and can be changed in the same way. The magnifier (or a double click) fills the whole window with a chart, in
  large letters; point at a column, a point or a slice to see its exact value. They can be read on dark colours, too.
- **A small chart in a cell (sparkline):** a line, columns, or gains and losses, beside every row with one press of a button. Those in
  files are shown and can be changed, and they are on paper, too.
- **Clipboard:** tables come from Word, mail, web pages and other spreadsheets with their formats, and go there the same way.
  Only texts, numbers and simple formats are let in from outside: no formulas, links or programs.
- **Inserting and deleting cells:** not only whole rows or columns but some cells, too; the others move down, up or sideways,
  and formulas follow. If a table or a merged cell would fall apart, the program says so and does not do it.
- **Cutting and moving:** notes, links, colours and lists go along with their cells, and charts take their numbers from the
  new place.
- **Recording what you do:** what you often do in the same way has to be shown only once. On the Automate tab press "Record", do
  it, then press "End"; from then on one press repeats it. A recording is made of steps you can read ("Type: =SUM(C2:C4)",
  "Format: bold"); steps can be deleted and put in another order. It can run in the same place, on the sheet in front, or from
  the selected cell on, and when a list has become longer, it goes to its end. It can be stopped on the way; if a step cannot be
  done, nothing changes, and the program says which one it was. One undo takes all of it back.
- **Macros of your own:** what a recording cannot do can be written down in simple words, one command to a line:

  ```
  for i = 2 to LASTROW(C:C)
    if C{i} > 1000 then format A{i}:C{i} bold, yellow background
  end
  E1 = "Total"
  formula E2 = SUM(C:C)
  ```

  Hungarian and English words both work, and so does every function of the cells. The editor colours the text, marks a wrong
  line in red and tells what is wrong with it; the help has an example of every command that can be put in. "Try it" shows the
  result on the sheet, and one button takes all of it back. It can be stopped on the way; if it cannot go on, nothing changes.
- **A button on the sheet:** one click runs a recording or a macro. Both stay in the file, together with the button.
- **A look at the macros of Excel:** when a file has macros written for Excel (VBA), you can read them, search them and copy
  them. It also tells in plain words what they would do in Excel and what would start them; when it sees something suspicious, a
  red bar says so and shows the line. Windows made by the author of the macros (UserForm) are shown, too: a picture, a list of what
  is on it, and the macros that belong to it. Looking is always safe: none of them starts by itself.
- **Running the macros of Excel, each with your permission:** the common ones, which work within the workbook, run here too,
  from the list or with their button on the sheet. They read and write cells, put in formulas, format, sort, filter, add
  sheets, tell and ask things; they may have types and classes of their own. Before a macro runs for the first time you are
  asked whether it may; the permission can be taken back at any time. One undo takes back all it has done. Windows made by
  the author of the macro (UserForm) open, too, and can be used: boxes for text, buttons, boxes to tick, lists, frames,
  pages. They can be made larger, and work without a mouse and with a screen reader; what was done on them is undone step by
  step. If there is a single instruction in it that is not known here, or that would reach for files, programs or the
  internet, the macro does not even start, and you are told which line is the reason.
- **Printing** with preview: paper, orientation, margins, all columns on one page (or on as many as you like), headings on every
  page, page breaks, words of your own above and below, notes at the end; one sheet or the whole workbook. Pages end where
  they end in Excel.
- **PDF** with one button and without another program: the same as on paper, with text that can be searched.
- **Comfort:** text size 70–250%, text weight, symbol size; light, dark and neon colours; every step can be undone. For large
  letters the buttons and panels are arranged anew, so that some of the sheet stays in sight.
- **Without a mouse, too:** everything can be reached with the keyboard. F6 goes round the parts of the window (sheet, panel,
  buttons, address box, tabs of the sheets, the bar at the top), Tab and the arrow keys go about among the buttons, and Esc leads
  back. The menu of a cell: Shift+F10.
- **With a screen reader, too:** cells, buttons and panels tell their name, value and header, and whether there is a formula, a note,
  a list or a filter.
- **Help in the program (F1):** a manual that can be searched, with ten steps to begin with. The same on the web:
  [docs/MANUAL.md](docs/MANUAL.md).
- **Large files:** those with several hundred thousand rows open as well; with a million rows opening, sorting and saving can take
  half a minute or longer. The window does not stop meanwhile: it says in large letters what it is doing, and the "Cancel" button
  stops it and puts everything back as it was.

## How it looks after your files

- **What it does not know, it keeps.** Macros of Excel (to the byte), special pivot tables and charts: it cannot edit these yet, but they
  stay in the file, and it says so when such a file is opened.
- **A recording or macro of somebody else starts only after a question.** You can look at what it does first. Neither reaches
  anything but the open workbook: no files, no programs, no network. A macro that runs too long or asks for too much memory is
  stopped, and everything is taken back.
- **If something would be lost after all**, it says so before saving, and saves into a copy by default.
- **It checks itself before saving:** it reads back what it is about to write, and replaces the file only if every cell
  is the same. If saving is interrupted, the old file remains.
- **Recovery:** if the computer or the program stops, the next start offers the unsaved work.
- **A sum under a list does not get mixed into it:** when the list is sorted, filtered, or made a table or a chart, it stays in its place.
- No network connection, advertisements, tracking or account. Its settings: `%LOCALAPPDATA%\Matrix`. More about this:
  [privacy](docs/PRIVACY.md), [disclaimer](docs/DISCLAIMER.md).

## What it cannot do yet

- The rarer kinds of charts (surface, stock, funnel, map, treemap, box plot) are neither made nor changed; a label marks their
  place, on paper too. A chart in three dimensions is shown flat; error bars and the table below a chart are not shown, but stay in
  the file. Into another workbook a chart goes as a picture. The axes of a bubble chart may end a little elsewhere than in Excel:
  here every bubble is seen as a whole.
- In pivot tables it does not know merged labels, filters beside each other, nor those whose data does not come
  from the file; such a pivot table is shown and kept, but not refreshed. It makes no new calculated fields, groups by hand or totals of
  another kind: those made in Excel are refreshed.
- It does not edit the macros of Excel, and runs only the common part of them: no charts, pivot tables, other workbooks,
  saving or printing. Nor does it open a window with a control of another program (ActiveX) on it. Windows open empty with
  every run; Excel may keep what is in them from one run to the next. What would start by itself in Excel (when the file
  is opened, when a cell is changed) does not start here, so the result may differ. What it says about macros is concluded
  from their text: it can be wrong, and does not replace a virus scanner. Excel, in turn, does not know the recordings and
  macros of this program: there a button is only a shape with a text.
- A macro in this program's own language makes no charts, pivot tables or pictures, and asks nothing while it runs; its messages
  are shown at the end.
- Inserting a picture, setting up a form, and whatever comes from another program or file, is left out of a recording; the program says so. A step
  of a recording can be deleted and moved, but not rewritten: record that step again. Buttons are not printed.
- On a protected sheet, cells that open with a password of their own stay locked here, and selecting locked cells cannot be forbidden. Turning
  on a protection with a password is left out of a recording. When you delete a cell style of your own, the cells keep their look (Excel makes them plain).
- Among the versions of Excel only Microsoft 365 shows a check box in a cell, older ones the word TRUE or FALSE; it has not been tried with Microsoft 365
  yet. Backgrounds with patterns or two colours are shown in one colour and not made, and the colours of a workbook (its theme) cannot be exchanged.
- It cannot add to conversations of Excel. Slicers stay behind when a sheet is copied.
- In the place of ten rare shapes (arrows in a circle or a swoosh, two gears, a funnel, some corners) stands a box with a caption. A filling with a pattern is
  shown in one colour; glow, reflection and depth are not shown. A line does not follow the shape it was fastened to in Excel; groups are neither made nor
  taken apart, and words inside a group cannot be changed.
- Spelling neither marks nor corrects words while you type, and does not look at notes. There is a dictionary only for languages Windows has one for.
- Flash fill looks for one rule for the whole column; where several rules would be needed, it fills only the rows that are alike.
- On paper a frame with a caption stands in the place of the rarer charts. A picture in a header is printed, but no new one is put
  there. A PDF has no password, and none of the marks for screen readers (headings, tables).
- There can be no subtotals between the rows of a table; use the totals or the row of totals there, or make it a plain list. While
  a filter hides rows of a list, no subtotals can be made and no repeated rows removed.
- No formulas can be typed on a form, and it cannot be printed. Only this program knows how a form is set up: that stays in the file,
  but Excel does not show it.
- Only this program knows the links between tables and the rules of their columns, too; in Excel the list to choose from works, but
  nothing keeps a row from being deleted. A column can refer to one table, by one column of it. A wrong code that is pasted or filled
  in is not refused but shown. Making a link is left out of a recording, a query is not.
- The result of a query does not follow later changes of the table: make a new one then.
- Text is split at a sign, not after a given number of letters.
- A filter by icons made in Excel is kept and applied, but no new one can be made. Dates open down to days in the list of the filter, not to hours.
- Beside a filtered list with hidden rows, cells can be inserted or deleted only in the full width of the list.
- Input rules check only what is typed; a wrong value that is pasted, filled in, or comes later from a formula stays in the
  cell, and "Mark wrong data" shows it.
- Among the colouring rules, it shows but does not edit colour scales, bars and icons with limits given by hand, and rules
  that stop the others; it can delete them and change their order.
- A whole table cannot be cut and moved elsewhere; a copy of one put elsewhere is a plain list. The header cannot be switched
  off, and the looks only resemble those of Excel: letters on yellow and grey are dark here, so that they can be read.
- It does not open xls files of Excel 95 or earlier, nor files protected by the rights management of a company.
- From an old xls (Excel 97–2003) charts, shapes, buttons laid on the sheet, pivot tables (but for their numbers), macro sheets and
  outside queries do not come along; the program lists what is left out. It never writes over the xls file: a new xlsx is made.
- From a binary file (xlsb) nearly everything comes along; custom views, macro sheets and pivot tables made from a cube or a data model
  (but for their numbers) are left out. These are listed as well, and the xlsb is never written over either.
- From an OpenDocument file (ods) charts, shapes, buttons, pivot tables (but for their numbers), macros, the password of the sheet protection, and
  formulas Excel does not know (but for their results) do not come along. It cannot save as ods. The samples were made with Excel and by hand; a real file
  of LibreOffice has not been tried yet.
- From a web page (htm, mht, or the "xls" of a bank) only the table comes along, no pictures and links, and of formulas the results. When Excel has saved
  several sheets as a web page (into a folder of their own), it does not open that: it goes to no other file. It does not know SYLK and DIF files.
- These functions are not recalculated; the result stored by Excel is shown:
  - complex numbers: `COMPLEX` and all that begin with `IM`; Bessel: `BESSELI`, `BESSELJ`, `BESSELK`, `BESSELY`;
  - forecasts: `FORECAST.ETS` with `.CONFINT`, `.SEASONALITY` and `.STAT`; summing up by formula: `GROUPBY`, `PIVOTBY`, `PERCENTOF`, `TRIMRANGE`;
  - cubes and data from outside: all that begin with `CUBE`, `RTD`, `WEBSERVICE`, `FILTERXML`, `FIELDVALUE`, `STOCKHISTORY`, `IMAGE`, `TRANSLATE`, `DETECTLANGUAGE`, `COPILOT`;
  - languages of the East and other rarities: `ASC`, `DBCS`, `PHONETIC`, `BAHTTEXT`, all that begin with `THAI` and `ROUNDBAHT`, `DATESTRING`, `NUMBERSTRING`, `USDOLLAR`, `INFO`.
- In Hungarian a full stop counts as a decimal sign, too, where a text becomes a number: `"1.5"+0` is 1.5 here and 5 January in a Hungarian Excel. With a
  few impossibly large numbers (`SIN(1E+10)`, `MOD(1E+17,7)`) Excel gives an error and Mátrix a result.
- Looking for a rate or a yield (`RATE`, `IRR`, `XIRR`, `YIELD`), Mátrix also finds one in cases where Excel gives up with an error. `COUPDAYS` counted in actual
  days (basis 1) can be 1 to 3 days off Excel's when the bond matures at the end of a month.
- The fonts are those of Windows. On another computer or printer lines may break differently than in Excel.

## Starting it

Unpack the ZIP and start `Matrix.exe`. 64-bit Windows 10 (2004) or later.

## For developers

Structure: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Changes: [CHANGELOG.md](CHANGELOG.md).

Licence: [GPL-3.0-or-later](LICENSE). Components used: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
Mátrix is an independent program, not a product of Microsoft; Excel is a trademark of Microsoft.
