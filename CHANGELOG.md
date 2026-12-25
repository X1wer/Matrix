# Változások / Changes

## 0.2.0 – előkészítés alatt / in preparation

- Jelszóval védett fájlok (az Excel 2007 óta használt fajtái) megnyitása és mentése; jelszó beállítása, cseréje, levétele a Menüben.
  A félretett eredeti és a nem mentett munka másolata is ezt a jelszót kapja. / Files with a password (the kinds Excel has used since
  2007) are opened and saved; a password is set, changed and removed in the Menu. The original that is put by and the copy of unsaved
  work get the same password.
- Régi Excel-fájlok (xls, xlt; Excel 97–2003) megnyitása: cellák, képletek, formázás, méretek, egyesítés, több munkalap, nevek, jegyzetek,
  hivatkozások, szűrő, táblázat, színezési és beviteli szabályok, képek, nyomtatási beállítás, védelem, makrók, jelszó. Mentéskor új
  xlsx- vagy xlsm-fájl készül, a régi érintetlen; ami nem jön át (például diagram, alakzat, kimutatás), azt a program felsorolja. /
  Old Excel files (xls, xlt; Excel 97–2003) are opened: cells, formulas, formats, sizes, merged cells, several sheets, names, notes,
  links, filter, tables, colouring and input rules, pictures, page settings, protection, macros, passwords. Saving makes a new xlsx or
  xlsm file, and the old one is left alone; what does not come along (charts, shapes, pivot tables, for example) is listed.
- Bináris Excel-fájlok (xlsb) megnyitása: a cellák, képletek, formázás és minden más, amit az Excel oda ment, a diagramok, képek, táblázatok,
  kimutatások, szeletelők, lekérdezések, makrók is. Mentéskor új xlsx- vagy xlsm-fájl készül, az eredeti érintetlen; ami nem jön át (például
  egyéni nézet, makrólap, adatmodellből készült kimutatás), azt a program felsorolja. / Binary Excel files (xlsb) are opened: cells, formulas, formats and
  whatever else Excel saves there, charts, pictures, tables, pivot tables, slicers, queries and macros too. Saving makes a new xlsx or xlsm
  file, and the original is left alone; what does not come along (custom views, macro sheets, pivot tables made from a data model, for
  example) is listed.
- Kimutatások, amelyek többet tudnak az összeadásnál, frissíthetők: százalékos, gyűjtött, az előzőhöz mért és helyezést mutató eredmények;
  „első 10”-es, feltételes és dátumszűrő; hetenként, naponta, óránként, számközönként vagy kézzel csoportosított elemek; számított mező és
  elem; másféle részösszegek; értékhez kötött színezés; egymás alá írt értékek, üres sorok, ismételt címkék. / Pivot tables that do more
  than add up can be refreshed: percentages, running totals, differences and ranks; filters like "top 10", by result or by date; items grouped
  by week, day, hour, by ranges or by hand; calculated fields and items; totals of other kinds; colours by value; values one below the other,
  blank lines, repeated labels.
- Új kimutatásnál választható, hogyan mutassa az eredményt, mennyi látszódjon belőle (csak a legnagyobbak), a dátum hetente, a szám számközönként;
  és kerülhet a lista mellé vagy meglévő munkalapra is. A csoportok a nevük melletti gombbal be- és kicsukhatók. / For a new pivot table it can
  be chosen how results are shown, how many of them (only the largest), dates by week and numbers in ranges; and it can go beside the list or on
  a sheet that is there. Groups fold with the button beside their names.
- Szeletelő és idősor: a fájlban lévők látszanak és kattinthatók, és újak is készíthetők táblázathoz és kimutatáshoz, nagy gombokkal. Egy szeletelő
  több kimutatást is szűrhet, a kimutatások szeletelővel is frissíthetők. A panelről egér nélkül és képernyőolvasóval is minden elérhető. /
  Slicers and timelines: those in files are shown and can be pressed, and new ones can be made for tables and pivot tables, with large buttons. One
  slicer can filter several pivot tables, and pivot tables with slicers can be refreshed. The panel does all of it without a mouse and
  for screen readers.
- Az Excel-makrók írójának saját ablakai (UserForm) megnézhetők: képen, úgy, ahogy az Excel mutatná, mellettük felsorolás arról, mi van rajtuk, és út a
  hozzájuk tartozó makrókhoz. / Windows made by the author of macros of Excel (UserForm) can be looked at: a picture of each as Excel would
  show it, beside it a list of what is on it, and the way to its macros.
- Az ilyen ablakot használó makrók futtathatók is, ugyanúgy egyenként adott engedéllyel. Szövegmező, gomb, jelölőnégyzet, választógomb, lista,
  lenyíló lista, keret, lapok, görgetősáv, léptető, kép; az események az Excelben mért sorrendben követik egymást. Az ablak nagyítható, egér nélkül és
  képernyőolvasóval is használható, és mindig leállítható; ami rajta történt, lépésenként vonható vissza. / Macros that use such windows can be run as
  well, each with your permission as before. Boxes for text, buttons, boxes to tick, option buttons, lists, drop-down lists, frames, pages, scroll bars,
  spin buttons, pictures; events come in the order measured with Excel. A window can be made larger, works without a mouse and with a
  screen reader, and can always be stopped; what was done on it is undone step by step.
- Olyan Excel-makró, amelyben egy típus nélküli számláló 32 767 fölé ment (`For i = 1 To 40000`), hibásan túlcsordulással állt le; javítva. / A macro of
  Excel whose counter has no type and went beyond 32,767 (`For i = 1 To 40000`) was stopped with an overflow by mistake; that is put right.
- Több Excel-makró futtatható: saját típus (`Type`), osztálymodul, `Property`, `Implements`, saját esemény (`RaiseEvent`, `WithEvents`), `GoSub`,
  `On … GoTo`, `Static`, állandó hosszú szöveg (`String * 10`), `LSet`, `RSet`, `Error`, `lista!név`. / More macros of Excel can be run: types of
  their own (`Type`), class modules, `Property`, `Implements`, events of their own (`RaiseEvent`, `WithEvents`), `GoSub`, `On … GoTo`, `Static`, texts of a
  fixed length (`String * 10`), `LSet`, `RSet`, `Error`, `list!name`.
- Biztonsági javítás: egy fájlban lévő betűtípusnév eddig egy másik géphez vagy mappához is vezethetett, és a program onnan próbálta volna betölteni a
  betűket. Most csak közönséges név számít. / A security fix: the name of a font in a file could lead to another computer or folder until now, and the
  program would have tried to fetch the letters from there. Now only ordinary names count.
- Képek, diagramok és szeletelők, amelyek nem méreteződnek a cellákkal, akkor is megtartják a méretüket, ha alattuk sorok tűnnek el (például szűréskor). /
  Pictures, charts and slicers that are not sized with the cells keep their size when rows under them are hidden, by a filter for example.
- Dátumra szűrt oszlop az Excelben is dátumként szűrődik. / A column filtered by days is filtered by days in Excel, too.
- Olyan kimutatás, amelynek a szűrőjében előbb több, majd egyetlen elem volt kiválasztva, az Excelnek sérült fájlt adott; javítva. / A pivot table whose
  filter had several items chosen and then a single one made a file Excel took for damaged; that is put right.
- A mai Excellel készült kimutatások egyikét sem frissítette a program egy ártalmatlan verzióbejegyzés miatt; most már igen. / Pivot tables made
  with today's Excel were never refreshed because of a harmless note about its version; now they are.
- Csökkenő sorrendnél az egyforma eredmények sorrendje olyan, mint az Excelben. / Equal results in descending order stand as in Excel.
- Nagyon nagy betűnél a fájlról szóló üzenet mellett is látszik a munkalap. / With very large letters the sheet can be seen beside the
  notice about the file, too.
- Valódi Excellel kipróbálva, és amit az Excel sérültnek vett, kijavítva: / Tried with Excel itself, and what Excel took for damaged is put right:
  - diagram, amelynek a számai között hiba áll (például `#ZÉRÓOSZTÓ!`); / a chart with an error among its numbers (`#DIV/0!`, for example);
  - szűrő, amely egy táblázat fölötti sorból indulva a táblázatra is rákerült; / a filter that began in a row above a table and lay over the table, too;
  - szűrt lista, amely az alatta lévő táblázatig nőtt: a szűrő megáll a táblázat előtt; / a filtered list that has grown down to a table: its filter stops before the
    table;
  - hivatkozás olyan munkalapra, amelynek a neve oszlop- vagy sorszámnak látszik (például `C3PO`, `R2D2`); / a reference to a sheet whose name looks like the
    number of a column or row (`C3PO`, `R2D2`);
  - olyan képlet, amelyet a Mátrix értett, az Excel nem (például `=SOR(1)`, `=SZUMHA(A1:A3;1;)`): beíráskor most megmondja, mi a baj; / formulas Mátrix understood
    and Excel does not (`=ROW(1)`, `=SUMIF(A1:A3,1,)`, for example): what is wrong is told while typing;
  - kimutatás olyan listából, amelynek egyik oszlopában számok és dátumok is vannak; / a pivot table of a list with numbers and dates in one column;
  - új kimutatás: már nem kéri, hogy az Excel megnyitáskor frissítse, mert abba az Excel néha beleomlott. / a new pivot table no longer asks Excel to refresh it on
    opening, for Excel sometimes broke down over that.
- Ha egy képlet törölt cellákra hivatkozik, a `SZUMHA`, az `XKERES` és társai `#HIV!` hibát adnak, mint az Excel. / When a formula refers to deleted cells, `SUMIF`,
  `XLOOKUP` and others give `#REF!`, as Excel does.
- Más programmal készült fájl, amelyből kimaradt a tömbképletek eredménye, most már menthető: eddig a mentés utáni ellenőrzés tévesen
  hibát jelzett. / A file of another program without the results of its array formulas can be saved now: the check after saving took
  that for a fault.
- A függvények határesetei az Excelhez mérve (több mint 600 kiszámoltatott képlet): az `ÁTHELYEZ` és az `ELTÁVOLÍT` eredménye cellaként is használható
  (`DARABTELI(ELTÁVOLÍT(A:A;1);"x")`), a `SZUM(SOR(A1:A9))` mind a kilenc sort összeadja, a `SZUMHATÖBB` és társai eltérő méretű tartományoknál
  hibát adnak, a `KICSI` lefelé kerekíti a sorszámot, a `RÓMAI` a rövidebb alakokat is tudja, a `{IGAZ\HAMIS}` beírható; pontosabb az
  `ISO.HÉT.SZÁMA`, `LKO`, `LKT`, `T.PRÓB`, `Z.PRÓB`, `KHINÉGYZET.PRÓBA`, `NEGBINOM.ELOSZLÁS`, `FKERES`, `XKERES`, `DÁTUM`, `IDŐ`, `ÁTLAGA` és még húsz. / The edges of the
  functions measured with Excel (more than 600 formulas worked out by it): what `TAKE` and `DROP` give can be used as cells
  (`COUNTIF(DROP(A:A,1),"x")`), `SUM(ROW(A1:A9))` adds up all nine rows, `SUMIFS` and the like give an error for ranges of different size, `SMALL`
  rounds its number down, `ROMAN` knows the shorter forms; `ISOWEEKNUM`, `GCD`, `LCM`, `T.TEST`, `Z.TEST`, `CHISQ.TEST`, `NEGBINOM.DIST`, `VLOOKUP`,
  `XLOOKUP`, `DATE`, `TIME`, `AVERAGEA` and some twenty more are more exact.
- Az `ÖSSZ.MUNKANAP` egy elírt, több milliárdos dátumnál befagyasztotta a programot; most `#SZÁM!` hibát ad. / `NETWORKDAYS` froze the program for a mistyped day of
  thousands of millions; now it gives `#NUM!`.
- Kimutatás: a sorcímkék más számformátuma és az időközben kiürült lista sem akasztja meg a frissítést; ha a kimutatásnak más oszlopai lettek, a belőle készült
  diagramról a program szól. / Pivot tables: neither another number format for the labels nor a list that has been emptied stops a refresh; when a table has got other
  columns, the program tells about the chart made from it.
- Szűrő: ha egy oszlopban ugyanaz a nap dátumként és szövegként is szerepel, mindkettő látszik, ha kiválasztod. / Filter: when a column has the same day as a day and as
  a text, both are shown when it is chosen.
- Excel-makrók: az értékadás bal oldala a jobb oldal után számolódik ki, mint az Excelben (`a(n) = Kov()`); a `Len` a számok helyigényét adja; pontosabb a hetek száma
  (`Format`, `DatePart`), a `FormatNumber`, az `StrConv`, a 0. nap szövege; ami eltérne (például `Rows.Insert CopyOrigin`), annál megáll. / Macros of Excel: where a
  value goes is worked out after the value, as in Excel (`a(n) = Nxt()`); `Len` gives the room numbers take; the numbers of weeks (`Format`, `DatePart`),
  `FormatNumber`, `StrConv` and the text of day 0 are right; it stops at what would come out differently (`Rows.Insert CopyOrigin`, for example).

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
