using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebIdentity;
using WebExpress.WebCore.WebMessage;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// What an <see cref="IElevationVerifier"/> is asked about: who wants to perform which
    /// action on what, in which request.
    /// </summary>
    public sealed class ElevationVerificationContext
    {
        /// <summary>
        /// Gets the signed-in identity that asks for the confirmation.
        /// </summary>
        public IIdentity Identity { get; init; }

        /// <summary>
        /// Gets the request the proof arrived with.
        /// </summary>
        public IRequest Request { get; init; }

        /// <summary>
        /// Gets the application the action belongs to.
        /// </summary>
        public IApplicationContext ApplicationContext { get; init; }

        /// <summary>
        /// Gets the action to be confirmed.
        /// </summary>
        public IPrivilegedActionContext Action { get; init; }

        /// <summary>
        /// Gets the resource the action concerns, or null when the confirmation covers the action
        /// as a whole.
        /// </summary>
        public string Subject { get; init; }
    }
}
