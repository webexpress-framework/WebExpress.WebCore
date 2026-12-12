namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// The outcome of an attempt to confirm a privileged action, distinct enough for the prompt
    /// to tell a mistyped proof (ask again) from a stale challenge (start over) and from a
    /// method that cannot serve the caller (choose another).
    /// </summary>
    public enum ElevationResult
    {
        /// <summary>
        /// The proof held; the confirmation is in force.
        /// </summary>
        Granted,

        /// <summary>
        /// The proof did not hold. The challenge stays valid, so the caller may try again.
        /// </summary>
        Failed,

        /// <summary>
        /// The challenge is unknown, expired, spent or belongs to another sign-in.
        /// </summary>
        Rejected,

        /// <summary>
        /// The chosen method does not exist, does not reach the level the action asks for or
        /// cannot serve the caller.
        /// </summary>
        Unavailable,

        /// <summary>
        /// The caller gave too many wrong proofs lately; no proof is checked until the window
        /// of <see cref="ElevationManager.FailureWindow"/> has passed.
        /// </summary>
        Throttled
    }
}
