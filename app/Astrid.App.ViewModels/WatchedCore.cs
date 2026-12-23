using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// The core, saying each time a command has been answered (task 684feb8a).
/// </summary>
/// <remarks>
/// Every command and not only the writes, which is the core's own rule for waking its delivery
/// loop (<c>App::run</c>): a list of which commands write would be one more thing to forget to add
/// to, and what it forgot would be a write the header never mentions.
/// </remarks>
internal sealed class WatchedCore(IAstridCore inner, Action answered) : IAstridCore
{
    public event Action<ChangeNotification>? Changed
    {
        add => inner.Changed += value;
        remove => inner.Changed -= value;
    }

    public async Task<AstridResponse> CallAsync(object command, CancellationToken cancellationToken = default)
    {
        try
        {
            return await inner.CallAsync(command, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // On the way out however it ended: cancelling abandons the wait and not the write.
            answered();
        }
    }
}
