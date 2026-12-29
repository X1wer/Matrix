// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Recording what the user does, playing it again, and buttons on the sheet that do so.</summary>
public sealed partial class WorkbookViewModel
{
    private Recorder? _recorder;
    private bool _isPlaying;
    private bool _changedMeanwhile;

    public ICommand RecordCommand { get; private set; } = null!;

    public ICommand StopRecordingCommand { get; private set; } = null!;

    public ICommand DropRecordingCommand { get; private set; } = null!;

    public ICommand RecordingsCommand { get; private set; } = null!;

    /// <summary>Plays the <see cref="StoredRecording"/> it is given.</summary>
    public ICommand PlayCommand { get; private set; } = null!;

    /// <summary>Lays a button for the <see cref="StoredRecording"/> it is given on the sheet.</summary>
    public ICommand LayButtonCommand { get; private set; } = null!;

    /// <summary>Does what the chosen button on the sheet is for. With "once" it is not chosen any more: the next click presses it instead of moving it.</summary>
    public ICommand PressButtonCommand { get; private set; } = null!;

    /// <summary>Shows the steps the chosen button plays.</summary>
    public ICommand ButtonStepsCommand { get; private set; } = null!;

    private void MakeMacroCommands()
    {
        MakeWrittenCommands();
        RecordCommand = new RelayCommand(StartRecording, () => IsWorksheet && !IsRecording);
        StopRecordingCommand = new RelayCommand(() => StopRecording(), () => IsRecording);
        DropRecordingCommand = new AsyncCommand(DropRecordingAsync, () => IsRecording);
        RecordingsCommand = new RelayCommand(() => Open(new RecordingsPanel(this)));
        PlayCommand = new AsyncCommand(r => PlayAsync(((StoredRecording)r!).Id), _ => !IsRecording);
        LayButtonCommand = new RelayCommand(r => LayButton((StoredRecording)r!), _ => IsWorksheet && !IsRecording);
        PressButtonCommand = new AsyncCommand(how =>
        {
            var button = ChosenPicture!;
            if (how is "once")
            {
                ChoosePicture(null);
            }
            return PressButtonAsync(button);
        }, _ => ChosenPicture is { IsButton: true });
        ButtonStepsCommand = new RelayCommand(() =>
        {
            if (ChosenPicture is { Drawing.Button: { } own })
            {
                OpenStored(own.Id);
            }
            else if (VbaOf(ChosenPicture) is var (module, procedure))
            {
                ShowVba(module.Name, procedure.Line);
            }
        }, () => ChosenPicture?.Drawing.Button is { } b ? Book.Recordings.Any(r => r.Id == b.Id) : VbaOf(ChosenPicture) is not null);
    }

    // ---- Recording ----

    public bool IsRecording => _recorder is not null;

    /// <summary>Said above the sheet while everything is being recorded.</summary>
    public string? RecordText => _recorder is { } r ? Loc.F("Record_Running", r.Count) : null;

    /// <summary>What was recorded last.</summary>
    public string? RecordLast => _recorder is { } r ? r.Steps is [.., var last] ? StepText.What(last) : Loc.Get("Record_Begin") : null;

    private void StartRecording()
    {
        if (IsRecording || !FinishTyping() || !IsSettled(StartRecording))
        {
            return;
        }
        if (Book.Recordings.Count >= RecordingStore.Most)
        {
            Shell.ShowToast(Loc.F("Record_TooMany", RecordingStore.Most));
            return;
        }
        _recorder = new Recorder(Editor, _sheet, Place.Active);
        _recorder.Changed += TellRecording;
        // After what the edit itself says: that this is missing in the recording matters more.
        _recorder.Missed += what => OnScreen(() => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (IsRecording)
            {
                Shell.ShowToast(what == "recorder.full" ? Loc.F("Record_Full", Recording.MaxSteps) : Loc.F("Record_Missed", Loc.Get(what)));
            }
        }, DispatcherPriority.Background));
        TellRecording();
        if (AreStartsOn && SelfStarts?.HearsChanges == true)
        {
            Shell.ShowToast(Loc.Get("VbaSelf_Recording"));
        }
    }

    private void TellRecording()
    {
        if (ShellViewModel.IsAside)
        {
            OnScreen(TellRecording);
            return;
        }
        Raise(nameof(IsRecording));
        Raise(nameof(RecordText));
        Raise(nameof(RecordLast));
    }

    private void EndRecording()
    {
        _recorder?.Dispose();
        _recorder = null;
        TellRecording();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Ends the recording and keeps it in the workbook; null when there is nothing to keep.</summary>
    /// <param name="show">Its steps are shown beside the sheet.</param>
    private string? StopRecording(bool show = true)
    {
        if (_recorder is not { } recorder || !FinishTyping())
        {
            return null;
        }
        var recording = recorder.ToRecording(FreeName("Record_Name"));
        EndRecording();
        if (recording is null || recording.Steps.All(s => s is SkippedStep))
        {
            Shell.ShowToast(Loc.Get(recording is null ? "Record_Nothing" : "Record_OnlySkipped"));
            return null;
        }
        // What was done at this computer just now is known: nobody has to be asked about it.
        SheetsModule.Trust(recording.Digest);
        if (!Do(() => Editor.KeepRecording(recording, _sheet)))
        {
            return null;
        }
        if (show)
        {
            Open(new RecordingPanel(this, recording.Id));
            Shell.ShowToast(Loc.F("Record_Done", recording.Name));
        }
        return recording.Id;
    }

    private async Task DropRecordingAsync()
    {
        if (_recorder is not { } recorder || Shell.HasDialog || !FinishTyping()
            || recorder.Count > 0 && await Shell.AskAsync(Loc.Get("Record_DropTitle"), Loc.F("Record_DropText", recorder.Count), [Loc.Get("Record_DropGo")], Loc.Get("Record_DropBack")) != 0)
        {
            return;
        }
        EndRecording();
        Shell.ShowToast(Loc.Get("Record_Dropped"));
    }

    /// <summary>The first name of this kind that no recording and no macro has.</summary>
    internal string FreeName(string key)
    {
        for (var n = 1; ; n++)
        {
            var name = Loc.F(key, n);
            if (!Book.Recordings.Any(r => string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                return name;
            }
        }
    }

    public void Closing()
    {
        if (IsRecording)
        {
            // It would be lost: kept, it is among what the user is asked about.
            _endedByClosing = StopRecording(show: false);
        }
    }

    private string? _endedByClosing;

    public void NotClosed()
    {
        if (_endedByClosing is { } id && Book.Recordings.FirstOrDefault(r => r.Id == id) is { } kept)
        {
            Shell.ShowToast(Loc.F("Record_ClosedKept", kept.Name));
        }
        _endedByClosing = null;
    }

    /// <summary>What takes back the macro or recording that is running, or waits for an answer; null when there is none.</summary>
    private Action? _interrupt;

    public void Interrupt() => _interrupt?.Invoke();

    /// <summary>
    /// Asks before something of somebody else's making runs for the first time. The keyboard starts on looking at it (or on
    /// leaving it): one key too many must not be an agreement.
    /// </summary>
    private async Task<int> ConsentAsync(string title, string text, bool canLook, string look) =>
        (await Shell.AskAsync(new DialogQuestion(title, text, canLook ? [Loc.Get("Play_AskGo"), Loc.Get(look)] : [Loc.Get("Play_AskGo")], Loc.Get("Common_Cancel"), null) { Usual = canLook ? 1 : -1 })).Answer;

    /// <summary>A recording with other steps. If the one before was known here, this is the user's own work and is known as well.</summary>
    internal bool ChangeRecording(Recording before, Recording after)
    {
        try
        {
            if (after.Steps.Count > 0 && SheetsModule.Trusts(before.Digest))
            {
                SheetsModule.Trust(after.Digest);
            }
            Editor.KeepRecording(after, _sheet);
            return true;
        }
        catch (EditRefusedException e)
        {
            Refuse(e);
            return false;
        }
    }

    internal bool DeleteRecording(string id)
    {
        var isMacro = Book.Recordings.FirstOrDefault(r => r.Id == id) is { Macro: not null };
        if (!Do(() => Editor.DeleteRecording(id, _sheet)))
        {
            return false;
        }
        Shell.ShowToast(Loc.Get(isMacro ? "Macro_Deleted" : "Record_Deleted"));
        return true;
    }

    // ---- Playing ----

    /// <summary>What the steps have to know of the screen.</summary>
    private sealed class ScreenLayout(Func<TextMaker> texts) : ILayout
    {
        public (double X, double Y) SizeOf(Sheet sheet, Drawing drawing) => new DrawingRoom(new Metrics(sheet, 1, 1, texts())).RectOf(drawing) is var r ? (r.Width * 9525, r.Height * 9525) : default;

        public IReadOnlyList<Shapes.ShapeBox> BoxesOf(Sheet sheet, IReadOnlyList<Drawing> drawings) => new Metrics(sheet, 1, 1, texts()) is var m ? PlainLayout.BoxesOf(drawings, m.ColWidth, m.RowHeight) : [];

        public IReadOnlyList<DrawingPlace> PlacesOf(Sheet sheet, IReadOnlyList<Shapes.ShapeBox> boxes) => new Metrics(sheet, 1, 1, texts()) is var m ? PlainLayout.PlacesOf(boxes, m.ColWidth, m.RowHeight) : [];

        public IReadOnlyList<double> HeightsOf(Sheet sheet, IReadOnlyList<int> rows) => new Metrics(sheet, 1, 1, texts()) is var m ? [.. rows.Select(r => m.RowHeight(r) * 9525)] : [];

        public double? BestWidth(Sheet sheet, int col) => new Metrics(sheet, 1, 1, texts()).BestWidth(col, 0, sheet.UsedArea.Row2);

        public (double X, double Y) CornerOf(Sheet sheet, int row, int col) => new DrawingRoom(new Metrics(sheet, 1, 1, texts())).At(row, col) is var p ? (p.X * 9525, p.Y * 9525) : default;

        // What is turned may look out of the sheet at its beginning: it stays there.
        public DrawingPlace PlaceOf(Sheet sheet, (double X, double Y) corner, (double X, double Y) size) => PlacesOf(sheet, [new Shapes.ShapeBox(corner.X, corner.Y, size.X, size.Y)])[0];

        public DrawingPlace Place(Sheet sheet, DrawingPlace place)
        {
            var (x, y) = CornerOf(sheet, place.From.Row, place.From.Col);
            return PlaceOf(sheet, (x + place.FromOffset.X, y + place.FromOffset.Y), place.Size);
        }
    }

    /// <summary>
    /// Plays a recording. One that was not made at this computer, or was changed somewhere else, is only played after the
    /// user has agreed; from then on it is known, as long as nothing in it changes.
    /// </summary>
    public async Task PlayAsync(string id)
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || !FinishTyping())
        {
            return;
        }
        if (IsRecording)
        {
            Shell.ShowToast(Loc.Get("Play_WhileRecording"));
            return;
        }
        if (IsOnlyForOne())
        {
            return;
        }
        if (Book.Recordings.FirstOrDefault(r => r.Id == id) is not { } stored)
        {
            await Shell.TellAsync(Loc.Get("Play_GoneTitle"), Loc.Get("Play_GoneText"));
            return;
        }
        if (stored.Macro is not null)
        {
            ForgetTrial();
            await RunMacroAsync(stored, null);
            return;
        }
        if (stored.Recording is not { } recording)
        {
            await Shell.TellAsync(Loc.Get("Play_UnknownTitle"), Loc.F("Play_UnknownText", stored.Name));
            return;
        }
        if (!SheetsModule.Trusts(recording.Digest))
        {
            switch (await ConsentAsync(Loc.Get("Play_AskTitle"), Loc.F("Play_AskText", stored.Name, recording.Steps.Count), true, "Play_AskLook"))
            {
                case 0:
                    SheetsModule.Trust(recording.Digest);
                    break;
                case 1:
                    Open(new RecordingPanel(this, id));
                    return;
                default:
                    return;
            }
        }
        await PlayAsync(recording);
    }

    private async Task PlayAsync(Recording recording)
    {
        Player player;
        try
        {
            player = new Player(Editor, recording, _sheet, Place.Active, Editor.Layout);
        }
        catch (EditRefusedException e)
        {
            Refuse(e);
            return;
        }
        PlayStoppedException? failed = null;
        bool finished = false, changed = false;
        var cursor = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.AppStarting;
        _isPlaying = true;
        _interrupt = player.Cancel;
        try
        {
            finished = await InPiecesAsync(player.Next, () => Loc.F("Play_Busy", recording.Name, player.Done, player.Count));
            changed = finished && player.Finish();
        }
        catch (PlayStoppedException e)
        {
            failed = e;
        }
        finally
        {
            // Nothing happens here when it has been finished.
            player.Cancel();
            _isPlaying = false;
            _interrupt = null;
            Mouse.OverrideCursor = cursor;
            CatchUp();
        }
        if (failed is not null)
        {
            await TellFailedAsync(recording, failed);
            return;
        }
        if (!finished)
        {
            Shell.ShowToast(Loc.Get("Play_Stopped"));
            return;
        }
        if (player.LastSheet is { State: SheetState.Visible } last)
        {
            Show(last);
        }
        if (changed)
        {
            GrowColumns([.. player.Touched.Where(t => t.Sheet == _sheet).Select(t => t.Area)]);
            MakeWay(Editor.TakeStood());
        }
        var done = Loc.F(changed ? "Play_Done" : "Play_Nothing", recording.Name, recording.Steps.Count(s => s is not SkippedStep));
        Shell.ShowToast(changed && player.Overwritten > 0 ? done + " " + Loc.F("Play_Overwritten", player.Overwritten) + " " + Loc.Get("Play_Undo") : changed ? done + " " + Loc.Get("Play_Undo") : done);
    }

    /// <summary>What has changed while the steps were done one after the other is shown now, once for all of them.</summary>
    private void CatchUp()
    {
        if (_changedMeanwhile)
        {
            _changedMeanwhile = false;
            ShowChanges();
        }
    }

    private async Task TellFailedAsync(Recording recording, PlayStoppedException failed)
    {
        var step = recording.Steps[failed.Index];
        var text = Loc.F("Play_FailedText", failed.Index + 1, StepText.What(step), StepText.Where(recording, step, Book), Reason(failed.InnerException!));
        if (await Shell.AskAsync(Loc.Get("Play_FailedTitle"), text, [Loc.Get("Play_AskLook")], Loc.Get("Common_Ok")) == 0)
        {
            Open(new RecordingPanel(this, recording.Id, failed.Index));
        }
    }

    private string Reason(Exception e)
    {
        switch (e)
        {
            case EditRefusedException refused:
                return Loc.F(refused.Key, refused.Args);
            case FormulaException wrong:
                return Explain(wrong);
            case PlayStoppedException { InnerException: { } why }:
                return Reason(why);
            case CheckFailedException check:
                return Loc.F("Play_Unsuitable", check.At);
            default:
                ShellHost.Log("play: " + e);
                return Loc.Get("Play_Unexpected");
        }
    }

    // ---- Buttons on the sheet ----

    /// <summary>A button on the sheet has been pressed.</summary>
    public Task PressButtonAsync(PictureInfo button) => button.Drawing.Button is { } b ? PlayAsync(b.Id) : button.Drawing.Macro is not null ? PressVbaAsync(button) : Task.CompletedTask;

    /// <summary>
    /// Lays a button on the sheet: over the selected cells if there are several, otherwise from the selected cell on, or
    /// beside everything when it would cover something there.
    /// </summary>
    private void LayButton(StoredRecording recording)
    {
        var room = SheetView.Grid.Room;
        var (area, used) = (Place.Area, _sheet.UsedArea);
        var others = PicturesOf(_sheet).Select(p => room.RectOf(p.Drawing)).ToList();
        Rect at;
        if (area.Count > 1 && !area.IsWholeCols && !area.IsWholeRows && _sheet.MergeAt(area.Row1, area.Col1) != area)
        {
            var (from, to) = (room.At(area.Row1, area.Col1), room.At(area.Row2 + 1, area.Col2 + 1));
            at = new Rect(from, new Size(Math.Clamp(to.X - from.X, 40, 600), Math.Clamp(to.Y - from.Y, 24, 200)));
        }
        else
        {
            var size = new Size(Math.Clamp(40 + (recording.Name.Length * 9), 120, 320), 40);
            var here = new Rect(room.At(area.Row1, area.Col1), size);
            var covers = room.PlaceOf(here) is var p && Enumerable.Range(p.From.Row, p.To.Row - p.From.Row + 1).Any(r => Enumerable.Range(p.From.Col, p.To.Col - p.From.Col + 1).Any(c => !_sheet.IsFreeAt(r, c)));
            at = covers ? new Rect(room.At(area.Row1, Math.Min(A1.MaxCols - 5, used.Col2 + 1)) + new Vector(16, 0), size) : here;
            while (others.Find(o => o.IntersectsWith(at)) is { Width: > 0 } other && at.Y < 100_000)
            {
                at.Y = other.Bottom + 8;
            }
        }
        var index = -1;
        if (Do(() => index = Editor.AddButton(_sheet, recording, room.PlaceOf(at))))
        {
            if (PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index) is { } laid && SheetView.Grid.RectOf(laid) is null)
            {
                SheetView.Grid.ScrollTo(laid.Drawing.From.Row, laid.Drawing.From.Col);
            }
            Shell.ShowToast(Loc.Get("Button_Added"));
            BackToSheet();
        }
    }
}
