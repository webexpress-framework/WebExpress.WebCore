namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Describes one input a verifier asks the caller for. The prompt in the browser is built
    /// from these descriptions alone, so a new verifier - a one-time code, a recovery key -
    /// needs no script of its own to be asked for.
    /// </summary>
    /// <param name="Name">The key the value is sent back under.</param>
    /// <param name="Kind">
    /// How the value is entered: <c>password</c> for a secret the browser may offer from its
    /// password store, <c>otp</c> for a one-time code, <c>text</c> for anything else.
    /// </param>
    /// <param name="Label">The label the prompt shows, as written (a translation key or a text).</param>
    public sealed record ElevationPromptField(string Name, string Kind, string Label);
}
