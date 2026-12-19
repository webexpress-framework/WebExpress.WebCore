using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebEndpoint;
using WebExpress.WebCore.WebIdentity;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebPlugin;
using WebExpress.WebCore.WebSettingPage;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Asks the caller to confirm a privileged action right before it runs and keeps the
    /// confirmation bound to the sign-in, the action and the resource it was given for.
    /// </summary>
    /// <remarks>
    /// Nothing about a confirmation lives on the server but replay and revocation markers: the
    /// challenge and the confirmations are tokens signed by the same authority as the sign-in,
    /// so every instance of a deployment honors them, and the markers live in the token store of
    /// the application, which every instance shares.
    /// </remarks>
    public sealed class ElevationManager : IElevationManager
    {
        /// <summary>
        /// How long a confirmation lasts when its action does not say.
        /// </summary>
        public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The longest a confirmation may last, whatever its action says.
        /// </summary>
        public static readonly TimeSpan MaximumLifetime = TimeSpan.FromHours(1);

        /// <summary>
        /// The longest a confirmation may be kept alive by use. Every use extends it by the
        /// lifetime of its action, so the user working under it is not interrupted; past this
        /// span it ends anyway, so a confirmation is given again at least once a working day
        /// and a copied cookie cannot be kept alive for good.
        /// </summary>
        public static readonly TimeSpan MaximumSpan = TimeSpan.FromHours(8);

        /// <summary>
        /// How long the caller has to answer a challenge.
        /// </summary>
        public static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);

        /// <summary>
        /// How many wrong proofs an identity may give within <see cref="FailureWindow"/>.
        /// </summary>
        public const int MaximumFailures = 5;

        /// <summary>
        /// The window wrong proofs are counted in. Counted per identity, not per client: whoever
        /// holds a stolen sign-in can ask from any number of addresses, and the password behind
        /// it is what they guess.
        /// </summary>
        public static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(5);

        // successful proofs give their attempt back, so a caller confirming many actions in a row
        // is never throttled; this many attempts in one window are counted at most
        private const int MaximumAttempts = 64;

        // a sign-in that gave its confirmations up this often confirms nothing more: a counter
        // without an end would let one grant make the store scan without an end
        private const int MaximumGenerations = 256;

        /// <summary>
        /// Names the response header that marks an answer as a challenge and the request header a
        /// script sends to say it can prompt the caller, so a page it loads is answered with the
        /// challenge rather than with a page explaining that the address needs one.
        /// </summary>
        public const string HeaderName = "X-WebExpress-Elevation";

        /// <summary>
        /// The prefix of the confirmation cookie; the secure prefix keeps insecure origins and
        /// sibling domains from planting one.
        /// </summary>
        public const string CookiePrefix = "__Host-wx-elevation-";
        internal const string DevelopmentCookiePrefix = "wx-elevation-";

        // a confirmation covers one action, so a cookie holding many keeps several confirmed
        // actions alive at once; the bound keeps it well below the browser's cookie size limit
        private const int MaximumEntries = 8;
        private const string ChallengePurpose = "elevation-challenge";
        private const string ElevationPurpose = "elevation";

        private readonly IComponentHub _componentHub;
        private readonly IHttpServerContext _httpServerContext;
        private readonly Lock _lock = new();
        private readonly List<PrivilegedActionContext> _actions = [];
        private readonly List<(IPluginContext Plugin, IApplicationContext Application, IElevationVerifier Verifier)> _verifiers = [];
        private readonly IElevationVerifier[] _builtInVerifiers;

        /// <summary>
        /// The actions of the framework itself; they belong to no plugin, so being described on
        /// first use is their registration and no oversight worth a warning.
        /// </summary>
        private static readonly Type[] _builtInActions = [typeof(ManageSettingsAction)];
        private readonly ConditionalWeakTable<IRequest, ElevationState> _states = new();

        /// <summary>
        /// Announces every step in the life of a confirmation, for an audit trail.
        /// </summary>
        public event EventHandler<ElevationAuditEventArgs> Audited;

        /// <summary>
        /// Gets the privileged actions of every application.
        /// </summary>
        public IEnumerable<IPrivilegedActionContext> Actions
        {
            get
            {
                lock (_lock)
                {
                    return [.. _actions.Where(x => x.PluginContext is not null)];
                }
            }
        }

        /// <summary>
        /// Gets the identity manager, which signs the tokens and knows the caller's sign-in.
        /// </summary>
        private IdentityManager IdentityManager => _componentHub?.IdentityManager as IdentityManager;

        /// <summary>
        /// Gets the clock of the identity manager, so a confirmation and the sign-in it is bound
        /// to see the same time.
        /// </summary>
        private TimeProvider Clock => IdentityManager?.Clock ?? TimeProvider.System;

        /// <summary>
        /// Keeps the confirmations of one request: read from its cookie once, changed by the
        /// request, written into its response.
        /// </summary>
        private sealed class ElevationState
        {
            internal List<Entry> Entries = [];
            internal bool Changed;
        }

        /// <summary>
        /// One confirmation in force.
        /// </summary>
        /// <param name="Id">The id its replay and revocation markers carry.</param>
        /// <param name="ConfirmedAt">When it was given; use extends it no further than <see cref="MaximumSpan"/> past this.</param>
        /// <param name="ExpiresAt">When it ends unless it is used before.</param>
        /// <param name="SingleUse">Whether the first execution spends it.</param>
        /// <param name="Action">The full name of the action type.</param>
        /// <param name="Subject">The key of the resource, empty for the action as a whole.</param>
        /// <param name="Generation">How often the confirmations of the grant had been given up when it was given.</param>
        private sealed record Entry(string Id, DateTimeOffset ConfirmedAt, DateTimeOffset ExpiresAt, bool SingleUse, string Action, string Subject, int Generation)
        {
            /// <summary>
            /// Gets the moment past which no use extends the entry.
            /// </summary>
            internal DateTimeOffset Horizon => ConfirmedAt + MaximumSpan;

            /// <summary>
            /// Writes the entry as one token claim value.
            /// </summary>
            /// <returns>The serialized entry.</returns>
            internal string Serialize() => string.Join('|', Id, ConfirmedAt.ToUnixTimeSeconds(), ExpiresAt.ToUnixTimeSeconds(), SingleUse ? "1" : "0", Action, Subject, Generation);

            /// <summary>
            /// Reads an entry from a verified token claim value.
            /// </summary>
            /// <param name="value">The serialized entry.</param>
            /// <returns>The entry, or null when the value is malformed.</returns>
            internal static Entry Parse(string value)
            {
                var parts = value?.Split('|');

                if (parts is not { Length: 7 } || string.IsNullOrEmpty(parts[0]) || string.IsNullOrEmpty(parts[4]) ||
                    !long.TryParse(parts[1], out var confirmed) || !long.TryParse(parts[2], out var expires) ||
                    parts[3] is not ("0" or "1") || !int.TryParse(parts[6], out var generation) || generation < 0)
                {
                    return null;
                }

                return new Entry(parts[0], DateTimeOffset.FromUnixTimeSeconds(confirmed), DateTimeOffset.FromUnixTimeSeconds(expires),
                    parts[3] == "1", parts[4], parts[5], generation);
            }
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="componentHub">The component hub.</param>
        /// <param name="httpServerContext">The reference to the context of the host.</param>
        [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Used via Reflection.")]
        private ElevationManager(IComponentHub componentHub, IHttpServerContext httpServerContext)
        {
            _componentHub = componentHub;
            _httpServerContext = httpServerContext;
            _builtInVerifiers = [new ConsentElevationVerifier(), new PasswordElevationVerifier(componentHub)];

            _componentHub?.PluginManager?.AddPlugin += OnAddPlugin;
            _componentHub?.PluginManager?.RemovePlugin += OnRemovePlugin;
            _componentHub?.ApplicationManager?.AddApplication += OnAddApplication;
            _componentHub?.ApplicationManager?.RemoveApplication += OnRemoveApplication;

            _httpServerContext?.Log?.Debug
            (
                I18N.Translate("webexpress.webcore:elevation.initialization")
            );
        }

        /// <summary>
        /// Returns the action of the type in an application, described from its attributes when
        /// the discovery did not register it.
        /// </summary>
        /// <param name="applicationContext">The application.</param>
        /// <param name="action">The action type.</param>
        /// <returns>The action context.</returns>
        public IPrivilegedActionContext GetAction(IApplicationContext applicationContext, Type action)
        {
            ArgumentNullException.ThrowIfNull(action);

            if (!typeof(IPrivilegedAction).IsAssignableFrom(action))
            {
                throw new ArgumentException($"'{action.FullName}' is not a privileged action.", nameof(action));
            }

            lock (_lock)
            {
                var known = _actions.FirstOrDefault(x => x.Action == action && x.ApplicationContext == applicationContext);

                if (known is not null)
                {
                    return known;
                }

                var described = Describe(action, null, applicationContext);
                _actions.Add(described);

                if (!_builtInActions.Contains(action))
                {
                    _httpServerContext?.Log?.Warning
                    (
                        I18N.Translate("webexpress.webcore:elevation.unregisteredaction", action.FullName, applicationContext?.ApplicationId)
                    );
                }

                return described;
            }
        }

        /// <summary>
        /// Returns the verifiers an application offers: those of its plugins first, so a plugin
        /// can replace a method of the framework, then the framework's own.
        /// </summary>
        /// <param name="applicationContext">The application.</param>
        /// <returns>The verifiers, one per method.</returns>
        public IEnumerable<IElevationVerifier> GetVerifiers(IApplicationContext applicationContext)
        {
            List<IElevationVerifier> own;

            lock (_lock)
            {
                own = [.. _verifiers.Where(x => x.Application == applicationContext).Select(x => x.Verifier)];
            }

            return own.Concat(_builtInVerifiers)
                .Where(x => !string.IsNullOrWhiteSpace(x.Method))
                .DistinctBy(x => x.Method, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>
        /// Adds a verifier to an application.
        /// </summary>
        /// <param name="verifier">The verifier.</param>
        /// <param name="applicationContext">The application.</param>
        public void RegisterVerifier(IElevationVerifier verifier, IApplicationContext applicationContext)
        {
            ArgumentNullException.ThrowIfNull(verifier);
            ArgumentNullException.ThrowIfNull(applicationContext);

            lock (_lock)
            {
                if (!_verifiers.Any(x => x.Application == applicationContext && ReferenceEquals(x.Verifier, verifier)))
                {
                    _verifiers.Add((null, applicationContext, verifier));
                }
            }
        }

        /// <summary>
        /// Removes a verifier from an application.
        /// </summary>
        /// <param name="verifier">The verifier.</param>
        /// <param name="applicationContext">The application it was added to.</param>
        /// <returns>True when the verifier was registered.</returns>
        public bool UnregisterVerifier(IElevationVerifier verifier, IApplicationContext applicationContext)
        {
            lock (_lock)
            {
                return _verifiers.RemoveAll(x => x.Application == applicationContext && ReferenceEquals(x.Verifier, verifier)) > 0;
            }
        }

        /// <summary>
        /// Tells whether the caller has confirmed the action, without spending a confirmation.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action type.</param>
        /// <param name="subject">The resource the action concerns, or null for the action as a whole.</param>
        /// <returns>True when a confirmation is in force.</returns>
        public bool IsElevated(IRequest request, Type action, string subject = null)
        {
            ArgumentNullException.ThrowIfNull(request);

            return TryUse(request, GetAction(request.ApplicationContext, action), subject, consume: false);
        }

        /// <summary>
        /// Tells whether the caller holds any confirmation of the action, whatever its resource.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action type.</param>
        /// <returns>True when at least one confirmation of the action is in force.</returns>
        public bool HoldsElevation(IRequest request, Type action)
        {
            ArgumentNullException.ThrowIfNull(request);

            return EntriesInForce(request, GetAction(request.ApplicationContext, action)).Any();
        }

        /// <summary>
        /// Requires the caller to have confirmed the action and spends a single-use confirmation.
        /// </summary>
        /// <typeparam name="TAction">The action type.</typeparam>
        /// <param name="request">The request.</param>
        /// <param name="subject">The resource the action concerns, or null for the action as a whole.</param>
        public void Demand<TAction>(IRequest request, string subject = null)
            where TAction : IPrivilegedAction
        {
            Demand(request, typeof(TAction), subject);
        }

        /// <summary>
        /// Requires the caller to have confirmed the action and spends a single-use confirmation.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action type.</param>
        /// <param name="subject">The resource the action concerns, or null for the action as a whole.</param>
        public void Demand(IRequest request, Type action, string subject = null)
        {
            ArgumentNullException.ThrowIfNull(request);

            var context = GetAction(request.ApplicationContext, action);

            if (!TryUse(request, context, subject, consume: true))
            {
                throw new ElevationRequiredException(new ElevationDemand(context, subject));
            }
        }

        /// <summary>
        /// Checks the elevation requirements an endpoint declares for the method of a request.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="endpointContext">The endpoint the request is addressed to.</param>
        /// <returns>The first confirmation that is missing, or null when the request may proceed.</returns>
        public ElevationDemand CheckElevation(IRequest request, IEndpointContext endpointContext)
        {
            ArgumentNullException.ThrowIfNull(request);

            var required = (endpointContext?.Attributes ?? [])
                .OfType<IElevationAttribute>()
                .Where(x => x.Method is null || x.Method == request.Method)
                .Select(x => x.Action)
                .Distinct()
                .Select(x => GetAction(endpointContext.ApplicationContext ?? request.ApplicationContext, x))
                .ToArray();

            // every requirement is checked before any is spent, so a request that lacks the second
            // confirmation does not waste the first single-use one
            var missing = required.FirstOrDefault(x => !TryUse(request, x, null, consume: false));

            if (missing is not null)
            {
                return new ElevationDemand(missing);
            }

            missing = required.FirstOrDefault(x => !TryUse(request, x, null, consume: true));

            return missing is null ? null : new ElevationDemand(missing);
        }

        /// <summary>
        /// Builds the answer to a request that lacks a confirmation.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="demand">The missing confirmation.</param>
        /// <returns>The challenge, or a refusal when the caller cannot be asked.</returns>
        public IResponse CreateElevationResponse(IRequest request, ElevationDemand demand)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(demand);

            var identityManager = IdentityManager;
            var identity = identityManager?.GetCurrentIdentity(request);

            if (identity is null)
            {
                var anonymous = new ResponseUnauthorized();
                anonymous.Header.WWWAuthenticate = false;

                return Json(anonymous, new { error = "authentication_required" });
            }

            var application = request.ApplicationContext ?? demand.Action.ApplicationContext;
            var grant = identityManager.GetCurrentGrant(request);
            var verification = Context(request, identity, demand.Action, demand.Subject);
            var verifier = Choose(verification);

            // a personal access token has no grant: nobody is there to ask, and the action is
            // refused rather than confirmed on the caller's behalf
            if (grant is null || verifier is null || TokenStore(application) is null ||
                !identityManager.IsAuthenticationConfigured(application))
            {
                Audit(ElevationAuditOutcome.Rejected, request, identity, demand.Action, demand.Subject, null);

                return Json(new ResponseForbidden(), new { error = "elevation_unavailable" });
            }

            var expires = Clock.GetUtcNow() + ChallengeLifetime;
            var claims = new Dictionary<string, object>
            {
                ["sub"] = identity.Id.ToString(),
                ["grant"] = grant,
                ["action"] = demand.Action.Action.FullName
            };

            // the caller sees the resource in the prompt anyway; the challenge carries it so a
            // verifier can be told what exactly is being confirmed
            if (demand.Subject is not null)
            {
                claims["subject"] = demand.Subject;
            }

            var challenge = identityManager.SignElevation(claims, application, ChallengePurpose, expires);

            Audit(ElevationAuditOutcome.Challenged, request, identity, demand.Action, demand.Subject, null);

            var response = Json(new ResponseForbidden(), new
            {
                error = "elevation_required",
                elevation = new
                {
                    challenge,
                    application = application.ApplicationId,
                    action = demand.Action.Action.FullName,
                    name = Translate(request, demand.Action.Name),
                    description = Translate(request, demand.Action.Description),
                    subject = demand.Subject,
                    // the prompt says who is confirming; on a shared computer that is the
                    // question the person in front of it has to answer
                    account = identity.Name,
                    assurance = demand.Action.Assurance.ToString().ToLowerInvariant(),
                    singleUse = demand.Action.SingleUse,
                    expiresAt = expires,
                    method = new
                    {
                        method = verifier.Method,
                        name = Translate(request, verifier.Name),
                        assurance = verifier.Assurance.ToString().ToLowerInvariant(),
                        fields = (verifier.Fields ?? []).Select(f => new
                        {
                            name = f.Name,
                            kind = f.Kind,
                            label = Translate(request, f.Label)
                        })
                    }
                }
            });

            response.Header.CustomHeader[HeaderName] = "required";

            return response;
        }

        /// <summary>
        /// Confirms the action a challenge names with the proof the caller gave.
        /// </summary>
        /// <param name="request">The request the proof arrived with.</param>
        /// <param name="challenge">The challenge the server issued.</param>
        /// <param name="method">The method the caller chose.</param>
        /// <param name="proof">The values the method asked for.</param>
        /// <param name="expiresAt">When the confirmation ends, on success.</param>
        /// <returns>The outcome.</returns>
        public ElevationResult Elevate(IRequest request, string challenge, string method,
            IReadOnlyDictionary<string, string> proof, out DateTimeOffset expiresAt)
        {
            ArgumentNullException.ThrowIfNull(request);
            expiresAt = default;

            var identityManager = IdentityManager;
            var application = request.ApplicationContext;
            var identity = identityManager?.GetCurrentIdentity(request);
            var grant = identityManager?.GetCurrentGrant(request);
            var token = identity is null || grant is null || application is null
                ? null
                : identityManager.ValidateElevation(challenge, application, ChallengePurpose);

            // a challenge only confirms for the sign-in it was issued to; a copy taken from
            // another browser, or kept across a new sign-in, confirms nothing
            if (token is null ||
                token.Subject != identity.Id.ToString() ||
                !token.TryGetPayloadValue<string>("grant", out var bound) || bound != grant ||
                !token.TryGetPayloadValue<string>("action", out var actionName) ||
                FindAction(application, actionName) is not { } action)
            {
                Audit(ElevationAuditOutcome.Rejected, request, identity, null, null, method);

                return ElevationResult.Rejected;
            }

            var subject = token.TryGetPayloadValue<string>("subject", out var named) ? named : null;
            var store = TokenStore(application);
            var verification = Context(request, identity, action, subject);
            var chosen = Choose(verification);
            var verifier = chosen is not null && string.Equals(chosen.Method, method, StringComparison.Ordinal) ? chosen : null;

            if (verifier is null || store is null)
            {
                Audit(ElevationAuditOutcome.Rejected, request, identity, action, subject, method);

                return ElevationResult.Unavailable;
            }

            var attempt = IdentityTokenStoreThrottle.Reserve(store, $"elevation:{identity.Id:N}", MaximumFailures, MaximumAttempts,
                FailureWindow, Clock.GetUtcNow());

            if (attempt is null)
            {
                Audit(ElevationAuditOutcome.Rejected, request, identity, action, subject, method);

                return ElevationResult.Throttled;
            }

            if (!Verify(verifier, verification, proof))
            {
                // the challenge stays valid: a mistyped password is asked again, while guessing
                // is bounded by the reserved attempts and the challenge's short life
                Audit(ElevationAuditOutcome.Failed, request, identity, action, subject, method);

                return ElevationResult.Failed;
            }

            IdentityTokenStoreThrottle.GiveBack(store, attempt.Value);

            if (!store.TryConsume("elevation-challenge:" + token.Id, new DateTimeOffset(token.ValidTo, TimeSpan.Zero)))
            {
                Audit(ElevationAuditOutcome.Rejected, request, identity, action, subject, method);

                return ElevationResult.Rejected;
            }

            var generation = Generation(store, grant);

            if (generation >= MaximumGenerations)
            {
                Audit(ElevationAuditOutcome.Rejected, request, identity, action, subject, method);

                return ElevationResult.Unavailable;
            }

            var now = Clock.GetUtcNow();
            var entry = new Entry(Guid.NewGuid().ToString("N"), now, now + action.Lifetime, action.SingleUse, action.Action.FullName,
                SubjectKey(subject), generation);
            var state = Load(request);

            // a new confirmation replaces the one for the same action and resource, and the cookie
            // keeps the most recent ones when the caller confirms many actions in a row
            state.Entries.RemoveAll(x => x.ExpiresAt <= now || (x.Action == entry.Action && x.Subject == entry.Subject));
            state.Entries.Add(entry);

            if (state.Entries.Count > MaximumEntries)
            {
                state.Entries.RemoveRange(0, state.Entries.Count - MaximumEntries);
            }

            state.Changed = true;
            expiresAt = entry.ExpiresAt;

            Audit(ElevationAuditOutcome.Granted, request, identity, action, subject, method);

            return ElevationResult.Granted;
        }

        /// <summary>
        /// Ends every confirmation the caller of a request holds.
        /// </summary>
        /// <param name="request">The request.</param>
        public void Drop(IRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            var state = Load(request);
            var store = TokenStore(request.ApplicationContext);
            var identityManager = IdentityManager;
            var grant = identityManager?.GetCurrentGrant(request);

            if (store is not null && grant is not null)
            {
                // revoked for the sign-in rather than entry by entry: every confirmation given so
                // far ends, also one only an older copy of the cookie - or the copy another tab
                // overwrote - still carries. Kept until the grant ends, past which nothing bound
                // to it is accepted anyway
                store.Revoke(DropMarker(grant, Generation(store, grant) + 1),
                    identityManager.GetCurrentGrantExpiry(request) ?? Clock.GetUtcNow() + MaximumSpan);
            }

            state.Entries.Clear();
            state.Changed = true;

            Audit(ElevationAuditOutcome.Dropped, request, IdentityManager?.GetCurrentIdentity(request), null, null, null);
        }

        /// <summary>
        /// Forgets the confirmations of a request whose sign-in ends or begins anew. They are
        /// bound to the grant and could not be used with another one; the cookie is removed so
        /// the browser does not carry them around.
        /// </summary>
        /// <param name="request">The request that signs in or out.</param>
        internal void EndGrant(IRequest request)
        {
            if (request?.ApplicationContext is null)
            {
                return;
            }

            var name = CookieName(request.ApplicationContext, IdentityManager?.RequiresHttps ?? true);
            var state = _states.GetOrCreateValue(request);

            // a browser that holds no confirmation is sent no removal, so a sign-in answers with
            // the cookies of the sign-in alone
            state.Changed |= state.Entries.Count > 0 || request.Header.Cookies.Any(x => x.Name == name);
            state.Entries = [];
        }

        /// <summary>
        /// Writes the confirmations a request changed into its response.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="response">The response.</param>
        internal void ApplyElevationCookies(IRequest request, IResponse response)
        {
            if (request?.ApplicationContext is null || response is null ||
                !_states.TryGetValue(request, out var state) || !state.Changed)
            {
                return;
            }

            var identityManager = IdentityManager;
            var secure = identityManager?.RequiresHttps ?? true;
            var name = CookieName(request.ApplicationContext, secure);
            var identity = identityManager?.GetCurrentIdentity(request);
            var grant = identityManager?.GetCurrentGrant(request);
            string value = null;

            if (state.Entries.Count > 0 && identity is not null && grant is not null)
            {
                value = identityManager.SignElevation(new Dictionary<string, object>
                {
                    ["sub"] = identity.Id.ToString(),
                    ["grant"] = grant,
                    ["elevations"] = state.Entries.Select(x => x.Serialize()).ToArray()
                }, request.ApplicationContext, ElevationPurpose, state.Entries.Max(x => x.ExpiresAt));
            }

            response.Header.CacheControl = "no-store";
            // a session cookie: the confirmations end with the browser, and the signed deadline
            // ends each of them earlier
            response.Header.Cookies.Add(IdentityManager.CreateCookie(name, value, "/", null, secure));
            // a privileged action is never started by another site, so no cross-site request needs it
            response.Header.CookieSameSite[name] = Microsoft.AspNetCore.Http.SameSiteMode.Strict;
            state.Changed = false;
        }

        /// <summary>
        /// Returns the name of an application's confirmation cookie. Each application has its own,
        /// so confirming an action in one does not discard the confirmations of another on the
        /// same host.
        /// </summary>
        /// <param name="applicationContext">The application.</param>
        /// <param name="secure">Whether the secure prefix applies.</param>
        /// <returns>The cookie name.</returns>
        internal static string CookieName(IApplicationContext applicationContext, bool secure = true)
        {
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(applicationContext?.ApplicationId ?? "")))[..16].ToLowerInvariant();

            return (secure ? CookiePrefix : DevelopmentCookiePrefix) + key;
        }

        /// <summary>
        /// Finds the confirmation in force for an action and resource, without spending it.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action.</param>
        /// <param name="subject">The resource, or null for the action as a whole.</param>
        /// <returns>The confirmation, or null when none is in force.</returns>
        private Entry FindEntry(IRequest request, IPrivilegedActionContext action, string subject)
        {
            var key = SubjectKey(subject);

            return EntriesInForce(request, action).FirstOrDefault(x => x.Subject == key);
        }

        /// <summary>
        /// Lists the confirmations in force for an action, for every resource, without spending them.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action.</param>
        /// <returns>The confirmations, lazily checked against the token store.</returns>
        private IEnumerable<Entry> EntriesInForce(IRequest request, IPrivilegedActionContext action)
        {
            var store = TokenStore(request.ApplicationContext);

            if (store is null)
            {
                return [];
            }

            var state = Load(request);
            var now = Clock.GetUtcNow();
            var grant = IdentityManager?.GetCurrentGrant(request);

            return state.Entries.Where(x => x.Action == action.Action.FullName &&
                x.ExpiresAt > now && !store.IsRevoked("elevation:" + x.Id) &&
                !store.IsRevoked(DropMarker(grant, x.Generation + 1)));
        }

        /// <summary>
        /// Returns how often the confirmations of a sign-in were given up. The markers of a
        /// grant all live until the grant ends, so the count never skips one.
        /// </summary>
        /// <param name="store">The token store of the application.</param>
        /// <param name="grant">The sign-in.</param>
        /// <returns>The generation a confirmation given now belongs to.</returns>
        private static int Generation(IIdentityTokenStore store, string grant)
        {
            var generation = 0;

            while (generation < MaximumGenerations && store.IsRevoked(DropMarker(grant, generation + 1)))
            {
                generation++;
            }

            return generation;
        }

        /// <summary>
        /// Names the marker that ends every confirmation of a sign-in up to a generation.
        /// </summary>
        /// <param name="grant">The sign-in.</param>
        /// <param name="generation">The generation that begins with the marker.</param>
        /// <returns>The marker key.</returns>
        private static string DropMarker(string grant, int generation) => $"elevation-drop:{grant}:{generation}";

        /// <summary>
        /// Finds a confirmation in force for the action and resource and, when asked to, spends it
        /// if it is single-use or extends it otherwise.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="action">The action.</param>
        /// <param name="subject">The resource, or null for the action as a whole.</param>
        /// <param name="consume">Whether the action is about to run.</param>
        /// <returns>True when a confirmation is in force.</returns>
        private bool TryUse(IRequest request, IPrivilegedActionContext action, string subject, bool consume)
        {
            var entry = FindEntry(request, action, subject);

            if (entry is null)
            {
                return false;
            }

            if (!consume)
            {
                return true;
            }

            if (!entry.SingleUse)
            {
                // working under a confirmation keeps it alive: it ends after a pause as long as
                // its lifetime, not in the middle of the work
                var state = Load(request);
                var extended = Clock.GetUtcNow() + action.Lifetime;

                if (extended > entry.Horizon)
                {
                    extended = entry.Horizon;
                }

                if (extended > entry.ExpiresAt)
                {
                    state.Entries[state.Entries.IndexOf(entry)] = entry with { ExpiresAt = extended };
                    state.Changed = true;
                }
            }
            else
            {
                // consumed atomically, so two concurrent requests cannot both spend one confirmation;
                // the revocation then makes the spent entry visible to the non-consuming checks
                var state = Load(request);
                var store = TokenStore(request.ApplicationContext);
                var first = store.TryConsume("elevation:" + entry.Id, entry.ExpiresAt);
                store.Revoke("elevation:" + entry.Id, entry.ExpiresAt);
                state.Entries.Remove(entry);
                state.Changed = true;

                if (!first)
                {
                    return false;
                }
            }

            Audit(ElevationAuditOutcome.Used, request, IdentityManager?.GetCurrentIdentity(request), action, subject, null);

            return true;
        }

        /// <summary>
        /// Reads the confirmations of a request from its cookie, once per request.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The state of the request.</returns>
        private ElevationState Load(IRequest request)
        {
            if (_states.TryGetValue(request, out var known))
            {
                return known;
            }

            var state = _states.GetOrCreateValue(request);
            var identityManager = IdentityManager;
            var application = request.ApplicationContext;

            if (identityManager is null || application is null)
            {
                return state;
            }

            var identity = identityManager.GetCurrentIdentity(request);
            var grant = identityManager.GetCurrentGrant(request);
            var cookie = IdentityManager.CookieValue(request, CookieName(application, identityManager.RequiresHttps));

            if (identity is null || grant is null || cookie is null)
            {
                return state;
            }

            var token = identityManager.ValidateElevation(cookie, application, ElevationPurpose);

            // confirmations of an earlier sign-in, or of another identity, are not carried over
            if (token is null || token.Subject != identity.Id.ToString() ||
                !token.TryGetPayloadValue<string>("grant", out var bound) || bound != grant ||
                !token.TryGetPayloadValue<string[]>("elevations", out var entries))
            {
                return state;
            }

            state.Entries = [.. (entries ?? []).Select(Entry.Parse).Where(x => x is not null)];

            return state;
        }

        /// <summary>
        /// Finds an action of an application by the type name a token carries. The type itself is
        /// never loaded from that name, so a token names only actions the application knows.
        /// </summary>
        /// <param name="applicationContext">The application.</param>
        /// <param name="name">The full name of the action type.</param>
        /// <returns>The action, or null.</returns>
        private IPrivilegedActionContext FindAction(IApplicationContext applicationContext, string name)
        {
            lock (_lock)
            {
                var known = _actions.FirstOrDefault(x => x.ApplicationContext == applicationContext &&
                    string.Equals(x.Action.FullName, name, StringComparison.Ordinal));

                if (known is not null)
                {
                    return known;
                }
            }

            // an action of the framework is known to every instance, also to one that has not
            // used it yet: another instance may have issued the challenge being answered
            var builtIn = _builtInActions.FirstOrDefault(x => string.Equals(x.FullName, name, StringComparison.Ordinal));

            return builtIn is not null ? GetAction(applicationContext, builtIn) : null;
        }


        /// <summary>
        /// Chooses the one method the caller confirms with: the strongest that can serve them
        /// and reaches the level the action asks for. The level of an action is a minimum; a
        /// caller who can give more proves more, and a choice between a confirmation and a
        /// password would only invite the weaker one. Among equally strong methods the first
        /// wins, so a plugin's method replaces the framework's.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <returns>The method, or null when none can serve the caller.</returns>
        private IElevationVerifier Choose(ElevationVerificationContext context)
        {
            IElevationVerifier chosen = null;

            foreach (var verifier in GetVerifiers(context.ApplicationContext))
            {
                bool usable;

                try
                {
                    usable = verifier.Assurance >= context.Action.Assurance &&
                        (chosen is null || verifier.Assurance > chosen.Assurance) &&
                        verifier.CanVerify(context);
                }
                catch (Exception ex)
                {
                    // a verifier that cannot tell is not chosen; the caller is left with the others
                    _httpServerContext?.Log?.Exception(ex);
                    usable = false;
                }

                if (usable)
                {
                    chosen = verifier;
                }
            }

            return chosen;
        }

        /// <summary>
        /// Asks a verifier about a proof; a verifier that throws refuses it.
        /// </summary>
        /// <param name="verifier">The verifier.</param>
        /// <param name="context">The caller and the action.</param>
        /// <param name="proof">The values the caller gave.</param>
        /// <returns>True when the proof holds.</returns>
        private bool Verify(IElevationVerifier verifier, ElevationVerificationContext context, IReadOnlyDictionary<string, string> proof)
        {
            try
            {
                return verifier.Verify(context, proof ?? new Dictionary<string, string>());
            }
            catch (Exception ex)
            {
                _httpServerContext?.Log?.Exception(ex);

                return false;
            }
        }

        /// <summary>
        /// Builds what a verifier is asked about.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="identity">The caller.</param>
        /// <param name="action">The action.</param>
        /// <param name="subject">The resource, or null.</param>
        /// <returns>The verification context.</returns>
        private static ElevationVerificationContext Context(IRequest request, IIdentity identity, IPrivilegedActionContext action, string subject)
        {
            return new ElevationVerificationContext
            {
                Identity = identity,
                Request = request,
                ApplicationContext = request.ApplicationContext ?? action.ApplicationContext,
                Action = action,
                Subject = subject
            };
        }

        /// <summary>
        /// Turns a resource into the key a confirmation is bound to. The resource names a record
        /// of the application and may say more than a cookie should carry, so only a digest of it
        /// leaves the server.
        /// </summary>
        /// <param name="subject">The resource, or null.</param>
        /// <returns>The key, empty for the action as a whole.</returns>
        private static string SubjectKey(string subject)
        {
            if (subject is null)
            {
                return "";
            }

            return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(subject)), 0, 16)
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>
        /// Resolves the store per call, so a store replaced together with its plugin is never used afterwards.
        /// </summary>
        /// <param name="applicationContext">The application.</param>
        /// <returns>The store, or null when none is available.</returns>
        private IIdentityTokenStore TokenStore(IApplicationContext applicationContext)
        {
            return applicationContext is null ? null : _componentHub?.IdentityTokenStoreManager?.GetStore(applicationContext);
        }

        /// <summary>
        /// Translates a text for the caller; a text that is no key is shown as written.
        /// </summary>
        /// <param name="request">The request with the caller's language.</param>
        /// <param name="key">The key or text.</param>
        /// <returns>The text to show, or null.</returns>
        private string Translate(IRequest request, string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return key;
            }

            return _componentHub?.InternationalizationManager?.Translate(request, key) ?? key;
        }

        /// <summary>
        /// Announces a step in the life of a confirmation and writes it to the log. An auditor
        /// that throws does not change the outcome it was told about.
        /// </summary>
        /// <param name="outcome">What happened.</param>
        /// <param name="request">The request.</param>
        /// <param name="identity">The caller.</param>
        /// <param name="action">The action, or null.</param>
        /// <param name="subject">The resource, or null.</param>
        /// <param name="method">The method, or null.</param>
        private void Audit(ElevationAuditOutcome outcome, IRequest request, IIdentity identity, IPrivilegedActionContext action, string subject, string method)
        {
            _httpServerContext?.Log?.Info
            (
                I18N.Translate
                (
                    "webexpress.webcore:elevation.audit",
                    outcome,
                    identity?.Id.ToString() ?? "-",
                    action?.Action.FullName ?? "-",
                    method ?? "-",
                    request?.ApplicationContext?.ApplicationId ?? "-"
                )
            );

            var handlers = Audited;

            if (handlers is null)
            {
                return;
            }

            var args = new ElevationAuditEventArgs
            {
                Outcome = outcome,
                Identity = identity,
                Action = action,
                Subject = subject,
                Method = method,
                Application = request?.ApplicationContext,
                ClientAddress = request?.ClientAddress,
                Time = Clock.GetUtcNow()
            };

            foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<ElevationAuditEventArgs>>())
            {
                try
                {
                    handler(this, args);
                }
                catch (Exception ex)
                {
                    _httpServerContext?.Log?.Exception(ex);
                }
            }
        }

        /// <summary>
        /// Serializes a JSON answer.
        /// </summary>
        /// <param name="response">The response.</param>
        /// <param name="body">The body.</param>
        /// <returns>The response.</returns>
        private static IResponse Json(IResponse response, object body)
        {
            response.Header.ContentType = "application/json; charset=utf-8";
            response.Header.CacheControl = "no-store";
            response.Content = JsonSerializer.Serialize(body);

            return response;
        }

        /// <summary>
        /// Describes an action type from its attributes.
        /// </summary>
        /// <param name="type">The action type.</param>
        /// <param name="pluginContext">The plugin that defines it, or null when it was not discovered.</param>
        /// <param name="applicationContext">The application.</param>
        /// <returns>The action context.</returns>
        private PrivilegedActionContext Describe(Type type, IPluginContext pluginContext, IApplicationContext applicationContext)
        {
            var assurance = type.GetCustomAttribute<AssuranceAttribute>()?.Assurance ?? ElevationAssurance.Credential;
            var lifetime = type.GetCustomAttribute<ElevationLifetimeAttribute>()?.Lifetime ?? DefaultLifetime;

            // the confirmation of the setting pages belongs to the operator, who sets its pause
            // in the configuration instead of in code
            if (type == typeof(ManageSettingsAction) &&
                (_httpServerContext?.Host as HttpServer)?.Settings?.Security?.ElevateSettingsLifetime is { } seconds)
            {
                lifetime = TimeSpan.FromSeconds(seconds);
            }

            return new PrivilegedActionContext
            {
                ActionId = new ComponentId(type.FullName),
                Action = type,
                Name = ConstructorText<NameAttribute>(type) ?? type.Name,
                Description = ConstructorText<DescriptionAttribute>(type),
                // an undefined level would compare below every verifier; it asks for the default instead
                Assurance = Enum.IsDefined(assurance) ? assurance : ElevationAssurance.Credential,
                Lifetime = lifetime <= TimeSpan.Zero ? DefaultLifetime : lifetime > MaximumLifetime ? MaximumLifetime : lifetime,
                SingleUse = type.GetCustomAttribute<SingleUseAttribute>() is not null,
                PluginContext = pluginContext,
                ApplicationContext = applicationContext
            };
        }

        /// <summary>
        /// Reads the text an attribute was declared with; the name and description attributes keep
        /// it only in their declaration.
        /// </summary>
        /// <typeparam name="TAttribute">The attribute type.</typeparam>
        /// <param name="type">The annotated type.</param>
        /// <returns>The text, or null.</returns>
        private static string ConstructorText<TAttribute>(Type type)
        {
            return type.CustomAttributes
                .FirstOrDefault(x => x.AttributeType == typeof(TAttribute))?
                .ConstructorArguments.FirstOrDefault().Value as string;
        }

        /// <summary>
        /// Registers the actions and verifiers of a plugin for its applications.
        /// </summary>
        /// <param name="pluginContext">The plugin.</param>
        /// <param name="applicationContexts">The applications the plugin serves.</param>
        private void Register(IPluginContext pluginContext, IEnumerable<IApplicationContext> applicationContexts)
        {
            var types = pluginContext?.Assembly?.GetTypes()
                .Where(x => x.IsClass && x.IsSealed && x.IsPublic && !x.ContainsGenericParameters)
                .ToArray() ?? [];
            var actionTypes = types.Where(typeof(IPrivilegedAction).IsAssignableFrom).ToArray();
            var verifierTypes = types.Where(typeof(IElevationVerifier).IsAssignableFrom).ToArray();

            foreach (var applicationContext in applicationContexts ?? [])
            {
                foreach (var type in actionTypes)
                {
                    lock (_lock)
                    {
                        // an action described on first use before its plugin was seen gets its plugin now
                        _actions.RemoveAll(x => x.Action == type && x.ApplicationContext == applicationContext && x.PluginContext is null);

                        if (_actions.Any(x => x.Action == type && x.ApplicationContext == applicationContext))
                        {
                            continue;
                        }

                        _actions.Add(Describe(type, pluginContext, applicationContext));
                    }

                    _httpServerContext?.Log?.Debug
                    (
                        I18N.Translate("webexpress.webcore:elevation.registeraction", type.FullName, applicationContext.ApplicationId)
                    );
                }

                foreach (var type in verifierTypes)
                {
                    lock (_lock)
                    {
                        if (_verifiers.Any(x => x.Plugin == pluginContext && x.Application == applicationContext && x.Verifier.GetType() == type))
                        {
                            continue;
                        }
                    }

                    var verifier = CreateVerifier(type, pluginContext, applicationContext);

                    if (verifier is null)
                    {
                        continue;
                    }

                    lock (_lock)
                    {
                        _verifiers.Add((pluginContext, applicationContext, verifier));
                    }
                }
            }
        }

        /// <summary>
        /// Constructs a verifier for an application. A verifier that cannot be constructed is
        /// left out and logged: a method that is not offered makes confirmations harder, never
        /// easier.
        /// </summary>
        /// <param name="type">The verifier type.</param>
        /// <param name="pluginContext">The plugin that defines it.</param>
        /// <param name="applicationContext">The application.</param>
        /// <returns>The verifier, or null.</returns>
        private IElevationVerifier CreateVerifier(Type type, IPluginContext pluginContext, IApplicationContext applicationContext)
        {
            var dependencies = new object[] { _componentHub, _httpServerContext, applicationContext, pluginContext };
            var constructor = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .OrderByDescending(x => x.GetParameters().Length)
                .FirstOrDefault(x => x.GetParameters().All(p => dependencies.Any(p.ParameterType.IsInstanceOfType)));

            try
            {
                if (constructor is not null)
                {
                    return (IElevationVerifier)constructor.Invoke([.. constructor.GetParameters()
                        .Select(p => dependencies.First(p.ParameterType.IsInstanceOfType))]);
                }
            }
            catch (Exception ex)
            {
                _httpServerContext?.Log?.Exception(ex is TargetInvocationException { InnerException: { } inner } ? inner : ex);
            }

            _httpServerContext?.Log?.Error
            (
                I18N.Translate("webexpress.webcore:elevation.verifierfailed", type.FullName, applicationContext?.ApplicationId)
            );

            return null;
        }

        /// <summary>
        /// Drops the actions and verifiers of a removed plugin or application.
        /// </summary>
        /// <param name="pluginContext">The removed plugin, or null.</param>
        /// <param name="applicationContext">The removed application, or null.</param>
        private void Remove(IPluginContext pluginContext, IApplicationContext applicationContext)
        {
            lock (_lock)
            {
                _actions.RemoveAll(x => (pluginContext is not null && x.PluginContext == pluginContext) ||
                    (applicationContext is not null && x.ApplicationContext == applicationContext));
                _verifiers.RemoveAll(x => (pluginContext is not null && x.Plugin == pluginContext) ||
                    (applicationContext is not null && x.Application == applicationContext));
            }
        }

        /// <summary>
        /// Registers the actions and verifiers of an added plugin.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The plugin.</param>
        private void OnAddPlugin(object sender, IPluginContext e)
        {
            Register(e, _componentHub.GetBoundApplications(e));
        }

        /// <summary>
        /// Drops the actions and verifiers of a removed plugin.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The plugin.</param>
        private void OnRemovePlugin(object sender, IPluginContext e)
        {
            Remove(e, null);
        }

        /// <summary>
        /// Registers the actions and verifiers of the plugins an added application uses.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The application.</param>
        private void OnAddApplication(object sender, IApplicationContext e)
        {
            foreach (var pluginContext in _componentHub?.PluginManager?.GetPlugins(e) ?? [])
            {
                Register(pluginContext, [e]);
            }
        }

        /// <summary>
        /// Drops the actions and verifiers of a removed application.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The application.</param>
        private void OnRemoveApplication(object sender, IApplicationContext e)
        {
            Remove(null, e);
        }

        /// <summary>
        /// Release of unmanaged resources reserved during use.
        /// </summary>
        public void Dispose()
        {
            GC.SuppressFinalize(this);
        }
    }
}
