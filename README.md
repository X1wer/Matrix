# Mátrix – táblázatkezelő Windowsra

[English version](README.en.md)

Táblázatkezelő nagy gombokkal és állítható betűvel, telepítés nélkül. Az Excel fájljait (xlsx, xlsm) nyitja meg,
szerkeszti és menti, a Microsoft Office-ra nincs szüksége. Magyarul és angolul is tud.

> **Letöltés:** a [kiadások oldalán](https://github.com/X1wer/Matrix/releases/latest)
> (`Matrix-<verzió>-Windows-x64-portable.zip`, mellette az ellenőrző összeg a `SHA256SUMS` fájlban). Kibontás után a
> `Matrix.exe` telepítés nélkül indul.
>
> **Állapot: 0.4.** Az Excel 2024-gyel kipróbálva: az ő fájljait itt megnyitva és elmentve, az itt készülteket ott megnyitva. Régebbi
> Excellel nem próbáltuk, ezért fontos fájlnál tarts meg egy másolatot az eredetiből (a program magától is félretesz egyet, mielőtt
> először felülír egy fájlt).

## Mit tud?

- **Fájlok:** xlsx, xlsm, xltx, xltm megnyitása és mentése; csv, tsv, txt; a bináris xlsb, a régi xls (Excel 97–2003), a LibreOffice ods-fájlja, és a bankok „xls” néven adott weboldalai, XML- és szövegfájljai megnyitása és mentése új xlsx-ként. Több ablak, több munkalap.
- **Jelszó egy fájlra:** az Excel jelszavas fájljait megnyitja, és ő is úgy menti őket, hogy az Excel ugyanazzal a jelszóval nyitja
  meg (AES-256). Jelszót a Menüben adhatsz, cserélhetsz és vehetsz le. A program saját másolatai is ezt a jelszót kapják.
- **Cellák:** beírás a cellába vagy a képletsorba; betű, méret, szín, kitöltés, szegély, igazítás, törés, döntés,
  egyesítés; számformátumok (pénznem, dátum, százalék és a többi); sor- és oszlopméret, elrejtés.
- **Kinézet cellán belül:** egy szövegben külön szó vagy betű is lehet félkövér, színes, áthúzott, felső vagy alsó indexben (m², H₂O).
  Kész cellastílusok egy kattintással („Jó”, „Rossz”, „Címsor 1”), és sajátot is készíthetsz.
- **Jelölőnégyzet a cellában:** kipipálható lista kattintással vagy a szóközzel; a képletek IGAZ és HAMIS értékként számolnak vele.
- **Védelem a véletlen átírás ellen:** megmondod, mely cellákba lehessen írni és mit lehessen még csinálni, a többi zárva marad. Kérhetsz
  hozzá jelszót; az Excel ugyanígy érti. Ez nem titkosítás, arra a fájl jelszava való. A munkalapok sorrendje és neve is lezárható.
- **Képletek:** több mint 400 függvény magyar és angol néven is (SZUM és SUM), beírás közben felkínálja és elmagyarázza őket;
  tömbképletek, hivatkozás másik munkalapra; hitel, kötvény, kincstárjegy, értékcsökkenés is, az Excellel összemérve.
- **Honnan jön ez a szám?** Nyilak és egy lista mutatja, miből számolódik egy cella és mi épül rá; a hibáknál azt is, hol keletkeznek és mit
  jelentenek. A képlet lépésenként is végignézhető.
- **Gyanús cellák:** kis jel figyelmeztet, ha elírás lehet valahol: kimaradt a lista vége az összegből, más képlet áll egy sorban, szövegként van beírva egy szám. Egy gomb elmondja, miért,
  és ha kéred, ki is javítja; egy másikkal elhallgattatható. **Képletnézet:** a cellákban az eredmény helyett a képlet látszik.
- **Számok más fájlokból:** ha egy munkafüzet másikból vesz át számokat, egy gombnyomásra frissíthetők. Előtte látszik, melyik fájlt olvassa; magától soha nem olvas, és hálózati vagy
  internetes helyhez nem nyúl.
- **Célérték:** megmondod, mennyi legyen az eredmény, és a program kikeresi, mennyinek kell lennie hozzá egy másik számnak.
- **Mi lenne, ha?** Számok egy név alatt elmentve („óvatos terv”, „bátor terv”): előre látszik, mit változtatnának, és egymás mellé is tehetők. Táblázat arról, mennyi lenne az eredmény sok
  különböző számmal. **Előrejelzés** diagrammal: hogyan folytatódna egy lista, és mennyire biztos ez.
- **Nevek** celláknak, számoknak, képleteknek; átnevezéskor minden képlet követi.
- **Kész táblázatok:** a kezdőlapon havi költségvetés, bevétel-kiadás napló, számlák és határidők, leltár és címlista vár.
  A képletek készen vannak bennük, csak ki kell tölteni.
- **Listák:** rendezés, szűrő, keresés és csere, sorozatok kitöltése húzással, rögzített fejléc. Szűrhetsz szín, időszak (e havi, tavalyi) és
  nagyság szerint (a legnagyobb 10), a dátumokat évek és hónapok szerint is; rendezhetsz szín szerint, saját sorrendben, és oszlopokat is.
- **Villámkitöltés:** a „Kovács János” mellé beírod, hogy „Kovács”, megnyomod a Ctrl+E-t, és a többi sor is megkapja a
  vezetéknevet. Megmutatja, hogyan értette a mintát, és a kijavított sorból is tanul. A család vagy a boltok neveiből saját kitöltési
  lista készíthető.
- **Helyesírás írás közben:** a hibásnak tűnő szavakat aláhúzza a cellákban és a jegyzetekben, jobb gombbal javaslatot ad, és a gyakori
  elütéseket kijavítja. Mindig kiírja, mit javított, és egy visszavonás visszahozza, amit beírtál. Kikapcsolható. Az F7 egyenként végigmegy
  a munkalap, a jegyzetek és az alakzatok szavain. A Windows szótárát használja; ha ahhoz a nyelvhez nincs, megmondja, hol lehet feltenni.
  Maga semmit nem tölt le.
- **Másolás, áthelyezés:** a cellákat egérrel is arrébb húzhatod; beillesztéskor a szám hozzáadható az ott lévőkhöz, szorozhatja
  őket, vagy hivatkozásként követheti az eredetit.
- **Összesítés egy kattintással:** kattints a listádba, és nyomd meg az „Összesítés” gombot az Adatok fülön: látod az összeget,
  az átlagot és a darabot, és azt, hogy mennyi van kategóriánként, havonta vagy évente. Új munkalapra is teheted, képletekkel.
- **Több munkalap együtt:** kipipálod a lapokat, és amit az egyikre írsz, formázol, beszúrsz vagy törölsz, az mindegyiken megtörténik. Egy nagy betűs sáv
  végig mutatja, melyik lapok változnak, és mi áll most a többin; mielőtt ott más adat elveszne, a program megkérdez. Egy gombbal vagy az Esc-kel vége.
- **Lapok összesítése egy gombbal:** például tizenkét hónap egy lapra, összeadva vagy átlagolva. Ami ugyanabban a cellában van, vagy aminek ugyanaz a felirata,
  az tartozik össze. Képletekkel követi a lapokat, vagy kész számokat ad; a lapokhoz nem nyúl.
- **Kimutatás:** kattints a listádba, és nyomd meg a „Kimutatás” gombot a Beszúrás fülön. Válaszd ki, mi szerint csoportosítson
  (dátumnál hetente, havonta, negyedévente vagy évente, számoknál számközönként is), és mit számoljon: összeget, darabot, átlagot,
  legkisebbet vagy legnagyobbat.
  Mutathatja az egész százalékában, sorról sorra gyűjtve, az előzőhöz képest vagy helyezésként is, és kérheted csak a legnagyobbakat.
  Rögtön látod, milyen lesz, és később is bármikor átrendezheted, szűrheted; a csoportjai − és + gombbal be- és kicsukhatók. Kerülhet
  új munkalapra vagy a lista mellé. Valódi kimutatásként kerül a fájlba. Ha az adatok megváltoztak, a lap tetején szól, és egy gombbal
  frissíthető, a lista új soraival együtt.
- **Saját csoportok és számítások a kimutatásban:** a Kert és a Piac együtt lehet „kinti”; új eredmény lehet az Összeg / Darab vagy az Összeg * 1,27,
  gombokkal is összerakva; a csoportok alatt összeg helyett átlag, darab, legnagyobb is állhat, vagy semmi. A listához egyik sem nyúl.
- **Kimutatásdiagram:** egy gombnyomással, vagy rögtön a kimutatással együtt. Mindig azt mutatja, amit a kimutatás, akárhogyan rendezed át vagy szűröd. A diagram alján nagy
  gombokkal választod ki, mi látszódjon; egér nélkül is megy. Az Excelben készült itt is működik, az itt készült az Excelben is.
- **Meglévő kimutatások:** a fájlokban lévők a színeikkel együtt látszanak. Azt frissíti és rendezi át, amelynek minden beállítását
  érti, a számított mezővel, kézi vagy számközös csoporttal, különleges szűrővel, saját részösszeggel, értékhez kötött színezéssel
  készülteket is; a többinél megmondja, miért nem, és változatlanul megőrzi.
- **Szeletelő és idősor:** nagy gombok a táblázat vagy a kimutatás mellé: egy kattintás a „Piac” gombra, és csak a piaci sorok látszanak.
  Kimutatásnál hónapok sora is lehet, amelyen húzással jelölöd ki az időszakot, és egy szeletelő több kimutatást is szűrhet. Az Excelben
  készültek itt is működnek, az itt készültek az Excelben is.
- **Részösszeg és csoportok:** minden csoport alá összesítő sor kerül, és a csoportok a lap szélén lévő − és + jellel be- és
  kicsukhatók. A részösszegek eltávolítása után a lista sorai maradnak. Sorokat és oszlopokat magad is csoportosíthatsz
  (Alt+Shift+→).
- **Ismétlődések:** megkeresi és bekeretezi az ismétlődő sorokat, törli őket, vagy másolatot készít nélkülük. Te mondod meg,
  melyik oszlopokat nézze.
- **Szöveg szétosztása:** egy oszlopból több lesz, például a névből vezetéknév és keresztnév. Előre megmutatja az eredményt, és
  ami mellette van, azt nem írja felül.
- **Szövegfájl beolvasása (csv, txt):** például bankszámla-kivonat. Az elválasztójelet, az ékezeteket, a dátumokat és a számokat
  magától felismeri, a kezdő nullák megmaradnak. Ha valami mégsem jó, oszloponként átállíthatod, és a lapon rögtön látod az
  eredményt.
- **Táblázat:** kattints a listádba, és nyomd meg a „Táblázat” gombot (Ctrl+T): a lista színes csíkokat és szűrő gombokat kap.
  Ha alá vagy mellé írsz, magától nagyobb lesz, a képletei, színei és szabályai az új sorba is bekerülnek, és a rá hivatkozó
  összegek is követik. Bekapcsolható az összesítő sor, oszloponként választható, mit mutasson: összeg, átlag, darab, legnagyobb,
  legkisebb. Nyolcféle kinézet, hét színben. Új sort úgy is kaphat, hogy ami mellette van, az a helyén marad. Az
  Excel-fájlokban lévő táblázatok is így látszanak és így működnek.
- **Adatlap a táblázatból:** az „Adatlap” gomb a táblázat egy sorát egész ablakos, nagy betűs lapként mutatja: egy ember, egy lap.
  „Következő” és „Előző” lapoz, az „Új” üres lapot ad, a „Törlés” előbb rákérdez. Amit beírsz, az azonnal a táblázatba kerül,
  és minden visszavonható. A dátum mellett „Ma” gomb, az ismétlődő adatoknál választék segít; a számolt mezőket a program tölti
  ki. A „Beállítás” alatt a mezők sorrendje, felirata és választéka átírható, a fölöslegesek elrejthetők; a táblázat közben nem
  változik.
- **Keresőlap:** egyetlen mezőbe írsz, és az egész táblázatban keres: névben, városban, számban, dátumban. Ékezet és nagybetű nem
  számít, több szó is lehet. A találat adatlapként nyílik meg.
- **Kapcsolt táblázatok:** egy vevő, több számla. A „Kapcsolatok” gombbal megmondod, hogy a számlák „Vevő” oszlopa a vevők közül
  választ; a program rendszerint ki is találja, neked csak rá kell nyomnod. Onnantól a vevőt listából választod, elgépelni nem lehet,
  és nem törölhető az a vevő, akinek számlája van. Ha egy vevő kódját átírod, a számláin is átíródik. Az adatlapon látszik, kié a
  kód, egy gombnyomásra megnyílik a vevő adatlapja, azon pedig ott vannak a számlái, és új is felvehető neki. Oszloponként kérheted,
  hogy mindig ki legyen töltve, vagy ne ismétlődhessen. Ami már eleve hibás, azt bekeretezi és megmutatja.
- **Lekérdezés:** „mutasd azokat, ahol a város Pécs, és az összeg legalább 1000”. A feltételek a kapcsolt táblázatra is
  vonatkozhatnak. A találatok számát azonnal látod, az eredmény új munkalapra kerül.
- **Színezés szabállyal:** a program magától kiszínezi, amit kérsz, és követi, ha a cellák változnak: „legyen piros, ami
  10 000 fölött van”, lejárt dátumok, ismétlődések, a legnagyobbak, színskála, sávok, ikonok, vagy saját képlet. Három
  lépés: hol, mikor, milyen legyen. Az Excel-fájlokban lévő ilyen szabályok (feltételes formázás) is látszanak.
- **Választék és beviteli szabály:** a cella mellett nyíl, kattintásra (vagy Alt+↓-ra) választék, amely gépelésre szűkül. A
  választékot beírhatod, vagy veheted a munkalap celláiból. Megadhatod azt is, mi írható be: szám, dátum, idő, szöveghossz
  vagy saját képlet; hibás adatnál a program megállít, rákérdez vagy csak szól. A „Hibás adatok megjelölése” megmutatja, ami
  nem felel meg. Az Excel-fájlokban lévő ilyen szabályok (adatérvényesítés) is működnek.
- **Jegyzet a cellához:** Shift+F2, és már írhatod is; nem kell menteni. Piros háromszög jelzi a cella sarkában, a szövege
  megjelenik, ha fölé viszed az egeret. Az Excelben írt beszélgetéseket (több hozzászólás egy cellánál) elolvashatod és
  törölheted.
- **Hivatkozás:** a cella weboldalra, e-mail-címre vagy a munkafüzet másik helyére vezethet (Ctrl+K). Ctrl + kattintás nyitja
  meg. Külső cím előtt a program mindig megmutatja a teljes címet, és megkérdez; fájlt és programot soha nem indít el, bármi
  áll is a táblázatban.
- **Képek:** fájlból vagy a vágólapról; egérrel arrébb húzhatók és a sarkuknál méretezhetők, vagy a „Képek,
  alakzatok” panelen gombokkal. Leírást is kaphatnak a képernyőolvasónak.
- **Ábra szavakból:** beírod egymás alá, mi álljon rajta, és kész a lista, a folyamat, a felépítés (ki van ki alatt), a körforgás
  vagy a piramis. A listája bármikor átírható és bővíthető, az ábra követi; semmi nem marad le róla. Az Excel ugyanígy mutatja.
- **Ikonok, összekötött alakzatok, csoportok:** 68 saját rajzolású kis kép (ház, pénz, autó, telefon…), kereshetően, bármilyen színben.
  A két alakzat közé húzott vonal követi őket, ha arrébb kerülnek vagy nagyobbak lesznek. Több alakzat egy csoportban együtt mozog,
  és ha szétszeded, minden a helyén marad.
- **Alakzatok, nyilak, szövegdobozok:** 40-féle, felirattal; a színük, a betűik, a vonaluk, a nyílhegyük átállítható, elforgathatók és
  tükrözhetők, egymás elé és mögé tehetők. A nyíl végét egyszerűen odahúzod, ahová mutasson. Az Excelben készült alakzatok is
  látszanak, színátmenettel, árnyékkal, csoportokkal együtt; papíron és PDF-ben ugyanúgy, mint a képernyőn.
- **Diagram készítése:** kattints egy listába, és nyomd meg a „Diagram” gombot a Beszúrás fülön (vagy Alt+F1). Három lépés: mit
  mutasson, milyen legyen, mi a címe. A fajtákat kis képek mutatják a saját számaiddal. Később bármi átírható: a fajta, a
  cím, az adatok, a színek, a színmagyarázat, a tengelyek felirata és határai.
- **Huszonhat diagramfajta:** a megszokottakon kívül vízesés (mi növelte és mi csökkentette a végösszeget), hisztogram (melyik
  nagyságból hány van), fatérkép és napkitörés (miből áll össze az egész, csoportokban), tölcsér, doboz (mennyire szórnak az
  értékek), árfolyam, felület, szintvonalak, buborék, sugár, oszlopok vonallal vagy pontokkal, sávok vonallal. A ritkábbaknál a
  panel azt is leírja, hogyan kell olvasni őket.
- **Hibasáv és táblázat a diagram alatt:** mennyit tévedhetnek az értékek (szám, százalék, szórás, standard hiba, vagy egy
  oszlop a táblázatból), és maguk a számok a diagram alatt, ha ott kellenek.
- **Trendvonal:** hatféle, a jövőbe is meghosszabbítható, az egyenlete és a pontossága is kiírható. Ugyanaz jön ki, mint az Excelben.
- **Diagram másolása:** Ctrl+C, Ctrl+X és Ctrl+V a táblázatban diagramként viszi át, levélbe, dokumentumba képként; PNG-képként
  menthető is. A munkalap másolatába a diagramok is átkerülnek, és a másolat számait mutatják.
- **Diagramok a fájlokban:** az oszlop-, sáv-, vonal-, terület-, kör-, gyűrű-, pont-, buborék-, sugár-, árfolyam- és felületdiagramok, a vízesés,
  a hisztogram, a fatérkép, a napkitörés, a tölcsér és a doboz látszanak a munkalapon és a nyomtatásban, követik a cellákat, és ugyanígy átírhatók. A nagyítóval (vagy dupla kattintással) egy diagram az egész
  ablakot kitölti, nagy betűkkel; ha rámutatsz egy oszlopra, pontra vagy szeletre, megjelenik a pontos értéke. Sötét
  háttéren is olvashatók.
- **Kis diagram egy cellában (értékgörbe):** vonal, oszlop vagy nyereség-veszteség, egy gombnyomással minden sor mellé. A fájlban
  lévők is látszanak és átírhatók, a nyomtatásban is ott vannak.
- **Vágólap:** Wordből, levélből, weboldalról és másik táblázatkezelőből a táblázat a formázásával együtt kerül át, és oda is
  így. Idegen helyről csak szöveg, szám és egyszerű formázás jöhet: képlet, hivatkozás, program nem.
- **Cellák beszúrása és törlése:** nemcsak egész sor vagy oszlop, hanem néhány cella is; a többi lejjebb, feljebb vagy oldalra
  megy, a képletek követik. Ha ettől szétesne egy táblázat vagy egy egyesített cella, a program szól, és nem csinálja meg.
- **Kivágás és áthelyezés:** a cellákkal együtt megy a jegyzetük, hivatkozásuk, színezésük és választékuk, és a diagramok is az
  új helyről veszik a számaikat.
- **Műveletek felvétele:** amit gyakran ugyanúgy csinálsz, azt elég egyszer megmutatni. Az Automatika fülön „Felvétel”, csináld
  végig, aztán „Vége”; utána egy gombnyomásra megismétlődik. A felvétel érthető lépésekből áll („Beírás: =SZUM(C2:C4)”,
  „Formázás: félkövér”), a lépések törölhetők, és a sorrendjük megváltoztatható. Lefuthat ugyanott, a megnyitott lapon vagy a
  kijelölt cellától, és ha a lista közben hosszabb lett, a végéig megy. Menet közben leállítható; ha valamelyik lépés nem
  megy, semmi nem változik, és a program megmondja, melyik volt az. Az egész egyetlen visszavonással visszacsinálható.
- **Saját makrók:** amihez a felvétel kevés, azt le is írhatod, egyszerű szavakkal, soronként egy paranccsal:

  ```
  minden i 2-től UTOLSÓSOR(C:C)-ig
    ha C{i} > 1000 akkor formázd A{i}:C{i} félkövér, sárga háttér
  vége
  E1 = "Összesen"
  képlet E2 = SZUM(C:C)
  ```

  Magyar és angol szavakkal is megy, ékezet nélkül is, és minden függvény használható benne, amely a cellákban. A szerkesztő
  színez, pirossal jelöli a hibás sort, és megmondja, mi a baj vele; a súgóban minden parancshoz van beszúrható példa. A
  „Kipróbálom” megmutatja az eredményt a munkalapon, és egy gombbal minden visszaáll. Menet közben leállítható; ha elakad, semmi
  nem változik.
- **Gomb a munkalapon:** egy kattintásra lefuttat egy felvételt vagy makrót. Ezek a gombbal együtt a fájlban maradnak.
- **Excel-makrók megnézése:** ha egy fájlban Excelhez írt (VBA-) makró van, elolvashatod, kereshetsz benne, és kimásolhatod.
  Hétköznapi szavakkal azt is elmondja, mit csinálna az Excelben, és mi indítaná el; ha gyanús dolgot lát, piros sávval szól,
  és megmutatja, melyik sorban van. A makrók írójának saját ablakait (UserForm) is megmutatja képen, felsorolással, a hozzájuk
  tartozó makrókkal. Megnézni mindig veszélytelen: az engedélyed nélkül egyik sem indul el.
- **Excel-makrók futtatása, egyenként adott engedéllyel:** a gyakori, csak a munkafüzetben dolgozó makrók itt is lefutnak, a
  listából vagy a munkalapon lévő gombjukkal. Cellákat írnak és olvasnak, képletet tesznek be, formáznak, rendeznek,
  szűrnek, munkalapot vesznek fel, üzennek és kérdeznek; saját típusuk és osztályuk is lehet. Minden makró első indítása
  előtt megkérdezi, engeded-e; az engedély bármikor visszavonható. Az eredmény egyetlen visszavonással eltűnik. A makró
  írójának saját ablakai (UserForm) is megnyílnak és használhatók: szövegmezők, gombok, jelölőnégyzetek, listák, keretek,
  lapok. Nagyíthatók, és egér nélkül, képernyőolvasóval is kezelhetők; ami rajtuk történt, lépésenként vonható vissza. Ha
  egy makróban akár egy olyan utasítás van, amit nem ismer, vagy ami fájlhoz, programhoz, internethez nyúlna, a makró el sem
  indul, és megmondja, melyik sor miatt. Diagramot, alakzatot, összekötőt, csoportot, kimutatást és nyomtatási beállítást is készíthetnek;
  nyomtatni nem tudnak.
- **Maguktól induló Excel-makrók:** amelyek a fájl megnyitásakor vagy egy cella átírásakor indulnának, ki vannak kapcsolva,
  amíg be nem kapcsolod őket, és az engedély csak addig szól, amíg a fájl nyitva van. Mentéskor, bezáráskor és
  nyomtatáskor semmi nem indul el. Ha egy makró másik nyitott munkafüzetet is kér, azt a program név szerint megkérdezi.
- **Nyomtatás** előnézettel: papír, tájolás, margó, minden oszlop egy lapra (vagy ahány lapra szeretnéd), fejléc minden lapon,
  oldaltörés, saját fejléc és lábléc, jegyzetek a végén; egyetlen munkalap vagy az egész munkafüzet. Az oldalak ott
  végződnek, ahol az Excelben.
- **Oldaltörések és papírlapok a táblázatban:** egy nézet megmutatja, hol kezdődik új oldal, és a vonal egérrel vagy gombokkal arrébb tehető; egy másikban papírlapokon,
  margóval és fejléccel dolgozhatsz. Ugyanazok az oldalak kerülnek a papírra és a PDF-be.
- **Két rész egyszerre:** a kettéosztott ablakban a lista eleje és vége egyszerre látszik, egymillió sornál is. **Teljes képernyő** az F11-gyel; az Esc vagy egy nagy gomb kivezet belőle.
- **PDF** egy gombbal, más program nélkül: ugyanaz, mint a papíron, a szövege kereshető.
- **Kényelem:** betűméret 70–250%, betűvastagság, a jelek mérete, világos, sötét és neon színek; minden művelet
  visszavonható. A nagy betűkhöz a gombok és a panelek is átrendeződnek, hogy a munkalapból maradjon látható.
- **Egér nélkül is:** minden elérhető billentyűzettel. F6 visz körbe az ablak részein (munkalap, panel, gombok, címmező,
  munkalapfülek, felső sáv), a gombok között a Tab és a nyilak, Esc visz vissza. A cella menüje: Shift+F10.
- **Képernyőolvasóval is:** a cellák, a gombok és a panelek megmondják a nevüket, az értéküket, a fejlécüket, és azt, ha képlet,
  jegyzet, választék vagy szűrő van ott.
- **Súgó a programban (F1):** kereshető kézikönyv, az elején tíz lépéssel az induláshoz. Ugyanez a weben:
  [docs/MANUAL.hu.md](docs/MANUAL.hu.md).
- **Nagy fájlok:** a több százezer soros is megnyílik; egymillió sornál a megnyitás, a rendezés és a mentés fél percig vagy tovább
  is tarthat. Az ablak közben sem áll meg: nagy betűkkel kiírja, mit csinál, és a „Mégse” gombbal megszakítható, ilyenkor minden az
  előző állapotába kerül vissza.

## Hogyan vigyáz a fájljaidra?

- **Amit nem ismer, azt megőrzi.** Az Excel makrói (bájtra pontosan), különleges kimutatások és diagramok: ezeket még nem
  szerkeszti, de mentéskor benne maradnak a fájlban, és megnyitáskor szól róluk.
- **Más felvétele és makrója csak kérdés után indul el.** Előbb azt is megnézheted, mit csinál. A saját munkafüzetén (és a
  többi nyitva lévőn, amelyet odaadsz neki) kívül egyik sem fér hozzá semmihez: fájlhoz, programhoz, internethez sem. A túl sokáig futó vagy túl sok memóriát kérő makró magától
  leáll, és minden visszaáll.
- **Ha valami mégis elveszne**, azt mentés előtt megmondja, és alapból másolatba ment.
- **Mentés előtt ellenőrzi önmagát:** visszaolvassa, amit írna, és csak akkor cseréli le a fájlt, ha minden cella
  egyezik. Félbeszakadt mentésnél a régi fájl marad meg.
- **Helyreállítás:** ha a gép vagy a program leáll, a következő indításkor felajánlja a nem mentett munkát. Ha csak a Windows rajzoló része áll le, a program
  félreteszi a munkát, magától újraindul, és megnyitja, ami nyitva volt.
- **A lista alatti összeg nem keveredik a listába:** rendezéskor, szűréskor, táblázat és diagram készítésekor a helyén marad.
- Nincs benne internetkapcsolat, reklám, követés, fiók. Beállításai: `%LOCALAPPDATA%\Matrix`. Bővebben:
  [adatkezelési tájékoztató](docs/PRIVACY.hu.md), [felelősségi tájékoztató](docs/DISCLAIMER.hu.md).

## Amit még nem tud

- A térképdiagram, az „oszlop a körből” és a körrel vagy sugárral kevert oszlop helyén felirat áll, a nyomtatásban is; a fájlban
  megmaradnak. A térbeli diagram síkban látszik (a felület kivételével). A rárajzolt alakzat, a színátmenet, a mintás kitöltés és a
  cellából vett felirat megmarad, de itt nem írható át; a diagram panelje megmondja, melyik van benne. Másik munkafüzetbe a diagram
  képként kerül át. A buborékdiagram tengelyei kicsit máshol végződhetnek, mint az Excelben: itt minden buborék egészben látszik.
  A felület legfeljebb hét színű, a fatérkép lapjai máshogy állhatnak, mint az Excelben; a számok ugyanazok.
- Kimutatásban nem tud egyesített címkéket, egymás mellé tett szűrőket, és olyat sem, amelynek az adatai nem a
  fájlból valók; az ilyen kimutatást megmutatja és megőrzi, de nem frissíti. Számított elemet (egy oszlop két eleméből egy harmadikat) újat nem
  készít: ami az Excelben készült, azt frissíti, és a kimutatását átrendezi. Kimutatásból pont-, buborék- és
  árfolyamdiagram, vízesés, hisztogram, fatérkép, napkitörés, tölcsér és doboz nem készíthető (az Excelben sem), felület sem.
- Az esetek másik munkafüzetből nem vehetők át, és egy eset legfeljebb 32 cellás (mint az Excelben). Az előrejelzés nem mindig ugyanakkora ismétlődést ismer fel, mint az Excel; ha a hosszát beírod, a számok egyeznek.
- Az Excel makróit nem szerkeszti, és csak a gyakori részüket futtatja: mentést, nyomtatást, fájl megnyitását, térbeli
  diagramot és szeletelőt nem. Olyan ablakot sem nyit meg, amelyen más program vezérlője (ActiveX) van. Az ablakok minden futtatáskor
  üresen nyílnak; az Excel két futás között is megőrizheti, ami bennük van. Ami az Excelben magától indulna, abból itt csak az
  kapcsolható be, ami a fájl megnyitásához és a cellák átírásához tartozik; a többi (mentés, bezárás, nyomtatás, cella
  kijelölése, számolás) soha nem indul el, ezért az eredmény eltérhet. Amit a makrókról mond, azt a szövegükből következteti ki:
  tévedhet, és nem helyettesíti a vírusirtót. A saját felvételeit és makróit pedig az Excel nem ismeri: ott a gomb csak egy
  feliratos alakzat.
- A saját nyelvén írt makró nem készít diagramot, kimutatást, képet, és nem kérdez a futása közben; az üzeneteit a végén
  mutatja meg.
- Felvételből kimarad a kép beszúrása, az adatlap beállítása és az, ami más programból vagy fájlból kerül a lapra; erről a program szól. A felvétel egy
  lépése törölhető és áthelyezhető, de a tartalma nem írható át: azt a lépést újra fel kell venni. A gombok nem kerülnek a papírra.
- Védett lapon a külön jelszóval megnyitható cellák itt zárva maradnak, és a zárolt cellák kijelölése nem tiltható. Jelszavas védelem
  bekapcsolása kimarad a felvételből. Ha egy saját cellastílust törölsz, a cellák kinézete megmarad (az Excel simára állítja őket).
- A jelölőnégyzetet az Excel közül csak a Microsoft 365 mutatja, a régebbi az IGAZ vagy HAMIS szót; Microsoft 365-tel még nem volt próba.
  A színátmenetes és mintás kitöltés egy színnel látszik, és nem készíthető; a munkafüzet színeit (téma) sem cseréli.
- Az Excel-beszélgetésekhez nem tud hozzászólni. Munkalap másolásakor a szeletelők kimaradnak a másolatból.
- Az alakzatok mintás kitöltése egy színnel látszik, a ragyogás, a tükröződés és a térhatás nem. A csoportban lévő feliratot nem írja át: ahhoz
  előbb szét kell szedni a csoportot. Diagram, szeletelő, gomb és hivatkozást takaró alakzat nem kerülhet csoportba.
- Az Excel saját ábráit (SmartArt) megmutatja és megőrzi, de nem írja át; a szavaikból új ábrát készít. Az itt készült ábra az Excelben
  alakzatok csoportja, nem SmartArt: a listája csak itt írható át.
- A helyesírás egyszerre egy nyelvet néz, a nyelvtant nem. Magyar szótár csak akkor van, ha a Windowsban fel van téve; valódi magyar
  szótárral még nem volt próba. Az alakzatokon lévő szavak alá a munkalapon nem húz vonalat, csak a panelen, ahol írod őket.
- A villámkitöltés egyetlen szabályt keres az egész oszlopra; amit több különböző szabály írna le, abban csak a hasonló sorokat tölti ki.
- A papírlapok nézete és a kettéosztás egyszerre is megy, a rögzített fejléc viszont egyikkel sem (papírlapokkal az Excelben sem). 60 000 sornál hosszabb lapon az oldalak csak a
  nyomtatás előnézetében látszanak. A margó a papírlapokon nem húzható, a nyomtatás beállításainál adható meg. A teljes képernyő nem kerül a fájlba.
- Nyomtatásban a nem ismert diagramok helyén feliratos keret áll. A fejlécben lévő képet kinyomtatja, de újat nem tesz
  oda. A PDF-ben nincs jelszó, és nincsenek benne a képernyőolvasóknak szóló jelölések (címsorok, táblázatok).
- Táblázat sorai közé nem kerülhet részösszeg; ott az összesítés vagy az összesítő sor segít, vagy lehet belőle sima lista.
  Szűrt listában, amíg sorok vannak elrejtve, részösszeg sem készíthető, és ismétlődő sor sem törölhető.
- Az adatlapon képletet nem lehet beírni, és nem nyomtatható. A beállításait csak ez a program ismeri: a fájlban maradnak, de az
  Excel nem mutatja őket.
- A táblázatok kapcsolatát és az oszlopok szabályait is csak ez a program ismeri; az Excelben a választólista működik belőlük, a
  törlés tiltása nem. Egy oszlop egy táblázatra hivatkozhat, és egyetlen oszlopa szerint. A beillesztett vagy kitöltött hibás kódot
  nem utasítja vissza, hanem megmutatja. Kapcsolat készítése felvételből kimarad, a lekérdezés nem.
- A lekérdezés eredménye nem követi a táblázat későbbi változásait: olyankor újat kell készíteni.
- Szöveget jelnél oszt szét, megadott számú betű után nem.
- Az Excelben ikon szerint beállított szűrőt megőrzi és alkalmazza, de újat így nem készít. A dátumok a szűrő listájában napokig nyílnak, órákig nem.
- Szűrt lista mellett, ha sorok vannak elrejtve, cellákat csak a lista teljes szélességében lehet beszúrni vagy törölni.
- A beviteli szabály csak a begépelt adatot ellenőrzi; a beillesztett, kitöltött vagy képlettel később megváltozó hibás érték a
  cellában marad, ezt a „Hibás adatok megjelölése” mutatja meg.
- A színezési szabályok közül a kézzel megadott határú színskálát, sávot és ikonsort, és azt, amelyik a többi szabályt
  leállítja, megmutatja, de nem szerkeszti; törölni és sorba rendezni tudja.
- Táblázatot egészben kivágni és máshová tenni nem lehet; a máshová másolt táblázat ott sima lista lesz. A fejléc nem
  kapcsolható ki, és a táblázatok kinézete csak hasonlít az Excelére: a sárga és szürke háttéren a betű itt sötét, hogy
  olvasható legyen.
- Az Excel 95 vagy korábbi xls-fájlját nem nyitja meg, és azt a védelmet sem ismeri, amelyet egy cég
  jogosultságkezelése tesz a fájlra.
- Régi xls-ből (Excel 97–2003) nem jönnek át a diagramok, alakzatok, a lapra tett gombok, a kimutatások (a számaik igen), a
  makrólapok és a külső lekérdezések; a program felsorolja, mi maradt ki. Az xls-fájlt soha nem írja felül: új xlsx készül.
- Bináris fájlból (xlsb) szinte minden átjön; kimaradnak az egyéni nézetek, a makrólapok, a kocka- és adatmodell-alapú kimutatások (a számaik
  megmaradnak). Ezt is felsorolja, és az xlsb-t sem írja felül.
- OpenDocument-fájlból (ods) nem jönnek át a diagramok, alakzatok, gombok, kimutatások (a számaik igen), makrók, a lapvédelem jelszava, és azok a
  képletek, amelyeket az Excel nem ismer (az eredményük igen). Ods-fájlt menteni nem tud. A minták az Excellel és kézzel készültek, valódi
  LibreOffice-fájllal még nem volt próba.
- Weboldalból (htm, mht, vagy a bank „xls”-e) csak a táblázat jön át, a képek és hivatkozások nem, a képleteknek az eredménye. Ha az Excel több munkalapot
  mentett weboldalként (külön mappába), azt nem nyitja meg: más fájlokhoz nem nyúl. SYLK- és DIF-fájlt nem ismer.
- Más munkafüzetre mutató új képletet beírhatsz, de az eredménye csak akkor jelenik meg, ha a munkafüzetet az Excel egyszer már megnyitotta és elmentette; onnantól itt is frissíthető. Jelszóval védett másik fájlból nem
  olvas. Néhány függvényt (`ELTOLÁS`, `INDIREKT`, `CELLA`, `KÉPLETSZÖVEG`) más fájl celláira csak az Excel számol ki, amíg a másik fájl nyitva van benne: ott az utolsó eredmény marad, és a program szól róla.
- A gyanús cellák között nem jelzi az üres cellára mutató képletet és a zárolatlan képletet; a jelölést az Excel is érti, de ha megnyitáskor mindent újraszámol, nála újra megjelenhet.
- Ezeket a függvényeket nem számolja újra, ott az Excel által tárolt eredmény látszik (az angol nevük; a magyar nevük ugyanezt jelenti):
  - kockák és külső adatok (az Excelben is csak interneten vagy más programon át működnek; a Mátrix képletből soha nem megy a hálózatra): a `CUBE…` kezdetűek, `RTD`, `WEBSERVICE`, `FIELDVALUE`,
    `STOCKHISTORY`, `IMAGE`, `TRANSLATE`, `DETECTLANGUAGE`, `COPILOT`;
  - ritkaságok, amelyeknek nincs leírásuk, vagy az európai Excelben is hibát adnak: a `THAI…` és `ROUNDBAHT…` kezdetűek, `ISTHAIDIGIT`, `DATESTRING`, `NUMBERSTRING`, `INFO`.
- A `GROUPBY`, `PIVOTBY`, `PERCENTOF` és `TRIMRANGE` függvényt az Excelnek csak a Microsoft 365-ös változata ismeri. A Mátrix a Microsoft leírása szerint számolja őket, de olyan Excellel, amely ismeri őket, még nem volt
  próba: az elrendezés apróságai (az összesen sor felirata, a fejlécek) eltérhetnek. Ha egy ilyen Excelben készült fájlban más áll, mint amit a Mátrix adna, az Excel eredménye marad. Régebbi Excel (2024 is) ezek helyén
  a tárolt eredményt mutatja, és hibát, ha újraszámolja.
- Az `ASC`, `DBCS` és `PHONETIC` azt adja, amit a Microsoft leír, vagyis amit egy japán Excel; az európai Excel változatlanul hagyja a szöveget, illetve hibát ad.
- Képletben a pontot is tizedesjelnek veszi, ha szövegből lesz szám: `"1.5"+0` itt 1,5, a magyar Excelben január 5-e. Néhány képtelenül nagy
  számnál (`SIN(1E+10)`, `MARADÉK(1E+17;7)`) az Excel hibát ad, a Mátrix eredményt.
- Kamatláb és hozam keresésénél (`RÁTA`, `BMR`, `XBMR`, `HOZAM`) a Mátrix ott is talál megoldást, ahol az Excel feladja és hibát ír. A `SZELVÉNYIDŐ` tényleges
  napokkal számolva (1-es alap) hónap végi lejáratnál 1–3 nappal eltérhet az Excelétől.
- A betűk azok, amelyek a Windowsban vannak. Más gépen, más nyomtatóval a sorok törése eltérhet az Excelétől.

## Indítás

Csomagold ki a ZIP-et, és indítsd el a `Matrix.exe`-t. Windows 10 (2004) vagy újabb, 64 bites.

## Fejlesztőknek

A felépítés: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) (angolul). Változások: [CHANGELOG.md](CHANGELOG.md).

Licenc: [GPL-3.0-or-later](LICENSE). Felhasznált összetevők: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
A Mátrix független program, nem a Microsoft terméke; az Excel a Microsoft védjegye.
