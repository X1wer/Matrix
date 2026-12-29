<!-- SPDX-FileCopyrightText: 2026 Mátrix contributors -->
<!-- SPDX-License-Identifier: GPL-3.0-or-later -->

# The manual of Mátrix

[Magyar változat](MANUAL.hu.md)

## First steps

These ten steps are enough to make a small list of expenses. If something goes wrong, the **Undo** button in the bar at the top (Ctrl+Z) always brings the earlier state back.

1. **Start the program.** On the start page click the “New spreadsheet” button. If you would rather not begin with an empty sheet, choose one of the ready-made ones, such as “Monthly budget”.
2. **If the letters are small,** click the “Menu” button at the top left, then “Settings”, and under “Text size” press the “Larger” button as many times as you need. The “Back” button leads back to the spreadsheet.
3. **Click the top left cell,** A1. Type `What`, and press the Tab key. In the next cell type `Price`, and press Enter. The program goes to the beginning of the next row by itself.
4. **Type a few rows** in the same way: `Bread`, Tab, `3.20`, Enter; `Milk`, Tab, `1.45`, Enter; `Apples`, Tab, `2.10`, Enter.
5. **To correct something,** click the cell and type it again. To change only one letter, double-click it.
6. **Add up the numbers:** click the empty cell under the numbers, press the “Sum” button on the Home tab, then Enter. When you change a number later, the sum follows by itself.
7. **Make it nicer:** click in the middle of your list, and press the “Table” button on the Data tab: the list gets stripes, buttons appear in its header, and the sum stays under it. In the panel on the right you can choose another colour; Esc closes it.
8. **Sort it:** click the small arrow beside “Price”, and press the “Sort descending” button. The most expensive one comes to the top.
9. **Save it:** click the save button at the top (or Ctrl+S). The first time it asks for a name; the best place is the Documents folder.
10. **Print it** if you need to: Menu › “Print” (Ctrl+P). It shows first how it fits on the paper.

Next time you find it on the start page under “Recent files”, one click away.

## The parts of the screen

- **The bar at the top:** on the left the “Menu” (new spreadsheet, open, save as, print, password, help, settings), on the right undo, redo, save and help (the question mark).
- **Tabs:** Home, Insert, Formulas, Data, View, Automate. Each has other buttons under it. A click on the open tab folds the buttons away, which leaves more room for the sheet.
- **Address box and formula bar:** on the left stands which cell you are in (B3, for example), beside it what the cell holds. You can type into the address box where to go: `D200`, or the name of a named cell.
- **The sheet:** columns with letters, rows with numbers.
- **The panel on the right:** here the program asks when it needs to know more. Esc closes it.
- **The bottom row:** the tabs of the sheets, and the zoom. When you select several numbers, their sum, average and count are shown here at once.

If you do not recognise a button, point at it with the mouse: it tells what it does and which key does the same.

## Larger letters, colours, language

Under the “Menu” button, in the “Settings”:

- **Text size** between 70 and 250%. The whole program grows with it, and the buttons and panels find new places.
- **Text thickness** and **symbol size** can be set separately.
- **Colours:** light, dark, neon, or the same as in Windows.
- **Language:** Hungarian or English. The names of the functions change with it; the file does not.

When the letters are very large and the window is low, the formula bar and the buttons hide, so that more rows of the sheet can be seen. The formula bar appears by itself while you type, or when you press F5; the buttons with F6.

The sheet alone can be enlarged with the + and − buttons at the bottom right, or with Ctrl + the mouse wheel. That changes nothing on paper.

## Opening and saving

What can be opened: Excel workbooks (xlsx, xlsm, xltx, xltm, the binary xlsb, and the old xls, xlt), LibreOffice workbooks (ods, ots, fods), text files (csv, tsv, txt), and the table in a web page or an XML file (htm, html, mht, xml). You can also drop a file on the window.

- **Save** (Ctrl+S): into the same file. The program first reads back what it is about to write, and replaces the old file only when every cell agrees.
- **Save as** (F12): with a new name or in a new place, for example when you want to keep the original.
- **Keeping the original:** before the program first writes over a file, it puts a copy of it by. The “Folder of the kept copies” button in the Settings opens their folder.
- **If the computer stops,** the program offers at its next start what you had not saved. This is only a help: saving is what is safe.
- **What the program does not know** in an Excel file, it leaves in it unchanged. If something would be lost after all, it says so before saving.
- **An old Excel file** (xls, the format of Excel 97–2003): it opens and can be edited. Saving makes a new xlsx file of it, and the old one stays as it is. What cannot be taken along (charts, for example) is listed when the file is opened, and again before it is saved.
- **A binary Excel file** (xlsb): it works the same way. Nearly everything in it comes along, charts, pivot tables and macros too.
- **A LibreOffice workbook** (ods): this, too, is saved as a new xlsx file. Cells, formulas, formats, notes and the pictures in the file come along; charts, shapes, pivot tables and macros do not, and the program lists them.
- **A file from the bank:** often it is a web page or a text, and only its name is that of an Excel file (xls). The program opens it all the same, and says above the sheet what it is. When the dates or the amounts do not look right, “How to read it” lets you say for each column what they mean. The original file stays.
- **When there is no table in the file of the bank,** the program says so. Mostly your login had expired, and the bank handed out a message instead of the list: sign in and download it again.
- **Nothing is fetched from the internet** because of a file from elsewhere, and no other file is opened for it.

## A password for a file

When only you may open a file, or those you tell the password: “Menu”, “Set a password”. Type the password twice, and press “Set it and save”.

- **Nobody can give back a forgotten password.** Write it down, and keep it in a safe place. Without it the content of the file is lost for good.
- **A good password** is long, for example three or four words in a row. Capital and small letters matter. “Show what I type” makes the letters visible.
- **When the file is opened,** the program asks for the password, and saving protects the file with the same one. Excel asks for this password, too, and a file protected in Excel opens here as well.
- **Another password, or none:** in the same place, with “Change it and save” or “Remove the password and save”.
- **The copies of the program are protected, too:** unsaved work and the original that is put by get the same password.
- **What it does not protect:** earlier copies of the file without a password (in a mail, on a USB stick, or among the kept copies), and text files (csv, txt), for those cannot have one.

## Typing into cells

- **Enter** goes to the next row, **Tab** to the cell on the right. After going along with Tab, Enter goes to the beginning of the next row.
- **Esc:** you do not change it after all, the old content stays.
- **A new line inside the cell:** Alt+Enter.
- **The same into several cells:** select them, type it, and press Ctrl+Enter.
- **Dates:** `2026-12-24`, `24 Dec` or `Dec 24`. Today's date: Ctrl+, (comma). The time now: Ctrl+Shift+, (comma).
- **Numbers:** you can also type `$1200` or `15%`; it stays a number that can be counted with.
- **A leading zero, a phone number:** set the cell to the “Text” format first, or put an apostrophe before it: `'0612345678`.

**A series:** type the first one or two values (`January`, or `2` and `4`), select them, and pull the small square at the bottom right corner of the selection. Without a mouse: select the values together with the empty cells, and choose “Continue the series down” under the “Fill” button.

From a date you can also choose “Continue dates by working days”, “Continue dates by months” and “Continue dates by years” there: weekends are left out, and the last day of a month is followed by the last day of the next one.

**A list of your own:** when the same names always follow each other for you (the family, the shops, the shifts), enter them once: “Fill”, “Fill lists of your own…”. After that it is enough to type the first one, and to pull its corner down. It can be chosen for sorting, too.

**Flash fill:** from one example the program works out what you want. One column has names, such as `John Smith`. Type `Smith` beside it, into the empty column, and press Ctrl+E. The other rows get the last name as well. In this way a column gives first names, initials, `Dear John!`, the name in an e-mail address, the year of a date.

- “Flash fill step by step…” under the “Fill” button first shows how it has understood the example, and what would go into the first rows.
- If one is wrong, type over it and press the button again: it learns from that, too.
- It writes only into empty cells. Where it finds nothing that fits, it leaves the cell empty, and says how many such rows there are.
- The result is plain text, no formula: when you change the name later, the last name does not change with it.

## Selecting, copying, moving

- **Selecting:** pull the mouse over the cells, or Shift + arrows. A whole column: click its letter; a whole row: its number. Several separate parts: Ctrl + click.
- **Copy** Ctrl+C, **cut** Ctrl+X, **paste** Ctrl+V. Formulas adapt to their new place.
- **Only the values:** Ctrl+Shift+V, or the “Paste in another way” button (three dots) on the Home tab. Then the results of the formulas are taken over, not the formulas.
- **Paste in another way…** (under the three dots, or with the right button): with the widths of the columns, without borders, with rows and columns swapped; or so that the copied number is added to those that are there, subtracted from them, multiplies or divides them. Prices up by 10%: type `1.1` into an empty cell, copy it, select the prices, and choose “Multiply the numbers that are there”.
- Pasted **as a link**, the new cells follow the original: when something changes there, it changes here.
- **Only the looks:** the brush (“Copy the format to another place”).
- **Moving:** cut (Ctrl+X), then paste in the new place (Ctrl+V). Formulas that point here follow.
- **Moving with the mouse:** take hold of the frame of the selection (the pointer becomes an arrow in four directions), and pull the cells to their new place; with the Ctrl key they are copied. If there is something already, the program asks first. While pulling, Esc leaves everything where it is.

A table can also be pasted from Word, an e-mail or a web page, with its formatting.

## Looks

Select the cells, and choose on the Home tab: font, size, bold, italic, underlined, colour, background, borders, alignment, breaking into lines, merging.

**Number format:** currency, percent, date, thousands, decimals. This changes only how it looks; the number itself stays exact. More of it: Ctrl+1.

**A unit beside the number:** press Ctrl+1, choose the kind “Custom”, type `0 kg`, `0.0 m` or `0 people`, and press the button below. The cell still holds the number, so it can be worked with; the word is only written beside it.

**Letters inside a cell:** a single word of a text can be bold or red, and you can write m² or H₂O. Double-click the cell (or F2), select the letters, and choose their look on the Home tab. The same with larger letters: “Letters inside a cell…” under the button beside the underline. Letters that are struck through, “Above the line (x²)” and “Below the line (x₂)” are there, too. A number or a formula can only be formatted as a whole.

**Cell styles:** a ready-made look with one press, such as “Good”, “Bad”, “Heading 1” or “Total”. On the Home tab the button to the right of the field of the number format opens them (its hint says “Cell styles: a ready-made look with one press”), or the right button, “Cell styles…”. At the bottom of the panel you can make a style of your own from the look of the selected cell. When you change a style of your own, all cells with it change, too.

If a cell shows `####`, the number does not fit: double-click the right edge of the column's letter, and the column becomes wide enough.

## Rows, columns, sheets

- **Inserting and deleting:** right-click the number of the row or the letter of the column. Formulas follow the change.
- **Inserting a few cells:** right-click the cell, “Insert or delete cells”.
- **Width, height:** pull the line between the letters or the numbers. A double click fits it to the content.
- **Hiding:** under the “Size” button, or with a right click.
- **Freeze header** (View tab): while you scroll the list, you still see which column is which.
- **Sheets:** the + button at the bottom adds a new one. Double-click its name to rename it; right-click to copy, move, colour, hide or delete it.

## Two parts at once, full screen

**The beginning and the end of a list at once:** View tab, “Split window”. Choose “Top and bottom apart” or “Left and right apart”. The two parts of the window scroll on their own, but show the same sheet: what you write in one of them is in the other, too.

- **The dividing bar** can be dragged with the mouse when one part needs more room. The arrows on it move it as well.
- **Selecting across the two parts:** click the first cell in the upper part, then Shift + click the last one in the lower. That selects a thousand rows without scrolling.
- **The end of it:** the button “Make it one” on the dividing bar. Ctrl+Z takes it back, too.
- **Without a mouse:** F6 leads to the other part, and then to the buttons on the dividing bar.
- A frozen header and a split window do not go together: the newer one takes the place of the older.

**Full screen:** F11, or the “Full screen” button on the View tab. The sheet fills the whole screen. **To leave:** the Esc key, or the large button “Leave the full screen (Esc)” at the top left. Nothing changes in the workbook.

## Several sheets together

When twelve months stand on twelve sheets that look alike, you need not do everything twelve times. View tab, “Sheets together”: tick the sheets. What you write or set on one of them from then on happens in the same cell of the others, too.

- **You always see that they are together:** a bar above the sheet names them in large letters, says which cell changes on all of them, and what it holds on the others now. Their tabs get a tick.
- **When the others have something else there,** the program first shows what would be lost, and you decide: change all of them, only the one you see, or nothing.
- **The end of it:** the button “Only this sheet” in the bar, or Esc. It also ends when you click a sheet that is none of them.
- **Undo:** in a single step, on all of them.
- **Faster:** Ctrl + click on a tab takes that sheet in or out, Shift + click all of them up to there.
- **What is ready on one of them:** select it, and one of the buttons of the panel copies the selected cells to the other sheets.
- **Printing** puts these sheets on paper, or into the PDF, at once.
- **What works on one sheet only:** sorting, filters, tables, charts, notes, deleting a sheet. The program says so, and does nothing as long as the sheets are together.
- **A protected sheet** cannot be one of them.

## Adding up sheets

The numbers of twelve months on one sheet: Formulas tab, “Add up sheets”, then the button “Make the summary”. The program finds out by itself which sheets are meant, and shows the beginning of the result. If something is not right, change it below.

- **What belongs together:** either what stands in the same cell on every sheet, or what has the same labels, wherever it is. When the rows are not in the same order, the second one is right, and the program tells you when you have chosen the wrong one.
- **With a list like a diary** (day, kind, shop, amount) you can choose the column to go by: by kind or by shop.
- **What to work out:** the sum, the average, how many, the largest or the smallest.
- **Should it follow the sheets?** With formulas it does: change a number of a month, and the summary changes. With finished numbers it does not.
- **Where to:** onto a new sheet, or where you are. If something stands there already, you are asked first.
- **What does not count:** rows of totals, numbers that were entered as texts, and dates that got among the amounts. The program says in which cell it has found one.
- The sheets it is made of do not change.
- When a completely new label comes onto one of the sheets later, it has no row in the summary: make it anew.

## Formulas

A formula begins with an equals sign: `=B2*C2`. You can put a cell into it with a click as well.

| What would you like? | Type this |
|---|---|
| Sum | `=SUM(B2:B20)` |
| Average | `=AVERAGE(B2:B20)` |
| How many are filled in | `=COUNTA(A2:A20)` |
| If…, then… | `=IF(B2>1000,"a lot","fine")` |
| A sum with a condition | `=SUMIF(A2:A20,"Food",B2:B20)` |
| Looking something up in another list | `=VLOOKUP(A2,Prices!A2:B50,2,FALSE)` |
| How many days are left | `=C2-TODAY()` |
| The monthly payment of a loan (interest, months, sum) | `=PMT(7%/12,20*12,-10000000)` |

- While you type, the program offers functions and tells what comes next. All of them: Shift+F3, or the “Functions” button.
- If your Windows writes decimals with a comma, put a semicolon between the parts of a function instead of the comma.
- **A fixed cell:** if it has to point to the same cell after filling down, put dollar signs into it: `$E$1`. While typing, F4 does it.
- **Naming:** with the “Names” button on the Formulas tab you can give a cell or a number a name, and write that into the formula: `=B2*tax`.

Error signs: `#DIV/0!` – you divided by zero; `#VALUE!` – there is text somewhere instead of a number; `#REF!` – it refers to a cell that was deleted; `#NAME?` – a mistyped name; `#N/A` – the lookup found nothing like that; `#SPILL!` – the result needs more empty cells below or beside the formula. Where the error comes from is shown by the “Where from?” button.

**A pivot table from a single formula.** `=GROUPBY(A2:A20,C2:C20,SUM)` makes groups of the first column and writes the sum of their numbers beside each; the total stands at the bottom. `=PIVOTBY(A2:A20,B2:B20,C2:C20,SUM)` makes groups to the right as well. Write the name of the calculation without brackets: `SUM`, `AVERAGE`, `COUNT`. The result follows the list by itself, there is nothing to refresh. Leave room below and beside the formula, or you will see `#SPILL!`.

- Only the Excel of Microsoft 365 knows these two functions (and `PERCENTOF` and `TRIMRANGE`). When the file is used in an older Excel as well, better make a summary with the “Pivot table” button.
- **When it takes long:** with a long list the program goes on working on the formula, and you can call that off with “Cancel”. The formula stays where it is all the same. When you change a number of the list and the new result is not ready at once, the old one is still shown, with a mark in its corner. F9, or the “?” button of the mark, works it out.
- **When it was made in Excel:** where the program would lay out the result otherwise than Excel, the result of Excel stays, and a mark warns you when the data have changed since.

## Where does a number come from, and how much should it be?

These buttons are on the Formulas tab; the first two are in the right-click menu of the cell as well.

- **“Where from?”** shows which cells the selected one is worked out from, and what is worked out from it. There are arrows on the sheet, too. Press a line of the list to go there; the button at the top takes you back. If there is an error in the cell, it tells what it means and takes you to where it arises.
- **“Step by step”** works out the formula as you would on paper. The underlined part always comes next, and below it stands what it gives. The “Next step” button takes you on.
- **“Goal: what does it take to get this result?”** (under the “What if…” button) finds what a number has to be for the result you want. For example: how large a loan can be paid with 600 a month? You answer three questions: which result, how much it should be, which number may change. The number found gets into the cell only when you say so.
- A long search can be stopped, and it ends by itself after a minute at the latest. It then tells you the nearest number found so far.
- **“Names”** (Ctrl+F3) lists the names: what they stand for, and how many formulas use them. A cell, a number (the rate of a tax, for example) and a formula can all have one. When you rename one, every formula follows; before one is deleted that a formula uses, you are asked.
- On a protected sheet these panels say nothing of hidden formulas either.

## What if? Cases, tables, forecasts

These are on the Formulas tab as well, under the “What if…” button.

**Cases.** A case is a few numbers under a name, for example “careful plan” and “bold plan”. That way you need not type the numbers back and forth.

- **New case:** select the numbers that may change (or the result that comes out of them), choose “Cases: keep several plans and compare them” under the button, and press “New case”. Give it a name, type its numbers and save it. The sheet does not change meanwhile.
- **Looking at one:** choose the case. The panel shows what would get into which cell, and what would come out. It only gets onto the sheet when you press “Show this case”.
- **Back:** Undo brings back in one step what was there. If no case keeps the numbers of now, the program first puts them aside as “Original numbers”, so that you can have them back later as well.
- **Formulas stay.** Where a formula stands in one of the cells of the case, the program does not write over it unless you tick a box for that.
- **Side by side:** “Cases side by side, on a new sheet” makes a table of all of them. These are finished numbers: make it again when the sheet changes.

**“What if” table.** It shows what the result would be with many different numbers, for example the monthly rate at 2%, 3% and 4% interest.

- Choose “Table: the result with many different numbers” under the button. Say which result you want to see, which number changes, from where to where, and in which steps. The program suggests an empty place, but you can begin at the selected cell as well.
- A second number can change, too: those of the first stand below each other, those of the second at the top, side by side.
- You can change the numbers at the edges, and new results come out. The middle cannot be typed into, because the program works it out. The table can only be moved or deleted as a whole.
- When working it out takes long, the program does not keep you waiting at every change: the old numbers stay, and a small brown mark warns you. Click the cell, then the “?” button, then “Work it out now”. F9 works it out as well.

**Forecast.** It shows how a list (the sales of every month, for example) would go on if everything went on as before. This is an estimate, not a promise.

- Click into the list and choose “Forecast: how would the list go on?”. The panel tells the next numbers, and in brackets how low and how high each may be. The further you look ahead, the wider this range is.
- The program looks whether something comes again in the list (more is sold every summer, for example). If it is wrong, type after how many steps it comes again, or turn it off.
- It tells you when there are few values, a time is missing, a row had to be left out, or the list goes up and down too much. For missing times you decide what counts.
- “Make it on a new sheet, with a chart” makes a new sheet. Your list does not change. If new values get into it later, make the forecast again.

## Is the number right? Cells to check, formulas, other files

These buttons are on the Formulas tab as well.

**Cells to check.** When something about a cell may not be right, there is a small brown triangle in its upper left corner. That is no error, only a hint: it is worth a look.

- **Why is it there?** Click the cell, then the “?” button that appears beside it (or press F8). The panel tells what looks wrong, and why.
- **What does the program look for?** A formula that gives an error; a formula that is not like those around it; a typed number among formulas; a sum that leaves out the end of its list; a number or a date that is only typed as text, so that it is not added to the sum.
- **Putting it right:** when the program knows something better, it shows what would stand there and how much that is, and for a number typed as text which number it will be. It changes the cell only when you press “Change it to this” or “Make this cell a number”. One undo brings the old one back.
- **If it is right as it is,** press “It is all right, no mark”: the mark goes, and does not come back after saving. When you type something else into the cell, it is looked at again.
- The “Check cells” button takes you through all of them, one after the other. Codes (`0012`), telephone and account numbers and the years in a heading get no mark. Nor does a text that can be read in two ways: with a decimal comma, `1.500` may be one and a half or one thousand five hundred. That is for you to decide and type.
- If the marks are in your way, take the tick off “Mark such cells in the corner” at the bottom of the panel. They never get onto paper.

**Formula view** (Ctrl+Shift+K): the cells show their formulas in place of the results, so one can see at a glance what is worked out how. Only the view changes: the numbers, the widths of the columns and the saved file do not. The “Show results” button in the bar above brings the numbers back. What is printed meanwhile are the results.

**Numbers out of other files.** A workbook made in Excel may take numbers from other files, from a list of prices for example. The program never reads them again by itself: what you see is the number that was read last.

- **Reading them again:** press “Other files”. The panel lists the files with the whole path to each. See whether it is the right one, then press “Read it again”. The other file does not change, and its macros do not run.
- **If the file is somewhere else,** you can show it with “Choose another file…”.
- **Files on a network or on the internet are not touched.** Copy them to this computer and choose them. A file that is only in the cloud (OneDrive) has to be fetched in the file manager first.
- If the file is not there, is damaged or has a password, the old numbers stay, and the program tells why.
- Some formulas can only be worked out by Excel, while the other file is open in it. They keep the last result that is known, and the panel tells how many there are.
- All of it is one step to undo. If you save the workbook into another folder, it still reads the same file.

## Sorting, filtering, finding

- **Sorting:** click into the column to sort by, and press “Sort ascending”. The rows stay together, and a sum under the list stays where it is. For more than one column: “Sort by several columns”.
- **Sorting in another way:** on the panel for sorting you can choose for each level the usual order, a colour (the chosen one on top or at the bottom), the order of the days of the week or of the months, the order of the choices of the cells, or “My own order…”: write the words below each other. Your own order is offered the next time as well. Columns can be sorted, too: “Put the columns in order”. Hidden rows stay where they are.
- **Filter** (Ctrl+Shift+L): with the arrow that appears in the header you choose which rows are shown. The others are still there, only not shown; “Show all rows” brings them back. Deleting, filling and colouring leave the hidden rows alone.
  - **Dates** are listed by years; the small arrow opens the months, and in those the days. Under “Filter by period”: this month, last week, this year, the first quarter and so on. When you open the file on another day, “Again” filters by the new day.
  - **Colours:** “Filter by colour”; the colours of colouring rules count as well.
  - **Numbers:** the largest or the smallest 10 (or as many as you type, in items or percent), those above the average, those below it.
- **Find** Ctrl+F, **replace** Ctrl+H. You can search on all sheets and in the formulas as well.

## A table from a list

The “Table” button (Ctrl+T) makes a colourful, striped table of your list, which grows by itself: when you type under it, the new row becomes a part of it, with its formulas and colours.

In the panel you can give it a name, a colour and a row of totals. In the row of totals you choose for each column whether it is a sum, an average, a count, the smallest or the largest.

You can use its name in a formula: `=SUM(Bills[Amount])`. That stays right when the table gets longer.

If you do not want it after all, “Make it a plain list” ends it; the data stay.

## Form and search page

**Form:** click into a table, and press the “Form” button on the Insert tab. One row is shown on a whole page, in large letters. “Next” and “Previous” turn the pages, “New” gives an empty one. What you type gets into the table at once.

**Search page:** you type into a single field, and the program searches the whole table. Accents and capitals do not matter. What is found opens as a form.

With the “Set up” button you can change the order of the fields, their labels and what can be chosen in them.

## Linked tables and queries

When one customer has several invoices, two tables are the right way: one with the customers, one with the invoices.

1. Make a table of both (Ctrl+T).
2. Click among the invoices, and press the “Links” button on the Insert tab.
3. Tell it that the “Customer” column chooses from the table of customers. The program usually finds that out by itself.

From then on you choose the customer from a list, and the form of the customer shows the invoices. A customer with invoices cannot be deleted by accident.

**Query:** “show those where the town is Leeds and the amount is at least 1000”. You choose the conditions one by one, see at once how many rows were found, and the result gets onto a new sheet. The result does not follow later changes: make a new one then.

## Totals, subtotals, pivot tables

- **Totals** (Data tab): the quickest one. It shows how much there is in each category, month or year.
- **Subtotals:** a row with the total gets under every group of the list. If the list is not sorted by the groups, the program sorts it first. With the − and + signs at the edge of the sheet the groups fold up and out.
- **Pivot table** (Insert tab): a short overview of a long list. You say what to group by, what goes into the columns, and what to work out. At the bottom of the panel you see at once what it will be like. When the data change, the “Refresh” button at the top of the sheet works it out again.
  - **Dates and numbers:** dates can be grouped by week, month, quarter or year (“by month, whatever the year” takes every January together), and a column of many different numbers in ranges (0–999, 1000–1999, for example).
  - **How to show it:** as it is, as a percentage of everything, added up from line to line, how much more than the one before, or its rank.
  - **How many to show:** ask for the 3, 5, 10 or 20 largest only, or for the smallest ones.
  - **Where to put it:** on a new sheet, beside the list, or on another sheet.
  - **Groups:** when you split by two things, the − button beside the name of a group folds it away, and + shows it again. The right button does the same (“Fold this group away”, “Fold all groups away”), and so do Alt+Shift+← and Alt+Shift+→ on the name of the group. The numbers do not change.
  - **What stands under its groups?** When you split by two things, there is a total under each group. You can ask for nothing there, or choose “totals of my own…” and tick what it should be: sum, count, average, largest, smallest, or several of them.
  - **More than one result:** “Work out something else, too” adds another column. “Put the results one below the other” sets them in the rows, which helps on narrow paper.
  - **Putting items together:** Garden and Market together are to be “outside”. In the panel press “Put items together…”, tick what belongs together, give it a name, and press “Make the group”. A group needs at least two items. It is quicker to select the names in the pivot table first (several with Ctrl) and use the right button. Later a group can get another name or other items, and it can be taken apart. To see the groups only, take the line of the items out of the panel.
  - **A calculation of your own:** a new result from those there are, for example Amount / Pieces or Amount * 1.27. After “A calculation of my own…” give it a name and type the formula, or put it together with the buttons for the columns and signs; the result for the whole list is seen at once. It always works with the sums of the groups, not row by row. Beside a calculation of your own there can be no totals of your own.
  - **A chart of it:** the “Chart of this pivot table…” button makes one; for a new pivot table it is enough to tick “Make a chart of it, too”. The chapter about charts tells more.
  - **A pivot table made in Excel:** special ones are refreshed and arranged anew, too (calculated fields, groups made by hand, totals of other kinds, an order or a condition of their own). What the panel has no choice for, it names and keeps. What Excel itself would not work out properly together is not done, and the reason is told. What the program does not understand it does not touch.
  - **The list never changes:** groups and calculations are in the pivot table only. Every step can be undone.

## Slicers and timelines

A **slicer** puts large buttons beside a table or a pivot table. Press the button that says Market, and only the rows of the market are shown.

1. Click into the table or the pivot table, and press the “Slicer” button on the Insert tab. A plain list has to become a table first (Ctrl+T).
2. In the panel choose the column it should go by.
3. The slicer appears on the sheet. Press one of its buttons.

- **Several at once:** hold the Ctrl key, draw the mouse over the buttons, or press the sign with the list in the heading of the slicer (“Choose several”).
- **Everything again:** the funnel in the heading, or the “Show everything” button in the panel.
- **A pale button:** there is no data for it at the moment, because of the other filters.
- **It is moved** by its heading and sized at its corner. After a double click its heading, its colour and the number of buttons beside each other can be changed in the panel.
- **Several pivot tables at once:** if you have more than one pivot table of the same list, mark in the panel which of them it should filter. One click then changes all of them.

A **timeline** is for pivot tables, when there is nothing but dates in the column: the “Timeline for it” button in the panel makes one. Press a month, or draw the mouse over several. It can be set to years, quarters and days as well; in the panel the days can be typed in, and the “Earlier” and “Later” buttons go on from there.

Without a mouse the panel does the same: there the entries are check boxes. Slicers and timelines made in Excel work here, and those made in Mátrix work in Excel.

## Charts and pictures

**Chart:** click into your list, and press the “Chart” button on the Insert tab (Alt+F1). Choose what it shows, what it looks like, and what its title is. When the numbers change, the chart follows them.

- A click chooses it, pulling moves it, and its corner changes its size.
- A double click fills the whole window with it, in large letters. Point at a column to see its exact value.
- Ctrl+C copies it, Ctrl+X cuts it, Ctrl+V puts it in: as a chart in a workbook, as a picture in an e-mail.
- When a sheet is copied, its charts come along, and there they show the numbers of the copy.

**Chart of a pivot table:** click into the pivot table, and press the “Chart” button. This chart always shows what the pivot table shows: rearrange, filter, group or refresh the table, and the chart changes with it. The rows with totals are not in it.

- **What to show:** along the bottom of the chart there are large buttons, each with the name of a column, Category and Shop for example. Press one, and at the side untick what you do not want to see now. The chart and the pivot table follow at once. A dark button with a funnel says that something is left out; “Show everything again” brings it back.
- **Without a mouse:** Alt+↓ on the chosen chart opens the same.
- **Swap rows and columns:** what stood along the bottom goes into the legend, and the other way round. They are swapped in the pivot table, too.
- **If the buttons are in your way,** untick “Show the buttons on the chart as well” in the panel of the chart. They are never on paper or in a picture.
- **Pie:** it shows one column only, the first one. Choose with the buttons which one that is.
- **When the pivot table grows** and would get under its chart, the chart goes beside it.
- **When you delete the pivot table,** the chart stays with the last numbers it had. When the table is made a plain list, the chart goes on showing its cells.
- **A chart of a pivot table made in Excel** works in the same way here. If the program does not understand its pivot table, it keeps the chart as it is, and says in the panel why it does not follow.

**The more special kinds** are behind the “More kinds…” button. For each of them the panel says what it is good for, and how to read it.

- **Columns with a line, bars with a line, columns with points:** two sorts of numbers in one, money and percent for example, or fact and plan. The last series becomes the line or the points.
- **Waterfall:** what a total is made of. One colour is for what made it larger, another for what made it smaller. In the panel you can tick which column is a total.
- **Treemap and sunburst:** what a whole consists of, in groups. The first column is the group (Home), beside it the item (Power), and then the sum. The larger the number, the larger its tile or slice.
- **Funnel:** how many are left step by step, interested, offer, customer for example.
- **Box:** how far values lie apart, the price of one thing in several shops for example. The box holds the middle half of the values, the thick line is the middle one, and single points are far from the others.
- **Stock:** prices day by day. It needs at least three columns: the highest, the lowest and the closing price; there may be an opening price and the volume as well. The panel says which column it has taken for what. If it is wrong, write in the heading what it is, and press “Draw it by the headings”.
- **Surface and contour lines:** one number depends on two things, temperature on hour and day for example. The surface is a landscape, and the contour lines are the same from above, like a map.
- **Histogram:** how many there are of which size. The program chooses the steps itself, but you can give them, too.
- **Bubbles:** three numbers at once: where it stands, how high, and how large it is.
- **Radar:** several qualities in a circle, to compare them.

**Trend line:** it shows where things are heading. In the panel of the chart press the “One series by itself, trend line…” button, and choose a line. “Straight” is good for most lists. You can also say how many steps it should go on into the future. This is only a guess: it shows what would come if everything went on in the same way.

**Error bars:** they show how far the values may be off. They are in the same place as the trend line. Choose the same number everywhere, a percent, a deviation, or a column of the table in which you have written how far each value may be off.

**The numbers below the chart:** tick “The numbers in a table below the chart” in the panel. When the chart is too small for that, the panel says so; make it larger, or press “Enlarge”.

**When you choose another kind** that has no room for something (a trend line, for example), the program tells what is left out. Ctrl+Z brings it back.

**A chart made in Excel:** when it holds something Mátrix cannot change (a shape drawn on it, for example), a yellow box in the panel lists it. It stays when you save.

**Sparkline** (a small chart): it fits into a single cell, so there can be one beside every row. Click into the list, and press the “Sparkline” button on the Insert tab. Choose a line or columns, then press the “Make the sparklines” button. To delete one, press the right button on it and choose “Delete the sparkline”.

**Picture:** with the “Picture” button from a file, or with Ctrl+V from the clipboard. In the “Pictures, shapes” panel it can be given a description, which a screen reader reads out.

## Shapes, arrows, text boxes

**A new shape:** click where it should go, and press the “Shape” button on the Insert tab. Choose what it should be: a text box, an arrow, a line, a circle, a star, a speech bubble. Type what should stand on it, and press the “Put it on the sheet” button.

- **Moving it:** pull it with the mouse. Take hold of a hollow one by its edge.
- **Larger, smaller:** by its corner. The end of an arrow or a line can be pulled alone: it points where you take it.
- **Its words:** click it and start typing. If they do not fit, the shape becomes higher.
- **Its colour, letters and line:** double-click it, and choose in the panel. There it can also be turned, mirrored, exchanged for another shape, and put in front of or behind another one.
- **Deleting:** choose it, and press Delete.

**A diagram made of words:** press the “Draw” button on the Insert tab, and choose the line “Diagram made of words: list, steps, who is under whom…”. Choose what it should be like, write the words below each other, one on each line, and press the “Make the diagram” button.

- **What belongs to something above** (a child to a parent, a part of a task to the task) gets a hyphen and a blank before it: `- Peter`. You can press the “Further in” button instead.
- **Changing it, adding to it:** double-click it, and type in its list. The diagram follows by itself, and gets larger when there is no more room for everything.
- **The diagrams of Excel** (SmartArt) are shown, and kept as they are. If you want to change one, make another beside it with the “A new diagram of the same words” button.

**An icon:** below the “Draw” button the line “Icon: house, money, car, telephone…”. Look for a word, click the picture, and press the “Put it on the sheet” button. Pull at its corner to make it larger; it can have any colour.

**A line between two shapes:** below the “Draw” button the line “A line between two shapes…”. Click the one where it should begin, then the one where it should go, and press the “Connect them” button. From then on the line follows the shapes.

- The end of a line or an arrow that is there already can be pulled onto a shape with the mouse, too: small circles show where it can be fastened.
- If you pull the line itself, it lets go of the shapes. The program says so, and undoing fastens it again.

**Several shapes as one:** click the first, then hold Ctrl down and click the others, and press the “Put them into one group” button. Then they move together, and are sized and copied together. The “Take the group apart” button makes them single again: everything stays where it is. If you stretch the group a lot, the end of a fastened line within it may slip beside its shape (it is so in Excel, too). Take the group apart and move the shape a little: the line jumps back to its place.

On paper and in the PDF it looks as it does on the screen.

When a shape in a file you were given hides a link, the program shows the whole address first and asks; it opens and downloads nothing by itself.

## Colour by rule, a list to choose from

**Colour by rule** (Data tab): “make red what is over 10,000”. Three steps: where, when, what it looks like. You can ask for a colour scale, bars or icons, and mark dates that have passed, or repeated values. The colours change by themselves when the cells do.

**A list to choose from:** an arrow appears beside the cell, and one can choose from a list (Alt+↓). In the panel you type what there is to choose. Here you can also say what may be typed: only numbers, only dates, no more than so many letters.

“Mark wrong data” frames what does not meet the rule.

When working out the formula of a rule would take too long, the program leaves the rule out, so that nobody has to wait for it, and the panel says which one it is. F9 tries it again.

## Check boxes in cells

For a list to tick off, select the cells, and press “Check box” on the Insert tab. A click or the space bar ticks a box; several selected ones change together. The same button takes them away.

- Behind the box there is `TRUE` or `FALSE`, so you can count with it: `=COUNTIF(B2:B20,TRUE)` tells how many are done.
- **In Excel** Microsoft 365 shows the box. Older ones show TRUE or FALSE in its place, and nothing is lost.

## Protection against changes by mistake

When only a few cells of a sheet are to be filled in, you can lock the others: View tab, “Protection”, “Protect the sheet…”.

1. Select the cells that can be written into, and press “The selected cells can be written into”.
2. If you like, tick what else can be done on the protected sheet: filtering, sorting, inserting rows, colouring.
3. “Turn the protection on”. It is turned off in the same place.

- **You need not give a password.** If you do, the protection can only be turned off with it, here and in Excel, and undoing asks for it, too. Write it down: nobody can bring back a forgotten password.
- **This is no encryption:** whoever gets the file can read all of it. If it is not even to open, give a password to the file (Menu, “Set a password”).
- **Hiding a formula:** Ctrl+1, “On a protected sheet”. As long as the protection is on, only the result is seen.
- **The order and names of the sheets** are protected separately, with the other line of the same button. Then nobody deletes or renames a sheet.

## Notes and links

- **Note:** Shift+F2, and you can write at once. A red triangle in the corner of the cell shows it.
- **Link:** Ctrl+K. It can lead to a web page, an e-mail address or another place in the workbook. Ctrl + click opens it. Before an outside address the program shows the whole address, and asks.

## Tidying up a list

- **Repeated rows:** finds the rows that are the same. You say which columns to look at. It can delete them, or make a copy without them.
- **Split text:** one column becomes several, for example a full name becomes first name and surname.
- **Import:** reads a csv or txt file, such as a bank statement, into a new sheet. It recognises accents, dates and numbers by itself; if something is not right, you can set it column by column.

## Spelling

**While you type** the program puts a red wavy line under words that look wrong, in cells and in notes.

- **To correct one:** click the word with the right button (without a mouse: go to the cell and press Shift+F10). The suggestions are at the top; click the right one.
- **If the word is right** (a name, for example), choose in the menu that this word is always right. Mátrix remembers the word; it is not added to the dictionary of Windows.
- Full names (John Smith), codes, addresses and abbreviations get no line; a surname by itself does when the dictionary does not know it. The line is only on the screen: it never gets onto paper or into the file.
- When most words on a sheet are unknown, it is probably in another language. Nothing is underlined there until you choose its language.

**Automatic correction:** common slips (such as teh for the) are corrected when you have typed them. At the bottom it always says what was corrected, and the corrected word has a line.

- **If you did not want that,** press Ctrl+Z: what you typed comes back, and that word is not corrected any more. Later you can still get it back from the menu of the cell (right button).
- Numbers, dates, formulas, codes, web and e-mail addresses and words in capitals are never touched.
- **Your own replacements:** you can have kf replaced by Kovács Ferenc when you type it as a word by itself.

**Settings:** the button “Lines and automatic correction…” is at the bottom of the “Spelling” panel, and in the menu of a wrong word, too. There you can turn off the lines or the correction, choose the language, and delete words it remembers.

**Going through all words:** press F7, or the “Spelling” button on the View tab. The program goes through the sheet, its notes and its shapes, and shows the words that look wrong one by one, names as well.

- **The suggestion is right:** click it.
- **You want something else:** type it, and press “Correct it”. If it is there several times: “Correct it everywhere”.
- **It is right as it is:** “It is right, go on”. For names, “This word is always right” means that it is not asked about again.

If you select several cells, only those and their notes are checked. Formulas, numbers and e-mail addresses are not looked at.

**If it says that there is no dictionary:** then nothing is underlined, but common slips are corrected all the same. The program uses the dictionary of Windows, and not every computer has one for every language. If you like, you can add it: Settings › Time & language › Language & region › the three dots beside the language › Language options › Basic typing › Download. The program itself downloads nothing.

## Recordings and your own macros

**Recording** (Automate tab): show once what you often do in the same way. “Record”, do it, then “End”. Afterwards one press repeats it. “Button on sheet” puts a button on the sheet that starts it.

**Macro:** where a recording is not enough, you can write down in simple lines what you want:

```
for i = 2 to LASTROW(C:C)
  if C{i} > 1000 then format A{i}:C{i} bold, yellow background
end
E1 = "Total"
formula E2 = SUM(C:C)
```

The macro editor has its own help, with an example to insert for every command (F1 opens that one there). “Try it” shows the result, and one button puts everything back. Excel does not know the recordings and macros, only this program does.

## Excel macros

When there is a macro in a file that was written in Excel, the program tells you. **Looking at it is always safe:** none of them starts unless you agree.

- “Look at the macros” tells in everyday words what the macro would do, and points out what is suspicious.
- When the author of the macros has made a window as well (a UserForm), choosing it in the list shows how it looks. A list below tells what is on it; what you choose there gets a frame in the picture, and a button leads to its macro. It is only a picture, its buttons do nothing here.
- Such a window opens when the macro runs, and is used as in Excel: with the mouse, or with Tab, the arrows, Enter and Esc. The buttons “Larger” and “Smaller” (magnifying glasses) change its size.
- “Stop the macro” always puts an end to it. What you have done on the window until then stays, and can be undone step by step.
- With very large letters the buttons “Look”, “Elements” and “Code” change what is seen.
- The usual macros that work only within the workbook run here, too. Before the first start the program asks for every macro whether you allow it; the permission can be taken back.
- They can also make charts, shapes and pivot tables, connect shapes and put them into groups, and set how a sheet is printed. They cannot print.
- What would reach for a file, another program or the internet does not even start.

**Macros that start by themselves:** some macros are not started by a button but by opening the file or changing a cell. They are switched off until you switch them on.

- Press the button “Macros that start by themselves…” in the bar above the sheet (or: Automate, “Excel macros”, “Switch on…”). The question lists which one would start when.
- You agree only for as long as the file is open. On the page “Excel macros” you can switch them off at any time.
- When such a macro stops, or you stop it, what you have entered stays, and only what the macro has changed is gone.
- They do not start when you undo something, nor while you edit several sheets together.
- Nothing starts when you save, close or print, so no macro can be in the way of that. When your last entry has just started one, the program waits for it and saves then.

**Another workbook:** when a macro also needs another workbook that is open, the program asks by its name whether you let the macro have it. You can give it for reading only, for changing as well, or not at all. What the macro changes there can be undone in that window. No macro can open, save or close a file.

Allow only macros whose source you know. What the program says about them is a help, not a virus scanner.

## Printing

Ctrl+P. The preview shows what gets onto the paper. You can choose the size of the paper, upright or sideways, the margins, and that all columns fit on one page.

- For a long list tick “The header on every page”. For a wide one “The first column on every page” helps.
- To print only a part, select it, and choose “Only the selection” in the preview.
- **The whole workbook at once:** choose “The whole workbook”. Ticks below it show which sheets are printed; take away those you do not need. What you change then holds for every sheet, as long as “My changes here hold for all of them” is ticked.
- **Words of your own above and below:** under the button “Words of my own above and below the pages” there are six places to write in: at the top and at the bottom of the page, left, centre and right. The page number, the date and the name of the sheet are put there with a button; they are seen in square brackets, and on paper the real number stands there.
- Pages at the end with nothing on them are not printed.
- **Less ink:** tick “In black, without background colours (saves ink)”.
- **Notes:** when there are notes on the sheet, you can have them in a list at the end, on a page of their own.

### Making a PDF

The button “Save as PDF” puts what you see in the preview into a file. It asks for the place and the name, and then you can open it at once. You can send a PDF to anybody: it looks the same everywhere. “Make a PDF” in the Menu leads here, too.

A PDF has no password, even when the spreadsheet has one; the program warns you of that.

### Where should a new page begin?

1. Select the row the new page is to begin with.
2. View tab › “Page breaks” › “A new page begins with the selected row”.

A thick dashed line shows the break on the sheet. You can take it away in the same place. In the same menu “Edges of the pages” also shows where the paper is full by itself.

### Moving page breaks

View tab › “Page breaks” › “Page break view”. What is grey is not printed; on the rest you can faintly read which page it gets onto.

- **With the mouse:** take hold of the thick line between two pages, and drag it to where the new page is to begin. Meanwhile you see at which row you are. Esc lets it go back.
- **With buttons:** in the yellow bar “Move with buttons…” lists the page breaks. Choose one, and press “One row up” or “One row down”, or select the row the page is to begin with.
- **When you put more on a page than there is room for,** the program prints with smaller letters so that it fits, and tells how much smaller. Ctrl+Z takes it back.
- **Taking a break away:** drag the line into the grey part, or press “Remove this break” in the panel.
- **Back:** the button “Usual view” in the yellow bar. The breaks stay, and printing and the PDF go by them, too.

### Writing on sheets of paper

View tab › “Sheets of paper”: the sheet looks as it will be printed, divided into pages, with margins, header and footer. You can write into it as usual, and there is room to go on after the last page. A double click on the header or the margin leads to the settings for printing. Back with the button “Usual view”.

A frozen header does not stay in place on sheets of paper; when you go back it is there again.

When you have said which part is to be printed (a print area), only that part is seen, and you can only write there: the program does not let you type into a cell you cannot see at the moment. Several print areas side by side, but at different heights, cannot be shown on sheets of paper; then the “Page break view” helps.

## Keys

| Key | What it does |
|---|---|
| F1 | Help |
| Ctrl+N, Ctrl+O, Ctrl+S | New, open, save |
| F12 | Save as |
| Ctrl+P | Print |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+C, Ctrl+X, Ctrl+V | Copy, cut, paste |
| Ctrl+Shift+V | Paste only the values |
| F2 | Change the cell |
| Alt+Enter | A new line inside the cell |
| Ctrl+Enter | The same into all selected cells |
| F4 | While typing: a fixed cell (`$`) |
| Delete | Delete the content |
| Ctrl+B, Ctrl+I, Ctrl+U, Ctrl+5 | Bold, italic, underlined, struck through; while typing only the selected letters |
| Space | On a check box: tick it, take the tick away |
| Ctrl+1 | Format cells |
| Ctrl+D, Ctrl+R | Fill down, to the right |
| Ctrl+E | Flash fill after the example |
| Ctrl++, Ctrl+− | Insert, delete a row or column (cells from the menu of the right button) |
| Alt++ | Sum |
| Ctrl+, | Today's date |
| Ctrl+Shift+, | The time now |
| Ctrl+F, Ctrl+H | Find, replace |
| Ctrl+G, F5 | Go to a cell |
| Ctrl+arrow | To the edge of the filled part |
| Ctrl+Home, Ctrl+End | To the beginning, to the end |
| Page Up, Page Down | One screen up, down |
| Ctrl+Page Up, Ctrl+Page Down | Previous, next sheet |
| Ctrl+Shift+Page Up, Ctrl+Shift+Page Down | The sheet beside it changes together with it |
| Ctrl+A | Select everything |
| Ctrl+Space, Shift+Space | Select the whole column, the whole row |
| Ctrl+T | Table |
| Ctrl+Shift+L | Filter |
| Ctrl+Shift+K | Formula view on and off |
| Alt+↓ | Open the list or the filter; on the chart of a pivot table: what to show |
| Alt+Shift+→, Alt+Shift+← | Group, ungroup; on the name of a group of a pivot table: open it, fold it away |
| Alt+F1 | Chart |
| Shift+F2 | Note |
| Ctrl+K | Link |
| Shift+F3 | Functions |
| Ctrl+F3 | Names |
| F7 | Spelling |
| F8 | Cells to check |
| F9 | Recalculate |
| Shift+F10 | The menu of the cell |
| F6, Shift+F6 | The next, the previous part |
| F11 | Full screen on and off; Esc leaves it, too |
| F10 | To the buttons |
| Alt+F | Menu |

## Without a mouse, with a screen reader

Everything can be reached with the keyboard.

- **F6** goes round the parts of the window: sheet (when it is split, both parts and the buttons of the dividing bar), panel, the buttons of the tabs, address box, tabs of the sheets, the bar at the top, and back to the sheet. **Shift+F6** goes the other way.
- Among the buttons **Tab** and the **arrows** lead on, **Enter** or **Space** presses one, **Esc** leads back to the sheet.
- **Esc** also stops what takes long (the same as the “Cancel” button).
- **Shift+F10** (or the menu key) opens the menu of the cell, on the tab of a sheet that of the sheet.
- **Pictures, shapes, charts, buttons on the sheet:** they can be chosen in the “Pictures, shapes” panel. The arrows move the chosen one, + and − change its size, Alt+← and Alt+→ turn a shape, Enter opens it, Tab goes to the next. Shapes can be connected and grouped without a mouse, too: the panels below the “Draw” button let you choose from a list. On the chart of a pivot table Alt+↓ (or the space bar) shows what there is to choose from.

**With a screen reader** (Narrator, NVDA) the program tells step by step where you are: the address and the value of the cell, the header of its column and row, and whether there is a formula, a note, a list or a filter. When you select it tells from where to where the area goes, when you type the result. Messages are read out, too.

## Large files

The program opens files with several hundred thousand rows, too; a sheet can hold up to 1,048,576 rows and 16,384 columns.

- With a million rows opening, sorting and saving can take half a minute or longer, and it needs more memory. If the computer has 8 GB or less, close the other programs first.
- **When something takes long,** the middle of the window says in large letters what the program is doing, and for how many seconds. Nothing can be typed into the workbook meanwhile, but the program has not frozen; you can go on working in its other windows.
- **“Cancel”** (or the Esc key) **stops it,** and everything will be exactly as it was before. When much has been done already, putting it back can take a few seconds as well.
- When the “Cancel” button disappears, the change is made, and the program is working out the results: that cannot be stopped any more, but afterwards Undo brings back what was there before.
- **Saving can be stopped, too:** the old file stays untouched, and the changes are not saved. The program puts the new file in the place of the old one only when it is complete and has been checked.
- While saving, the program also checks what it has written: that is why it takes longer than you would think.
- The copy that is put by (in case the computer stops) is made in the background; you can go on working.
- If working out is slow, give only the filled part in the formulas instead of whole columns, or make a table of the list.

## When something goes wrong

- **The top of the window and some buttons are gone:** you are in full screen. Press Esc.
- **The sheet is seen twice:** the window is split. Click “Make it one” on the dividing bar.
- **Part of the sheet is grey, or there are sheets of paper:** press “Usual view” in the yellow bar above the sheet.
- **Something has disappeared:** Ctrl+Z, several times if needed. If rows are missing, the list may be filtered: Data tab, “Show all rows”.
- **It takes no typing:** press Esc, and click the cell. A formula may have been left half done.
- **It says that the sheet is protected:** View tab, “Protection”, “Take the protection off the sheet…”, then “Turn the protection off” in the panel. If it needs a password, ask the one who made the file.
- **`####` is shown:** the column has to be wider.
- **A number is not added to the sum:** it is probably text (it stands on the left, with a small triangle in its corner). Click it, press F8, then “Make this cell a number”.
- **It does not let you save:** the file may be open elsewhere, too. Save it with another name.
- **You spoiled it and saved it as well:** behind the “Folder of the kept copies” button in the Settings there may be an earlier copy.
- **The program has stopped:** start it again, it offers the work that was not saved.
- **The program has started itself anew:** the part of Windows that draws had given up (because of the graphics card or the display), and the window could not have changed any more. Your work was put by, and what was open is open again. Save it. If it happens more than once, update the driver of the graphics card, or start the computer anew.
- **It does not take a number format:** Excel does not know one like it, either, and would call the file damaged. 0 and # stand for digits, and a word may stand beside them: `0 kg`.
- **The password is not accepted:** look whether Caps Lock is on, and which language the keyboard has. “Show what I type” helps.

## What it cannot do yet

- It does not open xls files of Excel 95 or earlier. From a newer xls file charts, shapes and pivot tables do not come along (the numbers of a pivot table do).
- In place of map charts and a few rare mixtures (columns with a pie, for example) there is a caption; they stay in the file.
- A pivot table cannot be shown as a scatter, bubble or stock chart, a waterfall, a histogram, a treemap, a sunburst, a funnel or boxes (nor can it be in Excel). Nor as a surface.
- Shapes with depth or a glow look plain. The words of a shape in a group cannot be changed: take the group apart first. The list of a diagram of Excel (SmartArt) cannot be changed either.
- It does not begin sentences with a capital by itself, and looks only at words, not at grammar. It knows one language at a time.
- It does not edit the macros of Excel, and runs only the usual part of them.
- When some cells of a protected sheet can be opened with a password of their own, they stay locked here.
- It cannot add to the conversations of Excel, only show them.
- Excel does not know the links between tables, the settings of the form, the recordings and your own macros; they stay in the file.

You can read more about this in the description of the program (README).
