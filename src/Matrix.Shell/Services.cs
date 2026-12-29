// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Matrix.Shell;

/// <summary>The clipboard; tests use one of their own, so the user's is left alone.</summary>
public interface IClipboard
{
    string? GetText();

    /// <summary>A page or a part of one, in the form <see cref="Matrix.Common.Files.ClipboardHtml"/> reads.</summary>
    byte[]? GetHtml();

    /// <summary>A picture as the bytes of an image file: one that was copied, or the only file that was copied when that is a picture.</summary>
    byte[]? GetPicture();

    /// <returns>False when another program does not let go of the clipboard.</returns>
    bool Set(string text, byte[]? html = null);

    /// <inheritdoc cref="Set" />
    bool SetPicture(byte[] png);

    /// <summary>Changes whenever somebody puts something on the clipboard.</summary>
    uint Number { get; }
}

public sealed class WindowsClipboard : IClipboard
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    public uint Number => GetClipboardSequenceNumber();

    public string? GetText() => Get(TextOf);

    public byte[]? GetHtml() => Get(HtmlOf);

    public byte[]? GetPicture() => Get(PictureOf);

    public bool Set(string text, byte[]? html = null) => Put(DataOf(text, html));

    public bool SetPicture(byte[] png) => Put(DataOf(png));

    // ---- What is in the package that lies on the clipboard ----

    public static DataObject DataOf(string text, byte[]? html)
    {
        var data = new DataObject();
        data.SetText(text);
        if (html is not null)
        {
            // As a stream it goes over as it is; as a string its letters would be written out once more.
            data.SetData(DataFormats.Html, new MemoryStream(html));
        }
        return data;
    }

    public static DataObject DataOf(byte[] png)
    {
        var data = new DataObject();
        data.SetData("PNG", new MemoryStream(png));
        data.SetImage(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
        return data;
    }

    public static string? TextOf(IDataObject data) => data.GetData(DataFormats.UnicodeText, true) as string;

    public static byte[]? HtmlOf(IDataObject data) => data.GetData(DataFormats.Html) switch
    {
        string s => Encoding.UTF8.GetBytes(s),
        MemoryStream m => m.ToArray(),
        _ => null,
    };

    public static byte[]? PictureOf(IDataObject data)
    {
        if (data.GetData("PNG") is MemoryStream { Length: > 0 } png)
        {
            return png.ToArray();
        }
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files)
        {
            return PictureFile.HasEnding(files[0]) && new FileInfo(files[0]) is { Exists: true, Length: < PictureFile.MaxLength } ? File.ReadAllBytes(files[0]) : null;
        }
        if (!data.GetDataPresent(DataFormats.Bitmap) || data.GetData(DataFormats.Bitmap, true) is not BitmapSource image)
        {
            return null;
        }
        // The fourth channel of such pictures is often nonsense: taken seriously, the picture would be invisible.
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0)));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }

    private static T? Get<T>(Func<IDataObject, T?> read)
        where T : class
    {
        for (var i = 0; ; i++)
        {
            try
            {
                return Clipboard.GetDataObject() is { } data ? read(data) : null;
            }
            catch (COMException) when (i < 5)
            {
                // Another program is using it at this moment.
                Thread.Sleep(40);
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or NotSupportedException or OutOfMemoryException or ArgumentException)
            {
                // What another program has put there may be damaged or too large.
                return null;
            }
        }
    }

    private static bool Put(DataObject data)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (ExternalException)
            {
                if (i >= 5)
                {
                    return false;
                }
                Thread.Sleep(40);
            }
        }
    }
}

public sealed class TestClipboard : IClipboard
{
    private string? _text;
    private byte[]? _html;
    private byte[]? _picture;

    /// <summary>As if another program were holding it.</summary>
    public bool IsHeld { get; set; }

    public uint Number { get; private set; }

    public string? GetText() => _text;

    public byte[]? GetHtml() => _html;

    public byte[]? GetPicture() => _picture;

    public bool Set(string text, byte[]? html = null) => Put(text, html, null);

    public bool SetPicture(byte[] png) => Put(null, null, png);

    private bool Put(string? text, byte[]? html, byte[]? picture)
    {
        if (IsHeld)
        {
            return false;
        }
        (_text, _html, _picture) = (text, html, picture);
        Number++;
        return true;
    }
}

/// <summary>Opens an address in the browser or the mail program; tests only note it down.</summary>
public interface IOpener
{
    /// <returns>False when Windows could not open it.</returns>
    bool Open(string address);

    /// <summary>Opens a PDF the program has just made, in whatever program shows such files.</summary>
    /// <returns>False when Windows could not open it.</returns>
    bool OpenPdf(string path);

    /// <summary>Shows a file in its folder.</summary>
    void ShowInFolder(string path);

    /// <summary>Shows the page of Windows' settings with the languages. It is only shown: what is done there the user does.</summary>
    void OpenLanguageSettings();
}

public sealed class WindowsOpener : IOpener
{
    public bool Open(string address)
    {
        // Who calls this has looked at the address already. It is looked at once more here, because Windows would start
        // a program just as readily.
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto"))
        {
            return false;
        }
        return Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    // Nothing but a PDF: Windows would start a program just as readily.
    public bool OpenPdf(string path) => string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && Start(new ProcessStartInfo(Path.GetFullPath(path)) { UseShellExecute = true });

    public void ShowInFolder(string path) => Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{Path.GetFullPath(path)}\""));

    public void OpenLanguageSettings() => Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });

    private static bool Start(ProcessStartInfo what)
    {
        try
        {
            using var process = Process.Start(what);
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

public sealed class TestOpener : IOpener
{
    public List<string> Opened { get; } = [];

    public bool Open(string address)
    {
        Opened.Add(address);
        return true;
    }

    public bool OpenPdf(string path) => Open(path);

    public void ShowInFolder(string path) => Open("folder: " + path);

    public void OpenLanguageSettings() => Open("settings: languages");
}

/// <summary>Asks for a file; tests answer by themselves.</summary>
public interface IFilePicker
{
    string? Open(string filter, string? folder);

    string? Save(string filter, int filterIndex, string folder, string name);
}

public sealed class WindowsFilePicker : IFilePicker
{
    public string? Open(string filter, string? folder)
    {
        var d = new OpenFileDialog { Filter = filter, InitialDirectory = folder ?? "" };
        return d.ShowDialog(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)) == true ? d.FileName : null;
    }

    public string? Save(string filter, int filterIndex, string folder, string name)
    {
        var d = new SaveFileDialog { Filter = filter, FilterIndex = filterIndex, InitialDirectory = folder, FileName = name, AddExtension = true, OverwritePrompt = true };
        return d.ShowDialog(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)) == true ? d.FileName : null;
    }
}

public sealed class TestFilePicker : IFilePicker
{
    public Queue<string?> Answers { get; } = new();

    /// <summary>The name that was offered for saving last.</summary>
    public string? Offered { get; private set; }

    /// <summary>The folder in which the last window for opening began.</summary>
    public string? Began { get; private set; }

    public string? Open(string filter, string? folder)
    {
        Began = folder;
        return Answers.Count > 0 ? Answers.Dequeue() : null;
    }

    public string? Save(string filter, int filterIndex, string folder, string name)
    {
        Offered = name;
        return Answers.Count > 0 ? Answers.Dequeue() : null;
    }
}
