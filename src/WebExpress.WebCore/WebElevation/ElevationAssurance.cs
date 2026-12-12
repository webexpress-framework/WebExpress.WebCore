namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Orders how much a caller has to prove before a privileged action runs. A sign-in shows who
    /// a caller was when the grant began; a privileged action asks again, at the moment it is
    /// about to happen, because the browser that holds the grant may no longer be in the hands of
    /// the person who signed in. The levels are ordered: a verifier of a higher level satisfies
    /// every action that asks for a lower one.
    /// </summary>
    public enum ElevationAssurance
    {
        /// <summary>
        /// The signed-in caller confirms the action explicitly. It turns an accidental click or a
        /// forged cross-site request into a refusal and leaves an audit record, but a script
        /// running in the page can confirm as well as the person can.
        /// </summary>
        Consent = 1,

        /// <summary>
        /// The caller proves knowledge of a credential again, the password for example. A stolen
        /// grant or a script in the page cannot act on its own any more.
        /// </summary>
        Credential = 2,

        /// <summary>
        /// The caller proves possession of a second factor (a one-time code, a security key).
        /// </summary>
        MultiFactor = 3
    }
}
