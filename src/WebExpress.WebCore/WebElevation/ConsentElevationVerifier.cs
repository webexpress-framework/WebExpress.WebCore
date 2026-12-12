using System.Collections.Generic;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Accepts the explicit confirmation of the signed-in caller. The confirmation itself is the
    /// request to the elevation endpoint: it carries the challenge the server signed for exactly
    /// this action and subject, it needs the custom header a cross-site form cannot send, and it
    /// leaves an audit record. It does not prove who sits in front of the browser.
    /// </summary>
    public sealed class ConsentElevationVerifier : IElevationVerifier
    {
        /// <summary>
        /// The method id of the confirmation.
        /// </summary>
        public const string MethodId = "consent";

        /// <summary>
        /// Gets the method id the caller picks the verifier by.
        /// </summary>
        public string Method => MethodId;

        /// <summary>
        /// Gets the name the prompt shows for the method.
        /// </summary>
        public string Name => "webexpress.webcore:elevation.method.consent";

        /// <summary>
        /// Gets the level a successful proof reaches.
        /// </summary>
        public ElevationAssurance Assurance => ElevationAssurance.Consent;

        /// <summary>
        /// Gets the inputs the caller is asked for: none.
        /// </summary>
        public IEnumerable<ElevationPromptField> Fields => [];

        /// <summary>
        /// Serves every signed-in caller.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <returns>Always true.</returns>
        public bool CanVerify(ElevationVerificationContext context) => true;

        /// <summary>
        /// Accepts the confirmation.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <param name="proof">Ignored; a confirmation carries no values.</param>
        /// <returns>Always true.</returns>
        public bool Verify(ElevationVerificationContext context, IReadOnlyDictionary<string, string> proof) => true;
    }
}
