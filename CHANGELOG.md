# Változások / Changes

## 0.3.0 – előkészítés alatt / in preparation

A 0.1.0 utáni első kiadás; 0.2.0 külön nem jelent meg. / The first release after 0.1.0; there was no separate 0.2.0.

**Röviden:** megnyitja a jelszavas, a régi (xls), a bináris (xlsb) és a LibreOffice-ban készült (ods) fájlokat, és a bankok „xls” néven adott letöltéseit. PDF-et ment. Megmutatja,
honnan jön egy szám, és kikeresi, mekkora szám kell egy kívánt eredményhez. Szűr szín, időszak és nagyság szerint, és egy-két mintából kitölti az oszlopot. Alakzatok, szövegdobozok, új
diagramfajták, trendvonal, szeletelők, jelölőnégyzetek, cellastílusok, lapvédelem, helyesírás-ellenőrzés. Az Excellel készült kimutatások is frissíthetők. Nagy táblázatnál sem áll meg az ablak, és a hosszú
műveletek megszakíthatók. Biztonsági javítás is van benne, ezért mindenkinek ajánlott.

**In short:** opens files with a password, old (xls) and binary (xlsb) ones, those of LibreOffice (ods), and what banks hand out as "xls". Saves PDF files. Shows where a number comes from, and finds the
number that leads to a wanted result. Filters by colour, period and size, and fills a column after one or two examples. Shapes, text boxes, new kinds of charts, trend lines, slicers, check boxes, cell styles,
protection of sheets, spelling. Pivot tables made in Excel can be refreshed. The window does not stop with large workbooks, and long operations can be called off. There is a security fix in it, so
everybody is advised to change to it.

### Biztonság / Security

- Szándékosan elrontott fájlok (egymásra hivatkozó nevek ezrei, végtelen nyomtatási terület, óriási képek, kusza rajzok, túlburjánzó stílusok) nem fagyasztják be a programot, és nem viszik el a memóriát. / Files made to do harm
  (thousands of names made of each other, print areas without end, huge pictures, tangled drawings, endless styles) neither freeze the program nor use up the memory.
- Biztonsági javítás: egy fájlban lévő betűtípusnév eddig egy másik géphez vagy mappához is vezethetett, és a program onnan próbálta volna betölteni a
  betűket. Most csak közönséges név számít. / A security fix: the name of a font in a file could lead to another computer or folder until now, and the
  program would have tried to fetch the letters from there. Now only ordinary names count.
- Idegen fájl megnyitásakor a program semmit nem tölt le: a weboldal képe, stíluslapja, kerete, a dokumentumban megnevezett másik fájl vagy cím érintetlen
  marad. / When a file from elsewhere is opened, nothing is fetched: pictures, style sheets and frames of a web page, other files or addresses a
  document names are left alone.
- Ha egy fájl a neve szerint xlsx, de valójában más van benne, felülírás előtt a program rákérdez, és másolatot ajánl. / When a file is called .xlsx but
  holds something else, the program asks before it writes over it, and offers a copy.

### Fájlok / Files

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
- Bankok és más programok fájljai: megnyílik a „xls” is, amely valójában weboldal (HTML), webarchívum (mht), XML-munkafüzet vagy szöveg; a program a fájl
  tartalmát nézi, nem a nevét, és megmondja, mi az. A weboldal táblázatánál a „Beolvasás beállításai” panelen átállítható, mit jelentenek a dátumok és
  az összegek. Ha egy weboldalban nincs táblázat (például a bank hibaüzenete), azt érthetően megírja. / Files of banks and other programs: an "xls" opens
  that is really a web page (HTML), a web archive (mht), an XML workbook or a text; what is in the file counts, not its name, and the program says what it
  is. For the table of a web page the panel behind "How to read it" sets what its dates and amounts mean. When a web page has no table (a message of the bank, for
  example), that is said in plain words.
- OpenDocument-munkafüzetek (ods, ots, fods; LibreOffice, OpenOffice) megnyitása: cellák, képletek, formázás, számformátumok, méretek, egyesítés, csoportok,
  jegyzetek, webhivatkozások, a fájlban lévő képek, nevek, szűrő, színezési és beviteli szabályok, nyomtatási beállítás, rögzített fejléc. Mentéskor új
  xlsx-fájl készül, az eredeti érintetlen; ami nem jön át (például diagram, alakzat, kimutatás, makró), azt a program felsorolja. / OpenDocument workbooks
  (ods, ots, fods; LibreOffice, OpenOffice) are opened: cells, formulas, formats, number formats, sizes, merged cells, groups, notes, web links, the pictures in
  the file, names, filter, colouring and input rules, page settings, frozen heads. Saving makes a new xlsx file, and the original is left alone; what does
  not come along (charts, shapes, pivot tables, macros, for example) is listed.
- Más programmal készült fájl, amelyből kimaradt a tömbképletek eredménye, most már menthető: eddig a mentés utáni ellenőrzés tévesen
  hibát jelzett. / A file of another program without the results of its array formulas can be saved now: the check after saving took
  that for a fault.

### Nagy táblázatok / Large workbooks

- Nagy táblázatnál a hosszú műveletek (rendezés, sorok beszúrása és törlése, kitöltés, beillesztés, csere, visszavonás, kimutatás…) alatt sem áll meg az ablak: nagy betűkkel kiírja, mit
  csinál és mióta, a többi ablak közben használható. A „Mégse” gomb vagy az Esc megszakítja, és a munkafüzet pontosan az előző állapotába kerül vissza; a megnyitás és a mentés is
  megszakítható, a régi fájl ilyenkor érintetlen. / In a large workbook the window no longer stops during long operations (sorting, putting rows in and taking them out, filling, pasting,
  replacing, undoing, pivot tables…): it says in large letters what it is doing and for how long, and other windows can be used meanwhile. "Cancel" or Esc stops it, and the workbook is exactly
  what it was before; opening and saving can be stopped as well, and the old file stays untouched then.
- Hosszú listában a szűrő panelje gyorsabban nyílik, ha ugyanaz az érték sokszor szerepel. / In a long list the panel of the filter opens faster when the same values come again and again.

### Listák, másolás, kitöltés / Lists, copying, filling

- Szűrés szín szerint (a színezési szabályok színei szerint is), a legnagyobb vagy legkisebb 10, az átlag fölöttiek és alattiak, időszakok (e havi, múlt heti, idei,
  első negyedév…), és a dátumok évek, hónapok, napok szerint kinyitható listában. Az Excelben készült ilyen szűrőket a program most már alkalmazza is, nem csak megőrzi;
  a panel megmondja, mi szerint van szűrve az oszlop. / Filtering by colour (the colours of colouring rules, too), the largest or smallest 10, above and below the average,
  periods (this month, last week, this year, the first quarter…), and dates in a list that opens by years, months and days. Such filters made in Excel are now applied as well,
  not only kept; the panel tells what a column is filtered by.
- Rendezés szín szerint, a hét napjainak vagy a hónapoknak a sorrendjében, a cellák választéka szerint, saját sorrendben; egyszerre nyolc szempont is; és az oszlopok is
  rendezhetők. / Sorting by colour, in the order of the days of the week or of the months, by the choices of the cells, in an order of one's own; up to eight levels; and columns
  can be sorted as well.
- Beillesztés másképp: hozzáadás, kivonás, szorzás, osztás az ott lévő számokkal, hivatkozásként, oszlopszélességgel, szegélyek nélkül, számformátummal, csak a jegyzetek vagy a
  beviteli szabályok, az üres cellák kihagyásával. / Pasting in other ways: adding to, subtracting from, multiplying and dividing the numbers that are there, as links, with the
  widths of columns, without borders, with number formats, only the notes or the input rules, leaving out empty cells.
- A kijelölt cellák a keretüknél fogva egérrel áthelyezhetők, Ctrl billentyűvel másolhatók; ha ott már van valami, a program megkérdez. / Selected cells can be moved with the
  mouse by their frame, and copied with Ctrl; if there is something already, the program asks.
- Kitöltés: dátumok folytatása munkanapokkal, havonta, évente; a vegyes oszlopok minden része folytatódik (`1, x` után `2, x`), és a „7 alma”, „1. hét”, „1. negyedév” is, úgy, ahogy az
  Excelben. / Filling: dates go on by working days, months and years; every part of a mixed column goes on (`1, x` is followed by `2, x`), and so do "7 apples", "Week 1", "Q1", as in Excel.
- Villámkitöltés (Ctrl+E): egy-két mintából kitölti az oszlopot, és meg is mondja, mit értett belőle; a kijavított sorból is tanul. Makróból is: `Range.FlashFill`, `AutoFill …, xlFlashFill`. / Flash fill (Ctrl+E): fills a column after one or two
  examples and tells what it has understood; it learns from a row that is corrected. From macros, too: `Range.FlashFill`, `AutoFill …, xlFlashFill`.
- Saját kitöltési listák: a sarkánál fogva lehúzott név után a lista többi tagja következik; rendezéskor is választhatók. / Fill lists of your own: a name pulled down by its corner is followed by the others of its list; they can be chosen for sorting, too.
- Rendezéskor a kézzel elrejtett sorok is a helyükön maradnak, és a kötőjel, aposztróf csak akkor számít, ha minden más egyforma („co-op” a „coop” mellé kerül), mint az Excelben; a képletek
  összehasonlításai is így működnek. / When sorting, rows hidden by hand stay where they are as well, and hyphens and apostrophes only count when everything else is the same ("co-op" stands beside
  "coop"), as in Excel; comparisons in formulas work like this, too.
- Kivágott cellákból nem lehet többé „csak az értékeket” beilleszteni: eddig a program ilyenkor szó nélkül mindent áthelyezett. / "Values only" can no longer be pasted from cut cells: until now the
  program moved everything then, without a word.
- Szűrő: ha egy oszlopban ugyanaz a nap dátumként és szövegként is szerepel, mindkettő látszik, ha kiválasztod. / Filter: when a column has the same day as a day and as
  a text, both are shown when it is chosen.

### Számolás / Working out

- „Honnan jön?”: nyilak és egy lista mutatja, melyik cellákból számolódik egy szám és mi épül rá, egy kattintással oda-vissza lehet menni; hibánál azt is, mit
  jelent és hol keletkezik. „Lépésenként”: a képlet részenként kiszámolva. / "Where from?": arrows and a list show what a number is worked out from and what
  builds on it, with one press there and back; for an error also what it means and where it arises. "Step by step": a formula worked out part by part.
- „Célérték”: kikeresi, mennyinek kell lennie egy számnak, hogy egy képlet eredménye a kívánt legyen; leállítható, és nem ír be semmit kérdés nélkül. / "Goal": finds
  what a number has to be for a formula to give the wanted result; it can be stopped, and writes nothing in without being told to.
- „Nevek”: név cellának, számnak és képletnek is, megjegyzéssel; átnevezéskor minden képlet, szabály és diagram követi; látszik, hány képlet használja. Makróból is
  (`Names.Add`, `GoalSeek`). / "Names": for cells, numbers and formulas, with a note; when one is renamed, every formula, rule and chart follows; it is shown how many
  formulas use it. From macros, too (`Names.Add`, `GoalSeek`).
- 28 új függvény kötvényekhez, kincstárjegyekhez és értékcsökkenéshez (`ÁR`, `HOZAM`, `KAMATÉRZ`, `IDŐSZAKI.KAMAT`, `SZELVÉNYSZÁM` és társai); a hitelfüggvények is pontosabbak
  a határeseteknél (nagyon kicsi kamat, tört időszak, hiányzó érték). Több mint 44 ezer képlet az Excellel összemérve. / 28 new functions for bonds, treasury bills and
  depreciation (`PRICE`, `YIELD`, `DURATION`, `ACCRINT`, `COUPNUM` and others); those for loans are more exact at the edges, too (very small rates, parts of a period, missing
  values). More than 44 thousand formulas compared with Excel.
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
- Ha egy képlet törölt cellákra hivatkozik, a `SZUMHA`, az `XKERES` és társai `#HIV!` hibát adnak, mint az Excel. / When a formula refers to deleted cells, `SUMIF`,
  `XLOOKUP` and others give `#REF!`, as Excel does.

### Kinézet, védelem, helyesírás / Looks, protection, spelling

- Lapvédelem a véletlen átírás ellen: megadható, mely cellákba lehessen írni és mit lehessen még csinálni (szűrés, rendezés, sorok, kinézet…), jelszóval vagy anélkül, úgy, ahogy az Excel
  érti; a képlet elrejthető, a munkalapok sorrendje és neve külön lezárható. A jelszó nélkül a visszavonás sem nyitja ki. Az Excelben megadott engedélyeket is betartja: eddig védett lapon semmit nem engedett. /
  Protection of a sheet against changes by mistake: which cells can be written into and what else can be done (filtering, sorting, rows, looks…), with a password or without, as Excel understands it; a formula can
  be hidden, and the order and names of the sheets locked. Undoing does not open it without the password either. What was allowed in Excel is allowed here as well: until now nothing was on a protected sheet.
- Betűk egy cellán belül: félkövér, színes vagy más méretű szavak, felső és alsó index (m², H₂O), a cellában beírás közben vagy a panelen. Ezek a fájlokból eddig nem mind látszottak. / Letters inside a cell: words that
  are bold, coloured or of another size, letters above and below the line (m², H₂O), while typing or in a panel. Not all of them were shown from files until now.
- Cellastílusok: az Excel saját stílusai és sajátok; a stílus átírásával minden cellája változik. / Cell styles: those of Excel and your own; when a style is changed, all its cells change.
- Jelölőnégyzet a cellában, ahogy a Microsoft 365 készíti: kattintással, szóközzel, több is egyszerre. / Check boxes in cells, as Microsoft 365 makes them: ticked with a click or the space bar, several at once.
- Helyesírás-ellenőrzés (F7) a cellákban és az alakzatokon, a Windows szótárával; ha ahhoz a nyelvhez nincs szótár, a program megmondja, hol lehet feltenni. Semmit nem tölt le és nem telepít. / Spelling (F7) in cells and on shapes, with the
  dictionary of Windows; when there is none for a language, the program says where one can be added. It downloads and installs nothing.
- A hónap rövid neve (`mmm`, `hhh`) magyarul pont nélkül áll, mint az Excelben: „márc”; a saját dátumformáinkban a pont megmarad. / The short name of a month (`mmm`) has no full stop in Hungarian, as in Excel; the
  formats of days this program offers keep it.

### Diagramok, alakzatok, képek / Charts, shapes, pictures

- Új diagramfajták: vízesés, hisztogram, buborék, sugár, oszlopok vonallal; egy-egy adatsor lehet oszlop, vonal vagy terület, saját számokkal a jobb
  oldalon. Ezek a fájlokban is látszanak, eddig felirat állt a helyükön. / New kinds of charts: waterfalls, histograms, bubbles, radars, columns with a
  line; each series can be columns, a line or an area, with numbers of its own on the right. Those in files are shown as well, where a label stood before.
- Trendvonal: egyenes, hajló, gyorsuló, lassuló, hatványgörbe és mozgóátlag, a jövőbe meghosszabbítva is, egyenlettel; a fájlokban lévők is látszanak. /
  Trend lines: straight, bending, speeding up, slowing down, of a power, and moving averages, also on into the future, with their equation; those in files
  are shown, too.
- Diagram másolása, kivágása és beillesztése diagramként; más programba továbbra is képként kerül. A munkalap másolatába a diagramok is átkerülnek. / Charts are
  copied, cut and pasted as charts, and as pictures into other programs as before. Charts come along when a sheet is copied.
- Kis diagram egy cellában (értékgörbe) készíthető, átírható és törölhető; kitöltéskor és másoláskor a cellával megy. / Sparklines are made, changed and deleted;
  they go along when their cells are filled or copied.
- Alakzatok, nyilak, vonalak, szövegdobozok: 40-féle készíthető; szín, vonal, nyílhegy, betűk, átlátszóság, forgatás, tükrözés, egymás elé és mögé, másolás másik munkafüzetbe is. Az Excelben készült alakzatok is látszanak (színátmenet, árnyék,
  csoport, SmartArt), és átírhatók; papíron és PDF-ben is, ahol eddig üres keret állt. A körvonalakat 364 mintán az Excelével vetettük össze. / Shapes, arrows, lines, text boxes: 40 kinds can be made; colour, line, arrow heads, letters,
  transparency, turning, mirroring, in front of and behind each other, copying into another workbook as well. Shapes made in Excel are shown (passages of colour, shadows, groups, SmartArt) and can be changed; on paper and in PDF files, too, where
  an empty frame has stood until now. The outlines are compared with those of Excel in 364 samples.
- A fekvő számtengelyen (sáv-, pont- és buborékdiagram) annyi vonal van, mint az Excelben. Adat nélküli logaritmikus tengely nem ad hibás számokat. / An axis of
  numbers that lies (bar, scatter and bubble charts) has as many lines as in Excel. A logarithmic axis without values no longer shows wrong numbers.
- Képek, diagramok és szeletelők, amelyek nem méreteződnek a cellákkal, akkor is megtartják a méretüket, ha alattuk sorok tűnnek el (például szűréskor). /
  Pictures, charts and slicers that are not sized with the cells keep their size when rows under them are hidden, by a filter for example.

### Kimutatások, szeletelők / Pivot tables, slicers

- A mai Excellel készült kimutatások egyikét sem frissítette a program egy ártalmatlan verzióbejegyzés miatt; most már igen. / Pivot tables made
  with today's Excel were never refreshed because of a harmless note about its version; now they are.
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
- Kimutatás szeletelője olyan oszlopnál, amelyben számok és dátumok is vannak: a szám számként áll a gombon, nem 1900-as dátumként. / The slicer of a pivot table by a column with numbers and dates: a number stands
  on its button as a number, not as a day of 1900.
- Kimutatás: a sorcímkék más számformátuma és az időközben kiürült lista sem akasztja meg a frissítést; ha a kimutatásnak más oszlopai lettek, a belőle készült
  diagramról a program szól. / Pivot tables: neither another number format for the labels nor a list that has been emptied stops a refresh; when a table has got other
  columns, the program tells about the chart made from it.
- Csökkenő sorrendnél az egyforma eredmények sorrendje olyan, mint az Excelben. / Equal results in descending order stand as in Excel.

### Nyomtatás és PDF / Printing and PDF

- Nyomtatás és PDF: a program maga készít PDF-et, a szövege kereshető, a hivatkozásai működnek. Egyszerre nyomtatható az egész munkafüzet vagy a
  kiválasztott munkalapjai, folyamatos oldalszámozással, mindegyik a maga papírján. Saját fejléc és lábléc hat helyre, oldalszámmal, dátummal,
  a munkalap és a fájl nevével; más fejléc az első oldalra. Kézi oldaltörés, amely a munkalapon is látszik, és az oldalak széle bekapcsolható.
  Igazítás megadott számú oldalra; ismétlődő oszlopok; több nyomtatási terület, mindegyik külön oldalon; jegyzetek a lista végén; nyomtatás
  háttérszínek nélkül. / Printing and PDF: the program makes PDF files itself, with text that can be searched and links that work. The whole workbook or
  chosen sheets are printed in one go, with page numbers that go on, each sheet on its own paper. Words of your own above and below the pages in six
  places, with page numbers, dates, the names of the sheet and the file; none on the first page if you like. Page breaks set by hand, which can be
  seen on the sheet, and the edges of all pages on request. Fitting to a number of pages; columns repeated on every page; several print areas, each
  on pages of its own; notes in a list at the end; printing without background colours.
- A lapok ott végződnek, ahol az Excelben: a papíron a sorok magassága és az oszlopok szélessége az Excel (mért) szabályát követi, így egy ott egy
  lapra férő lista itt is egy lapra fér. Az a munkalaposzlop, amelyről a fájl nem mond semmit, a képernyőn is olyan széles, mint az Excelben. /
  Pages end where they end in Excel: on paper the heights of rows and the widths of columns follow Excel's rule, found by measuring, so a list
  that fits on one page there fits on one page here. A column of which the file says nothing is as wide as in Excel, on the screen, too.

### Az Excel makrói / Macros of Excel

- Az Excel-makrók írójának saját ablakai (UserForm) megnézhetők: képen, úgy, ahogy az Excel mutatná, mellettük felsorolás arról, mi van rajtuk, és út a
  hozzájuk tartozó makrókhoz. / Windows made by the author of macros of Excel (UserForm) can be looked at: a picture of each as Excel would
  show it, beside it a list of what is on it, and the way to its macros.
- Az ilyen ablakot használó makrók futtathatók is, ugyanúgy egyenként adott engedéllyel. Szövegmező, gomb, jelölőnégyzet, választógomb, lista,
  lenyíló lista, keret, lapok, görgetősáv, léptető, kép; az események az Excelben mért sorrendben követik egymást. Az ablak nagyítható, egér nélkül és
  képernyőolvasóval is használható, és mindig leállítható; ami rajta történt, lépésenként vonható vissza. / Macros that use such windows can be run as
  well, each with your permission as before. Boxes for text, buttons, boxes to tick, option buttons, lists, drop-down lists, frames, pages, scroll bars,
  spin buttons, pictures; events come in the order measured with Excel. A window can be made larger, works without a mouse and with a
  screen reader, and can always be stopped; what was done on it is undone step by step.
- Több Excel-makró futtatható: saját típus (`Type`), osztálymodul, `Property`, `Implements`, saját esemény (`RaiseEvent`, `WithEvents`), `GoSub`,
  `On … GoTo`, `Static`, állandó hosszú szöveg (`String * 10`), `LSet`, `RSet`, `Error`, `lista!név`. / More macros of Excel can be run: types of
  their own (`Type`), class modules, `Property`, `Implements`, events of their own (`RaiseEvent`, `WithEvents`), `GoSub`, `On … GoTo`, `Static`, texts of a
  fixed length (`String * 10`), `LSet`, `RSet`, `Error`, `list!name`.
- Az Excel-makrók eredménye össze van mérve a valódi Excellel: 50 000 kifejezés és több tucat makró, néhány leírt kivétellel, ugyanazt adja, mint ott. Amit ez kijavított: a
  `Mid(szöveg, 5) = …` hossz nélkül, a `Select Case` szöveg és szám között, a dátumok szövegből (`CDate`, `IsDate`), a kis számok szövege (`0,00001`), a
  `Null`, a `Format` számos formája, a hétszámok, a `For` ciklus vége `Byte`, `Single` és típus nélküli számlálónál, a szomszéd cella szegélye, az oszlopszélesség, a cellába írt
  szöveg és pénz, a `WorksheetFunction.Text` és társai. / The results of macros of Excel are measured against Excel itself: 50,000 expressions and dozens of macros give the
  same as there, but for a few exceptions that are written down. What this has put right: `Mid(text, 5) = …` without a length, `Select Case` between texts and numbers, days out of texts (`CDate`, `IsDate`), small numbers as texts (`0.00001`), `Null`,
  many forms of `Format`, numbers of weeks, the end of `For` with a counter that is a `Byte`, a `Single` or has no type, the border of the cell beside, widths of columns, texts and
  money put into cells, `WorksheetFunction.Text` and its like.
- A makrók ablakainak (UserForm) eseményei az Excelben mért sorrendben jönnek akkor is, amikor maga a makró nyitja, zárja és tölti ki őket; az `Unload Me` után a makró már nem áll meg, és a cellához
  kötött mező követi a celláját. / Windows of macros (UserForm) hear of things in the order measured in Excel also when the macro itself opens, closes and fills them; a macro goes on behind
  `Unload Me`, and a box bound to a cell follows it.
- Excel-makrók: az értékadás bal oldala a jobb oldal után számolódik ki, mint az Excelben (`a(n) = Kov()`); a `Len` a számok helyigényét adja; pontosabb a hetek száma
  (`Format`, `DatePart`), a `FormatNumber`, az `StrConv`, a 0. nap szövege; ami eltérne (például `Rows.Insert CopyOrigin`), annál megáll. / Macros of Excel: where a
  value goes is worked out after the value, as in Excel (`a(n) = Nxt()`); `Len` gives the room numbers take; the numbers of weeks (`Format`, `DatePart`),
  `FormatNumber`, `StrConv` and the text of day 0 are right; it stops at what would come out differently (`Rows.Insert CopyOrigin`, for example).
- Excel-makrók: `AutoFill` minden fajtája (hónap, munkanap, év, formátum…), `AutoFilter` minden művelete az ikonokén kívül, `AutoFilter.Filters`, `ApplyFilter`, `PasteSpecial` művelettel és minden fajtával,
  `Paste Link:=True`, rendezés szín, lista (`CustomOrder`, `OrderCustom`, `AddCustomList`), kis- és nagybetű szerint és balról jobbra. Szűrt listában a több cellába írt érték csak a látszó sorokba kerül, és a szűrő az
  „egyenlő” feltételt a látszó szöveghez méri, mint az Excelben. Mind összemérve az Excellel. / Macros of Excel: all kinds of `AutoFill` (months, working days, years, formats…), all of `AutoFilter` but icons,
  `AutoFilter.Filters`, `ApplyFilter`, `PasteSpecial` with operations and of every kind, `Paste Link:=True`, sorting by colours, lists (`CustomOrder`, `OrderCustom`, `AddCustomList`), with the case of letters and from left to right.
  In a filtered list a value written into several cells only gets into the rows that can be seen, and "equal" is held against the text that is shown, as in Excel. All of it is measured against Excel.
- Excel-makrók: `Protect`, `Unprotect` minden engedéllyel és `UserInterfaceOnly`-val, `Characters`, `Superscript`, `Subscript`, `Style`, `FormulaHidden`; amit a védelem nem enged, azt a makró az Excel hibaszámával kapja meg.
  Jelszót makró sem kerülhet meg. / Macros of Excel: `Protect`, `Unprotect` with all permissions and `UserInterfaceOnly`, `Characters`, `Superscript`, `Subscript`, `Style`, `FormulaHidden`; what a protection refuses is told to
  a macro with the number Excel has for it. No macro gets past a password.
- Olyan Excel-makró, amelyben egy típus nélküli számláló 32 767 fölé ment (`For i = 1 To 40000`), hibásan túlcsordulással állt le; javítva. / A macro of
  Excel whose counter has no type and went beyond 32,767 (`For i = 1 To 40000`) was stopped with an overflow by mistake; that is put right.

### Javítva / Fixed

- Egész oszlop vagy sor áthelyezésekor a rá mutató képletek (`=SZUM(B:B)`) is követik; eddig a régi helyen maradtak, és nullát adtak. / When a whole column or row is moved, the formulas for it (`=SUM(B:B)`)
  follow; until now they stayed behind and gave zero.
- Szövegfájl és banki lista beolvasásakor a „1.”, „2.” sorszámok mellett is jól olvassa az ezres csoportokat („12.500” tizenkétezer-ötszáz); a dátumok oszlopát akkor is egyformán, ha „Összesen” sor áll alatta; a
  „08:30” is időpont; és a több pénznemben lévő összegek megtartják a sajátjukat. / Reading text files and lists of banks: thousands are read rightly beside line numbers such as "1.", "2." ("12.500" is twelve thousand five
  hundred in Hungarian); a column of days is read the same way when there is a line with a sum under it; "08:30" is a time, too; and amounts in several currencies keep their own.
- Szövegfájlba mentéskor akkor is szól, ha név, értékgörbe, védelem, szabály vagy cellán belüli kinézet veszne el, és ha a figyelmeztetés oka csak később keletkezett. / Saving as a text file also warns when names, sparklines,
  protection, rules or looks within a cell would be lost, and when the reason for the warning has come up only later.
- Képletben 255 betűnél hosszabb szöveget nem fogad el, mert attól az Excel az egész fájlt sérültnek veszi. / Texts of more than 255 letters are refused in formulas: Excel would take the whole file for damaged.
- Valódi Excellel kipróbálva, és amit az Excel sérültnek vett, kijavítva: / Tried with Excel itself, and what Excel took for damaged is put right:
  - diagram, amelynek a számai között hiba áll (például `#ZÉRÓOSZTÓ!`); / a chart with an error among its numbers (`#DIV/0!`, for example);
  - szűrő, amely egy táblázat fölötti sorból indulva a táblázatra is rákerült; / a filter that began in a row above a table and lay over the table, too;
  - szűrt lista, amely az alatta lévő táblázatig nőtt: a szűrő megáll a táblázat előtt; / a filtered list that has grown down to a table: its filter stops before the
    table;
  - hivatkozás olyan munkalapra, amelynek a neve oszlop- vagy sorszámnak látszik (például `C3PO`, `R2D2`); / a reference to a sheet whose name looks like the
    number of a column or row (`C3PO`, `R2D2`);
  - olyan képlet, amelyet a Mátrix értett, az Excel nem (például `=SOR(1)`, `=SZUMHA(A1:A3;1;)`): beíráskor most megmondja, mi a baj; / formulas Mátrix understood
    and Excel does not (`=ROW(1)`, `=SUMIF(A1:A3,1,)`, for example): what is wrong is told while typing;
  - szám vagy dátum egy táblázat összesítő sorában (mostantól képletként kerül oda, így szám is marad); / a number or a date in the row of totals of a table (it is
    kept as a formula from now on, and so stays a number);
  - kimutatás olyan listából, amelyben egy képlet eredményének nem volt helye (`#KIBONTÁS!`); / a pivot table of a list with a result that had no room (`#SPILL!`);
  - több cellát kitöltő képlet (például `=EGYEDI(…)`) egy táblázaton belül: most `#KIBONTÁS!` áll ott, ahogy az Excelben; / a formula that fills several cells (`=UNIQUE(…)`, for example) within a table: it shows
    `#SPILL!` now, as in Excel;
  - kimutatás olyan listából, amelynek egyik oszlopában számok és dátumok is vannak; / a pivot table of a list with numbers and dates in one column;
  - új kimutatás: már nem kéri, hogy az Excel megnyitáskor frissítse, mert abba az Excel néha beleomlott. / a new pivot table no longer asks Excel to refresh it on
    opening, for Excel sometimes broke down over that.
- Olyan kimutatás, amelynek a szűrőjében előbb több, majd egyetlen elem volt kiválasztva, az Excelnek sérült fájlt adott; javítva. / A pivot table whose
  filter had several items chosen and then a single one made a file Excel took for damaged; that is put right.
- Dátumra szűrt oszlop az Excelben is dátumként szűrődik. / A column filtered by days is filtered by days in Excel, too.
- Olyan táblázatoszlopra mutató képlet, amelynek a neve szóközzel kezdődik, megnyitás után is működik; a lap tetejére csúszott oldaltörés nem kerül a fájlba (az Excel hibásnak vehette). / A formula for a column whose name
  begins with a space still works after opening the file; a page break that has slipped to the top of the sheet is not saved (Excel might have taken the file for damaged).
- Javítva a nyomtatásban: a több lapra igazított munkalap egyetlen lapra zsugorodott; több nyomtatási terület helyett az egész lap nyomtatódott, és a
  terület nem követte a beszúrt sorokat; az ismétlődő sorok beállítása elvitte az ismétlődő oszlopokat; az első és a páros oldal saját fejléce, a fejléc
  színe és képe elmaradt; a fejléc nem a munkafüzet betűjével készült. / Put right in printing: a sheet fitted to several pages was squeezed onto one;
  instead of several print areas the whole sheet was printed, and they did not go along with rows put in; setting the repeated rows took away the
  repeated columns; the headers of the first and of even pages, and the colours and pictures of headers were left out; headers were not written in the
  font of the workbook.
- Javítva: a munkafüzet egy helyére mutató hivatkozás egy képen vagy alakzaton elromlott, ha a lapra új kép vagy diagram került; a cella szövegét mutató alakzat nem követte a beszúrt sorokat; az elforgatott, tükrözött, körbevágott képek most úgy
  látszanak, ahogy az Excelben; a diagramok árnyalatai az Excel színeivel egyeznek. / Fixed: a link of a picture or shape to a place in the workbook broke when a new picture or chart was put on the sheet; a shape showing the text of a cell did not follow
  rows put in; turned, mirrored and cropped pictures are shown as in Excel; the tints of charts are the colours of Excel.
- Javítva: a „990,-” összeg szövegfájlból mínusznak látszott; az Excelből másolt táblázat egymás melletti üres cellái összevonva kerültek be. / Fixed: the
  amount "990,-" in a text file was taken for a negative one; empty cells beside each other in a table copied from Excel came in merged.
- Nagyon nagy betűnél a fájlról szóló üzenet mellett is látszik a munkalap. / With very large letters the sheet can be seen beside the
  notice about the file, too.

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
