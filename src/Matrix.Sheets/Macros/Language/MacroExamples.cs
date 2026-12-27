// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Macros;

/// <summary>An example of the help beside the macro. The texts that explain it are called MacroHelp_ and the name.</summary>
/// <param name="Name">Its name in the texts of the program.</param>
/// <param name="Hungarian">The lines.</param>
/// <param name="English">The same in English.</param>
public sealed record MacroExample(string Name, string Hungarian, string English)
{
    public string For(string language) => language == "hu" ? Hungarian : English;
}

/// <summary>
/// The examples of the help: every command is in one of them, and all of them are run by the tests. They are about a list
/// with a date, a category, an item and an amount in A to D.
/// </summary>
public static class MacroExamples
{
    public static readonly IReadOnlyList<MacroExample> All =
    [
        new("Values", """
            // Két törtvonal után megjegyzés áll.
            F1 = "Összesen"
            F2 = SZUM(D2:D5)
            képlet F3 = SZUM(D2:D5)
            """, """
            // What follows two slashes is a note.
            F1 = "Total"
            F2 = SUM(D2:D5)
            formula F3 = SUM(D2:D5)
            """),
        new("Variables", """
            legyen ár = 1000
            legyen áfa = 27%
            F1 = ár * (1 + áfa)
            ár = ár + 500
            """, """
            let price = 1000
            let tax = 27%
            F1 = price * (1 + tax)
            price = price + 500
            """),
        new("If", """
            ha D2 > 10000 akkor
              E2 = "sok"
            különben ha D2 > 1000 akkor
              E2 = "közepes"
            különben
              E2 = "kevés"
            vége
            ha B2 = "" akkor B2 = "Egyéb"
            """, """
            if D2 > 10000 then
              E2 = "a lot"
            else if D2 > 1000 then
              E2 = "medium"
            else
              E2 = "little"
            end
            if B2 = "" then B2 = "Other"
            """),
        new("Rows", """
            minden i 2-től UTOLSÓSOR(D:D)-ig
              ha D{i} > 10000 akkor formázd A{i}:D{i} félkövér, piros betű
              képlet E{i} = D{i} * 1,27
            vége
            """, """
            for i = 2 to LASTROW(D:D)
              if D{i} > 10000 then format A{i}:D{i} bold, red text
              formula E{i} = D{i} * 1.27
            end
            """),
        new("Each", """
            minden c ebben: D2:D5
              c = KEREKÍTÉS(c; -2)
            vége
            minden c ebben: kijelölés
              ha c = "" akkor c = 0
            vége
            """, """
            for each c in D2:D5
              c = ROUND(c, -2)
            end
            for each c in selection
              if c = "" then c = 0
            end
            """),
        new("Repeat", """
            legyen n = 1
            ismételd 5-ször
              n = n * 2
              ha n > 20 akkor kilép
            vége
            amíg n > 1
              n = n / 2
              ha n = 4 akkor tovább
              F1 = n
            vége
            minden i 10-től 2-ig lépés -2
              F{i} = i
            vége
            """, """
            let n = 1
            repeat 5 times
              n = n * 2
              if n > 20 then break
            end
            while n > 1
              n = n / 2
              if n = 4 then continue
              F1 = n
            end
            for i = 10 to 2 step -2
              F{i} = i
            end
            """),
        new("Places", """
            hely cél = F2
            cél = "itt"
            legyen sor = 3
            F{sor} = "harmadik sor"
            {"G"}{sor + 1} = "negyedik sor"
            legyen melyik = LAPNEVE()
            F5 = {melyik}!D2
            """, """
            place target = F2
            target = "here"
            let row = 3
            F{row} = "third row"
            {"G"}{row + 1} = "fourth row"
            let which = SHEETNAME()
            F5 = {which}!D2
            """),
        new("Message", """
            ha DARAB(D:D) = 0 akkor állj "Nincs összeg a D oszlopban."
            üzenet "Összesen: " & SZUM(D:D) & " Ft"
            """, """
            if COUNT(D:D) = 0 then stop "There is no amount in column D."
            message "Total: " & SUM(D:D)
            """),
        new("Copy", """
            másold A1:D5 ide H1
            másold A1:D5 ide H10 csak értéket
            másold D2:D5 ide K11 csak értéket, hozzáadva
            helyezd át H1:K1 ide H8
            F1 = 1
            F2 = 2
            töltsd ki F1:F2 eddig F10
            töröld H2:K5
            töröld a formázást H10:K14
            """, """
            copy A1:D5 to H1
            copy A1:D5 to H10 values only
            copy D2:D5 to K11 values only, added
            move H1:K1 to H8
            F1 = 1
            F2 = 2
            fill F1:F2 to F10
            clear H2:K5
            clear format H10:K14
            """),
        new("Lists", """
            rendezd A1 eszerint "Kategória" és "Összeg" csökkenő
            szűrd A1 ahol "Kategória" = "Rezsi" és "Összeg" >= 1000
            minden látszik
            szűrő ki
            """, """
            sort A1 by "Category" and "Amount" descending
            filter A1 where "Category" = "Bills" and "Amount" >= 1000
            show all
            filter off
            """),
        new("Looks", """
            formázd A1:D1 félkövér, középre, sárga háttér, keret
            formázd D2:D5 jobbra, kék betű, betűméret 12
            számformátum D2:D5 = "pénz"
            oszlopszélesség D = 18
            oszlopszélesség A:C = automatikus
            sormagasság 1 = 30
            """, """
            format A1:D1 bold, center, yellow background, outline
            format D2:D5 right, blue text, size 12
            number format D2:D5 = "money"
            column width D = 18
            column width A:C = automatic
            row height 1 = 30
            """),
        new("Lines", """
            új sor 2
            töröld a sort 2
            új oszlop B
            töröld az oszlopot B
            rejtsd el C:C
            mutasd C:C
            egyesítsd F1:H1
            válaszd szét F1:H1
            rögzítsd A2
            jegyzet A1 = "Mikor fizettem"
            """, """
            new row 2
            delete row 2
            new column B
            delete column B
            hide C:C
            show C:C
            merge F1:H1
            unmerge F1:H1
            freeze A2
            note A1 = "When I paid"
            """),
        new("Sheets", """
            legyen innen = LAPNEVE()
            ha NEM(VANLAP("Összesítő")) akkor új lap "Összesítő"
            lap "Összesítő"
            A1 = SZUM({innen}!D2:D5)
            lapnév "Összesítő" = "Éves"
            lap innen
            rejtsd el a lapot "Éves"
            mutasd a lapot "Éves"
            töröld a lapot "Éves"
            """, """
            let here = SHEETNAME()
            if NOT(HASSHEET("Summary")) then new sheet "Summary"
            sheet "Summary"
            A1 = SUM({here}!D2:D5)
            sheet name "Summary" = "Year"
            sheet here
            hide sheet "Year"
            show sheet "Year"
            delete sheet "Year"
            """),
        new("Play", """
            lejátszd "Felvétel 1"
            """, """
            play "Recording 1"
            """),
    ];
}
