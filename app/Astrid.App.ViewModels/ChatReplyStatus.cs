using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// The one line under a conversation that says where an agent's answer is (task b3ac35c9,
/// ADEV-1288): "Astrid is working…", or that the message waits for the person's own computer.
/// A task's comments have one too (task 7ef844c8), which only ever says somebody is working.
/// </summary>
/// <remarks>
/// <para>
/// Two sources. The typing events only pass by, and end on a stop, on the agent's message, or when
/// they are not renewed. The computer's state is saved on the server, so it is the better answer
/// and is the one drawn while there is one.
/// </para>
/// <para>Agents only: nothing here is ever said about a person.</para>
/// </remarks>
public sealed class ChatReplyStatus : ObservableObject
{
    /// <summary>How long a start stands without a renewal (astrid-web docs/API_CONTRACT.md).</summary>
    public static readonly TimeSpan TypingLasts = TimeSpan.FromSeconds(45);

    private readonly Func<TimeSpan, Task> _wait;
    private ChatComputerState? _computer;
    private string? _typing;
    private int _typingTurn;

    public ChatReplyStatus(Func<TimeSpan, Task>? wait = null) => _wait = wait ?? Task.Delay;

    public bool IsShown => WordsKey is not null;

    /// <summary>Somebody is on it now, as opposed to the message waiting.</summary>
    public bool IsWorking => WordsKey == "chat.agent_working";

    /// <summary>A message is still with the person's computer, in whichever state.</summary>
    public bool WaitsForComputer => _computer is not null;

    /// <summary>What the line says, as a key; null for nothing.</summary>
    public string? WordsKey => _computer?.State switch
    {
        "working" => "chat.agent_working",
        "waiting" => "chat.computer.waiting",
        "offline" => "chat.computer.offline",
        _ => _typing is null ? null : "chat.agent_working",
    };

    /// <summary>Who is working. Empty when the server did not say.</summary>
    public string AgentName => (_computer is null ? _typing : _computer.AgentName) ?? string.Empty;

    /// <summary>An agent began, or is still at it; <paramref name="name"/> may be unknown.</summary>
    public async Task StartedAsync(string? name)
    {
        var turn = ++_typingTurn;
        _typing = name ?? string.Empty;
        RaiseAll();
        await _wait(TypingLasts);
        if (turn == _typingTurn)
        {
            Stopped();
        }
    }

    /// <summary>It stopped, answered, or was never going to.</summary>
    public void Stopped()
    {
        _typingTurn++;
        _typing = null;
        RaiseAll();
    }

    /// <summary>What the person's own computer is doing here, or null when nothing is open.</summary>
    public void Computer(ChatComputerState? state)
    {
        if (_computer is not null && state is null)
        {
            // Answered. The dots from sending it must not come back in its place.
            _typingTurn++;
            _typing = null;
        }
        _computer = state;
        RaiseAll();
    }

    /// <summary>Another conversation is on screen; what was said was about the last one.</summary>
    public void Clear()
    {
        _computer = null;
        Stopped();
    }

    private void RaiseAll()
    {
        Raise(nameof(WordsKey));
        Raise(nameof(AgentName));
        Raise(nameof(IsShown));
        Raise(nameof(IsWorking));
    }
}
