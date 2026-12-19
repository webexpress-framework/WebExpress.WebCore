using System;
using System.Collections.Generic;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebEndpoint;
using WebExpress.WebCore.WebMessage;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Runs privileged actions only after the caller confirmed them, right before they happen -
    /// the web counterpart of an operating system that asks before a program changes the system.
    /// </summary>
    /// <remarks>
    /// A request that lacks a confirmation is answered with a challenge the server signs for the
    /// caller's sign-in, the action and the resource. The caller proves what the action asks for
    /// with the one method offered - the strongest the caller has - at <c>/api/auth/elevate</c>
    /// and repeats the request; the confirmation travels in an http-only, same-site cookie, bound
    /// to the sign-in it was given in. It holds for one execution, or until the caller pauses for
    /// longer than the action's lifetime: every use extends it, up to a working day. Signing out,
    /// signing in again or dropping the confirmations ends them all. A personal access token never confirms
    /// anything: nobody is there to ask.
    /// </remarks>
    public interface IElevationManager : IComponentManager
    {
        /// <summary>
        /// Announces every step in the life of a confirmation, for an audit trail.
        /// </summary>
        event EventHandler<ElevationAuditEventArgs> Audited;

        /// <summary>
        /// Gets the privileged actions of every application.
        /// </summary>
        IEnumerable<IPrivilegedActionContext> Actions { get; }

        /// <summary>
        /// Returns the action of the type in an application. An action type the discovery did not
        /// register - one that is not public and sealed - is described from its attributes all the
        /// same, so a mistake in its declaration never lets the action run unconfirmed.
        /// </summary>
        /// <param name="applicationContext">The application.</param>
        /// <param name="action">The action type.</param>
        /// <returns>The action context.</returns>
        IPrivilegedActionContext GetAction(IApplicationContext applicationContext, Type action);

        /// <summary>
        /// Returns the verifiers an application offers, the framework's own among them.
        /// </summary>
        /// <param name="applicationContext">The application.</param>
        /// <returns>The verifiers.</returns>
        IEnumerable<IElevationVerifier> GetVerifiers(IApplicationContext applicationContext);

        /// <summary>
        /// Adds a verifier to an application. Plugins need not call this: their public sealed
        /// verifiers are discovered for the applications they serve.
        /// </summary>
        /// <param name="verifier">The verifier.</param>
        /// <param name="applicationContext">The application.</param>
        void RegisterVerifier(IElevationVerifier verifier, IApplicationContext applicationContext);

        /// <summary>
        /// Removes a verifier from an application.
        /// </summary>
        /// <param name="verifier">The verifier.</param>
        /// <param name="applicationContext">The application it was added to.</param>
        /// <returns>True when the verifier was registered.</returns>
        bool UnregisterVerifier(IElevationVerifier verifier, IApplicationContext applicationContext);

        /// <summary>
        /// Tells whether the caller of a request has confirmed the action, without spending a
        /// single-use confirmation - for a page that shows or hides a control accordingly.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action type.</param>
        /// <param name="subject">The resource the action concerns, or null for the action as a whole.</param>
        /// <returns>True when a confirmation is in force.</returns>
        bool IsElevated(IRequest request, Type action, string subject = null);

        /// <summary>
        /// Tells whether the caller of a request holds any confirmation of the action, for the
        /// action as a whole or for one of its resources - for a notice that tells the caller of
        /// the confirmations held and offers to give them up. It allows nothing: a confirmation
        /// for one resource still covers no other, which <see cref="IsElevated"/> answers.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action type.</param>
        /// <returns>True when at least one confirmation of the action is in force.</returns>
        bool HoldsElevation(IRequest request, Type action);

        /// <summary>
        /// Requires the caller to have confirmed the action before the code that follows runs,
        /// and spends a single-use confirmation. A confirmation is bound to the subject exactly:
        /// one given for a resource covers neither another resource nor the action as a whole.
        /// </summary>
        /// <typeparam name="TAction">The action type.</typeparam>
        /// <param name="request">The request.</param>
        /// <param name="subject">The resource the action concerns, or null for the action as a whole.</param>
        /// <exception cref="ElevationRequiredException">No confirmation is in force.</exception>
        void Demand<TAction>(IRequest request, string subject = null)
            where TAction : IPrivilegedAction;

        /// <summary>
        /// Requires the caller to have confirmed the action before the code that follows runs,
        /// and spends a single-use confirmation.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action type.</param>
        /// <param name="subject">The resource the action concerns, or null for the action as a whole.</param>
        /// <exception cref="ElevationRequiredException">No confirmation is in force.</exception>
        void Demand(IRequest request, Type action, string subject = null);

        /// <summary>
        /// Checks the elevation requirements an endpoint declares for the method of a request,
        /// and spends the single-use confirmations once all of them are in force.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="endpointContext">The endpoint the request is addressed to.</param>
        /// <returns>The first confirmation that is missing, or null when the request may proceed.</returns>
        ElevationDemand CheckElevation(IRequest request, IEndpointContext endpointContext);

        /// <summary>
        /// Builds the answer to a request that lacks a confirmation: the signed challenge and
        /// what the caller is asked to confirm, or a refusal when the caller cannot be asked.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="demand">The missing confirmation.</param>
        /// <returns>The response.</returns>
        IResponse CreateElevationResponse(IRequest request, ElevationDemand demand);

        /// <summary>
        /// Confirms the action a challenge names with the proof the caller gave.
        /// </summary>
        /// <param name="request">The request the proof arrived with.</param>
        /// <param name="challenge">The challenge the server issued.</param>
        /// <param name="method">The method the caller chose.</param>
        /// <param name="proof">The values the method asked for.</param>
        /// <param name="expiresAt">When the confirmation ends, on success.</param>
        /// <returns>The outcome.</returns>
        ElevationResult Elevate(IRequest request, string challenge, string method,
            IReadOnlyDictionary<string, string> proof, out DateTimeOffset expiresAt);

        /// <summary>
        /// Ends every confirmation the caller of a request holds.
        /// </summary>
        /// <param name="request">The request.</param>
        void Drop(IRequest request);
    }
}
