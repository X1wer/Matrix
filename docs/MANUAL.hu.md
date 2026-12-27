<!-- SPDX-FileCopyrightText: 2026 Mátrix contributors -->
<!-- SPDX-License-Identifier: GPL-3.0-or-later -->

# A Mátrix kézikönyve

[English version](MANUAL.md)

## Első lépések

Ez a tíz lépés elég ahhoz, hogy egy kis költséglistát készíts. Ha valami félresikerül, a felső sáv **Visszavonás** gombja (Ctrl+Z) mindig visszahozza az előző állapotot.

1. **Indítsd el a programot.** A kezdőlapon kattints az „Új táblázat” gombra. Ha nem üres lappal kezdenél, válassz a kész táblázatok közül, például a „Havi költségvetés”-t.
2. **Ha kicsik a betűk,** kattints balra fent a „Menü” gombra, ott a „Beállítások”-ra, és a „Betűméret” alatt nyomd meg a „Nagyobb” gombot, ahányszor kell. A „Vissza” gomb visz a táblázathoz.
3. **Kattints a bal felső cellára,** az A1-re. Írd be: `Mire`, és nyomd meg a Tab billentyűt. A következő cellába írd: `Mennyi`, és nyomj Entert. A program magától a következő sor elejére lép.
4. **Írj be néhány sort** ugyanígy: `Kenyér`, Tab, `890`, Enter; `Tej`, Tab, `450`, Enter; `Alma`, Tab, `620`, Enter.
5. **Javítani** úgy tudsz, hogy a cellára kattintasz, és újra beírod. Ha csak egy betűt cserélnél, kattints rá kétszer.
6. **Add össze a számokat:** kattints a számok alatti üres cellára, nyomd meg az „Összeg” gombot az Alap fülön, aztán az Entert. Ha később átírsz egy számot, az összeg magától követi.
7. **Legyen szebb:** kattints a listád közepére, és nyomd meg a „Táblázat” gombot az Adatok fülön: a lista csíkos lesz, a fejlécében gombok jelennek meg, az összeg pedig alatta marad. A jobb oldali panelen más színt is választhatsz; az Esc bezárja.
8. **Rendezd:** kattints a „Mennyi” melletti kis nyílra, és nyomd meg a „Rendezés csökkenően” gombot. A legdrágább kerül felülre.
9. **Mentsd el:** kattints fent a mentés gombjára (vagy Ctrl+S). Először a nevét kéri; a legjobb helye a Dokumentumok mappa.
10. **Nyomtasd ki,** ha kell: Menü › „Nyomtatás” (Ctrl+P). Előbb megmutatja, hogyan fér el a papíron.

Legközelebb a kezdőlapon a „Legutóbbi fájlok” között egy kattintásra megtalálod.

## A képernyő részei

- **Felső sáv:** balra a „Menü” (új táblázat, megnyitás, mentés más néven, nyomtatás, jelszó, súgó, beállítások), jobbra a visszavonás, a mégis, a mentés és a súgó (kérdőjel).
- **Fülek:** Alap, Beszúrás, Képletek, Adatok, Nézet, Automatika. Mindegyik alatt más gombok vannak. A nyitott fülre kattintva a gombok becsukódnak, és több hely marad a táblázatnak.
- **Címmező és képletsor:** balra az áll, melyik cellában vagy (például B3), mellette a cella tartalma. A címmezőbe beírhatod, hová szeretnél ugrani: `D200`, vagy egy elnevezett cella neve.
- **A munkalap:** betűvel jelölt oszlopok, számmal jelölt sorok.
- **Panel jobb oldalt:** itt kérdez a program, ha egy művelethez több minden kell. Az Esc bezárja.
- **Alsó sor:** a munkalapok fülei és a nagyítás. Ha több számot jelölsz ki, itt azonnal látszik az összegük, az átlaguk és a darabszámuk.

Ha a gombot nem ismered fel, állj rá az egérrel: megjelenik, mit csinál, és mi a billentyűje.

## Nagyobb betű, színek, nyelv

A „Menü” gomb alatt, a „Beállítások”-ban:

- **Betűméret** 70 és 250% között. Az egész program nő vele, a gombok és a panelek is átrendeződnek.
- **Betűvastagság** és a **jelek mérete** külön állítható.
- **Színek:** világos, sötét, neon, vagy ugyanaz, mint a Windowsban.
- **Nyelv:** magyar vagy angol. A képletek nevei is átváltanak, a fájl ettől nem változik.

Csak a táblázatot a jobb alsó sarok + és − gombjával nagyíthatod, vagy Ctrl + egérgörgővel. Ez a papíron nem változtat semmit.

## Megnyitás és mentés

Megnyitható: Excel-munkafüzet (xlsx, xlsm, xltx, xltm, a bináris xlsb, és a régi xls, xlt), LibreOffice-munkafüzet (ods, ots, fods), szövegfájl (csv, tsv, txt), és a weboldalban vagy XML-ben lévő táblázat (htm, html, mht, xml). A fájlt az ablakra is ráhúzhatod.

- **Mentés** (Ctrl+S): ugyanabba a fájlba. A program előbb visszaolvassa, amit írna, és csak akkor cseréli le a régit, ha minden cella egyezik.
- **Mentés más néven** (F12): új névvel vagy új helyre, például ha az eredetit is meg akarod tartani.
- **Az eredeti megőrzése:** mielőtt a program először felülír egy fájlt, félretesz belőle egy példányt. A mappáját a Beállítások „Megőrzött példányok mappája” gombja nyitja meg.
- **Ha a gép leáll,** a következő indításkor a program felajánlja, amit még nem mentettél el. Ez csak segítség: a biztos a mentés.
- **Amit a program nem ismer** egy Excel-fájlban, azt változatlanul benne hagyja. Ha valami mégis elveszne, mentés előtt szól.
- **Régi Excel-fájl** (xls, az Excel 97–2003 formátuma): megnyílik, és szerkeszthető. Mentéskor új, xlsx-fájl készül belőle, a régi változatlanul megmarad. Amit nem lehet átvinni (például a diagramokat), azt a program megnyitáskor és mentés előtt is felsorolja.
- **Bináris Excel-fájl** (xlsb): ugyanígy működik. Ebből szinte minden átjön, a diagramok, a kimutatások és a makrók is.
- **LibreOffice-munkafüzet** (ods): ez is új xlsx-ként menthető. A cellák, képletek, formázás, jegyzetek és a fájlban lévő képek átjönnek; a diagramok, alakzatok, kimutatások és makrók nem, ezeket a program felsorolja.
- **Fájl a banktól:** gyakran weboldal vagy szöveg, csak a neve olyan, mint egy Excel-fájlé (xls). A program így is megnyitja, és a táblázat fölött megírja, mi az. Ha a dátumok vagy az összegek nem jól látszanak, a „Beolvasás beállításai” gombbal oszloponként megmondhatod, mit jelentenek. Az eredeti fájl megmarad.
- **Ha a bank fájljában nincs táblázat,** a program ezt mondja. Ilyenkor többnyire lejárt a belépés, és a bank egy üzenetet adott a lista helyett: jelentkezz be, és töltsd le újra.
- **Idegen fájlból a program semmit nem tölt le** az internetről, és más fájlt sem nyit meg miatta.

## Jelszó egy fájlra

Ha egy fájlt csak te nyithatsz meg, vagy az, akinek elárulod a jelszót: „Menü”, „Jelszó beállítása”. Írd be a jelszót kétszer, és nyomd meg a „Beállítom és mentem” gombot.

- **Az elfelejtett jelszót senki nem tudja visszaadni.** Írd fel, és tedd biztos helyre. Nélküle a fájl tartalma végleg elveszett.
- **Jó jelszó:** hosszú, például három-négy szó egymás után. A kis- és nagybetű is számít. A „Mutasd, amit írok” láthatóvá teszi a betűket.
- **Megnyitáskor** a program kéri a jelszót, és mentéskor ugyanazzal védi a fájlt. Az Excel is ezt a jelszót kéri, és az Excelben jelszóval védett fájl itt is megnyílik.
- **Másik jelszó, vagy semmilyen:** ugyanitt, a „Kicserélem és mentem”, illetve a „Leveszem a jelszót és mentem” gombbal.
- **A program másolatai is védettek:** a nem mentett munka és a megőrzött eredeti példány is ugyanezt a jelszót kapja.
- **Amit nem véd:** a fájl korábbi, jelszó nélküli másolatait (egy levélben, egy pendrive-on, vagy a megőrzött példányok között), és a szövegfájlokat (csv, txt), mert azoknak nem lehet jelszavuk.

## Beírás a cellákba

- **Enter** a következő sorba, **Tab** a jobb oldali cellába visz. Ha Tabbal haladtál, az Enter a következő sor elejére lép.
- **Esc:** mégsem írod át, marad a régi.
- **Új sor a cellán belül:** Alt+Enter.
- **Több cellába ugyanaz:** jelöld ki őket, írd be, és Ctrl+Enter.
- **Dátum:** `2026.12.24`, `12.24.` vagy `dec 24`. A mai dátum: Ctrl+, (vessző). A mostani idő: Ctrl+Shift+, (vessző).
- **Számok:** tizedesvesszővel. Írhatod azt is, hogy `1200 Ft` vagy `15%`; az továbbra is szám marad, amivel számolni lehet.
- **Kezdő nulla, telefonszám:** előbb állítsd a cellát „Szöveg” formátumra, vagy írj elé egy aposztrófot: `'0612345678`.

**Sorozat:** írd be az első egy-két értéket (`január`, vagy `2` és `4`), jelöld ki őket, és a kijelölés jobb alsó sarkánál lévő kis négyzetet húzd tovább. Egér nélkül: jelöld ki az értékeket az üres cellákkal együtt, és válaszd a „Kitöltés” gomb alatt a „Sorozat folytatása lefelé” sort.

Dátumból kiindulva ugyanott a „Dátumok folytatása munkanapokkal”, a „Dátumok folytatása havonta” és a „Dátumok folytatása évente” is választható: a hétvégék kimaradnak, és a hónap utolsó napja a következő hónap utolsó napja lesz.

**Saját lista:** ha nálad mindig ugyanazok a nevek követik egymást (a család tagjai, a boltok, a műszakok), vedd fel őket egyszer: „Kitöltés”, „Saját kitöltési listák…”. Utána elég az elsőt beírni, és a sarkánál fogva lehúzni. Rendezéskor is választható.

**Villámkitöltés:** a program egy mintából rájön, mit szeretnél. Az egyik oszlopban nevek állnak, például `Kovács János`. Írd be mellé, az üres oszlopba: `Kovács`, és nyomj Ctrl+E-t. A többi sor is megkapja a vezetéknevet. Így lesz egy oszlopból keresztnév, monogram, `Kedves János!`, e-mail-címből a név, dátumból az év.

- A „Kitöltés” gomb alatt a „Villámkitöltés lépésenként…” előbb megmutatja, hogyan értette a mintát, és mi kerülne az első sorokba.
- Ha valamelyik nem jó, írd át, és nyomd meg újra: abból is tanul.
- Csak az üres cellákba ír. Ahol nem talál megfelelőt, ott üresen hagyja, és megmondja, hány ilyen sor van.
- Az eredmény kész szöveg, nem képlet: ha később átírod a nevet, a vezetéknév nem változik vele.

## Kijelölés, másolás, áthelyezés

- **Kijelölés:** húzd végig az egeret, vagy Shift + nyilak. Egész oszlop: kattints a betűjére; egész sor: a számára. Több külön rész: Ctrl + kattintás.
- **Másolás** Ctrl+C, **kivágás** Ctrl+X, **beillesztés** Ctrl+V. A képletek az új helyükhöz igazodnak.
- **Csak az értékek:** Ctrl+Shift+V, vagy a „Beillesztés másképp” (három pont) gomb az Alap fülön. Így a képletek eredménye kerül át, nem maga a képlet.
- **Beillesztés másképp…** (a három pont alatt vagy jobb gombbal): az oszlopok szélességével együtt, szegélyek nélkül, sorokat és oszlopokat felcserélve; vagy úgy, hogy a másolt szám hozzáadódjon az ott lévőkhöz, kivonódjon belőlük, szorozza vagy ossza őket. Áremelés 10%-kal: írj egy üres cellába `1,1`-et, másold ki, jelöld ki az árakat, és válaszd a „Szorzás az ott lévő számokkal” sort.
- **Hivatkozásként** beillesztve az új cellák követik az eredetit: ha ott változik valami, itt is.
- **Csak a kinézet:** az ecset („Formátum másolása egy másik helyre”).
- **Áthelyezés:** kivágás (Ctrl+X), aztán az új helyen beillesztés (Ctrl+V). Az ide mutató képletek követik.
- **Áthelyezés egérrel:** fogd meg a kijelölés keretét (az egér négyfelé mutató nyíl lesz), és húzd a cellákat az új helyükre; Ctrl billentyűvel másolat készül. Ha ott már van valami, a program előbb megkérdez. Húzás közben az Esc mindent a helyén hagy.

Wordből, levélből, weboldalról is beilleszthető táblázat, a formázásával együtt.

## Kinézet

Jelöld ki a cellákat, és válassz az Alap fülön: betűtípus, méret, félkövér, dőlt, aláhúzott, szín, háttér, szegély, igazítás, törés több sorba, egyesítés.

**Számformátum:** pénznem, százalék, dátum, ezres tagolás, tizedesjegyek. Ez csak a megjelenést változtatja, a szám maga pontos marad. A további lehetőségek: Ctrl+1.

**Betűk egy cellán belül:** egy szöveg egyetlen szava is lehet félkövér vagy piros, és írhatsz m²-t vagy H₂O-t. Kattints duplán a cellára (vagy F2), jelöld ki a betűket, és válassz kinézetet az Alap fülön. Nagyobb betűkkel ugyanez: az aláhúzás melletti gomb alatt a „Betűk egy cellán belül…” sor. Ugyanitt van az áthúzott betű, a „Felső index (x²)” és az „Alsó index (x₂)”. Szám vagy képlet csak egészben formázható.

**Cellastílusok:** kész kinézet egy kattintással, például „Jó”, „Rossz”, „Címsor 1” vagy „Összesen”. Az Alap fülön, a számformátum mezőjétől jobbra lévő gomb nyitja meg (ha fölé viszed az egeret, ezt írja: „Cellastílusok: kész kinézet egy kattintással”), vagy jobb gomb, „Cellastílusok…”. A panel alján saját stílust is készíthetsz a kijelölt cella kinézetéből. Ha egy saját stílust átírsz, minden ilyen cella vele változik.

Ha egy cellában `####` látszik, a szám nem fér ki: kattints duplán az oszlop betűjének jobb szélére, és az oszlop elég széles lesz.

## Sorok, oszlopok, munkalapok

- **Beszúrás és törlés:** kattints jobb gombbal a sor számára vagy az oszlop betűjére. A képletek követik a változást.
- **Néhány cella beszúrása:** jobb gomb a cellán, „Cellák beszúrása vagy törlése”.
- **Szélesség, magasság:** húzd a betűk vagy számok közötti vonalat. Dupla kattintásra a tartalomhoz igazodik.
- **Elrejtés:** a „Méret” gomb alatt, vagy jobb gombbal.
- **Fejléc rögzítése** (Nézet fül): a lista görgetése közben is látszik, melyik oszlop mi.
- **Munkalap:** alul a + gomb új lapot ad. Dupla kattintás a nevére: átnevezés; jobb gomb: másolás, mozgatás, szín, elrejtés, törlés.

## Képletek

A képlet egyenlőségjellel kezdődik: `=B2*C2`. Cellát kattintással is betehetsz bele.

| Mit szeretnél? | Így írd |
|---|---|
| Összeg | `=SZUM(B2:B20)` |
| Átlag | `=ÁTLAG(B2:B20)` |
| Hány van kitöltve | `=DARAB2(A2:A20)` |
| Ha…, akkor… | `=HA(B2>1000;"sok";"rendben")` |
| Összeg feltétellel | `=SZUMHA(A2:A20;"Étel";B2:B20)` |
| Keresés egy másik listában | `=FKERES(A2;Árak!A2:B50;2;HAMIS)` |
| Hány nap van hátra | `=C2-MA()` |
| Egy hitel havi részlete (kamat, hónapok, összeg) | `=RÉSZLET(7%/12;20*12;-10000000)` |

- Gépelés közben a program felkínálja a függvényeket, és megmondja, mi következik. Az összes: Shift+F3, vagy a „Függvények” gomb.
- A magyar és az angol név is jó: `=SUM(B2:B20)`.
- **Rögzített cella:** ha lefelé kitöltve is ugyanarra a cellára kell mutatnia, írj elé dollárjelet: `$E$1`. Beírás közben az F4 kiteszi.
- **Elnevezés:** a Képletek fül „Nevek” gombjával nevet adhatsz egy cellának vagy egy számnak, és azt írhatod a képletbe: `=B2*áfa`.

Hibajelek: `#ZÉRÓOSZTÓ!` – nullával osztottál; `#ÉRTÉK!` – szám helyett szöveg áll valahol; `#HIV!` – olyan cellára hivatkozik, amelyet töröltek; `#NÉV?` – elgépelt név; `#HIÁNYZIK` – a kereső nem talált ilyet. Hogy honnan jön a hiba, azt a „Honnan jön?” gomb mutatja meg.

## Honnan jön egy szám, és mennyi legyen?

Ezek a gombok a Képletek fülön vannak; az első kettő a cella jobb gombos menüjében is.

- **„Honnan jön?”** megmutatja, melyik cellákból számolódik a kijelölt cella, és mi számolódik belőle. A munkalapon nyilak is látszanak. Ha megnyomsz egy sort a listában, odaugrasz; a felső gomb visszavisz. Ha hiba van a cellában, elmondja, mit jelent, és odavisz, ahol keletkezik.
- **„Lépésenként”** úgy számolja ki a képletet, ahogy papíron tennéd. Mindig az aláhúzott rész következik, alatta az, hogy mennyi. A „Következő lépés” gombbal haladsz tovább.
- **„Célérték”** kikeresi, mennyinek kell lennie egy számnak, hogy a kívánt eredmény jöjjön ki. Például: mekkora hitel fér bele havi 60 000 forintba? Három kérdésre felelsz: melyik eredmény, mennyi legyen, melyik szám változhat. A talált szám csak akkor kerül a cellába, ha te beíratod.
- A hosszú keresés leállítható, és legkésőbb egy perc múlva magától is véget ér. Ilyenkor az addig talált legközelebbi számot mondja meg.
- **„Nevek”** (Ctrl+F3) felsorolja a neveket: mit jelentenek, és hány képlet használja őket. Név járhat cellának, számnak (például az áfakulcsnak) és képletnek is. Ha átnevezed, minden képlet követi; ha olyat törölnél, amelyet képlet használ, előbb megkérdezi.
- Védett lapon az elrejtett képletekről ezek a panelek sem árulnak el semmit.

## Rendezés, szűrés, keresés

- **Rendezés:** kattints abba az oszlopba, amelyik szerint rendeznél, és nyomd meg a „Rendezés növekvően” gombot. A sorok egyben maradnak, a lista alatti összeg a helyén marad. Több szempont: „Rendezés több szempont szerint”.
- **Rendezés másképp:** a rendezés paneljén minden szempontnál választhatsz szokásos sorrendet, színt (a kiválasztott szín legyen felül vagy alul), a hét napjainak vagy a hónapoknak a sorrendjét, a cellák választékának sorrendjét, vagy „Saját sorrend…”-et: írd a szavakat egymás alá. A saját sorrendet a program legközelebb is felajánlja. Oszlopokat is rendezhetsz: „Az oszlopok sorrendje változzon”. Az elrejtett sorok a helyükön maradnak.
- **Szűrő** (Ctrl+Shift+L): a fejlécben megjelenő nyíllal választhatod ki, mely sorok látsszanak. A többi megvan, csak nem látszik; a „Minden sor mutatása” visszahozza. Törlés, kitöltés, színezés közben az elrejtett sorokhoz a program nem nyúl.
  - **Dátumok:** évek szerint vannak felsorolva; a kis nyíl kinyitja a hónapokat, azokban a napokat. A „Szűrés időszak szerint” alatt: e havi, múlt heti, idei, első negyedév és társaik. Ha másnap nyitod meg a fájlt, a „Frissítés” gomb szűr újra, a mai naphoz igazítva.
  - **Színek:** „Szűrés szín szerint”; a színezési szabályok színei is számítanak.
  - **Számok:** a legnagyobb vagy legkisebb 10 (vagy ahányat beírsz, darabban vagy százalékban), az átlag fölöttiek, az átlag alattiak.
- **Keresés** Ctrl+F, **csere** Ctrl+H. Kereshetsz minden munkalapon és a képletekben is.

## Táblázat egy listából

A „Táblázat” gomb (Ctrl+T) a listádból színes, csíkos táblázatot készít, amely magától nő: ha alá írsz, az új sor is a része lesz, a képleteivel és a színeivel együtt.

A panelen adhatsz neki nevet, színt és összesítő sort. Az összesítő sorban oszloponként választható, hogy összeg, átlag, darab, legkisebb vagy legnagyobb legyen.

A nevét képletben is használhatod: `=SZUM(Számlák[Összeg])`. Ez akkor is jó marad, ha a táblázat hosszabb lesz.

Ha mégsem kell, a „Legyen sima lista” megszünteti, az adatok maradnak.

## Adatlap és keresőlap

**Adatlap:** kattints egy táblázatba, és nyomd meg az „Adatlap” gombot a Beszúrás fülön. Egy sor egy egész lapon jelenik meg, nagy betűkkel. A „Következő” és az „Előző” lapoz, az „Új” üres lapot ad. Amit beírsz, azonnal a táblázatba kerül.

**Keresőlap:** egyetlen mezőbe írsz, és a program az egész táblázatban keres. Az ékezet és a nagybetű nem számít. A találat adatlapként nyílik meg.

A „Beállítás” gombbal a mezők sorrendje, felirata és választéka átírható.

## Kapcsolt táblázatok és lekérdezés

Ha egy vevőnek több számlája van, két táblázat a jó megoldás: az egyikben a vevők, a másikban a számlák.

1. Mindkettőből készíts táblázatot (Ctrl+T).
2. Kattints a számlák közé, és nyomd meg a „Kapcsolatok” gombot a Beszúrás fülön.
3. Mondd meg, hogy a „Vevő” oszlop a vevők táblázatából válasszon. A program ezt rendszerint ki is találja.

Ezután a vevőt listából választod, a vevő adatlapján pedig ott vannak a számlái. Akinek számlája van, azt nem lehet véletlenül törölni.

**Lekérdezés:** „mutasd azokat, ahol a város Pécs, és az összeg legalább 1000”. A feltételeket sorban választod ki, a találatok számát azonnal látod, az eredmény új munkalapra kerül. Az eredmény nem követi a későbbi változásokat: olyankor készíts újat.

## Összesítés, részösszeg, kimutatás

- **Összesítés** (Adatok fül): a leggyorsabb. Megmutatja, mennyi van kategóriánként, havonta vagy évente.
- **Részösszeg:** a listában minden csoport alá összesítő sor kerül. Ha a lista nincs a csoportok szerint rendezve, a program előbb rendezi. A lap szélén lévő − és + jellel a csoportok be- és kicsukhatók.
- **Kimutatás** (Beszúrás fül): egy hosszú listából rövid áttekintés. Megadod, mi szerint csoportosítson, mi legyen az oszlopokban, és mit számoljon. A panel alján azonnal látod, milyen lesz. Ha az adatok megváltoznak, a lap tetején a „Frissítés” gomb számolja újra.
  - **Dátum és szám:** a dátum hetente, havonta, negyedévente vagy évente is csoportosítható, a sokféle szám pedig számközönként (például 0–999, 1000–1999).
  - **Hogyan mutassa?** Ahogy van, az egésznek hány százaléka, sorról sorra gyűjtve, mennyivel több az előzőnél, vagy hányadik a sorban.
  - **Mennyi látszódjon?** Kérheted csak a 3, 5, 10 vagy 20 legnagyobbat, vagy a legkisebbeket.
  - **Hova kerüljön?** Új munkalapra, a lista mellé, vagy egy másik munkalapra.
  - **Csoportok:** ha két dolog szerint bontod, a csoport neve melletti − gomb becsukja, a + kinyitja. Ugyanez a jobb gombbal is megy („Csoport becsukása”, „Minden csoport becsukása”), vagy a csoport nevén állva Alt+Shift+← és Alt+Shift+→. A számok ettől nem változnak.
  - **Excelben készült kimutatás:** a különlegeseket is frissíti (számított mező, kézi csoport, értékhez kötött színek). Ha a panel nem tudja átrendezni, ezt kiírja. Amit nem ért, azt nem bántja, és megmondja, mi az.

## Szeletelő és idősor

A **szeletelő** nagy gombokat tesz a táblázat vagy a kimutatás mellé. Megnyomod a Piac feliratú gombot, és csak a piaci sorok látszanak.

1. Kattints a táblázatba vagy a kimutatásba, és nyomd meg a „Szeletelő” gombot a Beszúrás fülön. Sima listából előbb táblázat kell (Ctrl+T).
2. A panelen válaszd ki, melyik oszlop szerint szűrjön.
3. A lapon megjelenik a szeletelő. Nyomd meg valamelyik gombját!

- **Több egyszerre:** tartsd nyomva a Ctrl billentyűt, húzd végig az egeret a gombokon, vagy nyomd meg a szeletelő fejlécében a listás jelet („Több is választható”).
- **Minden újra látszódjon:** a fejléc tölcsér jele, vagy a panelen a „Minden látszódjon” gomb.
- **Halvány gomb:** annak a többi szűrő mellett most nincs adata.
- **Arrébb tenni** a fejlécénél fogva lehet, méretezni a sarkánál. Dupla kattintásra a panelen átírható a felirata, a színe, és hogy hány gomb legyen egymás mellett.
- **Több kimutatás egyszerre:** ha ugyanabból a listából több kimutatásod van, a panelen megjelölheted, melyiket szűrje. Egy kattintás mindegyiken látszik.

Az **idősor** kimutatáshoz való, ha az oszlopban csak dátumok vannak: a panelen az „Idősor belőle” gomb készíti el. Nyomj meg egy hónapot, vagy húzd végig az egeret többön. Átállítható évre, negyedévre és napra is; a panelen a napok be is írhatók, a „Korábbi” és a „Későbbi” gomb pedig továbblép.

Egér nélkül a panel ugyanezt tudja: ott az elemek jelölőnégyzetek. Az Excelben készült szeletelő és idősor itt is működik, és a Mátrixban készült az Excelben is.

## Diagramok és képek

**Diagram:** kattints a listádba, és nyomd meg a „Diagram” gombot a Beszúrás fülön (Alt+F1). Válaszd ki, mit mutasson, milyen legyen, és mi a címe. Ha a számok változnak, a diagram követi őket.

- Kattintás kiválasztja, húzással arrébb tehető, a sarkánál méretezhető.
- Dupla kattintásra az egész ablakot kitölti, nagy betűkkel. Ha rámutatsz egy oszlopra, látod a pontos értékét.
- Ctrl+C lemásolja, Ctrl+X kivágja, Ctrl+V beilleszti: a táblázatban diagramként, levélbe képként kerül.
- A munkalap másolatába a diagramok is átkerülnek, és ott már a másolat számait mutatják.

**A különlegesebb fajták:**

- **Oszlopok vonallal:** kétféle szám egyben, például forint és százalék. Az utolsó adatsor lesz a vonal.
- **Vízesés:** miből lett a végösszeg. Az egyik szín az, ami növelte, a másik az, ami csökkentette. A panelen bejelölheted, melyik oszlop végösszeg.
- **Hisztogram:** melyik nagyságból hány van. A program maga választ közöket, de te is megadhatod őket.
- **Buborék:** három szám egyszerre: hol áll, milyen magasan, és mekkora.
- **Sugár:** több tulajdonság körben, összehasonlításra.

**Trendvonal:** azt mutatja, merre tart a dolog. A diagram paneljén nyomd meg az „Egy-egy adatsor beállítása, trendvonal…” gombot, és válassz vonalat. Az „Egyenes” a legtöbb listához jó. Azt is megadhatod, hány lépéssel menjen tovább a jövőbe. Ez csak becslés: azt mutatja, mi lenne, ha minden ugyanígy folytatódna.

**Kis diagram** (értékgörbe): egyetlen cellában elfér, így minden sor mellé kerülhet egy. Kattints a listába, és nyomd meg a „Kis diagram” gombot a Beszúrás fülön. Válaszd ki, vonal legyen vagy oszlop, aztán nyomd meg a „Kis diagram elkészítése” gombot. Törölni jobb gombbal, a „Kis diagram törlése” sorral lehet.

**Kép:** a „Kép” gombbal fájlból, vagy Ctrl+V-vel a vágólapról. A „Képek, alakzatok” panelen leírást is kaphat, amelyet a képernyőolvasó felolvas.

## Alakzatok, nyilak, szövegdobozok

**Új alakzat:** kattints oda, ahová kerüljön, és nyomd meg az „Alakzat” gombot a Beszúrás fülön. Válaszd ki, mi legyen: szövegdoboz, nyíl, vonal, kör, csillag, szövegbuborék. Írd be, mi álljon rajta, és nyomd meg „A munkalapra teszem” gombot.

- **Arrébb:** húzd az egérrel. Üres belsejű alakzatot a szélénél fogj meg.
- **Nagyobb, kisebb:** a sarkánál fogva. A nyíl és a vonal végét külön is húzhatod: arra mutat, amerre viszed.
- **A szövege:** kattints rá, és már írhatod is. Ha nem fér ki, az alakzat magasabb lesz.
- **A színe, a betűi, a vonala:** kattints rá duplán, és a panelen válassz. Ugyanott elforgatható, tükrözhető, más alakzatra cserélhető, és egy másik elé vagy mögé tehető.
- **Törlés:** jelöld ki, és nyomj Delete-et.

Papíron és a PDF-ben ugyanúgy látszik, mint a képernyőn.

Ha egy kapott fájlban az alakzat hivatkozást takar, a program előbb megmutatja a teljes címet, és megkérdez; magától semmit nem nyit meg és nem tölt le.

## Színezés szabállyal, választék a cellában

**Színezés szabállyal** (Adatok fül): „legyen piros, ami 10 000 fölött van”. Három lépés: hol, mikor, milyen legyen. Kérhetsz színskálát, sávokat, ikonokat, és kiemelheted a lejárt dátumokat vagy az ismétlődéseket. A színek maguktól változnak, ha a cellák változnak.

**Választék:** a cella mellett nyíl jelenik meg, és listából lehet választani (Alt+↓). A panelen beírod, mik közül. Ugyanitt adhatod meg azt is, mit lehet beírni: csak számot, csak dátumot, legfeljebb ennyi betűt.

A „Hibás adatok megjelölése” bekeretezi, ami a szabálynak nem felel meg.

## Jelölőnégyzet a cellában

Kipipálható listához jelöld ki a cellákat, és nyomd meg a Beszúrás fül „Jelölőnégyzet” gombját. Bejelölni kattintással vagy a szóközzel lehet; több kijelölt négyzet egyszerre változik. Ugyanaz a gomb le is veszi őket.

- A négyzet mögött `IGAZ` vagy `HAMIS` áll, ezért számolni is lehet vele: `=DARABTELI(B2:B20;IGAZ)` megmondja, hány van kész.
- **Az Excelben** a Microsoft 365 mutatja a négyzetet. A régebbiekben IGAZ vagy HAMIS látszik a helyén, és semmi nem vész el.

## Védelem a véletlen átírás ellen

Ha egy lapon csak néhány cellát kell kitölteni, a többit lezárhatod: Nézet fül, „Védelem”, „Munkalap védelme…”.

1. Jelöld ki azokat a cellákat, amelyekbe írni lehet, és nyomd meg „A kijelölt cellák legyenek írhatók” gombot.
2. Ha kell, jelöld be, mit lehessen még csinálni a védett lapon: szűrni, rendezni, sort beszúrni, színezni.
3. „Védelem bekapcsolása”. Kikapcsolni ugyanitt lehet.

- **Jelszó nem kötelező.** Ha adsz, a védelmet csak azzal lehet kikapcsolni, itt és az Excelben is, és a visszavonás is kéri. Írd fel: az elfelejtett jelszót senki nem tudja visszaadni.
- **Ez nem titkosítás:** aki megkapja a fájlt, mindent elolvashat benne. Ha azt szeretnéd, hogy meg se nyíljon, a fájlnak adj jelszót (Menü, „Jelszó beállítása”).
- **Képlet elrejtése:** Ctrl+1, „Védett lapon”. Amíg a védelem be van kapcsolva, csak az eredmény látszik.
- **A munkalapok sorrendje és neve** külön védhető, ugyanennek a gombnak a másik sorával. Így senki nem töröl vagy nevez át munkalapot.

## Jegyzet és hivatkozás

- **Jegyzet:** Shift+F2, és már írhatod is. Piros háromszög jelzi a cella sarkában.
- **Hivatkozás:** Ctrl+K. Vezethet weboldalra, e-mail-címre vagy a munkafüzet másik helyére. Megnyitni Ctrl + kattintással lehet. Külső cím előtt a program megmutatja a teljes címet, és megkérdez.

## Rendrakás egy listában

- **Ismétlődések:** megkeresi az egyforma sorokat. Te mondod meg, mely oszlopokat nézze. Törölheti őket, vagy másolatot készít nélkülük.
- **Szétosztás:** egy oszlopból több lesz, például a teljes névből vezetéknév és keresztnév.
- **Importálás:** csv vagy txt fájl, például bankszámla-kivonat beolvasása új munkalapra. Az ékezeteket, dátumokat, számokat magától felismeri; ha valami nem jó, oszloponként átállíthatod.

## Helyesírás

Nyomj F7-et, vagy a Nézet fülön a „Helyesírás” gombot. A program végigmegy a munkalapon, és egyenként megmutatja a hibásnak tűnő szavakat.

- **Jó a javaslat:** kattints rá.
- **Mást írnál:** írd be, és „Javítás”. Ha többször is előfordul: „Javítás mindenhol”.
- **Jó, ahogy van:** „Ez jó így, tovább”. Neveknél az „Ez a szó mindig jó” gombbal többet nem kérdezi meg.

Ha több cellát jelölsz ki, csak azokat nézi. Képletet, számot, e-mail-címet nem vizsgál.

**Ha azt írja, hogy nincs szótár:** a program a Windows szótárát használja, és a magyar nem minden gépen van fent. Ha szeretnéd, te fel tudod tenni: Gépház › Idő és nyelv › Nyelv és régió › a magyar mellett a három pont › Nyelvi beállítások › Alapszintű gépelés › Letöltés. A program maga semmit nem tölt le.

## Felvétel és saját makró

**Felvétel** (Automatika fül): amit gyakran ugyanúgy csinálsz, mutasd meg egyszer. „Felvétel”, csináld végig, aztán „Vége”. Utána egy gombnyomásra megismétlődik. A „Gomb a lapra” gombot tesz a munkalapra, amely elindítja.

**Makró:** ha a felvétel kevés, egyszerű sorokban le is írhatod, mit szeretnél:

```
minden i 2-től UTOLSÓSOR(C:C)-ig
  ha C{i} > 1000 akkor formázd A{i}:C{i} félkövér, sárga háttér
vége
E1 = "Összesen"
képlet E2 = SZUM(C:C)
```

A makró szerkesztőjének saját súgója van, minden parancshoz beszúrható példával (ott az F1 azt nyitja meg). A „Kipróbálom” megmutatja az eredményt, és egy gombbal minden visszaáll. A felvételt és a makrót az Excel nem ismeri, csak ez a program.

## Excel-makrók

Ha egy fájlban Excelben írt makró van, a program szól róla. **Megnézni mindig veszélytelen:** magától egyik sem indul el.

- A „Makrók megnézése” hétköznapi szavakkal elmondja, mit csinálna a makró, és kiemeli, ami gyanús.
- Ha a makró írója saját ablakot is készített (UserForm), a listában kiválasztva látszik, hogyan néz ki. Alatta felsorolás mondja el, mi van rajta; amit kiválasztasz, azt a kép bekeretezi, és egy gomb a hozzá tartozó makróhoz visz. Ez csak kép, a gombjai itt nem működnek.
- Az ilyen ablak a makró futtatásakor nyílik meg, és úgy használható, mint az Excelben: egérrel, vagy a Tab, a nyilak, az Enter és az Esc billentyűvel. A „Nagyobb” és a „Kisebb” gomb (nagyító) a méretét állítja.
- A „Makró leállítása” mindig véget vet neki. Amit az ablakon addig elvégeztél, megmarad, és lépésenként visszavonható.
- Nagyon nagy betűnél a „Kinézet”, „Elemek” és „Kód” gomb váltja, mi látszódjon.
- A gyakori, csak a munkafüzetben dolgozó makrók itt is lefutnak. Az első indítás előtt a program minden makrónál megkérdezi, engeded-e; az engedély visszavonható.
- Ami fájlhoz, másik programhoz vagy az internethez nyúlna, az el sem indul.

Csak olyan makrót engedélyezz, amelynek ismered a forrását. A program magyarázata segítség, nem vírusirtó.

## Nyomtatás

Ctrl+P. Az előnézet megmutatja, mi kerül a papírra. Választható a papír mérete, az álló vagy fekvő lap, a margó, és az, hogy minden oszlop férjen egy lapra.

- Hosszú listánál jelöld be „A fejléc minden oldalon” sort. Széles listánál „Az első oszlop minden oldalon” segít.
- Ha csak egy részt nyomtatnál, jelöld ki, és az előnézetben válaszd a „Csak a kijelölést” lehetőséget.
- **Az egész munkafüzet egyszerre:** válaszd „Az egész munkafüzetet” sort. Alatta pipa mutatja, melyik munkalap kerül rá; amelyik nem kell, onnan vedd ki. Amit ilyenkor átállítasz, minden munkalapra szól, amíg az „Amit itt átállítok, mindegyikre szóljon” pipája be van téve.
- **Saját fejléc és lábléc:** a „Saját fejléc és lábléc” gomb alatt hat helyre írhatsz: a lap tetejére és aljára, balra, középre, jobbra. Az oldalszám, a dátum és a munkalap neve gombbal tehető oda; ezek szögletes zárójelben látszanak, a papíron már a valódi szám áll.
- **Kevesebb festék:** jelöld be a „Feketével, háttérszínek nélkül (kevesebb festék)” sort.
- **Jegyzetek:** ha a munkalapon van jegyzet, kérheted, hogy a végén, külön oldalon felsorolva is rákerüljön.

### PDF készítése

A „Mentés PDF-be” gomb ugyanazt teszi fájlba, amit az előnézetben látsz. Megkérdezi a helyét és a nevét, utána rögtön meg is nyithatod. A PDF-et bárkinek elküldheted: mindenhol ugyanígy néz ki. A Menüben a „PDF készítése” is ide vezet.

A PDF-en nincs jelszó, akkor sem, ha a táblázaton van; erre a program figyelmeztet.

### Hol kezdődjön új oldal?

1. Jelöld ki azt a sort, amelyikkel az új oldal kezdődjön.
2. Nézet fül › „Oldaltörés” › „Új oldal a kijelölt sortól”.

A törést vastag szaggatott vonal mutatja a munkalapon. Ugyanitt veheted le is. Az „Oldalak széle” gomb azt is megmutatja, hol telik meg magától a papír.

## Billentyűk

| Billentyű | Mit csinál |
|---|---|
| F1 | Súgó |
| Ctrl+N, Ctrl+O, Ctrl+S | Új, megnyitás, mentés |
| F12 | Mentés más néven |
| Ctrl+P | Nyomtatás |
| Ctrl+Z, Ctrl+Y | Visszavonás, mégis |
| Ctrl+C, Ctrl+X, Ctrl+V | Másolás, kivágás, beillesztés |
| Ctrl+Shift+V | Csak az értékek beillesztése |
| F2 | A cella átírása |
| Alt+Enter | Új sor a cellán belül |
| Ctrl+Enter | Ugyanaz minden kijelölt cellába |
| F4 | Beírás közben: rögzített cella (`$`) |
| Delete | A tartalom törlése |
| Ctrl+B, Ctrl+I, Ctrl+U, Ctrl+5 | Félkövér, dőlt, aláhúzott, áthúzott; beírás közben csak a kijelölt betűk |
| Szóköz | Jelölőnégyzeten: bejelölés, a jelölés levétele |
| Ctrl+1 | Cellák formázása |
| Ctrl+D, Ctrl+R | Kitöltés lefelé, jobbra |
| Ctrl+E | Villámkitöltés a minta alapján |
| Ctrl++, Ctrl+− | Sor vagy oszlop beszúrása, törlése (cellát a jobb gombos menüből) |
| Alt++ | Összeg |
| Ctrl+, | A mai dátum |
| Ctrl+Shift+, | A mostani idő |
| Ctrl+F, Ctrl+H | Keresés, csere |
| Ctrl+G, F5 | Ugrás egy cellához |
| Ctrl+nyíl | A kitöltött rész széléig |
| Ctrl+Home, Ctrl+End | Az elejére, a végére |
| Page Up, Page Down | Egy képernyővel feljebb, lejjebb |
| Ctrl+Page Up, Ctrl+Page Down | Előző, következő munkalap |
| Ctrl+A | Minden kijelölése |
| Ctrl+szóköz, Shift+szóköz | Egész oszlop, egész sor kijelölése |
| Ctrl+T | Táblázat |
| Ctrl+Shift+L | Szűrő |
| Alt+↓ | Választék vagy szűrő megnyitása |
| Alt+Shift+→, Alt+Shift+← | Csoportosítás, megszüntetése; kimutatás csoportjának nevén: kinyitás, becsukás |
| Alt+F1 | Diagram |
| Shift+F2 | Jegyzet |
| Ctrl+K | Hivatkozás |
| Shift+F3 | Függvények |
| Ctrl+F3 | Nevek |
| F7 | Helyesírás |
| F9 | Újraszámolás |
| Shift+F10 | A cella menüje |
| F6, Shift+F6 | A következő, előző rész |
| F10 | A gombokhoz |
| Alt+F | Menü |

## Egér nélkül, képernyőolvasóval

Minden elérhető billentyűzettel.

- **F6** visz körbe az ablak részein: munkalap, panel, a fülek gombjai, címmező, munkalapfülek, felső sáv, és vissza a munkalapra. **Shift+F6** visszafelé.
- A gombok között a **Tab** és a **nyilak** visznek, **Enter** vagy **szóköz** nyomja meg, **Esc** visz vissza a munkalapra.
- **Esc** szakítja meg azt is, ami sokáig tart (ugyanaz, mint a „Mégse” gomb).
- **Shift+F10** (vagy a menübillentyű) a cella menüje, munkalapfülön a munkalapé.
- **Képek, alakzatok, diagramok, gombok a lapon:** a „Képek, alakzatok” panelen választhatók ki. A kiválasztottat a nyilak mozgatják, a + és − méretezi, az Alt+← és az Alt+→ az alakzatot forgatja, az Enter megnyitja, a Tab a következőre visz.

**Képernyőolvasóval** (Narrátor, NVDA) a program lépésről lépésre elmondja, hol jársz: a cella címét, értékét, az oszlop és a sor fejlécét, és azt, ha képlet, jegyzet, választék vagy szűrő van ott. Kijelöléskor megmondja, mettől meddig tart a terület, beíráskor az eredményt. Az üzeneteket is felolvassa.

## Nagy fájlok

A program több százezer soros fájlokat is megnyit; egy munkalapon legfeljebb 1 048 576 sor és 16 384 oszlop lehet.

- Egymillió sornál a megnyitás, a rendezés és a mentés fél percig vagy tovább is tarthat, és több memória kell hozzá. Ha a gépben 8 GB vagy kevesebb van, előtte zárd be a többi programot.
- **Ha valami sokáig tart,** az ablak közepén nagy betűkkel ott áll, mit csinál a program, és hány másodperce. A táblázat addig nem írható, de a program nem fagyott le; a többi ablakában közben dolgozhatsz.
- **„Mégse”** (vagy az Esc billentyű) **megszakítja,** és minden pontosan olyan lesz, amilyen előtte volt. Ha már sok minden elkészült, a visszaállítás is eltarthat néhány másodpercig.
- Ha a „Mégse” gomb eltűnik, a művelet már elkészült, és a program az eredményeket számolja: ezt már nem lehet megszakítani, de utána a Visszavonás visszahozza a régi állapotot.
- **Mentés közben is megszakíthatod:** a régi fájl érintetlen marad, a változások pedig nincsenek elmentve. A program csak akkor cseréli le a régi fájlt, amikor az új már kész, és ellenőrizte is.
- Mentés közben a program ellenőrzi is, amit leírt: ezért tart tovább, mint gondolnád.
- A félretett példány (ha leállna a gép) a háttérben készül, közben dolgozhatsz.
- Ha a számolás lassú, a képletekben egész oszlop helyett csak a kitöltött részt add meg, vagy készíts táblázatot a listából.

## Ha valami nem sikerül

- **Eltűnt valami:** Ctrl+Z, többször is. Ha sorok hiányoznak, lehet, hogy szűrve van a lista: Adatok fül, „Minden sor mutatása”.
- **Nem ír be semmit:** nyomj Esc-et, és kattints a cellára. Lehet, hogy egy képlet félbemaradt.
- **Azt írja, hogy a munkalap védett:** Nézet fül, „Védelem”, „Munkalap védelmének kikapcsolása…”, majd a panelen „Védelem kikapcsolása”. Ha jelszó kell hozzá, attól kérd, aki a fájlt készítette.
- **`####` látszik:** szélesebb oszlop kell.
- **A szám nem adódik hozzá az összeghez:** valószínűleg szöveg (balra igazítva áll). Írd be újra, vagy állítsd a cellát „Szám” formátumra.
- **Nem enged menteni:** a fájl talán máshol is nyitva van. Mentsd el más néven.
- **Elrontottad és el is mentetted:** a Beállítások „Megőrzött példányok mappája” gombja mögött lehet egy korábbi példány.
- **Leállt a program:** indítsd el újra, felajánlja a nem mentett munkát.
- **Nem jó a jelszó:** nézd meg, nincs-e bekapcsolva a Caps Lock, és milyen nyelvű a billentyűzet. A „Mutasd, amit írok” segít.

## Amit még nem tud

- Az Excel 95-nél nem újabb xls-t nem nyitja meg. Az újabb xls-ből a diagram, az alakzat és a kimutatás nem jön át (a kimutatás számai igen).
- A ritkább diagramok (felület, árfolyam, tölcsér, térkép) helyén felirat áll; a fájlban megmaradnak.
- Tíz ritka alakzat helyén (például körbe hajló nyíl, fogaskerék) feliratos doboz áll, a térbeli és ragyogó kinézet simán látszik. A vonal nem követi az alakzatot, amelyhez az Excelben hozzá volt kötve.
- Írás közben magától nem javít, és a jegyzetek helyesírását nem nézi.
- Az Excel makróit nem szerkeszti, és csak a gyakori részüket futtatja.
- Ha egy védett lapon egyes cellák külön jelszóval nyithatók meg, azok itt zárva maradnak.
- Az Excel-beszélgetésekhez nem tud hozzászólni, csak megmutatja őket.
- A kapcsolatokat, az adatlap beállításait, a felvételeket és a saját makrókat az Excel nem ismeri; a fájlban megmaradnak.

Bővebben a program leírásában (README) olvashatsz erről.
