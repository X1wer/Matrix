// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Common.Files;
using Matrix.Sheets.Files;
using Matrix.Sheets.Files.Foreign;
using Matrix.Sheets.Model;
using Matrix.Sheets.Templates;
using Matrix.Sheets.Vba;

namespace Matrix.Sheets.UI;

/// <summary>What the spreadsheet module remembers.</summary>
public sealed class SheetsSettings
{
    /// <summary>The buttons above the sheet are unfolded.</summary>
    public bool RibbonOpen { get; set; } = true;

    /// <summary>
    /// The contents (<see cref="Macros.Recording.Digest"/>) of the recordings made at this computer or agreed to by the user,
    /// the latest ones last. All others are only played after a question.
    /// </summary>
    public List<string> KnownRecordings { get; set; } = [];

    /// <summary>The orders of words the user has made for sorting, the latest one last; a word in a line.</summary>
    public List<string> SortOrders { get; set; } = [];

    /// <summary>The lists of words the user has made for filling; a word in a line.</summary>
    public List<string> FillLists { get; set; } = [];

    /// <summary>Words the user has said are right, whatever the dictionary says.</summary>
    public List<string> KnownWords { get; set; } = [];
}

/// <summary>A workbook made of a text file or a web page, which could be read in another way, too.</summary>
internal sealed record LoadedText(Workbook Book, TextImport Import);

/// <summary>A workbook made of a template, with the name to save it under.</summary>
internal sealed record LoadedTemplate(Workbook Book, string Name);

/// <summary>The spreadsheet, as the common window sees it.</summary>
public sealed class SheetsModule : IDocumentModule
{
    private static readonly string[] TextFiles = [".csv", ".tsv", ".txt"];

    private ShellHost? _host;

    public string Id => "sheets";

    public string Glyph => char.ConvertFromUtf32(0xE80A);

    public string NewKey => "Doc_NewButton";

    public IReadOnlyList<string> Extensions { get; } = [".xlsx", ".xlsm", ".xltx", ".xltm", ".csv", ".tsv", ".txt", ".xls", ".xlt", ".xlsb", ".ods", ".ots", ".fods", ".htm", ".html", ".mht", ".mhtml", ".xml"];

    public IReadOnlyList<FileType> SaveTypes { get; } = [new(".xlsx", "File_Xlsx", true), new(".xlsm", "File_Xlsm", true), new(".csv", "File_Csv"), new(".tsv", "File_Tsv"), new(".xltx", "File_Xltx", true), new(".xltm", "File_Xltm", true)];

    public static bool IsText(string path) => TextFiles.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The fonts of this computer.</summary>
    public static IReadOnlyList<string> Fonts => field ??= [.. System.Windows.Media.Fonts.SystemFontFamilies.Select(NameOf).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)];

    private static string NameOf(FontFamily f) => f.FamilyNames.TryGetValue(System.Windows.Markup.XmlLanguage.GetLanguage("en-us"), out var n) ? n : f.Source;

    public SheetsSettings Settings => field ??= (_host ?? ShellHost.Current)?.Settings.Module<SheetsSettings>(Id) ?? new SheetsSettings();

    public void ChangeSettings(Action<SheetsSettings> change)
    {
        change(Settings);
        (_host ?? ShellHost.Current)?.Settings.UpdateModule(Id, Settings);
    }

    private const int MostKnown = 500;

    /// <summary>The recording may be played without a question.</summary>
    public bool Trusts(string digest) => Settings.KnownRecordings.Contains(digest);

    /// <summary>The user has made or agreed to a recording or a macro with this content.</summary>
    /// <param name="digest">What it is known by.</param>
    /// <param name="insteadOf">What it was like before, when nobody can come back to that.</param>
    public void Trust(string digest, string? insteadOf = null)
    {
        if (!Trusts(digest) || insteadOf is not null)
        {
            ChangeSettings(s =>
            {
                s.KnownRecordings.RemoveAll(d => d == digest || d == insteadOf);
                s.KnownRecordings.Add(digest);
                s.KnownRecordings.RemoveRange(0, Math.Max(0, s.KnownRecordings.Count - MostKnown));
            });
        }
    }

    /// <summary>The user no longer agrees: it is asked again before it runs.</summary>
    public void Distrust(string digest)
    {
        if (Trusts(digest))
        {
            ChangeSettings(s => s.KnownRecordings.RemoveAll(d => d == digest));
        }
    }

    public object Load(string path, byte[] content)
    {
        // By what is in it: an old workbook may be called .xlsx, and what a bank calls .xls may be a web page or a text.
        var (book, import) = ForeignFile.Open(content, Loc.Instance.Texts.Culture, SheetNameFor(path), IsText(path));
        if (import is not null)
        {
            return new LoadedText(book, import);
        }
        // Looked through here already, where nobody waits for it: the notice about the file tells of them.
        VbaReport.Of(book);
        _ = book.Calculator.CountOfUncalculated;
        return book;
    }

    public IReadOnlyList<DocumentTemplate> Templates { get; } = [.. Template.All.Select(t => new DocumentTemplate(t.Id,
        char.ConvertFromUtf32(t.Id switch { "budget" => 0xE825, "journal" => 0xE82D, "bills" => 0xE787, "inventory" => 0xE7B8, "addresses" => 0xE779, _ => 0xE80A }), "Template_" + t.Id, $"Template_{t.Id}_Text"))];

    public object LoadTemplate(DocumentTemplate template) =>
        new LoadedTemplate(Template.All.First(t => t.Id == template.Id).Make(Loc.Instance.Texts.Culture, DateTime.Now), Loc.Get(template.NameKey));

    /// <summary>The sheet of a text file is called like the file, as far as sheets may be called so.</summary>
    internal static string SheetNameFor(string path)
    {
        var name = new string([.. Path.GetFileNameWithoutExtension(path).Where(c => !@"\/?*[]:".Contains(c))]).Trim('\'', ' ');
        name = name.Length > 31 ? name[..31].TrimEnd('\'', ' ') : name;
        return name.Length == 0 ? "1" : name;
    }

    public IDocument Create(ShellViewModel shell, object? loaded, string? path)
    {
        _host = shell.Host;
        return loaded switch
        {
            LoadedText text => new WorkbookViewModel(shell, this, text.Book, path) { Text = text.Import },
            LoadedTemplate template => new WorkbookViewModel(shell, this, template.Book, path) { Name = template.Name },
            _ => new WorkbookViewModel(shell, this, loaded as Workbook ?? Workbook.Create(Loc.Instance.Texts.Culture, Loc.Get("Doc_FirstSheet")), path),
        };
    }

    public FrameworkElement? SettingsView(ShellHost host) => null;
}
