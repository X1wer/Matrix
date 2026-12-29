// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Run;

/// <summary>What a macro cannot know from its workbook alone.</summary>
public sealed record VbaAround
{
    /// <summary>The name of the file, without the folders it is in; null when it is not to be told. Without it a macro cannot ask for other workbooks either.</summary>
    public string? Name { get; init; }

    /// <summary>For a procedure that starts because cells were changed: which ones.</summary>
    public (Model.Sheet Sheet, IReadOnlyList<Model.Area> Areas)? Changed { get; init; }

    /// <summary>What the variables of the modules still hold; null when every run begins with nothing.</summary>
    public VbaMemory? Memory { get; init; }

    /// <summary>"Application.EnableEvents" as the macro before has left it.</summary>
    public bool EventsAreOn { get; init; } = true;
}
