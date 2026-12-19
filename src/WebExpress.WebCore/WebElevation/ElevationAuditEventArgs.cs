using System;
using System.Net;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebIdentity;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// What happened to a confirmation, for an audit trail.
    /// </summary>
    public enum ElevationAuditOutcome
    {
        /// <summary>
        /// A request lacked a confirmation and the caller was asked for it.
        /// </summary>
        Challenged,

        /// <summary>
        /// The caller confirmed the action.
        /// </summary>
        Granted,

        /// <summary>
        /// The caller gave a proof that did not hold.
        /// </summary>
        Failed,

        /// <summary>
        /// A confirmation attempt was refused before any proof was checked: a stale or foreign
        /// challenge, a method that cannot serve the caller, or a caller throttled after too
        /// many wrong proofs.
        /// </summary>
        Rejected,

        /// <summary>
        /// A confirmed action ran.
        /// </summary>
        Used,

        /// <summary>
        /// The caller gave up every confirmation in force.
        /// </summary>
        Dropped
    }

    /// <summary>
    /// Describes one event in the life of a confirmation. A privileged action is exactly what an
    /// audit trail exists for, so every step is announced - never the proof itself.
    /// </summary>
    public sealed class ElevationAuditEventArgs : EventArgs
    {
        /// <summary>
        /// Gets what happened.
        /// </summary>
        public ElevationAuditOutcome Outcome { get; init; }

        /// <summary>
        /// Gets the caller.
        /// </summary>
        public IIdentity Identity { get; init; }

        /// <summary>
        /// Gets the action concerned, or null when the event concerns every confirmation of the caller.
        /// </summary>
        public IPrivilegedActionContext Action { get; init; }

        /// <summary>
        /// Gets the resource the action concerns, or null.
        /// </summary>
        public string Subject { get; init; }

        /// <summary>
        /// Gets the method the caller chose, or null when none was involved.
        /// </summary>
        public string Method { get; init; }

        /// <summary>
        /// Gets the application the event happened in. The request itself is not handed out:
        /// its body carries the proof, which an audit trail must never see.
        /// </summary>
        public IApplicationContext Application { get; init; }

        /// <summary>
        /// Gets the address the request came from, or null when it is unknown.
        /// </summary>
        public IPAddress ClientAddress { get; init; }

        /// <summary>
        /// Gets the time of the event.
        /// </summary>
        public DateTimeOffset Time { get; init; }
    }
}
