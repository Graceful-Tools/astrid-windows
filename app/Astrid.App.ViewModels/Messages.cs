namespace Astrid.App.ViewModels;

/// <summary>
/// The messages a view model sets for itself, as string keys (task 56baf980).
/// </summary>
/// <remarks>
/// <para>
/// A view model has no resources, so it used to set the English sentence, and somebody using the
/// app in another language read English exactly when something had gone wrong. It sets a key
/// instead, and <c>MessageConverter</c> says the word where the message is drawn.
/// </para>
/// <para>
/// The same property also carries a sentence the server or the core sent, so the converter
/// translates only what starts with <see cref="Prefix"/> and leaves everything else alone.
/// </para>
/// </remarks>
public static class Messages
{
    /// <summary>What marks a message as a key rather than somebody's sentence.</summary>
    public const string Prefix = "message.";

    /// <summary>
    /// The one line for every action that cannot wait in the outbox. It names no action, because it
    /// is drawn beside the thing just pressed, and one sentence is translated well where twenty
    /// near-copies would not be.
    /// </summary>
    public const string NeedsConnection = "message.needs_connection";

    /// <summary>An invitation that did not go: says so, because the address looks accepted.</summary>
    public const string InviteNeedsConnection = "message.invite_needs_connection";

    public const string ListUnreadable = "message.list_unreadable";
    public const string PasskeysLoadFailed = "message.passkeys_load_failed";
    public const string PasskeyNeedsHello = "message.passkey_needs_hello";
    public const string PasskeyStartFailed = "message.passkey_start_failed";
    public const string PasskeyNoChallenge = "message.passkey_no_challenge";
    public const string WebhookSent = "message.webhook_sent";
    public const string WebhookNotSent = "message.webhook_not_sent";
    public const string LinkedListsLoadFailed = "message.linked_lists_load_failed";
    public const string SignInStartFailed = "message.sign_in_start_failed";
}
