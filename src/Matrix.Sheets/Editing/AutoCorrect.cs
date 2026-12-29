// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Editing;

/// <summary>One word that was put right by itself.</summary>
/// <param name="Start">Where the new one begins in the new text.</param>
/// <param name="From">What was typed.</param>
/// <param name="To">What stands there instead.</param>
public sealed record WordChange(int Start, string From, string To);

/// <summary>A text after its slips were put right.</summary>
public sealed record CorrectedText(string Text, IReadOnlyList<WordChange> Changes);

/// <summary>
/// Puts slips right by itself: words that are nothing but a slip ("hgoy"), and what the user has asked for ("kf" for a whole name). It only touches words made of letters that stand by themselves.
/// Numbers, days, formulas, codes, addresses and words in capitals are none of its business.
/// </summary>
public sealed class AutoCorrect
{
    /// <summary>So long a word may be that the user wants to have replaced.</summary>
    public const int LongestFrom = 40;

    /// <summary>So long what comes in its place.</summary>
    public const int LongestTo = 255;

    private readonly string _language;
    private readonly CultureInfo _culture;
    private readonly IReadOnlyDictionary<string, string> _known;
    private readonly IReadOnlyDictionary<string, string> _own;
    private readonly Func<string, bool> _isLeft;
    private readonly Func<string, bool?> _isRight;

    /// <param name="language">The language of the texts ("hu-HU"); there are lists of slips for Hungarian and English.</param>
    /// <param name="own">What the user wants to have replaced; the words are looked up whatever their capitals are.</param>
    /// <param name="isLeft">The user has taken it back once: it is never put right again.</param>
    /// <param name="isRight">Whether a dictionary knows a word; null when there is none.</param>
    public AutoCorrect(string language, IReadOnlyDictionary<string, string> own, Func<string, bool> isLeft, Func<string, bool?> isRight)
    {
        _culture = CultureOf(language);
        _known = SlipsOf(language);
        (_language, _own, _isLeft, _isRight) = (language, own, isLeft, isRight);
    }

    /// <summary>Two capitals at the beginning (ALma) are put right as well. That takes a dictionary: KJanos may be the name of a user.</summary>
    public bool WithCapitals { get; init; } = true;

    private static CultureInfo CultureOf(string language)
    {
        try
        {
            return CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary>The slips this program knows in a language, with what was meant.</summary>
    public static IReadOnlyDictionary<string, string> SlipsOf(string language) => language.Length < 2 ? None : language[..2].ToLowerInvariant() switch { "hu" => Hungarian, "en" => English, _ => None };

    /// <summary>Whether something can be replaced by something else at all: one word that is not all in capitals, by something with letters that is no formula. Anything else would never be done.</summary>
    public static bool IsPair(string from, string to) =>
        from.Length is >= 2 and <= LongestFrom && from.All(char.IsLetter) && !WordRules.HasUpper(from.AsSpan(1)) && to.Trim() == to && to.Length is > 0 and <= LongestTo && to.All(c => !char.IsControl(c)) && to.Any(char.IsLetter)
        && to[0] is not ('=' or '\'' or '+' or '-' or '@') && !string.Equals(from, to, StringComparison.Ordinal);

    /// <summary>Puts a text right; null when there is nothing to do.</summary>
    /// <param name="text">What was typed.</param>
    /// <param name="before">What stood there before: words out of it were not typed now, and stay.</param>
    public CorrectedText? Of(string text, string before = "")
    {
        List<WordChange>? changes = null;
        System.Text.StringBuilder? made = null;
        HashSet<string>? old = null;
        var done = 0;
        for (var i = 0; i < text.Length;)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }
            var end = i;
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
            {
                end++;
            }
            var (from, to) = WordRules.Core(text, i, end - i);
            i = end;
            if (to - from is < 2 or > LongestFrom || !AreLetters(text.AsSpan(from, to - from)))
            {
                continue;
            }
            var word = text[from..to];
            if (MeantBy(word, () => WordRules.IsName(text, from, to - from, _language)) is not { } meant || _isLeft(word) || (old ??= WordsOf(before)).Contains(word))
            {
                continue;
            }
            made ??= new System.Text.StringBuilder(text.Length + 16);
            made.Append(text, done, from - done);
            (changes ??= []).Add(new WordChange(made.Length, word, meant));
            made.Append(meant);
            done = to;
        }
        return changes is null ? null : new CorrectedText(made!.Append(text, done, text.Length - done).ToString(), changes);
    }

    private static bool AreLetters(ReadOnlySpan<char> word)
    {
        foreach (var c in word)
        {
            if (!char.IsLetter(c))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The words of a text, without any signs.</summary>
    internal static HashSet<string> WordsOf(string text)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < text.Length; i++)
        {
            var from = i;
            while (i < text.Length && char.IsLetter(text[i]))
            {
                i++;
            }
            if (i > from)
            {
                all.Add(text[from..i]);
            }
        }
        return all;
    }

    /// <param name="word">The word.</param>
    /// <param name="isName">It stands where names stand.</param>
    private string? MeantBy(string word, Func<bool> isName)
    {
        if (!WordRules.HasLower(word))
        {
            return null;
        }
        if (WordRules.HasUpper(word.AsSpan(1)))
        {
            // ALma. Any other capital inside a word is there on purpose.
            if (!WithCapitals || word.Length < 4 || !char.IsUpper(word[0]) || !char.IsUpper(word[1]) || WordRules.HasUpper(word.AsSpan(2)) || word[1] == 'B' && word[0] is 'K' or 'M' or 'G' or 'T' or 'X'
                || word[0] is 'O' or 'D' or 'L' && _language.StartsWith("en", StringComparison.OrdinalIgnoreCase) || isName())
            {
                // MBytes, XBox, OBrien, DArcy: right as they are, whatever the dictionary says.
                return null;
            }
            var plain = word[..1] + char.ToLower(word[1], _culture) + word[2..];
            return _isRight(word) == false && _isRight(plain) == true ? plain : null;
        }
        var isCapital = char.IsUpper(word[0]);
        if (!_own.TryGetValue(word, out var meant) && (!_known.TryGetValue(word, out meant) || isCapital && (AlsoNames.Contains(word) || isName()) || _isRight(word) == true))
        {
            return null;
        }
        if (isCapital)
        {
            meant = char.ToUpper(meant[0], _culture) + meant[1..];
        }
        return meant == word ? null : meant;
    }

    // ---- What is known ----

    /// <summary>With a capital these are the names of people, too.</summary>
    private static readonly HashSet<string> AlsoNames = new(StringComparer.OrdinalIgnoreCase) { "erös", "szedra", "teh", "wich", "thier", "freind" };

    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    private static Dictionary<string, string> Read(string list) => list.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);

    // Only what is no word in any other sense either. A slip that could be two words ("bevétle": bevétel, bevétele) is left for the user to decide about, and so is a missing accent: whoever writes
    // without them does so on purpose.
    private static readonly IReadOnlyDictionary<string, string> Hungarian = Read("""
        hgoy=hogy hoyg=hogy vgay=vagy vayg=vagy nagoyn=nagyon naygon=nagyon nagyno=nagyon mindne=minden midnen=minden minedn=minden miniden=minden mindeig=mindig mindgi=mindig
        vlami=valami vlaami=valami valmai=valami vlaaki=valaki akkro=akkor akokr=akkor amkior=amikor azrét=azért vlot=volt lehte=lehet leehet=lehet
        utánna=utána utánnam=utánam muszály=muszáj roszabb=rosszabb rosszab=rosszabb töb=több töbször=többször töbszőr=többször
        kevesseb=kevesebb fontossabb=fontosabb eggyütt=együtt egyűtt=együtt eggyik=egyik eggyéb=egyéb egyébb=egyéb pédlául=például péládul=például hamarossan=hamarosan
        szeretnmé=szeretném szrentém=szeretném kérlke=kérlek kösöznöm=köszönöm köszönm=köszönöm köszőnöm=köszönöm kőszőnőm=köszönöm
        külömben=különben külömböző=különböző külömbség=különbség különbözö=különböző különbőző=különböző kűlön=külön önáló=önálló bövebben=bővebben
        elözö=előző előzö=előző következö=következő idöpont=időpont időpotn=időpont jövö=jövő jővő=jövő elsö=első hütö=hűtő erös=erős fözelék=főzelék felelös=felelős vevö=vevő
        elöre=előre elött=előtt mielött=mielőtt késöbb=később idö=idő valószinű=valószínű valószinüleg=valószínűleg valószínüleg=valószínűleg
        bíztos=biztos bíztosan=biztosan bíztosítás=biztosítás bíztosító=biztosító biztosíás=biztosítás
        összessen=összesen öszesen=összesen öszessen=összesen összesne=összesen öszeg=összeg összge=összeg
        költésg=költség költsgé=költség költésgek=költségek kiadsá=kiadás kidaás=kiadás kiadásko=kiadások bevéetl=bevétel bevétlek=bevételek számlla=számla
        fiztés=fizetés fizeéts=fizetés befizteés=befizetés élelmsizer=élelmiszer élemiszer=élelmiszer ajándkék=ajándék bevásrálás=bevásárlás vásrálás=vásárlás keynér=kenyér
        telefno=telefon telfon=telefon teelfon=telefon üzemnayag=üzemanyag tegnpa=tegnap hlonap=holnap holnpa=holnap holanp=holnap
        hétfö=hétfő hétőf=hétfő szedra=szerda csütörtk=csütörtök csütrötök=csütörtök csütörötk=csütörtök csötörtök=csütörtök pénetk=péntek péntke=péntek
        szomabt=szombat szombta=szombat vasárnpa=vasárnap vasránap=vasárnap
        jaunár=január janaur=január februrár=február feburár=február márcuis=március márcisu=március áprlis=április juniús=június juliús=július
        augsztus=augusztus auguztus=augusztus auguszuts=augusztus szepetmber=szeptember szepmteber=szeptember noevmber=november novmeber=november decmeber=december deecmber=december
        """);

    private static readonly IReadOnlyDictionary<string, string> English = Read("""
        teh=the hte=the adn=and taht=that thsi=this waht=what whcih=which wich=which wiht=with thier=their freind=friend wierd=weird truely=truly untill=until becuase=because beacuse=because
        recieve=receive recieved=received beleive=believe seperate=separate definately=definitely occured=occurred occurence=occurrence acheive=achieve accomodate=accommodate
        accomodation=accommodation begining=beginning buisness=business bussiness=business collegue=colleague comittee=committee enviroment=environment goverment=government
        independant=independent neccessary=necessary necesary=necessary noticable=noticeable posession=possession prefered=preferred reccomend=recommend recomend=recommend refered=referred
        succesful=successful successfull=successful transfered=transferred adress=address amoutn=amount ammount=amount totla=total toatl=total recipt=receipt reciept=receipt invocie=invoice
        insurence=insurance grocieries=groceries tommorow=tomorrow tommorrow=tomorrow tomorow=tomorrow
        wensday=Wednesday wendesday=Wednesday thrusday=Thursday saterday=Saturday tuseday=Tuesday janurary=January febuary=February
        """);
}
