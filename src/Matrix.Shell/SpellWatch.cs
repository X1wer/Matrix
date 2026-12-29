// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Shell;

/// <summary>
/// Looks for wrong words while people type and scroll. The dictionary is asked on a thread of its own, so that neither ever waits for it: whoever draws a text gets what is known about it at once, and is told
/// when more is. Only texts that are to be seen at the moment are waiting to be looked at, however fast somebody goes through a long list.
/// </summary>
public sealed class SpellWatch : IDisposable
{
    /// <summary>So many texts are remembered, and so many letters of them: whoever writes a long note makes a new text with every key.</summary>
    private const int MostKept = 20_000, MostLetters = 8_000_000;

    /// <summary>A language without a dictionary is asked about again after this time (in milliseconds): the user may have installed one. So is a text the dictionary has failed at.</summary>
    internal static long AskAgain { get; set; } = 20_000;

    /// <summary>What has been found is told about this often while there is more to do.</summary>
    private const long TellEvery = 40;

    private readonly Func<ISpelling> _spelling;
    private readonly Action<Action> _window;
    private readonly Lock _lock = new();
    private readonly AutoResetEvent _work = new(false);
    private readonly Dictionary<(string Language, string Text), IReadOnlyList<(int Start, int Length)>> _known = [];
    private readonly Dictionary<object, (string Language, List<string> Texts)> _wanted = [];
    private readonly Dictionary<(string Language, string Text), long> _failed = [];
    private readonly Queue<Action<ISpelling>> _questions = [];
    private readonly Dictionary<string, (bool Is, long Since)> _has = new(StringComparer.OrdinalIgnoreCase);
    private Thread? _thread;
    private long _letters;
    private int _age;
    private bool _isTold = true;
    private volatile bool _ends;

    /// <param name="spelling">The dictionary; asked for every time, because tests change it.</param>
    /// <param name="window">Does something on the thread of the windows, after what the user does: <see cref="Learned"/> is told there.</param>
    public SpellWatch(Func<ISpelling> spelling, Action<Action> window) => (_spelling, _window) = (spelling, window);

    /// <summary>More is known than before. Told on the thread of the windows, after what the user does.</summary>
    public event Action? Learned;

    /// <summary>How many texts have been looked at (for tests).</summary>
    public int Looked { get; private set; }

    /// <summary>Nothing is waiting to be looked at (for tests).</summary>
    public bool IsIdle
    {
        get
        {
            lock (_lock)
            {
                return _wanted.Count == 0 && _questions.Count == 0 && _isTold;
            }
        }
    }

    /// <summary>Whether there is a dictionary; null as long as nobody has looked.</summary>
    public bool? Has(string language)
    {
        lock (_lock)
        {
            return _has.TryGetValue(language, out var has) ? has.Is : null;
        }
    }

    /// <summary>The places of a text the dictionary does not know; null when it has not been looked at.</summary>
    public IReadOnlyList<(int Start, int Length)>? Known(string language, string text)
    {
        lock (_lock)
        {
            if (_failed.Count > 0 && _failed.TryGetValue((language, text), out var since) && Environment.TickCount64 - since > AskAgain)
            {
                // The dictionary could not say anything about it then. It is asked once more.
                _failed.Remove((language, text));
                _known.Remove((language, text));
            }
            return _known.GetValueOrDefault((language, text));
        }
    }

    /// <summary>These are the texts somebody wants to know about now; what the same one has wanted before is forgotten.</summary>
    /// <param name="who">Who wants to know.</param>
    /// <param name="language">The language of the texts.</param>
    /// <param name="texts">The texts; none when there is nothing to ask.</param>
    public void Want(object who, string language, List<string> texts)
    {
        lock (_lock)
        {
            if (texts.Count == 0 || _has.TryGetValue(language, out var has) && !has.Is && Environment.TickCount64 - has.Since < AskAgain)
            {
                _wanted.Remove(who);
                return;
            }
            // The last one is taken first: they are taken off the end.
            texts.Reverse();
            _wanted[who] = (language, texts);
        }
        Begin();
    }

    /// <summary>Asks the dictionary something, and waits for the answer, but not for long.</summary>
    /// <param name="question">What is asked.</param>
    /// <param name="patience">How long, in milliseconds.</param>
    /// <param name="otherwise">What is said when there is no answer by then.</param>
    public T Ask<T>(Func<ISpelling, T> question, int patience, T otherwise)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _questions.Enqueue(s => answer.TrySetResult(question(s)));
        }
        Begin();
        return answer.Task.Wait(patience) ? answer.Task.Result : otherwise;
    }

    /// <summary>Everything is looked at anew: there is another dictionary.</summary>
    public void Forget()
    {
        lock (_lock)
        {
            _known.Clear();
            _failed.Clear();
            _has.Clear();
            _letters = 0;
            _age++;
        }
        Tell();
    }

    private void Begin()
    {
        if (_ends)
        {
            return;
        }
        if (_thread is null)
        {
            _thread = new Thread(Look) { IsBackground = true, Name = "Matrix spelling", Priority = ThreadPriority.BelowNormal };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
        _work.Set();
    }

    private void Look()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var isNew = false;
        while (!_ends)
        {
            Action<ISpelling>? question = null;
            string? language = null, text = null;
            var age = 0;
            lock (_lock)
            {
                if (!_questions.TryDequeue(out question) && _wanted.Count > 0)
                {
                    var (who, wanted) = _wanted.First();
                    (language, text, age) = (wanted.Language, wanted.Texts[^1], _age);
                    wanted.Texts.RemoveAt(wanted.Texts.Count - 1);
                    if (wanted.Texts.Count == 0)
                    {
                        _wanted.Remove(who);
                    }
                }
                _isTold = question is null && text is null && !isNew;
            }
            if (question is null && text is null)
            {
                if (isNew)
                {
                    isNew = false;
                    Tell();
                    continue;
                }
                _work.WaitOne();
                continue;
            }
            try
            {
                if (question is not null)
                {
                    question(_spelling());
                    continue;
                }
                isNew |= Look(language!, text!, age);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A text nothing can be said about is no reason to stop.
                lock (_lock)
                {
                    if (language is not null && text is not null)
                    {
                        _known[(language, text)] = [];
                        _failed[(language, text)] = Environment.TickCount64;
                    }
                }
            }
            if (isNew && clock.ElapsedMilliseconds > TellEvery)
            {
                clock.Restart();
                isNew = false;
                Tell();
            }
        }
    }

    /// <summary>Looks at one text; true when something is known now that was not before.</summary>
    private bool Look(string language, string text, int age)
    {
        var spelling = _spelling();
        bool? had;
        lock (_lock)
        {
            if (_known.ContainsKey((language, text)))
            {
                return false;
            }
            had = _has.TryGetValue(language, out var h) && (h.Is || Environment.TickCount64 - h.Since < AskAgain) ? h.Is : null;
        }
        if (had is null)
        {
            var has = spelling.Knows(language);
            lock (_lock)
            {
                if (age != _age)
                {
                    return true;
                }
                _has[language] = (has, Environment.TickCount64);
            }
            had = has;
            if (!has)
            {
                return true;
            }
        }
        if (had == false)
        {
            return false;
        }
        var wrong = spelling.Check(language, text);
        lock (_lock)
        {
            if (age == _age)
            {
                if (_known.Count >= MostKept || _letters > MostLetters)
                {
                    _known.Clear();
                    _failed.Clear();
                    _letters = 0;
                }
                _known[(language, text)] = wrong;
                _letters += text.Length;
            }
            Looked++;
        }
        return true;
    }

    private void Tell() => _window(() => Learned?.Invoke());

    public void Dispose()
    {
        _ends = true;
        _work.Set();
    }
}
