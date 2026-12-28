using System.Globalization;
using System.Speech.Recognition;
using Astrid.App.ViewModels;
using Microsoft.UI.Dispatching;

namespace Astrid.App;

/// <summary>
/// Speech to text with the recogniser built into Windows, so the audio never leaves the device
/// (task e9e417ef, ADEV-1354).
/// </summary>
/// <remarks>
/// NOT <c>Windows.Media.SpeechRecognition</c>, which is newer and hears better: its dictation sends
/// the audio to Microsoft's online service, and the comment microphone promises that nothing is sent.
/// </remarks>
internal sealed class OfflineSpeech : ISpeechRecogniser
{
    /// <summary>
    /// A .wav file to listen to instead of the microphone. For the UI tests, as
    /// <c>ASTRID_LANGUAGE</c> is: a test machine has nobody to speak to it.
    /// </summary>
    private const string FileVariable = "ASTRID_SPEECH_FILE";

    private readonly RecognizerInfo _recogniser;
    private readonly DispatcherQueue _dispatcher;

    private OfflineSpeech(RecognizerInfo recogniser, DispatcherQueue dispatcher)
    {
        _recogniser = recogniser;
        _dispatcher = dispatcher;
    }

    /// <summary>
    /// The recogniser for the language the app is in, or null when Windows has none. One for
    /// another language would write nonsense, so it is not a fallback.
    /// </summary>
    /// <remarks>Reads the registry and loads the speech library: call it off the UI thread.</remarks>
    public static OfflineSpeech? For(CultureInfo language, DispatcherQueue dispatcher)
    {
        try
        {
            var installed = SpeechRecognitionEngine.InstalledRecognizers();
            var match = installed.FirstOrDefault(one => one.Culture.Name == language.Name)
                ?? installed.FirstOrDefault(one =>
                    one.Culture.TwoLetterISOLanguageName == language.TwoLetterISOLanguageName);
            return match is null ? null : new OfflineSpeech(match, dispatcher);
        }
        catch (Exception error)
        {
            App.Log($"speech is not available: {error.Message}");
            return null;
        }
    }

    public ISpeechSession Start(Action<string, bool> heard, Action<bool> ended) =>
        new Session(_recogniser,
            (text, settled) => _dispatcher.TryEnqueue(() => heard(text, settled)),
            failed => _dispatcher.TryEnqueue(() => ended(failed)));

    private sealed class Session : ISpeechSession
    {
        /// <summary>How long the last phrase may take to settle once somebody has pressed stop.</summary>
        private const int LastPhraseMs = 2000;

        private readonly Lock _gate = new();
        private readonly Action<string, bool> _heard;
        private readonly Action<bool> _ended;
        private SpeechRecognitionEngine? _engine;
        private bool _stopped;

        public Session(RecognizerInfo recogniser, Action<string, bool> heard, Action<bool> ended)
        {
            _heard = heard;
            _ended = ended;
            // Loading the dictation model takes a second or so, and every engine call can block.
            _ = Task.Run(() => Open(recogniser));
        }

        public void Finish() => _ = Task.Run(async () =>
        {
            Stop(engine => engine.RecognizeAsyncStop());
            // Somebody still talking would otherwise keep the microphone open after pressing stop.
            await Task.Delay(LastPhraseMs);
            Stop(engine => engine.RecognizeAsyncCancel());
        });

        public void Cancel() => _ = Task.Run(() => Stop(engine => engine.RecognizeAsyncCancel()));

        private void Open(RecognizerInfo recogniser)
        {
            SpeechRecognitionEngine? engine = null;
            try
            {
                engine = new SpeechRecognitionEngine(recogniser);
                if (Environment.GetEnvironmentVariable(FileVariable) is { Length: > 0 } file)
                {
                    engine.SetInputToWaveFile(file);
                }
                else
                {
                    engine.SetInputToDefaultAudioDevice();
                }
                engine.LoadGrammar(new DictationGrammar());
                engine.SpeechHypothesized += (_, said) => _heard(said.Result.Text, false);
                engine.SpeechRecognized += (_, said) => _heard(said.Result.Text, true);
                engine.SpeechRecognitionRejected += (_, _) => _heard(string.Empty, true);
                engine.RecognizeCompleted += (_, completed) => Close(completed);
                lock (_gate)
                {
                    if (!_stopped)
                    {
                        engine.RecognizeAsync(RecognizeMode.Multiple);
                        _engine = engine;
                        return;
                    }
                }
                engine.Dispose();
                _ended(false);
            }
            catch (Exception error)
            {
                // No microphone, one Windows will not let apps use, or one another app holds.
                App.Log($"could not listen: {error.Message}");
                engine?.Dispose();
                _ended(true);
            }
        }

        private void Stop(Action<SpeechRecognitionEngine> stop)
        {
            lock (_gate)
            {
                _stopped = true;
                if (_engine is { } engine)
                {
                    stop(engine);
                }
            }
        }

        private void Close(RecognizeCompletedEventArgs completed)
        {
            bool failed;
            SpeechRecognitionEngine? engine;
            lock (_gate)
            {
                failed = !_stopped && completed.Error is not null;
                engine = _engine;
                _engine = null;
            }
            if (completed.Error is { } error)
            {
                App.Log($"listening ended: {error.Message}");
            }
            _ended(failed);
            // Not here: this is the engine's own thread, and disposing waits for it.
            _ = Task.Run(() => engine?.Dispose());
        }
    }
}
