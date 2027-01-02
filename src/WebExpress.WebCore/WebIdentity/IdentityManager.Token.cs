using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebSetting;

namespace WebExpress.WebCore.WebIdentity
{
    /// <summary>
    /// Enforces disjoint trust rules for access, refresh, and personal credentials.
    /// Access verification needs only the shared signing configuration and the signed claims; replay
    /// and revocation markers live in the store that <see cref="IIdentityTokenStoreManager"/> binds to
    /// the application the credential was issued for, which every application of its group consults.
    /// </summary>
    public partial class IdentityManager
    {
        private readonly JsonWebTokenHandler _tokenHandler = new() { MaximumTokenSizeInBytes = 16384 };
        private readonly object _authorityGate = new();
        private TokenAuthority _authority;
        private string _reportedAuthorityError;

        /// <summary>
        /// The signing key in the settings files of the source repositories.
        /// </summary>
        internal const string DevelopmentSigningKey = "V2ViRXhwcmVzcy1EZXZlbG9wbWVudC1Pbmx5LUtleSEh";

        /// <summary>
        /// Holds the validated trust boundary so weak secrets are rejected before any credential is signed.
        /// </summary>
        /// <param name="Signing">The deployment-wide HMAC signing credentials.</param>
        /// <param name="Issuer">The authority that issues WebExpress tokens.</param>
        /// <param name="Audience">The audience prefix, completed by the application identifier.</param>
        /// <param name="AccessLifetime">The lifetime of a signed authorization snapshot.</param>
        /// <param name="RefreshLifetime">The absolute lifetime of a login grant.</param>
        /// <param name="PersonalLifetime">The maximum lifetime of a personal credential.</param>
        /// <param name="Groups">The configured groups of applications that accept each other's tokens.</param>
        private sealed record TokenAuthority(SigningCredentials Signing, string Issuer, string Audience,
            TimeSpan AccessLifetime, TimeSpan RefreshLifetime, TimeSpan PersonalLifetime,
            IReadOnlyList<string[]> Groups);

        /// <summary>
        /// Gets or sets the UTC clock that enforces signed expiration boundaries, replaceable so tests can cross deadlines without sleeping.
        /// </summary>
        internal TimeProvider Clock { get; set; } = TimeProvider.System;

        /// <summary>
        /// Loads the signing authority once and rejects missing or weak deployment secrets instead of falling back to per-process keys.
        /// </summary>
        private TokenAuthority Authority
        {
            get
            {
                lock (_authorityGate)
                {
                    if (_authority is not null) { return _authority; }
                    var settings = _httpServerContext.Configuration.GetSection("WebExpress:Authentication").Get<AuthenticationSettings>();
                    if (settings is null) { return null; }
                    ArgumentException.ThrowIfNullOrWhiteSpace(settings.Issuer);
                    ArgumentException.ThrowIfNullOrWhiteSpace(settings.Audience);
                    var key = Convert.FromBase64String(settings.SigningKey ?? "");
                    // RequireHttps marks a deployment meant for others; with a key everybody can
                    // read in the source code, any visitor could sign a token for any identity
                    if (settings.RequireHttps && UsesDevelopmentSigningKey(settings))
                    {
                        throw new ArgumentException("The signing key is the public development key. Configure a random key of your own.");
                    }
                    if (key.Length < 32) { throw new ArgumentException("Authentication requires at least 256 random signing-key bits."); }
                    if (settings.AccessTokenLifetime < TimeSpan.FromSeconds(1) ||
                        settings.RefreshTokenLifetime <= settings.AccessTokenLifetime ||
                        settings.MaximumPersonalAccessTokenLifetime < TimeSpan.FromSeconds(1))
                    {
                        throw new ArgumentException("Authentication token lifetimes are invalid.");
                    }
                    var groups = (settings.ApplicationGroups ?? [])
                        .Select(x => (x.Value ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToArray())
                        .Where(x => x.Length > 1)
                        .ToArray();
                    _authority = new TokenAuthority(new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
                        settings.Issuer, settings.Audience, settings.AccessTokenLifetime, settings.RefreshTokenLifetime,
                        settings.MaximumPersonalAccessTokenLifetime, groups);
                    return _authority;
                }
            }
        }

        /// <summary>
        /// Tells whether tokens are signed with the key the development settings ship. It is part
        /// of the public source code, so it protects nothing beyond the developer's own machine.
        /// </summary>
        /// <param name="settings">The authentication settings, or null when none are configured.</param>
        /// <returns>True when the public key is configured.</returns>
        internal static bool UsesDevelopmentSigningKey(AuthenticationSettings settings)
        {
            return string.Equals(settings?.SigningKey?.Trim(), DevelopmentSigningKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// Reports whether the application can both sign credentials and persist their replay and revocation markers.
        /// </summary>
        /// <param name="applicationContext">The application whose authentication endpoints are being served.</param>
        /// <returns>True when a signing authority and a token store are available; otherwise, false.</returns>
        public bool IsAuthenticationConfigured(IApplicationContext applicationContext)
        {
            try
            {
                return Authority is not null && TokenStore(applicationContext) is not null;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                // the authority and the configuration binder reject the section by throwing, which
                // is right for signing but not for a question a probe asks on every request
                _httpServerContext?.Log?.Warning
                (
                    I18N.Translate("webexpress.webcore:identitymanager.authentication.invalid", ex.Message)
                );
                return false;
            }
        }

        /// <summary>
        /// Gives every authentication source the same short-lived authorization snapshot.
        /// </summary>
        /// <param name="identity">The verified identity whose authorization snapshot is being processed.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <param name="rememberMe">Whether browser credentials persist beyond the browser session.</param>
        /// <returns>The signed access and refresh credentials for the new login grant.</returns>
        public IdentityTokenPair Issue(IIdentity identity, IApplicationContext applicationContext, bool rememberMe = true)
        {
            return IssuePair(identity, applicationContext, Guid.NewGuid().ToString("N"), Clock.GetUtcNow() + RequireAuthority().RefreshLifetime, rememberMe);
        }

        /// <summary>
        /// Accepts access credentials only, preventing refresh or personal tokens from entering through cookies.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <returns>The verified access identity, or null when validation fails.</returns>
        public IIdentity ValidateAccessToken(string token, IApplicationContext applicationContext)
        {
            var jwt = ValidateToken(token, applicationContext, "access");

            if (jwt is null)
            {
                return null;
            }

            // a revoked grant - signed out, or a replayed refresh credential - ended only its
            // renewal, and a copied access cookie stayed valid until it expired; it ends now.
            // without a store nothing can be revoked, and access stays stateless as designed
            if (jwt.TryGetPayloadValue<string>("grant", out var grant) && !string.IsNullOrEmpty(grant)
                && CredentialStore(jwt, applicationContext) is { } store && store.IsRevoked("grant:" + grant))
            {
                return null;
            }

            return ReadIdentity(jwt);
        }

        /// <summary>
        /// Restricts bearer credentials to explicitly created, unrevoked personal tokens.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <returns>The verified personal identity, or null when validation or revocation checks fail.</returns>
        public IIdentity ValidatePersonalAccessToken(string token, IApplicationContext applicationContext)
        {
            var jwt = ValidateToken(token, applicationContext, "pat");
            // without a store a revocation cannot be ruled out, so the credential is refused
            var store = CredentialStore(jwt, applicationContext);
            return jwt is not null && store is not null && !store.IsRevoked("pat:" + jwt.Id) ? ReadIdentity(jwt) : null;
        }

        /// <summary>
        /// Rotates each refresh credential once and revokes the entire grant when it is replayed.
        /// The original grant deadline is retained so renewal cannot make a login immortal.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <returns>The rotated token pair, or null when validation or replay protection rejects renewal.</returns>
        public IdentityTokenPair Refresh(string token, IApplicationContext applicationContext)
        {
            var jwt = ValidateToken(token, applicationContext, "refresh");
            var identity = ReadIdentity(jwt);
            var store = CredentialStore(jwt, applicationContext);
            if (identity is null || store is null || !jwt.TryGetPayloadValue<string>("grant", out var grant) ||
                string.IsNullOrEmpty(grant) || store.IsRevoked("grant:" + grant)) { return null; }
            var expires = new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero);
            if (!store.TryConsume("refresh:" + jwt.Id, expires))
            {
                store.Revoke("grant:" + grant, expires);
                return null;
            }
            var rememberMe = !jwt.TryGetPayloadValue<bool>("remember_me", out var persistent) || persistent;
            // the renewed pair keeps the audience of the application the sign-in was issued for:
            // renewing in a member of an overlapping group must not hand the grant to the
            // applications that only trust the renewing one
            return IssuePair(identity, applicationContext, grant, expires, rememberMe, IssuedFor(jwt));
        }

        /// <summary>
        /// Returns the application a token was issued for, read from its audience.
        /// </summary>
        /// <param name="jwt">The verified token.</param>
        /// <returns>The application id, or null when the audience is not one of this deployment.</returns>
        private string IssuedFor(JsonWebToken jwt)
        {
            var prefix = RequireAuthority().Audience + "/";
            var audience = jwt.Audiences.FirstOrDefault(x => x.StartsWith(prefix, StringComparison.Ordinal));

            return audience?[prefix.Length..];
        }

        /// <summary>
        /// Persists revocation so the personal credential stops working on every instance sharing the application's store.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <returns>True when a valid personal credential was revoked; otherwise, false.</returns>
        public bool RevokePersonalAccessToken(string token, IApplicationContext applicationContext)
        {
            RequireAuthority();
            var jwt = ValidateToken(token, applicationContext, "pat");
            if (jwt is null) { return false; }
            RequireCredentialStore(jwt, applicationContext).Revoke("pat:" + jwt.Id, new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero));
            return true;
        }

        /// <summary>
        /// Ends renewal using the grant reference in an access cookie, even when the refresh cookie's
        /// narrow path keeps it out of the logout request. Existing access tokens expire naturally.
        /// </summary>
        /// <param name="accessToken">The signed access credential identifying the login grant to revoke.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        public void RevokeGrant(string accessToken, IApplicationContext applicationContext)
        {
            var jwt = ValidateToken(accessToken, applicationContext, "access", validateLifetime: false);
            if (jwt is not null && jwt.TryGetPayloadValue<string>("grant", out var grant) &&
                jwt.TryGetPayloadValue<long>("grant_exp", out var expiration))
            {
                RequireCredentialStore(jwt, applicationContext).Revoke("grant:" + grant, DateTimeOffset.FromUnixTimeSeconds(expiration));
            }
        }

        /// <summary>
        /// Signs correlation data with a purpose that cannot authorize application requests.
        /// </summary>
        /// <param name="claims">The trusted claims bound into the signed credential.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <returns>The signed browser correlation credential.</returns>
        internal string ProtectChallenge(Dictionary<string, object> claims, IApplicationContext applicationContext)
        {
            return SignToken(claims, applicationContext, "challenge", Clock.GetUtcNow() + TimeSpan.FromMinutes(5));
        }

        /// <summary>
        /// Accepts only unexpired browser correlation credentials for the selected application.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <returns>The verified correlation token, or null when validation fails.</returns>
        internal JsonWebToken ValidateChallenge(string token, IApplicationContext applicationContext)
        {
            return ValidateToken(token, applicationContext, "challenge");
        }

        /// <summary>
        /// Prevents different server instances from exchanging a code with the same challenge.
        /// </summary>
        /// <param name="challenge">The verified browser correlation token that must be consumed exactly once.</param>
        /// <param name="applicationContext">The application whose store records the consumption.</param>
        /// <returns>True for the first successful consumption; otherwise, false.</returns>
        internal bool ConsumeChallenge(JsonWebToken challenge, IApplicationContext applicationContext)
        {
            return TokenStore(applicationContext)?.TryConsume("challenge:" + challenge.Id,
                new DateTimeOffset(challenge.ValidTo, TimeSpan.Zero)) ?? false;
        }

        /// <summary>
        /// Signs a challenge or a confirmation of a privileged action with the deployment's
        /// authority, under a purpose no other part of the trust boundary accepts.
        /// </summary>
        /// <param name="claims">The trusted claims bound into the signed credential.</param>
        /// <param name="applicationContext">The application the action belongs to.</param>
        /// <param name="purpose">Either <c>elevation-challenge</c> or <c>elevation</c>.</param>
        /// <param name="expires">The signed expiration deadline of the credential.</param>
        /// <returns>The signed token.</returns>
        internal string SignElevation(Dictionary<string, object> claims, IApplicationContext applicationContext, string purpose, DateTimeOffset expires)
        {
            return SignToken(claims, applicationContext, RequireElevationPurpose(purpose), expires);
        }

        /// <summary>
        /// Accepts only an unexpired challenge or confirmation of a privileged action issued for the application.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application the action belongs to.</param>
        /// <param name="purpose">Either <c>elevation-challenge</c> or <c>elevation</c>.</param>
        /// <returns>The verified token, or null when validation fails.</returns>
        internal JsonWebToken ValidateElevation(string token, IApplicationContext applicationContext, string purpose)
        {
            return ValidateToken(token, applicationContext, RequireElevationPurpose(purpose));
        }

        /// <summary>
        /// Keeps the elevation helpers from signing or accepting a credential of any other purpose,
        /// which would let them mint sign-ins.
        /// </summary>
        /// <param name="purpose">The requested purpose.</param>
        /// <returns>The purpose, when it is one of the elevation purposes.</returns>
        private static string RequireElevationPurpose(string purpose)
        {
            return purpose is "elevation-challenge" or "elevation"
                ? purpose
                : throw new ArgumentException("Only elevation purposes are accepted.", nameof(purpose));
        }

        /// <summary>
        /// Allows logout at the refresh cookie path to end the original login grant.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        internal void RevokeRefreshGrant(string token, IApplicationContext applicationContext)
        {
            var jwt = ValidateToken(token, applicationContext, "refresh");
            if (jwt is not null && jwt.TryGetPayloadValue<string>("grant", out var grant))
            {
                RequireCredentialStore(jwt, applicationContext).Revoke("grant:" + grant, new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero));
            }
        }

        /// <summary>
        /// Creates an explicitly bounded credential and intersects its permissions with its owner's grants.
        /// Policies and roles are omitted so they cannot bypass a PAT's permission restriction.
        /// </summary>
        /// <param name="identity">The verified identity whose authorization snapshot is being processed.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <param name="lifetime">The explicit validity period requested for the personal credential.</param>
        /// <param name="permissions">The requested permission identifiers, limited to the owner's grants.</param>
        /// <returns>The signed personal credential with the requested authorized permissions.</returns>
        private string SignPersonalAccessToken(IIdentity identity, IApplicationContext applicationContext, TimeSpan lifetime,
            IEnumerable<string> permissions)
        {
            ArgumentNullException.ThrowIfNull(identity);
            ArgumentNullException.ThrowIfNull(permissions);
            if (lifetime < TimeSpan.FromSeconds(1) || lifetime > RequireAuthority().PersonalLifetime) { throw new ArgumentOutOfRangeException(nameof(lifetime)); }
            var requested = permissions.Distinct(StringComparer.Ordinal).ToArray();
            if (requested.Except(identity.Permissions, StringComparer.Ordinal).Any())
            {
                throw new ArgumentException("A personal token cannot exceed its owner's permissions.", nameof(permissions));
            }
            var restricted = new Identity(identity.Id, identity.Name, identity.Email, permissions: requested);
            return SignIdentity(restricted, applicationContext, "pat", Clock.GetUtcNow() + lifetime);
        }

        /// <summary>
        /// Keeps both credentials inside the absolute grant deadline and browser cookie size limits.
        /// </summary>
        /// <param name="identity">The verified identity whose authorization snapshot is being processed.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <param name="grant">The identifier of the original login grant.</param>
        /// <param name="deadline">The absolute deadline beyond which the login grant cannot be renewed.</param>
        /// <param name="rememberMe">Whether browser credentials persist beyond the browser session.</param>
        /// <param name="issuedFor">The application whose audience the pair carries; null for the given application.</param>
        /// <returns>The signed token pair constrained by the absolute grant deadline.</returns>
        private IdentityTokenPair IssuePair(IIdentity identity, IApplicationContext applicationContext, string grant, DateTimeOffset deadline, bool rememberMe,
            string issuedFor = null)
        {
            ArgumentNullException.ThrowIfNull(identity);
            var accessDeadline = Clock.GetUtcNow() + RequireAuthority().AccessLifetime;
            if (accessDeadline > deadline) { accessDeadline = deadline; }
            var pair = new IdentityTokenPair
            {
                AccessToken = SignIdentity(identity, applicationContext, "access", accessDeadline, grant, deadline, issuedFor: issuedFor),
                RefreshToken = SignIdentity(identity, applicationContext, "refresh", deadline, grant, deadline, rememberMe, issuedFor),
                AccessTokenExpiresAt = accessDeadline,
                RefreshTokenExpiresAt = deadline,
                RememberMe = rememberMe
            };
            if (pair.AccessToken.Length > 3800 || pair.RefreshToken.Length > 3800)
            {
                throw new InvalidOperationException("Identity claims exceed the authentication cookie limit.");
            }
            return pair;
        }

        /// <summary>
        /// Copies only credential-free identity claims into a purpose-specific payload.
        /// </summary>
        /// <param name="identity">The verified identity whose authorization snapshot is being processed.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <param name="purpose">The token purpose separating access, renewal, and browser correlation.</param>
        /// <param name="expires">The signed expiration deadline of the credential.</param>
        /// <param name="grant">The identifier of the original login grant.</param>
        /// <param name="grantExpires">The expiration deadline shared by credentials from one login grant.</param>
        /// <param name="rememberMe">Whether a refresh credential may restore persistent browser cookies.</param>
        /// <param name="issuedFor">The application whose audience the credential carries; null for the given application.</param>
        /// <returns>The signed credential containing the trusted identity snapshot.</returns>
        private string SignIdentity(IIdentity identity, IApplicationContext applicationContext, string purpose, DateTimeOffset expires,
            string grant = null, DateTimeOffset? grantExpires = null, bool rememberMe = true, string issuedFor = null)
        {
            var claims = new Dictionary<string, object>
            {
                ["sub"] = identity.Id.ToString(), ["name"] = identity.Name,
                ["roles"] = identity.Roles.ToArray(), ["permissions"] = identity.Permissions.ToArray(),
                ["policies"] = identity.PolicyNames.ToArray()
            };
            if (purpose == "refresh") { claims["remember_me"] = rememberMe; }
            if (identity.Email is not null) { claims["email"] = identity.Email; }
            if (grant is not null) { claims["grant"] = grant; claims["grant_exp"] = grantExpires.Value.ToUnixTimeSeconds(); }
            return SignToken(claims, applicationContext, purpose, expires, issuedFor);
        }

        /// <summary>
        /// Binds claims to their signing authority, application, purpose, and expiration.
        /// </summary>
        /// <param name="claims">The trusted claims bound into the signed credential.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <param name="purpose">The token purpose separating access, renewal, and browser correlation.</param>
        /// <param name="expires">The signed expiration deadline of the credential.</param>
        /// <param name="issuedFor">The application whose audience the credential carries; null for the given application.</param>
        /// <returns>The signed JWT bound to the deployment trust boundary.</returns>
        private string SignToken(Dictionary<string, object> claims, IApplicationContext applicationContext, string purpose, DateTimeOffset expires,
            string issuedFor = null)
        {
            var authority = RequireAuthority();
            ArgumentNullException.ThrowIfNull(applicationContext);
            ArgumentException.ThrowIfNullOrWhiteSpace(applicationContext.ApplicationId);
            claims["jti"] = Guid.NewGuid().ToString("N");
            claims["token_use"] = purpose;
            return _tokenHandler.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = authority.Issuer, Audience = authority.Audience + "/" + (issuedFor ?? applicationContext.ApplicationId),
                IssuedAt = Clock.GetUtcNow().UtcDateTime, NotBefore = Clock.GetUtcNow().UtcDateTime,
                Expires = expires.UtcDateTime, Claims = claims, SigningCredentials = authority.Signing,
                TokenType = "wx-" + purpose + "+jwt"
            });
        }

        /// <summary>
        /// Enforces the complete token trust boundary before any claims are consumed.
        /// </summary>
        /// <param name="token">The serialized credential that must pass the required trust checks.</param>
        /// <param name="applicationContext">The application that scopes token audiences and authentication.</param>
        /// <param name="purpose">The token purpose separating access, renewal, and browser correlation.</param>
        /// <param name="validateLifetime">A value indicating whether this operation must enforce expiration.</param>
        /// <returns>The verified JWT, or null when any required trust check fails.</returns>
        private JsonWebToken ValidateToken(string token, IApplicationContext applicationContext, string purpose, bool validateLifetime = true)
        {
            var authority = TryGetAuthority();
            if (authority is null || string.IsNullOrEmpty(token) || token.Length > 16384 ||
                string.IsNullOrEmpty(applicationContext?.ApplicationId)) { return null; }
            var result = _tokenHandler.ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = authority.Issuer,
                ValidateAudience = true, ValidAudiences = AcceptedAudiences(authority, applicationContext, purpose),
                ValidateIssuerSigningKey = true, IssuerSigningKey = authority.Signing.Key,
                RequireSignedTokens = true, RequireExpirationTime = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256], ValidTypes = ["wx-" + purpose + "+jwt"],
                ValidateLifetime = validateLifetime, ClockSkew = TimeSpan.Zero,
                LifetimeValidator = validateLifetime ? (notBefore, expires, _, _) =>
                    notBefore.HasValue && expires.HasValue && notBefore <= Clock.GetUtcNow().UtcDateTime &&
                    expires > Clock.GetUtcNow().UtcDateTime && notBefore < expires : null
            }).GetAwaiter().GetResult();
            if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt || string.IsNullOrEmpty(jwt.Id) ||
                !jwt.TryGetPayloadValue<string>("token_use", out var use) || use != purpose) { return null; }
            return jwt;
        }

        /// <summary>
        /// Returns the audiences a token of the purpose is accepted with in the application: its own,
        /// and for the credentials of a sign-in also those of the applications grouped with it. A
        /// challenge correlates one browser round trip with one application and stays its own.
        /// </summary>
        /// <param name="authority">The signing authority.</param>
        /// <param name="applicationContext">The application the token is presented to.</param>
        /// <param name="purpose">The token purpose.</param>
        /// <returns>The accepted audiences.</returns>
        private static IEnumerable<string> AcceptedAudiences(TokenAuthority authority, IApplicationContext applicationContext, string purpose)
        {
            var own = applicationContext.ApplicationId;
            // a confirmation of a privileged action stays with the application that asked for it,
            // so no member of its group can spend it
            var applications = purpose is "challenge" or "elevation-challenge" or "elevation"
                ? [own]
                : authority.Groups
                    .Where(x => x.Contains(own, StringComparer.OrdinalIgnoreCase))
                    .SelectMany(x => x)
                    .Append(own)
                    .Distinct(StringComparer.OrdinalIgnoreCase);

            return [.. applications.Select(x => authority.Audience + "/" + x)];
        }

        /// <summary>
        /// Prevents authentication from silently falling back to ephemeral signing configuration.
        /// </summary>
        /// <returns>The signing authority configured for this deployment.</returns>
        private TokenAuthority RequireAuthority()
        {
            return Authority ?? throw new InvalidOperationException("Configure WebExpress:Authentication before signing in.");
        }

        /// <summary>
        /// Reads the signing authority for verification, where a rejected configuration has to mean
        /// "not authenticated" rather than a failed request. Verification runs for every request that
        /// carries a credential, so a throwing authority would turn a configuration mistake into an
        /// outage and hand its exception to the error page an anonymous caller sees.
        /// </summary>
        /// <returns>The signing authority, or null when none is configured or the configuration is rejected.</returns>
        private TokenAuthority TryGetAuthority()
        {
            try
            {
                return Authority;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                // reported once per distinct problem, otherwise every credential-bearing request logs it again
                lock (_authorityGate)
                {
                    if (_reportedAuthorityError == ex.Message) { return null; }
                    _reportedAuthorityError = ex.Message;
                }

                _httpServerContext?.Log?.Warning
                (
                    I18N.Translate("webexpress.webcore:identitymanager.authentication.invalid", ex.Message)
                );
                return null;
            }
        }

        /// <summary>
        /// Resolves the store per call, so a store replaced or removed together with its plugin is never used afterwards.
        /// </summary>
        /// <param name="applicationContext">The application whose credentials are consumed or revoked.</param>
        /// <returns>The store bound to the application, or null when none is available.</returns>
        private IIdentityTokenStore TokenStore(IApplicationContext applicationContext)
        {
            return _componentHub?.IdentityTokenStoreManager?.GetStore(applicationContext);
        }

        /// <summary>
        /// Resolves the store that holds the markers of a sign-in credential. Every application of a
        /// group honors the credential, so its markers must live in one place - the store of the
        /// application it was issued for; with each member's own store, a refresh token would be
        /// consumed once per member and a revocation in one member would go unseen in the others.
        /// </summary>
        /// <param name="jwt">The verified credential, or null.</param>
        /// <param name="applicationContext">The application the credential was presented to.</param>
        /// <returns>The store of the issuing application, or null when it is not available here.</returns>
        private IIdentityTokenStore CredentialStore(JsonWebToken jwt, IApplicationContext applicationContext)
        {
            var issuedFor = jwt is null ? null : IssuedFor(jwt);

            if (issuedFor is null || string.Equals(issuedFor, applicationContext?.ApplicationId, StringComparison.OrdinalIgnoreCase))
            {
                return TokenStore(applicationContext);
            }

            // an issuing application this instance does not serve has markers nobody here can
            // consult; the receiving application's store never saw them, so the credential is refused
            var issuer = _componentHub?.ApplicationManager?.GetApplication(issuedFor);

            return issuer is null ? null : TokenStore(issuer);
        }

        /// <summary>
        /// Fails a revocation outright rather than reporting success for a marker that was never persisted.
        /// </summary>
        /// <param name="jwt">The verified credential being revoked.</param>
        /// <param name="applicationContext">The application the credential was presented to.</param>
        /// <returns>The store that holds the credential's markers.</returns>
        private IIdentityTokenStore RequireCredentialStore(JsonWebToken jwt, IApplicationContext applicationContext)
        {
            return CredentialStore(jwt, applicationContext) ??
                throw new InvalidOperationException("Configure WebExpress:Authentication:TokenStorePath or register an identity token store for every application of the group.");
        }

        /// <summary>
        /// Rejects incomplete subjects before constructing a credential-free identity.
        /// </summary>
        /// <param name="jwt">The verified JWT from which credential-free claims are read.</param>
        /// <returns>The immutable identity snapshot, or null when required claims are absent.</returns>
        private static IIdentity ReadIdentity(JsonWebToken jwt)
        {
            if (jwt is null || !Guid.TryParse(jwt.Subject, out var subject) || subject == Guid.Empty ||
                !jwt.TryGetPayloadValue<string>("name", out var name) || string.IsNullOrWhiteSpace(name)) { return null; }
            try
            {
                jwt.TryGetPayloadValue<string>("email", out var email);
                return new Identity(subject, name, email, ReadArray(jwt, "roles"), ReadArray(jwt, "permissions"), ReadArray(jwt, "policies"));
            }
            catch (JsonException) { return null; }
        }

        /// <summary>
        /// Reads authorization labels without constructing executable types from serialized claims.
        /// </summary>
        /// <param name="jwt">The verified JWT from which credential-free claims are read.</param>
        /// <param name="name">The exact claim name to inspect.</param>
        /// <returns>The claim values, or an empty array when the claim is absent.</returns>
        private static string[] ReadArray(JsonWebToken jwt, string name)
        {
            return jwt.TryGetPayloadValue<string[]>(name, out var values) ? values : [];
        }
    }
}
