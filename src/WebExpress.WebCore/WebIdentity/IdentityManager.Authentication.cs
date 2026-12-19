using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebMetrics;
using WebExpress.WebCore.WebMetrics.Model;

namespace WebExpress.WebCore.WebIdentity
{
    /// <summary>
    /// Connects credential issuance and request verification without retaining an identity in session state.
    /// </summary>
    public partial class IdentityManager
    {
        /// <summary>
        /// Prevents insecure origins and sibling domains from planting an authentication cookie.
        /// </summary>
        public const string AccessCookieName = "__Host-wx-access";

        /// <summary>
        /// Allows a narrow cookie path while retaining the browser's Secure-prefix protection.
        /// </summary>
        public const string RefreshCookieName = "__Secure-wx-refresh";
        internal const string DevelopmentAccessCookieName = "wx-access";
        internal const string DevelopmentRefreshCookieName = "wx-refresh";

        /// <summary>
        /// Names the one authentication cookie a page's script may read. Both credentials stay
        /// unreadable, so without it the script could not tell whether a grant exists or when the
        /// access credential runs out; it carries the application and that deadline, nothing secret.
        /// </summary>
        public const string RenewalHintCookieName = "__Host-wx-auth-renew";
        internal const string DevelopmentRenewalHintCookieName = "wx-auth-renew";

        /// <summary>
        /// Keeps secure transport mandatory unless the deployment explicitly opts into development HTTP.
        /// </summary>
        internal bool RequiresHttps => _httpServerContext.Configuration.GetValue("WebExpress:Authentication:RequireHttps", true);

        /// <summary>
        /// Separates development cookies from the browser-enforced production cookie namespace.
        /// </summary>
        private string AccessCookie => RequiresHttps ? AccessCookieName : DevelopmentAccessCookieName;

        /// <summary>
        /// Keeps development renewal credentials outside the protected production cookie namespace.
        /// </summary>
        private string RefreshCookie => RequiresHttps ? RefreshCookieName : DevelopmentRefreshCookieName;

        /// <summary>
        /// Keeps the development renewal hint outside the protected production cookie namespace.
        /// </summary>
        private string RenewalHintCookie => RequiresHttps ? RenewalHintCookieName : DevelopmentRenewalHintCookieName;
        /// <summary>
        /// Keeps refresh credentials out of ordinary application requests.
        /// </summary>
        public const string RefreshPath = "/api/auth/refresh";

        private readonly ConditionalWeakTable<IRequest, AuthenticationState> _authenticationStates = new();

        /// <summary>
        /// Gets the framework series for logins and active users, resolved on use because the
        /// metrics manager is created after this manager.
        /// </summary>
        internal FrameworkMetrics Metrics => (_componentHub?.MetricsManager as MetricsManager)?.Framework;

        /// <summary>
        /// Keeps pending authentication changes local to one HTTP request.
        /// </summary>
        private sealed class AuthenticationState
        {
            internal IIdentity Identity;
            internal IdentityTokenPair Pair;
            internal bool Changed;

            // the login grant behind the identity; null for a personal access token, which no
            // interactive confirmation can be bound to
            internal string Grant;

            // the end every credential of the grant shares
            internal DateTimeOffset? GrantExpiresAt;

            /// <summary>
            /// Takes the grant and its end from an access token, or clears both.
            /// </summary>
            /// <param name="token">The access token, or null.</param>
            internal void TakeGrant(string token)
            {
                (Grant, GrantExpiresAt) = GrantOf(token);
            }
        }

        /// <summary>
        /// Gets the elevation manager, resolved on use because it is created after this manager.
        /// </summary>
        private WebElevation.ElevationManager ElevationManager => _componentHub?.ElevationManager as WebElevation.ElevationManager;

        /// <summary>
        /// Converts a verified identity into a credential-free snapshot and queues protected token cookies.
        /// </summary>
        /// <param name="identity">The verified identity whose authorization snapshot is being processed.</param>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <param name="rememberMe">Whether browser credentials persist beyond the browser session.</param>
        /// <returns>The issued token pair, or null when no identity was authenticated.</returns>
        public IdentityTokenPair Login(IIdentity identity, IRequest request, bool rememberMe = true)
        {
            if (identity is null) { return null; }
            ArgumentNullException.ThrowIfNull(request);
            var snapshot = Snapshot(identity, request.ApplicationContext);
            var pair = Issue(snapshot, request.ApplicationContext, rememberMe);
            var state = _authenticationStates.GetOrCreateValue(request);
            state.Identity = snapshot;
            state.Pair = pair;
            state.TakeGrant(pair.AccessToken);
            state.Changed = true;
            RegenerateSession(request);
            ElevationManager?.EndGrant(request);
            Metrics?.Logins.Increment("success");
            Metrics?.RecordActiveUser(snapshot.Id);
            return pair;
        }

        /// <summary>
        /// Rotates the refresh credential without extending the original grant or creating a session.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <returns>The rotated token pair, or null when validation or replay protection rejects renewal.</returns>
        public IdentityTokenPair Refresh(IRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            var pair = Refresh(CookieValue(request, RefreshCookie), request.ApplicationContext);
            var state = _authenticationStates.GetOrCreateValue(request);
            if (pair is null)
            {
                // a grant that cannot be renewed is over; removing its cookies, the hint among them,
                // keeps the page's script from asking again on every page
                state.Identity = null;
                state.Pair = null;
                state.TakeGrant(null);
                state.Changed = true;
                return null;
            }
            // a grant that may no longer act is not renewed either; its cookies are removed as above
            state.Identity = Confirm(ValidateAccessToken(pair.AccessToken, request.ApplicationContext), pair.AccessToken, request);
            state.Pair = state.Identity is not null ? pair : null;
            state.TakeGrant(state.Identity is not null ? pair.AccessToken : null);
            state.Changed = true;
            return state.Pair;
        }

        /// <summary>
        /// Clears browser credentials and revokes future renewal while issued access tokens expire naturally.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        public void Logout(IRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            RevokeGrant(CookieValue(request, AccessCookie), request.ApplicationContext);
            RevokeRefreshGrant(CookieValue(request, RefreshCookie), request.ApplicationContext);
            var state = _authenticationStates.GetOrCreateValue(request);
            state.Identity = null;
            state.Pair = null;
            state.TakeGrant(null);
            state.Changed = true;
            RegenerateSession(request);
            ElevationManager?.EndGrant(request);
            Metrics?.Logouts.Increment();
        }

        /// <summary>
        /// Returns the login grant behind the identity of a request - the one thing an
        /// interactive confirmation of a privileged action can be bound to. A personal access
        /// token has no grant: nobody is there to confirm anything.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <returns>The grant, or null when the request is anonymous or carries a personal access token.</returns>
        internal string GetCurrentGrant(IRequest request)
        {
            if (GetCurrentIdentity(request) is null || !_authenticationStates.TryGetValue(request, out var state))
            {
                return null;
            }

            return state.Grant;
        }

        /// <summary>
        /// Returns when the login grant behind the identity of a request ends. Markers bound to
        /// the grant are kept until then: past it, nothing bound to the grant is accepted anyway.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <returns>The end of the grant, or null when the request carries none.</returns>
        internal DateTimeOffset? GetCurrentGrantExpiry(IRequest request)
        {
            return GetCurrentGrant(request) is not null && _authenticationStates.TryGetValue(request, out var state)
                ? state.GrantExpiresAt
                : null;
        }

        /// <summary>
        /// Reads the grant claim of an access token this manager verified or issued, and the end
        /// the grant shares with every credential issued for it.
        /// </summary>
        /// <param name="token">The access token.</param>
        /// <returns>The grant and its end, or nulls.</returns>
        private static (string Grant, DateTimeOffset? ExpiresAt) GrantOf(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return (null, null);
            }

            var jwt = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(token);

            if (!jwt.TryGetPayloadValue<string>("grant", out var grant) || string.IsNullOrEmpty(grant))
            {
                return (null, null);
            }

            return (grant, jwt.TryGetPayloadValue<long>("grant_exp", out var expires) ? DateTimeOffset.FromUnixTimeSeconds(expires) : null);
        }

        /// <summary>
        /// Gives the session of a request a new id when its privilege changes.
        /// </summary>
        /// <remarks>
        /// The session id survived the sign-in, so an id an attacker planted in the victim's
        /// browser before - or observed - named the authenticated session afterwards (session
        /// fixation). The old id stops resolving; the response carries the new one.
        /// </remarks>
        /// <param name="request">The request that signs in or out.</param>
        private void RegenerateSession(IRequest request)
        {
            if (request is RequestBase concrete && concrete.ExistingSession is { } session)
            {
                _componentHub?.SessionManager?.RegenerateId(session);
            }
        }

        /// <summary>
        /// Authenticates each request from a signed cookie or an explicitly supplied personal bearer credential.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <returns>The verified request identity, or null when no accepted credential authenticates it.</returns>
        public IIdentity GetCurrentIdentity(IRequest request)
        {
            if (request?.ApplicationContext is null) { return null; }
            if (_authenticationStates.TryGetValue(request, out var state)) { return state.Identity; }
            var identity = Confirm(AuthenticateRequest(request, out var token), token, request);
            if (identity is not null)
            {
                Metrics?.RecordActiveUser(identity.Id);
            }
            // kept for the rest of the request: a page checks policies once per protected fragment, and
            // each check would otherwise verify the signature again. unchanged state queues no cookies
            var current = _authenticationStates.GetOrCreateValue(request);
            current.Identity = identity;
            // only the browser credential belongs to a sign-in; a bearer token carries no grant
            current.TakeGrant(identity is not null && request.Header.Authorization is null ? token : null);
            return identity;
        }

        /// <summary>
        /// Verifies the credential a request carries, preferring an explicit authorization header over the browser cookie.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <param name="token">The credential the request carries, or null.</param>
        /// <returns>The verified request identity, or null when no accepted credential authenticates it.</returns>
        private IIdentity AuthenticateRequest(IRequest request, out string token)
        {
            var authorization = request.Header.Authorization;
            // an explicit, invalid authorization header must never fall back to browser credentials
            if (authorization is not null)
            {
                token = authorization.Token;
                return string.Equals(authorization.Type, "Bearer", StringComparison.OrdinalIgnoreCase)
                    ? ValidatePersonalAccessToken(authorization.Token, request.ApplicationContext) : null;
            }
            token = CookieValue(request, AccessCookie);
            return token is null ? null : ValidateAccessToken(token, request.ApplicationContext);
        }

        /// <summary>
        /// Creates an explicitly bounded credential whose permissions cannot exceed the owning identity.
        /// </summary>
        /// <param name="identity">The verified identity whose authorization snapshot is being processed.</param>
        /// <param name="applicationContext">The application context that owns the requested operation.</param>
        /// <param name="lifetime">The explicit validity period requested for the personal credential.</param>
        /// <param name="permissions">The requested permission identifiers, limited to the owner's grants.</param>
        /// <returns>The signed personal credential with the requested authorized permissions.</returns>
        public string CreatePersonalAccessToken(IIdentity identity, IApplicationContext applicationContext,
            TimeSpan lifetime, IEnumerable<string> permissions)
        {
            return SignPersonalAccessToken(Snapshot(identity, applicationContext), applicationContext, lifetime, permissions);
        }

        /// <summary>
        /// Applies queued credential changes to the outgoing response while keeping tokens out of its body.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <param name="response">The outgoing response governed by the authentication transport contract.</param>
        public void ApplyAuthenticationCookies(IRequest request, IResponse response)
        {
            // confirmations of privileged actions travel with the sign-in they are bound to
            ElevationManager?.ApplyElevationCookies(request, response);
            if (request is null || response is null || !_authenticationStates.TryGetValue(request, out var state) || !state.Changed) { return; }
            response.Header.CacheControl = "no-store";
            var expiration = state.Pair?.RememberMe == true ? state.Pair.RefreshTokenExpiresAt : (DateTimeOffset?)null;
            // an expired access credential still identifies the grant for logout; validation always enforces its signed expiry
            response.Header.Cookies.Add(CreateCookie(AccessCookie, state.Pair?.AccessToken, "/", expiration, RequiresHttps));
            response.Header.Cookies.Add(CreateCookie(RefreshCookie, state.Pair?.RefreshToken, RefreshPath, expiration, RequiresHttps));
            // only the own scripts ever renew the grant, so no cross-site request needs the refresh token
            response.Header.CookieSameSite[RefreshCookie] = Microsoft.AspNetCore.Http.SameSiteMode.Strict;

            // lives as long as the refresh cookie, so the script still finds it on a page rendered
            // after the access credential ran out (an idle tab, a restarted server) and can renew there
            var hint = state.Pair is null ? null
                : request.ApplicationContext?.ApplicationId + ":" + state.Pair.AccessTokenExpiresAt.ToUnixTimeSeconds();
            var hintCookie = CreateCookie(RenewalHintCookie, hint, "/", expiration, RequiresHttps);
            hintCookie.HttpOnly = false;
            response.Header.Cookies.Add(hintCookie);
        }

        /// <summary>
        /// Applies protected cookie attributes and an expired deadline when removing a credential.
        /// </summary>
        /// <param name="name">The exact cookie or claim name to inspect.</param>
        /// <param name="value">The value being validated or placed in the protected response.</param>
        /// <param name="path">The route or cookie path that constrains credential use.</param>
        /// <param name="expiration">The cookie deadline, or null for a browser session cookie. A null value always deletes the cookie.</param>
        /// <param name="secure">Whether the browser must restrict the cookie to HTTPS transport.</param>
        /// <returns>The protected authentication cookie or its deletion counterpart.</returns>
        internal static Cookie CreateCookie(string name, string value, string path, DateTimeOffset? expiration, bool secure = true)
        {
            return new Cookie(name, value ?? "", path)
            {
                Secure = secure,
                HttpOnly = true,
                Expires = value is null ? DateTime.UnixEpoch : expiration?.UtcDateTime ?? DateTime.MinValue
            };
        }

        /// <summary>
        /// Rejects duplicate credentials so browser cookie ordering cannot determine the authenticated identity.
        /// </summary>
        /// <param name="request">The HTTP request whose authentication context is being evaluated.</param>
        /// <param name="name">The exact cookie or claim name to inspect.</param>
        /// <returns>The matching cookie value, or null when absent or ambiguous.</returns>
        internal static string CookieValue(IRequest request, string name)
        {
            var cookies = request.Header.Cookies.Where(x => x.Name == name).ToArray();
            return cookies.Length == 1 ? cookies[0].Value : null;
        }

        /// <summary>
        /// Captures effective authorization before mutable provider state crosses the token boundary.
        /// </summary>
        /// <param name="identity">The verified identity whose authorization snapshot is being processed.</param>
        /// <param name="application">The application whose provider bindings or authorization definitions apply.</param>
        /// <returns>The immutable identity containing the effective authorization claims.</returns>
        private Identity Snapshot(IIdentity identity, IApplicationContext application)
        {
            ArgumentNullException.ThrowIfNull(identity);
            ArgumentNullException.ThrowIfNull(application);
            var permissions = identity.Permissions.Concat(Permissions.Where(x => x.ApplicationContext == application &&
                (CheckAccess(application, identity, x.Permission) ||
                 identity.PolicyNames.Any(policy => CheckAccess(application, policy, x.Permission))))
                .Select(x => x.Permission.FullName));
            return new Identity(identity.Id, identity.Name, identity.Email, identity.Roles, permissions, identity.PolicyNames);
        }
    }
}
