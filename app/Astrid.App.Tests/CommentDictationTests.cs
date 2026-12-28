using System.Text.Json;
using Astrid.App.ViewModels;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>The microphone in the comment box (task e9e417ef, ADEV-1354).</summary>
public sealed class CommentDictationTests
{
    private sealed class FakeSpeech : ISpeechRecogniser
    {
        public List<Session> Sessions { get; } = [];

        public Session Last => Sessions[^1];

        public ISpeechSession Start(Action<string, bool> heard, Action<bool> ended)
        {
            Sessions.Add(new Session(heard, ended));
            return Last;
        }

        public sealed record Session(Action<string, bool> Heard, Action<bool> Ended) : ISpeechSession
        {
            public bool Finished { get; private set; }

            public bool Cancelled { get; private set; }

            public void Finish() => Finished = true;

            public void Cancel() => Cancelled = true;
        }
    }

    private static object Detail(bool comments = true) => new
    {
        task = new { id = "t1", title = "Buy milk", description = "", priority = 0, completed = false },
        supports = new { comments },
    };

    private static async Task<(TaskDetailViewModel View, FakeSpeech Speech, FakeCore Core)> OpenAsync()
    {
        var core = new FakeCore().AnswerOk("postComment").AnswerOk("taskDetail", Detail());
        var view = new TaskDetailViewModel(core);
        var speech = new FakeSpeech();
        view.Dictation.Recogniser = speech;
        await view.OpenAsync("t1");
        return (view, speech, core);
    }

    [Fact]
    public async Task Without_speech_there_is_no_microphone_task_e9e417ef()
    {
        var (view, _, _) = await OpenAsync();
        Assert.True(view.Dictation.IsAvailable);
        view.Dictation.Recogniser = null;
        Assert.False(view.Dictation.IsAvailable);
        view.Dictation.Toggle();
        Assert.False(view.Dictation.IsListening);
    }

    [Fact]
    public async Task Spoken_words_go_after_what_is_typed_task_e9e417ef()
    {
        var (view, speech, _) = await OpenAsync();
        view.CommentDraft = "Typed first.";
        view.Dictation.Toggle();
        Assert.True(view.Dictation.IsListening);

        // The phrase in progress is replaced as it firms up, and the next one follows it.
        speech.Last.Heard("then", false);
        Assert.Equal("Typed first. then", view.CommentDraft);
        speech.Last.Heard("Then spoken.", true);
        Assert.Equal("Typed first. Then spoken.", view.CommentDraft);
        speech.Last.Heard("um", false);
        speech.Last.Heard("", true);
        Assert.Equal("Typed first. Then spoken.", view.CommentDraft);
        speech.Last.Heard("And more.", true);
        Assert.Equal("Typed first. Then spoken. And more.", view.CommentDraft);
        Assert.True(view.Dictation.IsListening);
        Assert.True(view.CanSendComment);
    }

    [Theory]
    [InlineData("", "hello", "hello")]
    [InlineData("Ends in a space ", "hello", "Ends in a space hello")]
    [InlineData("牛乳を", "買う", "牛乳を買う")]
    [InlineData("우유", "사기", "우유 사기")]
    public async Task Words_are_joined_as_the_language_writes_them_task_e9e417ef(
        string typed, string said, string together)
    {
        var (view, speech, _) = await OpenAsync();
        view.CommentDraft = typed;
        view.Dictation.Toggle();
        speech.Last.Heard(said, true);
        Assert.Equal(together, view.CommentDraft);
    }

    [Fact]
    public async Task Stopping_keeps_the_last_phrase_task_e9e417ef()
    {
        var (view, speech, _) = await OpenAsync();
        view.Dictation.Toggle();
        speech.Last.Heard("buy mil", false);
        view.Dictation.Toggle();
        Assert.False(view.Dictation.IsListening);
        Assert.True(speech.Last.Finished);
        Assert.False(speech.Last.Cancelled);
        speech.Last.Heard("Buy milk", true);
        speech.Last.Ended(false);
        Assert.Equal("Buy milk", view.CommentDraft);
        Assert.Null(view.ErrorMessage);
    }

    [Fact]
    public async Task Late_words_cannot_refill_a_sent_comment_task_e9e417ef()
    {
        var (view, speech, core) = await OpenAsync();
        // Posting reads the task again.
        core.AnswerOk("taskDetail", Detail());
        view.Dictation.Toggle();
        speech.Last.Heard("Buy milk", false);
        Assert.True(await view.SendDraftAsync());
        Assert.Contains(core.Sent, sent => sent.Contains("postComment") && sent.Contains("Buy milk"));
        Assert.False(view.Dictation.IsListening);
        Assert.True(speech.Last.Cancelled);

        speech.Last.Heard("Buy milk today", true);
        speech.Last.Ended(true);
        Assert.Equal(string.Empty, view.CommentDraft);
        Assert.Null(view.ErrorMessage);
    }

    [Fact]
    public async Task Typing_ends_the_dictation_and_keeps_the_edit_task_e9e417ef()
    {
        var (view, speech, _) = await OpenAsync();
        view.Dictation.Toggle();
        speech.Last.Heard("Buy silk", false);
        // The box handing back what dictation wrote is not an edit.
        view.CommentDraft = "Buy silk";
        Assert.True(view.Dictation.Wrote("Buy silk"));
        Assert.True(view.Dictation.IsListening);

        view.CommentDraft = "Buy milk";
        Assert.False(view.Dictation.IsListening);
        Assert.True(speech.Last.Cancelled);
        Assert.False(view.Dictation.Wrote("Buy milk"));
        speech.Last.Heard("Buy silk now", true);
        Assert.Equal("Buy milk", view.CommentDraft);
    }

    [Fact]
    public async Task Words_from_an_earlier_run_do_not_reach_the_next_task_e9e417ef()
    {
        var (view, speech, _) = await OpenAsync();
        view.Dictation.Toggle();
        view.Dictation.Toggle();
        view.Dictation.Toggle();
        Assert.Equal(2, speech.Sessions.Count);
        Assert.True(speech.Sessions[0].Cancelled);
        speech.Sessions[0].Heard("old", true);
        speech.Sessions[0].Ended(false);
        Assert.True(view.Dictation.IsListening);
        speech.Last.Heard("new", true);
        Assert.Equal("new", view.CommentDraft);
    }

    [Fact]
    public async Task Leaving_the_task_stops_listening_task_e9e417ef()
    {
        var (view, speech, _) = await OpenAsync();
        view.Dictation.Toggle();
        await view.OpenAsync("t1");
        Assert.True(view.Dictation.IsListening);
        await view.OpenAsync("t2");
        Assert.False(view.Dictation.IsListening);
        Assert.True(speech.Last.Cancelled);

        view.Dictation.Toggle();
        view.Close();
        Assert.False(view.Dictation.IsListening);
        Assert.True(speech.Last.Cancelled);
    }

    [Fact]
    public async Task A_board_that_takes_no_comments_stops_listening_task_e9e417ef()
    {
        var (view, speech, core) = await OpenAsync();
        view.Dictation.Toggle();
        core.AnswerOk("taskDetail", Detail(comments: false));
        await view.ReloadAsync();
        Assert.False(view.ShowsCommentComposer);
        Assert.False(view.Dictation.IsListening);
        Assert.True(speech.Last.Cancelled);
    }

    [Fact]
    public async Task A_microphone_that_cannot_be_used_is_said_task_e9e417ef()
    {
        var (view, speech, _) = await OpenAsync();
        view.CommentDraft = "Typed";
        view.Dictation.Toggle();
        speech.Last.Ended(true);
        Assert.False(view.Dictation.IsListening);
        Assert.Equal(Messages.VoiceNoMicrophone, view.ErrorMessage);
        Assert.Equal("Typed", view.CommentDraft);
    }
}
