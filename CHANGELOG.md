# Változások / Changes

## 0.4.0 – 2026-12-29

A 0.1.0 utáni első kiadás: a 0.3.0 külön nem jelent meg, minden, ami lentebb nála áll, ebben is benne van. / The first release after 0.1.0: there was no separate 0.3.0, and everything written under it below is
in this one.

**Röviden:** megnyitja a jelszavas, a régi (xls), a bináris (xlsb) és a LibreOffice-ban készült (ods) fájlokat, és a bankok „xls” néven adott letöltéseit; PDF-et ment. Több munkalapra ír egyszerre, és összeadja őket. A
képernyőn is mutatja, hol törik az oldal, és kettéosztható az ablaka. Kimutatásdiagram, kézi csoportok, saját számítások a kimutatásban; árfolyam-, tölcsér-, doboz- és más új diagramok, hibasáv, trendvonal; ábrák
szavakból, ikonok, alakzatok közti vonal. „Mi lenne, ha” táblázat, esetek és előrejelzés. Hullámos vonallal jelzi az elírást, kis jellel a gyanús cellát. Az Excel-makrók közül az is fut, amelyik magától indul,
diagramot vagy kimutatást készít, de csak ha megengeded. Sok hibát kijavít, köztük olyat is, amelytől a program bezárult, adat veszett el, vagy az Excel sérültnek mondta a fájlt; és egy biztonsági hibát. Ezért
mindenkinek ajánlott.

**In short:** opens files with a password, old (xls) and binary (xlsb) ones, those of LibreOffice (ods), and what banks hand out as "xls"; saves PDF files. Writes on several sheets at once, and adds them up. Shows on the
screen where pages end, and its window can be split. Charts of pivot tables, groups by hand and calculations of your own in them; stock, funnel, box and other new charts, error bars, trend lines; diagrams made of words,
icons, lines between shapes. "What if" tables, cases and forecasts. A wavy line shows a slip in a word, a small mark a suspicious cell. Macros of Excel that start by themselves, or make charts and pivot tables, run as
well, but only when you allow it. Many mistakes are put right, among them some that closed the program, lost data, or made Excel call a file damaged; and one of security. So everybody is advised to change to it.

### Amit mindenképp tudj meg róla / What was put right first

Ezek a hibák a letölthető 0.1.0-ban is benne vannak. / These mistakes are in 0.1.0 as well.

- A „Részösszeg” panelen más összegfajtát választva a program azonnal bezárult, a mentetlen munkával együtt. / Choosing another kind of sum in the "Subtotals" panel closed the program at once, together with everything that was
  not saved.
- Ugyanígy bezárult, ha egy kész kimutatásnál olyan oszlopot választottál, amellyel nem fért volna el a lapon. Most megmondja, mi az akadály, és a kimutatás marad, ahogy volt. / It closed in the same way when you chose a column for
  a finished pivot table with which there would have been no room for it on the sheet. Now it says what stands in the way, and the pivot table stays as it was.
- A „Cellák formázása” panelen (Ctrl+1) beírt, szöveget is tartalmazó formátum (`0 kg`, `0 m`, `0 éves`) miatt az Excel sérültnek mondta az egész fájlt. Mostantól a szó magától idézőjelbe kerül, és amit az Excel nem ismer, azt a
  program nem fogadja el. A régebbi, ilyen fájlok megnyitás és mentés után rendben vannak. / A number format typed with a word in it (Ctrl+1) (`0 kg`, `0 m`, `0 years`) made Excel call the whole file damaged. Words get their
  quotation marks by themselves now, and what Excel does not know is not accepted. Older files of that kind are all right again once they are opened and saved.
- Egész oszlopot vagy sort másik munkafüzetbe másolva az a lap széléig ismétlődött, és felülírta, ami ott volt. / A whole column or row copied into another workbook was repeated to the edge of the sheet, over
  whatever stood there.
- Ha két, több cellát kitöltő képlet (`=SORSZÁMLISTA(…)`) közül sorokat töröltél, az egyik eredménye a másikra csúszott. / When rows between two formulas that fill several cells (`=SEQUENCE(…)`) were deleted, the results of one slid over
  those of the other.
- Az Adatok fül „Csoport” menüje nem nyílt meg. / The menu "Group" on the Data tab did not open.
- Ha a mentés közben a régi fájl cseréje félbeszakadt, előfordulhatott, hogy egyik sem maradt meg. Most az új mindig a helyére kerül. / When the exchange of the old file for the new one was broken off while saving, neither might have
  been left. Now the new one always gets into its place.

### Ha baj van / When something goes wrong

- Ha a Windows rajzoló része leáll (videokártya, képernyő, kevés memória), a program ablaka eddig mozdulatlan maradt. Most félreteszi a munkát, magától újraindul, megnyitja, ami nyitva volt, és elmondja, mi történt. / When the
  part of Windows that draws gives up (graphics card, display, too little memory), the window of the program used to stand still. Now it puts the work by, starts itself anew, opens what was open, and says what has
  happened.
- A Windows leállításakor minden ablak munkája külön félrekerül, akkor is, ha az egyiké nem sikerül. / When Windows is shut down the work of each window is put by, even if that of one of them fails.
- Amit a gép elfoglaltsága alatt gépelsz, nem vész el, ha a dolog rendben véget ér, és oda kerül, ahová írtad; ha mégsem fogadható el, a program megmondja. / What you type while the program is busy is not lost when all
  ends well, and gets where you were typing; when it cannot be taken, the program says so.
- A végtelenül számolódó színezési szabály nem fagyasztja le a munkalapot, a nyomtatást és a PDF-et: a program kihagyja, megmondja, melyik az, és az F9 újra megpróbálja. / A colouring rule that takes for ever no longer freezes
  the sheet, printing or the PDF: it is left out, the program says which one it is, and F9 tries it again.
- Nagyon nagy betűnél kis ablakban is marad hely a táblázatnak; a szerkesztőléc gépeléskor és az F5-re jelenik meg. / With very large letters in a small window there is room for the sheet; the formula bar appears while
  you type, and with F5.
- Egy ismeretlen szó a beállítások fájljában mindent elvitt, amit a programnak megtanítottál (szavak, javítások, listák). / One unknown word in the file of settings took away all the program had been taught (words,
  corrections, lists).
- Védett lapon a jegyzet panelje engedte a hosszú írást, majd eldobta. Most előre szól, és csak olvasható. / On a protected sheet the panel of notes let you write, and then threw it away. It says so before now, and can only be read.

### Munkalapok / Sheets

- Több munkalap együtt: a kipipált (vagy Ctrl, illetve Shift billentyűvel kiválasztott) lapokon egyszerre lehet írni, törölni, beilleszteni, kitölteni, formázni, sort, oszlopot, cellákat beszúrni,
  törölni, méretezni, elrejteni, és egyszerre nyomtathatók. Nagy betűs sáv mutatja, melyik lapok változnak, melyik cella, és mi áll benne a többin. Ha ott más adat van, a program előbb megkérdez. Egy
  lépésben visszavonható; ha az egyik lapon nem végezhető el, egyiken sem történik semmi. Védett lap nem lehet köztük. A mentett fájl az Excelben is csak egy kijelölt lappal nyílik. / Several sheets
  together: on the sheets that are ticked (or chosen with Ctrl or Shift) one can type, clear, paste, fill and format, put in, delete, size and hide rows, columns and cells at once, and print them together. A
  bar in large letters shows which sheets change, which cell, and what it holds on the others. When something else stands there, the program asks first. It is one step to undo; when it cannot be done on one of
  the sheets, nothing happens on any. Protected sheets stay out. The saved file opens with a single sheet selected in Excel, too.
- Az összes érintett lapon egyszerre beszúrt vagy törölt sort, oszlopot a több lapra szóló képlet (`=SZUM(Január:Március!B4)`) is követi, mint az Excelben. / Formulas over several sheets
  (`=SUM(January:March!B4)`) follow rows and columns that are put in or taken out on all of those sheets at once, as in Excel.
- Lapok összesítése: több munkalap számai egy lapon, összeg, átlag, darab, legnagyobb vagy legkisebb; hely vagy felirat szerint, a lapokat követő képletekkel vagy kész számokkal, új lapra vagy a kijelölt
  cellától. A program ajánlja, melyik lapokat és hogyan, előre megmutatja az eredmény elejét, és szól, ha a feliratok nem illenek össze. A lapok nem változnak, meglévő adatot csak kérdés után ír felül. / Adding
  up sheets: the numbers of several sheets on one, as sum, average, count, largest or smallest; by place or by labels, with formulas that follow the sheets or as finished numbers, on a new sheet or from the
  selected cell on. The program suggests which sheets and how, shows the beginning of the result before, and warns when the labels do not match. The sheets do not change, and what is there already is only
  written over after a question.

### Nézet / Views

- Kettéosztott ablak: két vagy négy rész, amely külön görgethető, így egy hosszú lista eleje és vége egyszerre látszik. A részek közti sáv egérrel húzható, a rajta lévő gombokkal is mozgatható, és egy
  gombbal megszüntethető. F6 visz át egyik részből a másikba. Az Excelben kettéosztott ablak itt is az, és a mentett fájl az Excelben is ugyanazt mutatja. / A split window: two or four parts that scroll on
  their own, so the beginning and the end of a long list are seen at once. The bar between them can be dragged with the mouse or moved with the buttons on it, and one button makes the window one again. F6 leads
  from one part to the other. A window that was split in Excel is split here, too, and a saved file shows the same in Excel.
- Oldaltörések nézete: látszik, melyik cella hányadik oldalra kerül és mi nem nyomtatódik; az oldaltörés egérrel, a panel gombjaival és billentyűzettel is áthelyezhető, a magától keletkező is. Ha így több kerül
  egy oldalra, mint amennyi elfér, a nyomtatás kisebb lesz, ahogy az Excelben is, és a program megmondja, mennyivel. A nyomtatás és a PDF ugyanezeket az oldalakat adja. / A view of the page breaks: it shows which
  cells get onto which page and what is not printed; a break can be moved with the mouse, with the buttons of a panel and with the keyboard, one that comes from the paper as well. When that puts more on a page than
  there is room for, everything is printed smaller, as in Excel, and the program says how much. Printing and the PDF give the same pages.
- Papírlapok nézete: a munkalap lapokra osztva látszik, margóval, fejléccel és lábléccel, ahogy nyomtatva lesz, és ugyanúgy szerkeszthető. / A view with sheets of paper: the sheet is seen divided into pages, with
  margins, header and footer, as it will be printed, and can be worked on as usual.
- Olyan cellába, amely az adott nézetben nem látszik (nincs a papírlapokon, vagy a rögzített sorok előtt van), nem lehet véletlenül írni, beilleszteni vagy törölni: a program szól, és megmondja, mit tehetsz.
  / Nobody can type, paste or delete by accident in a cell that is not seen in the view that is shown (it is on no sheet of paper, or before the frozen rows): the program says so, and what can be done about it.
- Mindhárom nézetnek saját nagyítása van, és a fájl megőrzi, melyik volt elöl. / Each of the three views has a zoom of its own, and the file keeps which one was shown.
- Az utolsó, teljesen üres oldalak nem nyomtatódnak ki, és a PDF-be sem kerülnek, mint az Excelben. / Blank pages at the end are not printed, nor do they get into the PDF, as in Excel.
- Teljes képernyő (F11): a táblázat az egész képernyőt kitölti; az Esc és egy mindig látható nagy gomb vezet ki belőle. / Full screen (F11): the sheet fills the whole screen; Esc and a large button that is always
  there lead out of it.
- Javítva: ha egy fájlt az Excel legörgetve mentett, és itt rögzítetted a fejlécét, az Excelben nem az első sor maradt a helyén, hanem az, amelyik mentéskor legfelül volt, a fölötte lévők pedig elérhetetlenek
  lettek. / Put right: when Excel had saved a file scrolled down and the header was frozen here, Excel did not keep the first row in place but the one that was at the top when it was saved, and nobody could
  get to the rows above it.
- Javítva: az Excelben legörgetett állapotban rögzített sorok és oszlopok itt is ugyanazok, és megnyitáskor ott folytatódik a lap, ahová görgetve volt. / Put right: rows and columns that were frozen in Excel while the
  sheet was scrolled are the same ones here, and the sheet opens where it was scrolled to.
- Javítva: az oldaltörés-nézetben mentett Excel-fájl nagyítása mentéskor nem írja át a szokásos nézetét. / Put right: saving a file that Excel had left in the page break view no longer changes the zoom of the usual
  view.

### Kimutatások / Pivot tables

- Elemek csoportosítása: egy oszlop kijelölt elemei egy csoportba kerülnek, saját névvel (a panelről vagy a kimutatásban kijelölve, jobb gombbal). A csoport átnevezhető, az elemei cserélhetők, megszüntethető; a
  lista új elemei egyedül állnak. / Putting items together: chosen items of a column become one group with a name of your own (from the panel, or selected in the pivot table, with the right button). A group can
  get another name or other items, and be taken apart; new items of the list stand alone.
- Saját számítás: új eredmény a kimutatás összegeiből (`Összeg / Darab`, `Összeg * 1,27`, `HA(…)`), beírva vagy gombokkal összerakva, azonnal látható eredménnyel. Átírható, átnevezhető, törölhető; egyik a
  másikra épülhet. / A calculation of your own: a new result from the sums of the pivot table (`Amount / Pieces`, `Amount * 1.27`, `IF(…)`), typed or put together with buttons, with the result seen at once. It
  can be changed, renamed and deleted, and one can stand on another.
- Saját részösszeg: a csoportok alatt összeg, darab, átlag, legnagyobb, legkisebb állhat, több is, vagy semmi. / Totals of your own: under the groups there can be sums, counts, averages, the largest, the
  smallest, several of them, or nothing.
- Az eredmények egymás alatt is állhatnak; a hónap és a negyedév év nélkül is választható (minden január együtt). / Results can stand one below the other; months and quarters can be had without their years (every
  January together).
- Amit eddig csak frissíteni lehetett, az a panelen is átrendezhető: a számított mezős, kézi csoportos, saját részösszeges, külön sorrendű vagy feltételű, egymás alá írt eredményű, sorok nélküli, több
  dátumszintű (év, negyedév, hónap) kimutatás is. Amiről a panelnek nincs választéka, az megmarad. Amit az Excel együtt nem számol jól, azt a program nem engedi, és megmondja, miért. / What could only be
  refreshed so far can be arranged anew in the panel: pivot tables with calculated fields, groups by hand, totals, orders or conditions of their own, results one below the other, without rows, or with
  several levels of dates (years, quarters, months). What the panel has no choice for stays. What Excel does not work out properly together is not done, and the reason is told.
- Kimutatásdiagram: a kimutatásból egy gombbal, vagy az új kimutatással együtt. Mindig ugyanazt mutatja, mint a kimutatás (átrendezés, csoportosítás, saját számítás, szeletelő, frissítés és visszavonás után
  is), az összesen sorok nélkül. A diagram alján nagy gombokkal választható, mi látszódjon (egér nélkül Alt+↓); a kimutatás ugyanabban a lépésben követi. A színek ahhoz tartoznak, amit mutatnak, nem a helyéhez.
  Sorok és oszlopok a panelen felcserélhetők. A kimutatás törlésekor a diagram megmarad az utolsó számaival. / Charts of pivot tables: made of the pivot table with one button, or together with a new one. Such a
  chart always shows what the table shows (after rearranging, grouping, calculations, slicers, refreshing and undoing as well), without the totals. With large buttons along its bottom one chooses what is
  seen (Alt+↓ without a mouse); the pivot table follows in the same step. Colours belong to what they show, not to its place. Rows and columns can be swapped in the panel. When the pivot table is deleted, the
  chart stays with its last numbers.
- Az Excelben készült kimutatásdiagram is követi a kimutatását: eddig a program az ilyen kimutatást nem engedte átrendezni, ha a diagramnak is változnia kellett volna. / Charts of pivot tables made in Excel follow their
  table, too; until now such a table could not be rearranged here when the chart would have had to change.
- Javítva: egy munkalap átnevezése után az Excelben készült kimutatásdiagram elvesztette a kapcsolatát a kimutatásával, és mentéskor az összesen sorok is belekerültek. / Put right: after a sheet had been renamed,
  a chart of a pivot table made in Excel lost its tie to the table, and saving put the rows with totals into it.
- Javítva: ha egy szeletelő két kimutatást szűr, és az egyik máshogy írja ki ugyanazokat a számokat vagy napokat, mindkettőben ugyanaz marad ki. / Put right: where one slicer filters two pivot tables and one of
  them writes the same numbers or days in another format, the same items are left out of both.
- Javítva: ha a szűrés után semmi nem marad egy összesen sorok nélküli kimutatásban, a mentett fájlban nem marad üres sorlista. / Put right: when a filter leaves nothing in a pivot table without totals, the saved
  file has no empty list of lines.
- Javítva: ha a kimutatásból kihagytad az „(üres)” elemet, frissítéskor nem jön vissza. / Put right: when you have left the “(blank)” item out of a pivot table, a refresh does not bring it back.
- Javítva, az Excelhez mérve: a százalékos, gyűjtött és helyezést mutató eredmények a saját részösszegek soraiban, a becsukott csoportokban, és ahol az összeg nulla vagy hiba; két üres sor egymás után; a
  mezőnevek nélküli kimutatás több eredménnyel; a „csak a legnagyobbak” a legbelső szint saját részösszegei mellett; az elemek sorrendje, ha egy oszlopban szám, szöveg és dátum is van. / Put right, measured
  with Excel: percentages, running results and ranks in rows with totals of their own, in closed groups, and where the total is nothing or an error; two empty lines one after the other; pivot tables without
  the names of their fields and with several results; “only the largest” beside totals of the innermost level; the order of items where a column holds numbers, texts and dates.
- Javítva: ha egy szeletelő két kimutatást szűr, és csak az egyik mutatja az oszlopát, az Excel frissítéskor a másikban is megtartja a szűrést. / Put right: where one slicer filters two pivot tables and
  only one of them shows its column, Excel keeps the other one filtered as well when it refreshes.
- Az IGAZ és HAMIS értékek szerint csoportosított, Excelben készült kimutatást is frissíti és átrendezi. / Pivot tables made in Excel that are grouped by TRUE and FALSE can be refreshed and arranged as
  well.

### Képletek / Formulas

- Gyanús cellák: kis jel a cella sarkában, ha elírás lehet benne (hibát adó képlet, a szomszédaitól eltérő képlet, beírt szám a képletek között, a lista végét kihagyó összeg, szövegként beírt szám vagy
  dátum). A cella melletti „?” gomb elmondja, miért, és ha van jobb, megmutatja; átírni csak gombnyomásra írja át. Egy gombbal elhallgattatható, ezt a fájl is megjegyzi, az Excel módján. Kódszámot,
  évszámos fejlécet, negyedéves részösszeget nem jelez. Kikapcsolható, papírra nem kerül. / Cells to check: a small mark in the corner when there may be a slip (a formula that gives an error, one that is not
  like its neighbours, a typed number among formulas, a sum that leaves out the end of its list, a number or date typed as text). The “?” button beside the cell tells why and shows something better if there is
  any; the cell is only changed when a button is pressed. One button silences it, and the file remembers that the way Excel does. Codes, years in headings and sums of quarters get no mark. It can be turned off
  and never gets onto paper.
- Képletnézet: a cellákban az eredmény helyett a képlet látszik, gombbal vagy Ctrl+Shift+K-val. Csak a nézet változik, a számok, az oszlopszélességek és a mentett fájl nem. / Formula view: the cells show
  their formulas in place of the results, with a button or Ctrl+Shift+K. Only the view changes, not the numbers, the widths of columns or the saved file.
- Más munkafüzetből vett számok frissítése: a „Más fájlok” gomb felsorolja a fájlokat a teljes helyükkel, és egyenként, gombnyomásra kiolvassa belőlük az értékeket; másik fájl is választható. Magától
  soha nem olvas, hálózati és internetes helyhez nem nyúl, a másik fájl nem változik, a makrói nem indulnak. Az ilyen képlet most a fájlban tárolt értékekkel is számol, tehát követi, ami mellette változik, és
  a fájl nevét írja ki a sorszáma helyett. / Reading numbers from another workbook again: “Other files” lists the files with the whole path to each and reads their values, one by one, when a button is pressed;
  another file can be chosen. Nothing is ever read by itself, places on a network or the internet are not touched, the other file does not change and its macros do not run. Such formulas are now worked out with
  the values kept in the file, so they follow what changes beside them, and show the name of the file in place of its number.
- Javítva: ha egy munkafüzetet, amely a mellette lévő fájlból vesz számokat, másik mappába mentettél, onnantól az ottani, azonos nevű fájlra mutatott. Most ugyanaz a fájl marad. / Fixed: a workbook that takes
  numbers from a file beside it pointed to a file of the same name in the new folder once it was saved into another one. Now it stays the same file.
- Javítva: rendezéskor a másik fájl cellájára mutató képlet másik cellára csúszott, ha a két munkalap neve megegyezett. / Fixed: when rows were sorted, a formula that reads a cell of another file slipped to
  another cell of it if the two sheets had the same name.
- Javítva: ha olyan képletet másoltál, amelyet a program nem tud kiszámolni (ismeretlen függvény, más fájl), a másolat az eredeti cella számát mutatta. Most hibajel áll ott, amíg nincs igazi eredménye. /
  Fixed: a copy of a formula the program cannot work out (an unknown function, another file) showed the number of the cell it was copied from. Now there is an error sign until it has a result of its own.

### Függvények / Functions

- **Figyelem, ez meglévő munkafüzetek eredményét is megváltoztathatja:** az üres cella üres marad azokban a listákban, amelyeket egy függvény ad (`FÜGG.HALMOZÁS`, `VÍZSZ.HALMOZÁS`, `SZŰRŐ`, `SORBA.RENDEZ`, `EGYEDI`,
  `SORVÁLASZTÁS`, `OSZLOPHOZ` és társaik); eddig nullának számított. Emiatt más lehet az átlaguk, a darabszámuk, a legkisebb értékük, a sorrendjük, és az, hogy `=""` igaz-e rájuk. Most ugyanaz jön ki, mint az Excelben
  (több mint 7000 képlettel összemérve), a színezési szabályokban, beviteli szabályokban és makrókban is. A cellában továbbra is 0 látszik, mint az Excelben. / **Mind that this may change results in workbooks you have:** an
  empty cell stays empty in the lists that a function gives (`VSTACK`, `HSTACK`, `FILTER`, `SORT`, `UNIQUE`, `CHOOSEROWS`, `TOCOL` and their like); it counted as a zero so far. So their average, their count, their smallest
  value, their order, and whether `=""` is true for them may be different. Now it is what Excel gives (compared with more than 7,000 formulas), in colouring rules, input rules and macros as well. The cell itself still
  shows 0, as in Excel.
- Új: `GROUPBY` és `PIVOTBY`, kimutatás egyetlen képlettel, valamint `PERCENTOF` és `TRIMRANGE`. A számolás nevét zárójel nélkül kell írni (`SZUM`), ugyanígy a `BYROW`, `BYCOL`, `MAP`, `REDUCE`, `SCAN` függvényben is. Az Excelnek csak a
  Microsoft 365-ös változata ismeri őket, és olyannal még nem volt próba; ha egy fájlban az Excel eredménye más, az marad. Régebbi Excelben az itt kiszámolt eredmény látszik, amíg újra nem számolja. / New: `GROUPBY` and `PIVOTBY`, a pivot table from a single formula, and `PERCENTOF` and `TRIMRANGE`.
  The name of the calculation is written without brackets (`SUM`), and so it is in `BYROW`, `BYCOL`, `MAP`, `REDUCE` and `SCAN`. Only the Excel of Microsoft 365 knows them, and none of these could be asked yet; where the result
  of Excel in a file is another one, that stays. An older Excel shows the results worked out here, until it works them out again.
- Ha egy ilyen képlet sokáig tart, az ablak nem áll meg: a számolás megszakítható, a régi eredmény marad, és jel figyelmeztet rá; az F9 kiszámolja. / When such a formula takes long, the window does not stop: the work can be
  called off, the old result stays, and a mark warns you; F9 works it out.
- Új: komplex számok (`KOMPLEX`, `KÉPZ.ÖSSZEG`, `KÉPZ.GYÖK` és a többi, összesen 26) és a Bessel-függvények. A számjegyeik az Excelével egyeznek. / New: complex numbers (`COMPLEX`, `IMSUM`, `IMSQRT` and the others, 26 in all)
  and the Bessel functions. Their digits are those of Excel.
- Új: `XMLSZŰRÉS`, amely a cellában lévő XML-szövegből keres ki értékeket. Fájlt, internetes címet soha nem nyit meg, akármi áll a szövegben, és a szándékosan felfújt szöveg sem állítja meg a programot. / New: `FILTERXML`, which
  finds values in a text of XML in a cell. It never opens a file or an address, whatever the text says, and a text that is blown up on purpose does not stop the program.
- Új: `ASC`, `KBKK`, `FONETIKUS`, `BAHTSZÖVEG`, `USDOLLAR`. / New: `ASC`, `DBCS`, `PHONETIC`, `BAHTTEXT`, `USDOLLAR`.
- Javítva: a begépelt „E12”, „e5” és hasonló kód nullává vált; most szöveg marad. / Put right: codes such as “E12” or “e5” became a zero when typed; now they stay texts.
- Javítva: `FKERES(…)&""` üres cellánál „0”-t adott; most üres szöveget, mint az Excel. / Put right: `VLOOKUP(…)&""` gave “0” for an empty cell; now it is an empty text, as in Excel.
- Javítva, az Excelhez mérve: a számok szöveggé alakításának utolsó jegyei (`=1E-10&""`), a `SIN`, `COS`, `TAN` utolsó számjegye, az `LKT`, `HARM.KÖZÉP`, `MÓDUSZ` üres és szöveges cellákkal, az egyetlen számmal megadott `INDEX`, és
  hogy egy listában melyik hiba kerül előre. / Put right, measured with Excel: the last digits of numbers that become texts (`=1E-10&""`), the last digit of `SIN`, `COS` and `TAN`, `LCM`, `HARMEAN` and `MODE` with empty cells and
  texts, `INDEX` with a single number, and which error of a list comes first.
- Javítva: ha egy olyan képletet töröltél, vagy írtál az eredményei közé, amelyet csak az Excel tud kiszámolni, a visszavonás nem hozta vissza az eredményeit. / Put right: when a formula only Excel can work out was
  deleted, or something typed among its results, undoing did not bring its results back.

### Mi lenne, ha? / What if?

- Esetek: néhány szám egy név alatt (például „óvatos terv”). Megmutatás előtt látszik, melyik cella mire változna és mi jönne ki; a képletek megmaradnak, hacsak külön nem kéred; az eredeti számokat a program
  elteszi, és egy visszavonás is visszahozza őket. Az összes eset egymás mellé tehető egy új lapon. Az Excelben készült eseteket („forgatókönyv”) is mutatja és írja, az Excel is megnyitja az itt készülteket. /
  Cases: a few numbers under a name (“careful plan”, for example). Before one is shown you see what each cell would change to and what would come out; formulas stay unless you ask for it; the original numbers
  are put aside, and one step back brings them back as well. All cases can be put side by side on a new sheet. Those made in Excel (“scenarios”) are shown and changed as well, and Excel opens the ones made here.
- „Mi lenne, ha” táblázat: mennyi lenne egy vagy több eredmény sok különböző számmal, vagy két szám minden párosításával. Ugyanaz, mint az Excel adattáblája (`{=TÁBLA(…)}`): az ott készültek eddig csak
  megmaradtak a fájlban, most itt is újraszámolódnak. Ha a kiszámolása sokáig tart, a régi számok maradnak, és jel figyelmeztet rá. / “What if” table: what one result, or several, would be with many different
  numbers, or with every pair of two numbers. It is the data table of Excel (`{=TABLE(…)}`): those made there only stayed in the file so far, and are now worked out here as well. When that takes long, the old
  numbers stay, and a mark warns you.
- Előrejelzés: hogyan folytatódna egy lista, diagrammal, új lapon. Megmondja, mennyire biztos, észreveszi az ismétlődést (például az évszakokat), és szól, ha kevés vagy hiányos az adat. / Forecast: how a list would
  go on, with a chart, on a new sheet. It tells how certain that is, sees what comes again (the seasons, for example), and warns when there are few values or some are missing.
- Új függvények: `FORECAST.ETS`, `FORECAST.ETS.CONFINT`, `FORECAST.ETS.SEASONALITY`, `FORECAST.ETS.STAT` (a magyar Excelben is ez a nevük). A számaik az Excelével egyeznek; csak az ismétlődés hosszát ismerik fel néha
  másképp, ezért ha az számít, írd ki. / New functions: `FORECAST.ETS`, `FORECAST.ETS.CONFINT`, `FORECAST.ETS.SEASONALITY`, `FORECAST.ETS.STAT`. Their numbers are those of Excel; only the length of what comes again is
  now and then found to be another one, so write it out when it matters.
- A `FORECAST.LINEAR` a magyar felületen is ezen a néven látszik, mint a magyar Excelben; a régi név (`ELŐREJELZÉS.LINEÁRIS`) begépelve továbbra is jó. / `FORECAST.LINEAR` has its own name in Hungarian as well, as in the
  Hungarian Excel; the old one is still understood when typed.
- A „Célérték” a „Mi lenne, ha…” gomb alá került. / “Goal” is under the “What if…” button now.

### Diagramok / Charts

- Kilenc új fajta: árfolyam, tölcsér, fatérkép, napkitörés, doboz, felület, szintvonalak, sávok vonallal, oszlopok pontokkal (összesen 26). A fájlokban is látszanak és átírhatók; eddig felirat állt a
  helyükön. A panel először a gyakori tizenkettőt mutatja, a többit egy gomb; a ritkábbaknál azt is leírja, hogyan kell olvasni őket. / Nine new kinds: stock charts, funnels, treemaps, sunbursts, boxes,
  surfaces, contour lines, bars with a line, columns with points (26 in all). They are also shown and changed in files, where a caption stood in their place. The panel shows the twelve usual ones first and
  the others with a button, and tells how to read the rarer ones.
- Árfolyamdiagram: a program a fejlécekből (vagy a szokásos sorrendből) felismeri, melyik oszlop a nyitó, a legmagasabb, a legalacsonyabb, a záró ár és a forgalom, bármilyen sorrendben állnak, és kiírja,
  mit minek vett. / Stock charts: the headings (or the usual order) tell which column is the opening, highest, lowest and closing price and the volume, in whatever order they stand, and the panel says what
  it has taken for what.
- Dobozdiagram: a negyedek kétféleképpen számolhatók, mint az Excelben; kérhetők a kiugró értékek, az átlag, az átlagok vonala és minden érték pontként. / Boxes: the quarters are worked out in either of the
  two ways of Excel; values far from the others, the average, a line through the averages and every value as a point can be shown.
- Hibasáv: ugyanakkora szám, százalék, szórás, standard hiba, vagy saját számok a táblázat egy oszlopából; pontoknál vízszintesen is. Ugyanakkorák, mint az Excelben. / Error bars: one number, a percent,
  deviations, the standard error, or numbers from a column of the table; for points across as well. They are as long as in Excel.
- A számok táblázatban a diagram alatt. Ha a diagram túl kicsi hozzá, a program szól, és nem ír olvashatatlan számokat. / The numbers in a table below the chart. When the chart is too small for it, the
  program says so and writes no numbers that could not be read.
- Az érték alatti jegyzet és a képernyőolvasó többet mond: egy nap összes árát, egy doboz negyedeit, a hibasáv két végét, egy lap részesedését. / The note beside a value and the screen reader tell more: all
  prices of a day, the quarters of a box, both ends of an error bar, the share of a tile.
- Fajtaváltáskor a program megmondja, ha valami (trendvonal, hibasáv, táblázat, választott szín, tengelyfelirat) az új fajtában nem marad meg. Ami nullánál nem nagyobb szám, és ezért a fatérképen,
  napkitörésen vagy tölcséren nem látszik, azt is kiírja. Ami egy Excelben készült diagramban itt nem írható át, azt a panel felsorolja; mentéskor
  megmarad. / When a chart is given another kind, the program tells what (a trend line, error bars, the table, chosen colours, titles of axes) the new kind has no room for. Numbers that are not above zero, and so cannot be seen in a
  treemap, a sunburst or a funnel, are told as well. What cannot be changed here in a chart made in Excel is listed in
  the panel, and stays when saving.
- Az új fajták, a hibasáv, a táblázat és a doboz beállítása felvehető és makróból is lejátszható. / The new kinds, error bars, the table and the settings of boxes can be recorded and played.
- Javítva: az itt készített vízesés és hisztogram az Excelben szín és cím nélkül jelent meg. / Put right: waterfalls and histograms made here had neither colours nor a title in Excel.
- Javítva: a függőleges tengely néha egy lépéssel lejjebb végződött, mint az Excelben (8, 24 és 10 mellett 25-nél, nem 30-nál). / Put right: the axis of values sometimes ended a step lower than in Excel
  (with 8, 24 and 10 at 25 in place of 30).
- Javítva: ha a második számtengely ki van kapcsolva, az adatsora az első tengelyhez igazodik, mint az Excelben. / Put right: when the second axis of values is switched off, its series goes by the first
  one, as in Excel.
- Javítva: szám soha nem látszik levágva: ami nem fér ki, az a rajzról kimarad, és az értékre mutatva olvasható. / Put right: a number is never shown cut off: what does not fit is left out of the picture and can be
  read by pointing at the value.
- Javítva: rengeteg adatsorból álló, százalékos diagram is gyorsan elkészül. / Put right: charts in percent with very many series are drawn quickly, too.
- Javítva: ha egy tengelyen sok ezer szám a felirat (például százezer mérés), a diagram másodpercekig készült. / Put right: a chart with many thousand numbers as names along its axis took seconds to draw.
- Javítva: ha egy több sornyi diagramadatból egyetlen sor maradt, vagy a neveket két sor adta, a feliratok összekeveredtek; másik lapra beillesztve a diagram hivatkozása elveszett. / Put right: labels were mixed up when a
  single row was left of the data, or when two rows gave the names; the link of a chart was lost when it was pasted on another sheet.
- Javítva: a halvány végű színátmenettel kitöltött oszlop nem látszott a fehér háttéren. / Put right: columns whose colour fades to white could not be seen on a white ground.

### Rajzok / Drawings

- Ábra szavakból: a „Rajz” gomb alatt. Egymás alá írt szavakból lista, folyamat, felépítés, körforgás vagy piramis készül, egyszínű, színes vagy világos dobozokkal. A kötőjellel kezdődő sor az előző alá
  tartozik. A listája bármikor átírható, bővíthető, a fajtája és a színe cserélhető; a betű akkora, amekkora elfér, és ha nincs elég hely, az ábra nő, így semmi nem marad le róla. / Diagrams made of
  words, below the button “Draw”. Words written below each other become a list, steps, a tree, a circle or a pyramid, with boxes in one colour, in several, or light ones. A line that begins with a hyphen
  belongs to the one above. The list can be changed and added to at any time, and so can the kind and the colours; the letters are as large as there is room for, and the diagram grows when there is none, so
  nothing is ever left out.
- Ikonok: 68 saját rajzolású kis kép (ház, pénz, autó, telefon, naptár…), névre kereshetően. Bármilyen színű és méretű lehet, elforgatható. / Icons: 68 small pictures of our own (house, money, car,
  telephone, calendar…) that can be searched by name, in any colour and size, turned as you like.
- Vonal két alakzat közé: egyenes, sarkos vagy ívelt. Követi az alakzatokat, ha elmozdulnak, nagyobbak lesznek, elfordulnak, vagy sorok, oszlopok kerülnek közéjük; ha az egyiket törlöd, a vonal a helyén
  marad. A vonal vége egérrel is ráhúzható egy alakzatra. Az Excelben összekötött alakzatoknál ugyanez történik. / A line between two shapes: straight, with corners, or curved. It follows the shapes when
  they are moved, sized or turned, and when rows or columns are put in between; when one of them is deleted, the line stays where it is. Its end can be pulled onto a shape with the mouse as well. Shapes
  that were connected in Excel behave the same way.
- Csoport: több alakzat, kép, vonal egyben mozgatható, méretezhető, forgatható és másolható; kijelölés Ctrl-lal vagy listából. Szétszedéskor minden ott marad, ahol látszott, elforgatott, tükrözött és
  egymásba tett csoportnál is. / Groups: several shapes, pictures and lines are moved, sized, turned and copied as one; chosen with Ctrl or from a list. When a group is taken apart everything stays where it
  was seen, also with groups that are turned, mirrored or within one another.
- Tíz eddig hiányzó alakzat (tölcsér, két fogaskerék, körbe hajló és suhanó nyíl, sarokdíszek) is a valódi formájában látszik, és készíthető makróval. / Ten shapes that were missing (a funnel, two gears,
  arrows in a circle and a swoosh, corners) are shown as they are, and can be made by macros.
- Az új rajzok felvehetők és lejátszhatók, és Excel-makróból is készíthetők: `Range(…).Group`, `Ungroup`, `GroupItems`, `AddConnector`, `ConnectorFormat`. / The new drawings can be recorded and played, and
  made by macros of Excel: `Range(…).Group`, `Ungroup`, `GroupItems`, `AddConnector`, `ConnectorFormat`.
- Javítva: az Excel ábrája (SmartArt) nyújtva látszott, ha a dobozai nem töltötték ki a keretét, a szervezeti ábra összekötő vonalai pedig a lap széléig futottak, és a nyomtatás rengeteg üres oldalt adott.
  Csoportban lévő ábra eddig egyáltalán nem látszott. / Put right: a diagram of Excel (SmartArt) was stretched when its boxes did not fill its frame, and the lines of an organization chart ran to the end of
  the sheet, so that printing gave a great many empty pages. A diagram within a group was not shown at all.
- Javítva: beszúrt vagy törölt sorok és oszlopok, elrejtett sorok és visszakisebbített betűk mellett is megmarad a rajzok mérete; az is, ha a lista melletti összes oszlopot elrejted, majd visszahozod (eddig a kép, a
  szeletelő ilyenkor semmivé zsugorodott). / Put right: drawings keep their size when rows or columns are put in or taken out, when rows are hidden, and when letters are made smaller again; also when all columns beside
  the list are hidden and shown again (pictures and slicers shrank to nothing).
- Javítva: ívelt nyíl hegye arra mutat, amerre a vonal tart, mint az Excelben. / Put right: the head of a curved arrow points where the line goes, as in Excel.

### Helyesírás / Spelling

- Írás közben a hibásnak tűnő szavak alatt hullámos vonal van, a cellákban, a szerkesztőlécen, a jegyzetekben és az alakzatok szövegének írásakor. Jobb gombbal (vagy Shift+F10-zel) javaslatok jönnek, és megmondható, hogy a szó mindig jó: ezt a Mátrix jegyzi meg, a
  Windows szótárába nem ír. Teljes nevet, kódot, címet, rövidítést nem húz alá. Papírra, PDF-be, fájlba nem kerül; kikapcsolható, a nyelve választható. / While you type, words that look wrong have a wavy line in cells, in the bar above the sheet, in notes and where
  the words of a shape are written. The right button (or Shift+F10) gives suggestions, and a word can be called always right: Mátrix remembers that and writes nothing into the dictionary of Windows. Full names, codes, addresses and abbreviations get no line. It
  never gets onto paper, into a PDF or a file; it can be turned off, and its language can be chosen.
- Automatikus javítás: a gyakori elütéseket (hgoy → hogy) a beírás után kijavítja, kiírja, mit javított, és a szót megjelöli. Egy visszavonás visszahozza, amit beírtál, és azt a szót többet nem javítja. Számhoz, dátumhoz, képlethez, kódhoz, webcímhez, e-mail-címhez, csupa
  nagybetűs szóhoz nem nyúl. Saját cserék is megadhatók; az egész kikapcsolható. / Automatic correction: common slips (teh → the) are corrected after typing; it says what was corrected and marks the word. One step back brings back what you typed, and that word is not
  corrected any more. Numbers, dates, formulas, codes, web and e-mail addresses and words in capitals are left alone. You can add replacements of your own, and turn all of it off.
- Az F7 a jegyzetek szavain is végigmegy. / F7 goes through the words of notes as well.
- Javítva: a „Javítás mindenhol” az e-mail-címekben és webcímekben is átírta a szót. / Fixed: “Correct it everywhere” changed the word inside e-mail and web addresses, too.
- Javítva: ha egy szó kijavítása után a szövegből dátum lett volna („márcc 5”), a cella szöveg maradt, de dátumformát kapott. / Fixed: when a corrected text would have been a day (“marcch 5”), the cell stayed a text but was given the format of a day.
- Ha a Windowsban nincs szótár a szöveg nyelvéhez, a program ezt egyszer megmondja, és semmit nem húz alá. / When Windows has no dictionary for the language, the program says so once and underlines nothing.

### Az Excel makrói / Macros of Excel

- Maguktól induló Excel-makrók (a fájl megnyitásakor, egy cella átírásakor): ki vannak kapcsolva, amíg be nem kapcsolod őket. A kérdés felsorolja, melyik mikor indulna, melyik nem futtatható és
  miért; az engedély csak addig szól, amíg a fájl nyitva van, és bármikor visszavonható. Hiba vagy leállítás után a beírt adat megmarad. Az egymást végtelenül kiváltó makrókat a program
  megállítja. Mentéskor, bezáráskor és nyomtatáskor semmi nem indul el. / Macros of Excel that start by themselves (when the file is opened, when a cell is changed): they are off until you switch
  them on. The question lists which one would start when, and which cannot be run and why; you agree only for as long as the file is open, and can take it back at any time. After an error, or when
  you stop one, what you have entered stays. Macros that set off one another without an end are stopped. Nothing starts when you save, close or print.
- Javítva: beillesztés után a következő sorbeszúrás még egyszer beszúrta a másolt cellákat; a másolás most ott ér véget, ahol az Excelben. / Put right: after pasting, the next row that was put in got the copied cells
  once more; copying ends where it does in Excel now.
- Javítva: ha másolás és beillesztés között megváltozott a másolt cella, a makró a régi értéket illesztette be; az Excel az újat. / Put right: when the copied cell had changed between copying and pasting, a macro pasted the
  old value; Excel pastes the new one.
- Javítva: olyan makró után, amely a fájlban tárolhatatlan betűt írt egy névbe vagy formátumba, nem lehetett menteni. / Put right: after a macro that had written a letter no file can hold into a name or a format, the
  workbook could not be saved.
- Egy makró másik, már nyitva lévő munkafüzetet is használhat, ha név szerint odaadod neki: csak olvasásra, vagy írásra is. A változás ott is egyetlen lépésben visszavonható. Fájlt megnyitni,
  felsorolni, menteni vagy bezárni nem tud. / A macro can use another workbook that is open already when you let it have that one, asked for by its name: for reading only, or for changing as well.
  What it changes there is a single step to undo, too. It cannot open, list, save or close files.
- Diagram Excel-makróból: `ChartObjects`, `Shapes.AddChart2`, `SetSourceData`, `ChartType`, `SeriesCollection`, `Axes`, címek, jelmagyarázat, színek. / Charts in macros of Excel: `ChartObjects`,
  `Shapes.AddChart2`, `SetSourceData`, `ChartType`, `SeriesCollection`, `Axes`, titles, legend, colours.
- Kimutatás Excel-makróból: `PivotCaches.Create`, `CreatePivotTable`, `AddDataField`, `PivotFields`, `PivotItems`, `RefreshTable`, elrendezés és részösszegek; csak a munkafüzet saját celláiból. /
  Pivot tables in macros of Excel: `PivotCaches.Create`, `CreatePivotTable`, `AddDataField`, `PivotFields`, `PivotItems`, `RefreshTable`, layout and subtotals; only from cells of the workbook.
- Alakzat Excel-makróból: `Shapes.AddShape`, `AddTextbox`, `AddLine`, `AddConnector`, hely, méret, forgatás, szín, vonal, szöveg, sorrend, csoport, törlés. / Shapes in macros of Excel:
  `Shapes.AddShape`, `AddTextbox`, `AddLine`, `AddConnector`, place, size, turning, colours, lines, text, order, groups, deleting.
- Nyomtatási beállítás és nézet Excel-makróból: `PageSetup`, oldaltörések, `ActiveWindow.View`, `SplitRow`, `SplitColumn`, `FreezePanes`. Nyomtatni és PDF-et menteni makró nem tud. / Page settings
  and views in macros of Excel: `PageSetup`, page breaks, `ActiveWindow.View`, `SplitRow`, `SplitColumn`, `FreezePanes`. No macro can print or save a PDF.
- Az új részek eredménye is össze van mérve az Excellel (több mint 60 makró, 900 sor); a néhány eltérés le van írva, és amit a program nem tud, azt futás előtt vagy a megállás helyén megmondja. / What the
  new parts give was compared with Excel as well (more than 60 macros, 900 lines); the few differences are written down, and what the program cannot do it says before the start or where it stops.

## 0.3.0 – külön nem jelent meg / not released by itself

Minden, ami itt áll, a 0.4.0-ban van benne; a 0.2.0 sem jelent meg külön. / All that is written here is in 0.4.0; there was no separate 0.2.0 either.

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
- Javítva: egyetlen félkövér betű egy `_x000D_` alakú jelet tartalmazó szövegben (rosszul átalakított listákban gyakori) menthetetlenné tette a munkafüzetet. / Put right: a single bold letter in a text with a sign like
  `_x000D_` in it (common in badly converted lists) made the workbook impossible to save.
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
