using System.Collections.Generic;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Checks one kind of proof a caller gives before a privileged action runs - a confirmation,
    /// the password, a one-time code, the approval of a second person. The framework offers every
    /// verifier that can serve the caller and reaches the level the action asks for, and the
    /// caller picks one; what the proof is stays the verifier's business alone.
    /// </summary>
    /// <remarks>
    /// The framework brings <see cref="ConsentElevationVerifier"/> and
    /// <see cref="PasswordElevationVerifier"/>. A plugin's public sealed class implementing the
    /// interface is discovered for every application the plugin serves and constructed once per
    /// application; its constructor may take the component hub, the server context, the
    /// application context and the plugin context. A verifier is only asked once the signed
    /// challenge was checked against the caller's sign-in, so it never has to protect against a
    /// foreign request; the challenge is spent when the proof holds. A proof that fails leaves
    /// the challenge valid for another try, and the elevation endpoint throttles those tries per
    /// caller. A verifier that throws refuses the proof.
    /// </remarks>
    public interface IElevationVerifier
    {
        /// <summary>
        /// Gets the method id the caller picks the verifier by; unique within an application.
        /// </summary>
        string Method { get; }

        /// <summary>
        /// Gets the name the prompt shows for the method, as written (a translation key or a text).
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Gets the level a successful proof reaches.
        /// </summary>
        ElevationAssurance Assurance { get; }

        /// <summary>
        /// Gets the inputs the caller is asked for; empty for a mere confirmation.
        /// </summary>
        IEnumerable<ElevationPromptField> Fields { get; }

        /// <summary>
        /// Decides whether the verifier can serve the caller at all - a password check cannot
        /// serve an identity that signed in elsewhere and has no password here.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <returns>True when the method is offered to the caller.</returns>
        bool CanVerify(ElevationVerificationContext context);

        /// <summary>
        /// Checks the proof the caller gave.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <param name="proof">The values of <see cref="Fields"/>, by name; a missing value is absent.</param>
        /// <returns>True when the proof holds.</returns>
        bool Verify(ElevationVerificationContext context, IReadOnlyDictionary<string, string> proof);
    }
}
