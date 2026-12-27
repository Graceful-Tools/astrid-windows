namespace Astrid.App.ViewModels;

/// <summary>Something that turns speech into words on this device. The shell has the real one.</summary>
public interface ISpeechRecogniser
{
    /// <summary>Start listening. Both callbacks arrive on the thread that called this.</summary>
    /// <param name="heard">
    /// The phrase being spoken so far, and whether it is settled. A phrase that is not settled is
    /// replaced by the next call; a settled empty one means it came to nothing.
    /// </param>
    /// <param name="ended">Listening is over, and whether that is because it failed.</param>
    ISpeechSession Start(Action<string, bool> heard, Action<bool> ended);
}

/// <summary>One stretch of listening.</summary>
public interface ISpeechSession
{
    /// <summary>Stop listening, but still say what the last phrase was.</summary>
    void Finish();

    /// <summary>Stop listening and drop whatever has not been said yet.</summary>
    void Cancel();
}

/// <summary>
/// The microphone in the comment box: spoken words go after what is already typed (task e9e417ef,
/// ADEV-1354).
/// </summary>
/// <remarks>
/// It holds the draft only while nobody else touches it. Sending the comment, typing in the box or
/// leaving the task ends it, and a word that arrives after that is dropped, so a late one cannot
/// refill a comment that was sent.
/// </remarks>
public sealed class CommentDictation : ObservableObject
{
    private readonly Func<string> _read;
    private readonly Action<string> _write;
    private readonly Action _failed;
    private ISpeechRecogniser? _recogniser;
    private ISpeechSession? _session;
    private bool _isListening;
    private bool _holdsDraft;
    private int _run;
    // What is typed or settled, and what the box holds once the phrase in progress is added.
    private string _settled = string.Empty;
    private string _written = string.Empty;

    /// <param name="read">The draft as it stands.</param>
    /// <param name="write">Put a new draft in the box.</param>
    /// <param name="failed">The microphone could not be used.</param>
    public CommentDictation(Func<string> read, Action<string> write, Action failed)
    {
        _read = read;
        _write = write;
        _failed = failed;
    }

    /// <summary>What listens, or null where speech is not available and no microphone is drawn.</summary>
    public ISpeechRecogniser? Recogniser
    {
        get => _recogniser;
        set
        {
            End();
            if (Set(ref _recogniser, value))
            {
                Raise(nameof(IsAvailable));
            }
        }
    }

    public bool IsAvailable => Recogniser is not null;

    /// <summary>Whether the button is a stop button.</summary>
    public bool IsListening
    {
        get => _isListening;
        private set => Set(ref _isListening, value);
    }

    /// <summary>Whether this text is what dictation put in the box, not something typed.</summary>
    public bool Wrote(string text) => _holdsDraft && text == _written;

    /// <summary>What pressing the button does: start, or stop and keep the last phrase.</summary>
    public void Toggle()
    {
        if (IsListening)
        {
            IsListening = false;
            _session?.Finish();
            return;
        }
        // The last phrase of the run before may still be on its way.
        End();
        if (Recogniser is not { } recogniser)
        {
            return;
        }
        var run = ++_run;
        _settled = _written = _read();
        _holdsDraft = true;
        IsListening = true;
        var session = recogniser.Start((text, settled) => Heard(run, text, settled), failed => Ended(run, failed));
        if (run == _run && _holdsDraft)
        {
            _session = session;
        }
    }

    /// <summary>The draft changed. Anything but dictation's own writing ends the dictation.</summary>
    public void DraftChanged(string draft)
    {
        if (_holdsDraft && draft != _written)
        {
            End();
        }
    }

    /// <summary>Stop now. Nothing said from here on reaches the draft.</summary>
    public void End()
    {
        var session = _session;
        Release();
        session?.Cancel();
    }

    private void Heard(int run, string text, bool settled)
    {
        if (run != _run || !_holdsDraft)
        {
            return;
        }
        // Remembered before it is written: the write comes back through DraftChanged.
        _written = Join(_settled, text.Trim());
        if (settled)
        {
            _settled = _written;
        }
        _write(_written);
    }

    private void Ended(int run, bool failed)
    {
        if (run != _run || !_holdsDraft)
        {
            return;
        }
        Release();
        if (failed)
        {
            _failed();
        }
    }

    private void Release()
    {
        _run++;
        _session = null;
        _holdsDraft = false;
        IsListening = false;
    }

    private static string Join(string before, string phrase)
    {
        if (before.Length == 0 || phrase.Length == 0)
        {
            return before + phrase;
        }
        var last = before[^1];
        // Chinese and Japanese put no space between words.
        var unspaced = last is >= '\u3000' and <= '\u9fff' or >= '\uff00' and <= '\uffef';
        return char.IsWhiteSpace(last) || unspaced ? before + phrase : $"{before} {phrase}";
    }
}
