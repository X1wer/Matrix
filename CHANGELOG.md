# Változások / Changes

## 0.1.0 – 2026-12-24

Az első változat. / The first version.

- xlsx, xlsm, xltx, xltm, csv, tsv, txt megnyitása, szerkesztése, mentése; amit a program nem ismer, az a fájlban marad. /
  Opens, edits and saves xlsx, xlsm, xltx, xltm, csv, tsv and txt; what the program does not know stays in the file.
- Több mint 400 függvény magyar és angol néven, számformátumok, cellaformázás, rendezés, szűrő, keresés-csere, kitöltés,
  rögzített fejléc, nyomtatás előnézettel. / More than 400 functions by Hungarian and English names, number formats, cell
  formatting, sorting, filter, find and replace, filling, frozen headings, printing with preview.
- Színezés szabállyal (feltételes formázás): a fájlokban lévő szabályok látszanak a munkalapon és nyomtatásban, és újak is
  készíthetők; színskála, sávok, ikonok, képlet. / Colour by rule (conditional formatting): the rules in files are shown on
  the sheet and on paper, and new ones can be made; colour scales, bars, icons, formulas.
- Választék a cellában és beviteli szabályok (adatérvényesítés): a fájlokban lévők működnek, és újak is készíthetők; beviteli
  üzenet, hibás adatok megjelölése. / Lists to choose from and input rules (data validation): those in files work, and new
  ones can be made; input messages, marking of wrong data.
- Táblázatok: színes sávok, szűrő gombok, összesítő sor, saját név a képletekben; maguktól nőnek, ha alájuk vagy melléjük írsz;
  sor beszúrása és törlése csak a táblázatban; a fájlokban lévők is így látszanak. / Tables: coloured stripes, filter buttons, a
  row of totals, a name of their own in formulas; they grow when you type below or beside them; rows put in and taken out of
  the table only; those in files are shown the same way.
- Adatlap a táblázatból: egy sor, egy lap, nagy betűkkel; lapozás, új lap, törlés rákérdezéssel, választék, „Ma” gomb, hibás adatnál
  magyarázat a mező alatt. A mezők sorrendje, felirata, választéka átírható, a fölöslegesek elrejthetők; ez a fájlban marad.
  Keresőlap: egy mezőből az egész táblázatban keres, ékezet és nagybetű nélkül is. / A form for a table: one row, one page, in large
  letters; turning pages, new ones, deleting after a question, lists to choose from, a "Today" button, and the reason below a field
  when something does not fit. The order, labels and lists of the fields can be changed, and fields hidden; this stays in the file.
  A search page: one field searches the whole table, without accents and capitals, too.
- Kapcsolt táblázatok (egy vevő – több számla): választólista a másik táblázatból, törlés tiltása, amíg hivatkoznak rá, a kódok
  követése átíráskor; kötelező és nem ismétlődő oszlopok; a hibás sorok megmutatása. Az adatlapról a kapcsolt sor egy gombnyomásra
  megnyílik, és alatta látszanak a hozzá tartozók. Lekérdezés: „mutasd azokat, ahol…”, a kapcsolt táblázat oszlopai szerint is, az
  eredmény új munkalapon. / Linked tables (one customer, many invoices): a list to choose from the other table, no deleting while
  something refers to it, codes followed when they change; columns that have to be filled in or may not repeat; wrong rows shown. From a
  form the linked row opens with one press, and those that belong to it are listed below. Query: "show those where…", by the columns
  of the linked table, too, with the result on a new sheet.
- Sablonok a kezdőlapon: havi költségvetés, bevétel-kiadás napló, számlák és határidők, leltár, címlista, kész képletekkel. /
  Templates on the start page: monthly budget, income and expenses, bills and due dates, inventory, address list, with their
  formulas.
- Részösszeg csoportonként, sorok és oszlopok be- és kicsukható csoportjai (a fájlokban lévők is); ismétlődő sorok megkeresése
  és törlése; szöveg szétosztása oszlopokra; összesítés kategóriánként, havonta vagy évente egy kattintással. / Subtotals by
  group, groups of rows and columns that fold up and out (those in files, too); repeated rows found and removed; text split
  into columns; totals by category, month or year with one click.
- Kimutatás: új készítése a panelen, azonnali előnézettel (sorok, oszlopok, több eredmény, szűrő, dátum havonta, negyedévente, évente);
  valódi kimutatásként menti. A fájlokban lévők látszanak, és ha a program minden beállításukat érti, frissíthetők és átrendezhetők.
  `KIMUTATÁSADATOT.VESZ` függvény. / Pivot tables: made in the panel with a preview (rows, columns, several results, filters, dates by
  month, quarter and year) and saved as real ones. Those in files are shown, and can be refreshed and rearranged when every setting of
  theirs is understood. The function `GETPIVOTDATA`.
- Műveletek felvétele és lejátszása: olvasható, törölhető, átrendezhető lépések; ugyanott, a megnyitott lapon vagy a kijelölt cellától
  fut, a hosszabb lett lista végéig; megszakítható, hibánál minden visszaáll, egy visszavonási lépés. A felvételek a fájlban vannak,
  gomb is tehető hozzájuk a munkalapra; más felvétele csak kérdés után indul. / Recording what is done and playing it: steps that can
  be read, deleted and rearranged; in the same place, on the sheet in front or from the selected cell on, to the end of a list that
  has grown; it can be stopped, is taken back when a step fails, and is one step to undo. Recordings are kept in the file, and
  buttons on the sheet can play them; one of somebody else starts only after a question.
- Saját makrónyelv magyar és angol szavakkal: változó, feltétel, ismétlés, cellák olvasása és írása, minden függvény, formázás,
  rendezés, szűrés, sorok, munkalapok, felvétel lejátszása. Szerkesztő színezéssel, soronkénti hibajelzéssel, beszúrható példákkal
  és visszavonható próbával. Csak a megnyitott munkafüzetet éri el; idő-, lépés- és memóriakorlát, „Leállítás” gomb; más makrója
  csak kérdés után indul. / A macro language with Hungarian and English words: variables, conditions, loops, reading and writing
  cells, every function, formatting, sorting, filtering, rows, sheets, playing a recording. An editor with colours, mistakes marked by
  line, examples to put in, and a trial that can be taken back. It reaches the open workbook only; limits for time, steps and memory,
  a "Stop" button; one of somebody else starts only after a question.
- Az Excel (VBA-) makrói megnézhetők, kereshetők, másolhatók; áttekintés hétköznapi szavakkal: mit csinálnának, mi indítja el
  őket, mit nem ismer a program; gyanús hívásoknál piros figyelmeztetés a sor megmutatásával. Magától semmi nem fut belőlük, mentéskor
  bájtra azonosak maradnak. / The macros of Excel (VBA) can be looked at, searched and copied; an overview in plain words: what
  they would do, what starts them, what the program does not know; a red warning for suspicious calls, with the line. None of it
  starts by itself, and saving keeps them byte for byte.
- Az Excel makróinak gyakori része le is futtatható, makrónként adott és visszavonható engedéllyel, a listából vagy a munkalapon
  lévő gombbal: változók, elágazások, ismétlések, eljárások, cellák, képletek, formázás, rendezés, szűrő, munkalapok, `MsgBox` és
  `InputBox`. Saját értelmező, amely csak a megnyitott munkafüzetet éri el; egyetlen ismeretlen vagy kifelé nyúló hívásnál a makró
  el sem indul, és a program megmutatja a sort. Idő-, lépés- és memóriakorlát, „Leállítás” gomb, egy visszavonási lépés. / The common
  part of them can be run, too, with a permission given for each macro, which can be taken back, from the list or with a button on
  the sheet: variables, conditions, loops, procedures, cells, formulas, formats, sorting, filters, sheets, `MsgBox` and `InputBox`.
  An interpreter of its own that reaches the open workbook only; with a single call that is unknown or reaches out the macro does not
  even start, and the line is shown. Limits for time, steps and memory, a "Stop" button, one step to undo.
- A hosszú kérdések nagy betűknél is az elejüktől olvashatók. / Long questions are read from their beginning with large letters, too.
- Szövegfájl beolvasása új munkalapra is; elválasztójel, ékezetek, tizedesjel és oszloponként a fajta (szöveg, szám, dátum)
  állítható, az eredmény rögtön látszik. / Text files read into a new sheet, too; the separator, the letters, the decimal sign
  and the kind of each column (text, number, date) can be set, and the result is seen at once.
- Jegyzetek írása, olvasása, törlése; beszélgetések olvasása. Hivatkozások weboldalra, e-mail-címre, a munkafüzeten belülre;
  külső cím csak kérdés után nyílik meg, fájl és program soha. / Notes written, read and deleted; conversations read. Links to
  web pages, e-mail addresses and places in the workbook; addresses outside open only after a question, files and programs never.
- Képek fájlból és a vágólapról: mozgatás, méretezés, leírás, törlés. Táblázatok másolása formázással más programokba és
  onnan vissza. / Pictures from files and the clipboard: moving, sizing, describing, deleting. Tables copied with their formats
  to other programs and back.
- Diagramok: a fájlokban lévő oszlop-, sáv-, vonal-, terület-, kör-, gyűrű- és pontdiagramok látszanak a munkalapon, külön
  diagramlapon és nyomtatásban, és követik a cellákat; nagyítás az egész ablakra, pontos érték az egér alatt vagy a
  nyilakkal. / Charts: the column, bar, line, area, pie, ring and scatter charts in files are shown on the sheet, on chart
  sheets and on paper, and follow the cells; enlarged to the whole window, exact values under the mouse or with the arrow keys.
- Diagram készítése három lépésben (adat, fajta, cím), tizenkét fajtából, képes választóval; a meglévők fajtája, címe, adatai,
  színei, színmagyarázata, tengelyei átírhatók; mentés és másolás képként. / Charts made in three steps (data, kind, title) in
  twelve kinds, chosen from pictures; the kind, title, data, colours, legend and axes of those there are can be changed;
  saved and copied as pictures.
- A cellákban lévő értékgörbék (sparkline) látszanak a munkalapon és nyomtatásban. / Sparklines in cells are shown on the sheet
  and on paper.
- Néhány cella beszúrása és törlése, a többi eltolásával. / Some cells put in or taken out, with the others moving.
- A gombok fülenként, összetartozó csoportokban; kis ablakban és nagy betűknél a panelek és a gombok helyet adnak a
  munkalapnak. F6-tal egér nélkül is elérhető minden rész. / The buttons in groups that belong together, tab by tab; in a small
  window and with large letters the panels and buttons make room for the sheet. F6 reaches every part without a mouse.
- Képernyőolvasónak név, szerep, érték és fejléc minden cellán, gombon és panelen; a cella értéke onnan is beírható. / For screen
  readers a name, a role, a value and headings on every cell, button and panel; a cell can be filled in from there, too.
- Súgó a programban (F1): kereshető kézikönyv magyarul és angolul, tíz lépéssel az elején; adatkezelési és felelősségi
  tájékoztató. / Help in the program (F1): a manual that can be searched, in Hungarian and English, with ten steps to begin with;
  notices about privacy and liability.
- Nagy fájlok: gyorsabb megnyitás, mentés, rendezés és számolás, kevesebb memóriával; ismételt keresések (`FKERES`, `HOL.VAN`,
  `SZUMHA`) ugyanabban a listában indexszel; a helyreállítási példány a háttérben készül. / Large files: opening, saving, sorting and
  working out are quicker and take less memory; repeated lookups in the same list (`VLOOKUP`, `MATCH`, `SUMIF`) use an index; the
  recovery copy is made in the background.
- A lista alatti összeg rendezéskor, szűréskor, táblázat és diagram készítésekor a lista alatt marad. / A sum under a list stays
  under it when the list is sorted, filtered, or made a table or a chart.
- Mentés előtti önellenőrzés, megszakadást túlélő mentés, helyreállítás. / Checks itself before saving, saving that
  survives an interruption, recovery.
- Betűméret 70–250%, világos, sötét és neon színek, magyar és angol nyelv. / Text size 70–250%, light, dark and neon
  colours, Hungarian and English.
- A szűrővel elrejtett sorokhoz törlés, kitöltés, színezés és sortörlés közben nem nyúl; ezek a sorok megmaradnak. / Rows a filter
  hides are left alone by clearing, filling, colouring and deleting.
- Szövegfájlba mentéskor a számok és időpontok minden jegye megmarad, akkor is, ha a cella kevesebbet mutat belőlük. / Numbers and
  times keep all their digits when a text file is saved, even where the cell shows fewer.
