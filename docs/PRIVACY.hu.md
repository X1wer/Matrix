<!-- SPDX-FileCopyrightText: 2026 Mátrix contributors -->
<!-- SPDX-License-Identifier: GPL-3.0-or-later -->

# Adatkezelési tájékoztató

[English version](PRIVACY.md)

A Mátrix nem gyűjt adatot, és semmit nem küld sehová. Nincs benne internetkapcsolat, fiók, reklám, követés és statisztika. A program készítői nem látják, hogy használod-e, és azt sem, mi van a fájljaidban.

### Mi marad a gépeden?

A `%LOCALAPPDATA%\Matrix` mappában, csak a te Windows-fiókodban:

- **a beállításaid:** betűméret, színek, nyelv, a legutóbbi fájlok neve és helye, a rendezéshez megadott saját sorrendjeid, a kitöltési listáid, és a helyesírás szavai: amelyekre azt mondtad, hogy mindig jók, a saját cseréid, és amelyeknek a javítását visszavontad;
- **félretett példányok:** mielőtt a program először felülír egy fájlt, elteszi az eredetit. A 40 legutóbbit őrzi meg. A Beállításokban kikapcsolható;
- **a nem mentett munkád másolata,** arra az esetre, ha a gép leállna. Mentés vagy bezárás után törlődik;
- **az engedélyeid:** mely makrók és felvételek futtatását engedted meg, és melyek készültek ezen a gépen. A szövegük helyett csak egy ujjlenyomat (egy hosszú szám) van itt. A maguktól induló makrókra és a másik munkafüzetre adott engedély nem kerül ide: a fájl bezárásakor megszűnik;
- **hibanapló,** ha a programban váratlan hiba történt. Fájlnév szerepelhet benne; a program nem küldi el senkinek.

Ezek a másolatok a táblázataid tartalmát is tartalmazzák, titkosítás nélkül. Ha a számítógépet más is használja a te fiókoddal, ő is meg tudja nyitni őket.

**Ha a fájlnak jelszót adsz,** a másolatai is ezzel a jelszóval készülnek. Ami azelőtt készült, jelszó nélkül marad: ha kell, töröld a megőrzött példányok mappájából. Magát a jelszót a program sehová nem írja le, csak addig tudja, amíg a fájl nyitva van; elfelejtett jelszót ezért nem tud megmondani.

**A helyesírást** a Windows ellenőrzi, ezen a gépen; a program a szavakat sehová nem küldi, és a Windows szótárába sem írja be őket.

### Mi van a mentett fájlban?

Az, amit beleírtál. A megnyitott Excel-fájlban lévő egyéb adatokat (például a készítő nevét) a program változatlanul benne hagyja. Ha elküldöd a fájlt valakinek, ő ezeket is láthatja, a rejtett sorokat és munkalapokat is.

**A PDF-ben** csak az van, ami a papírra is kerülne, a hivatkozások címe, a fájl és a munkalapok neve és a készítés ideje. A neved, a gép neve, a rejtett sorok és a fényképek felvételi adatai (például a helyük) nem kerülnek bele.

**Ha egy munkafüzet más fájlból is vesz számokat,** a program azt a fájlt csak akkor olvassa el, ha megnyomod a gombját; előtte megmutatja a teljes helyét. Hálózaton vagy interneten lévő fájlhoz nem nyúl, azt sem nézi meg, ott van-e. A kiolvasott számok a munkafüzetbe kerülnek, így a mentett fájlban is benne vannak.

### Mikor kerül ki valami a gépből?

Csak ha te kéred: ha rákattintasz egy hivatkozásra, és a kérdésre igennel válaszolsz, a böngésződ vagy a leveleződ nyitja meg. Onnantól annak az oldalnak a saját szabályai érvényesek. Ha a fájlt felhőbe szinkronizált mappába mented (például OneDrive), azt az a szolgáltatás tölti fel, nem a Mátrix.

### Törlés

Töröld a program mappáját és a `%LOCALAPPDATA%\Matrix` mappát. A táblázataid ott maradnak, ahová mentetted őket.
