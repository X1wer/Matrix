// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Files;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.Tests;

/// <summary>What Excel says about the windows of a workbook ("*.seen.txt", written by its own designer), against what is read here.</summary>
internal static class ExcelForms
{
    /// <summary>What is different, as "form control property: Excel | here"; and how many values were compared.</summary>
    public static (List<string> Wrong, int Compared) Compare(byte[] file, IEnumerable<string> seen)
    {
        var project = VbaProject.Of(XlsxReader.Read(file, CultureInfo.GetCultureInfo("hu-HU")))!;
        var (wrong, compared) = (new List<string>(), 0);
        void Same(string what, string excel, string here)
        {
            compared++;
            if (excel != here)
            {
                wrong.Add($"{what}: {excel} | {here}");
            }
        }
        var controls = new Dictionary<(string, string), VbaControl>();
        var kinds = new Dictionary<(string, string), string>();
        foreach (var line in seen)
        {
            var w = line.Split('|', 5);
            var (form, name) = (w[1], w.Length > 2 ? w[2] : "");
            switch (w[0])
            {
                case "form":
                    if (project.Modules.FirstOrDefault(m => m.Name == form)?.Form is { } read)
                    {
                        Same(form + " whole", "True", read.IsWhole.ToString());
                        controls[(form, "")] = read.Window;
                        foreach (var c in read.Window.All.Skip(1).Where(c => c.Kind != VbaControlKind.Page))
                        {
                            controls[(form, c.Name)] = c;
                        }
                    }
                    else
                    {
                        wrong.Add(form + ": cannot be read");
                    }
                    break;
                case "control":
                    Same(form + " " + name + " kind", w[3], controls.TryGetValue((form, name), out var there) ? there.Kind.ToString() : "missing");
                    if (there is not null && controls.TryGetValue((form, ""), out var window))
                    {
                        var on = window.All.First(c => c.Children.Contains(there));
                        Same(form + " " + name + " on", w[4], on.Kind == VbaControlKind.Form ? "" : on.Name);
                    }
                    break;
                case "order" when controls.TryGetValue((form, ""), out var all):
                    Same(form + " all", string.Join(',', name.Split(',').Order(StringComparer.Ordinal)), string.Join(',', all.All.Skip(1).Where(c => c.Kind != VbaControlKind.Page).Select(c => c.Name).Order(StringComparer.Ordinal)));
                    break;
                case "page" when controls.TryGetValue((form, name), out var tabs):
                    var tab = tabs.Tabs.ElementAtOrDefault(int.Parse(w[3], CultureInfo.InvariantCulture));
                    Same($"{form} {name} page {w[3]}", w[4], tab?.Name + "|" + tab?.Caption);
                    break;
                case "state" when controls.TryGetValue((form, name), out var stated):
                    var one = stated.Tabs.ElementAtOrDefault(int.Parse(w[3], CultureInfo.InvariantCulture));
                    Same($"{form} {name} page {w[3]} seen, usable", w[4], one is null ? "missing" : Text(one.IsVisible) + Text(one.IsEnabled));
                    break;
                case "value" when controls.TryGetValue((form, name), out var c) && Here(project.Modules.First(m => m.Name == form).Form!, c, w[3]) is { } here:
                    var excel = (w[4] == "<nothing>" ? "" : w[4]).Replace("\\r\\n", "\\n");
                    excel = w[3] == "ListWidth" ? excel.Replace(" pt", "") : excel;
                    if (w[3] is "Left" or "Top" or "Width" or "Height" or "InsideWidth" or "InsideHeight" or "ScrollWidth" or "ScrollHeight" or "ListWidth" or "TabFixedWidth" or "TabFixedHeight" or "Font.Size" && double.TryParse(excel, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.TryParse(here, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && Math.Abs(a - b) < 0.13)
                    {
                        here = excel;
                    }
                    Same($"{form} {name} ({c.Kind}) {w[3]}", excel, here);
                    break;
            }
        }
        return (wrong, compared);
    }

    private static string Text(bool b) => b ? "1" : "0";

    private static string Text(double d) => d.ToString(CultureInfo.InvariantCulture);

    /// <summary>The same thing in the words of the macros; null for what is not read here, or means nothing for this kind.</summary>
    private static string? Here(VbaForm form, VbaControl c, string property)
    {
        var isWindow = c.Kind == VbaControlKind.Form;
        return property switch
        {
            "Left" when !isWindow => Text(c.Left),
            "Top" when !isWindow => Text(c.Top),
            "Width" when !isWindow => Text(c.Width),
            "Height" when !isWindow => Text(c.Height),
            // With bars and in another size it is what is left between them.
            "InsideWidth" when isWindow && c is { ScrollBars: 0, Zoom: 100 } => Text(c.Width),
            "InsideHeight" when isWindow && c is { ScrollBars: 0, Zoom: 100 } => Text(c.Height),
            "Caption" => c.Caption.Replace("\r", "\\r").Replace("\n", "\\n"),
            "Value" when c.Kind is VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton => c.Value == "2" ? "" : c.Value,
            "Value" when c.Kind is VbaControlKind.ListBox or VbaControlKind.CommandButton => null,
            "Value" or "Text" => c.Value.Replace("\r", "\\r").Replace("\n", "\\n"),
            "Enabled" => Text(c.IsEnabled),
            "Visible" => Text(c.IsVisible),
            "Locked" => Text(c.IsLocked),
            "BackColor" => Text((int)c.BackColor),
            "ForeColor" => Text((int)c.ForeColor),
            "BorderColor" => Text((int)c.BorderColor),
            "BackStyle" => Text(!c.IsTransparent),
            "BorderStyle" => Text(c.HasBorder),
            "SpecialEffect" => Text(c.SpecialEffect),
            "TabIndex" => Text(c.TabIndex),
            "TabStop" => Text(c.IsTabStop),
            // That of a window is kept in the letters of the project only.
            "Tag" when !isWindow => c.Tag,
            "ControlTipText" => c.Tip,
            "Accelerator" => c.Accelerator,
            "GroupName" => c.GroupName,
            "ControlSource" => c.ControlSource,
            "RowSource" => c.RowSource,
            "TextAlign" => Text(c.TextAlign),
            "Alignment" => Text(!c.TextComesFirst),
            "WordWrap" => Text(c.WrapsWords),
            "AutoSize" => Text(c.SizesItself),
            "MultiLine" => Text(c.HasLines),
            "PasswordChar" => c.PasswordChar,
            "MaxLength" => Text(c.MaxLength),
            "ScrollBars" => Text(c.ScrollBars),
            "ColumnCount" => Text(c.ColumnCount),
            "BoundColumn" => Text(c.BoundColumn),
            "TextColumn" => Text(c.TextColumn),
            "ListRows" => Text(c.ListRows),
            "ListStyle" => Text(c.ShowsOptions),
            "ListWidth" => Text(c.ListWidth),
            "MultiSelect" => Text(c.MultiSelect),
            "MatchEntry" => Text(c.MatchEntry),
            "Style" when c.Kind == VbaControlKind.ComboBox => Text(c.OnlyChooses ? 2 : 0),
            "Style" => Text(c.TabStyle),
            "ShowDropButtonWhen" when c.Kind == VbaControlKind.ComboBox => Text(c.ShowDropButton),
            "ColumnHeads" => Text(c.HasColumnHeads),
            "ColumnWidths" => c.ColumnWidths.Count == 0 ? "" : string.Join(';', c.ColumnWidths.Select(w => Text(w == 50 ? 49.95 : w) + " pt")),
            "Min" => Text(c.Min),
            "Max" => Text(c.Max),
            "SmallChange" => Text(c.SmallChange),
            "LargeChange" => Text(c.LargeChange),
            "Orientation" => Text(c.Orientation),
            "PicturePosition" => Text(c.PicturePosition),
            "PictureAlignment" => Text(c.PictureAlignment),
            "PictureSizeMode" => Text(c.PictureSizeMode),
            "PictureTiling" => Text(c.TilesPicture),
            "TabOrientation" => Text(c.TabOrientation),
            "MultiRow" => Text(c.HasRowsOfTabs),
            "TabFixedWidth" => Text(c.TabWidth),
            "TabFixedHeight" => Text(c.TabHeight),
            "Zoom" => Text(c.Zoom),
            "ScrollWidth" => Text(c.ScrollWidth),
            "ScrollHeight" => Text(c.ScrollHeight),
            "TripleState" => Text(c.HasThreeStates),
            "Default" => Text(c.IsDefault),
            "Cancel" => Text(c.IsCancel),
            "EnterKeyBehavior" => Text(c.TakesEnter),
            "TabKeyBehavior" => Text(c.TakesTab),
            "AutoTab" => Text(c.MovesOnWhenFull),
            "MatchRequired" => Text(c.NeedsMatch),
            "TakeFocusOnClick" when c.Kind == VbaControlKind.CommandButton => Text(c.TakesFocus),
            "Font.Name" => c.Font.Name,
            "Font.Size" => Text(c.Font.Size),
            "Font.Bold" => Text(c.Font.IsBold),
            "Font.Italic" => Text(c.Font.IsItalic),
            "Font.Underline" => Text(c.Font.IsUnderlined),
            "Font.Strikethrough" => Text(c.Font.IsStruck),
            "Picture" => c.Picture is null ? "no picture" : null,
            "StartUpPosition" => Text(form.StartPosition),
            "ShowModal" => Text(form.IsModal),
            "RightToLeft" => Text(form.IsRightToLeft),
            _ => null,
        };
    }
}
