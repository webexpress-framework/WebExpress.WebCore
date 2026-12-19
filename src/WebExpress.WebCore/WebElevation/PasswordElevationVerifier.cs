using System.Collections.Generic;
using System.Linq;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebIdentity;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Asks the signed-in caller for their password again and checks it with the local directory
    /// that knows the identity - through <see cref="LocalIdentityProvider.Authenticate"/>, so an
    /// application with its own password store is asked the same way its sign-in is.
    /// </summary>
    /// <remarks>
    /// Only the account that signed in can be confirmed: the password is checked for the name the
    /// directory holds under the identity's id, never for a name the caller types, so a caller
    /// cannot confirm an action with somebody else's password.
    /// </remarks>
    public sealed class PasswordElevationVerifier : IElevationVerifier
    {
        /// <summary>
        /// The method id of the password check.
        /// </summary>
        public const string MethodId = "password";

        /// <summary>
        /// The name the password is sent back under.
        /// </summary>
        public const string PasswordField = "password";

        private readonly IComponentHub _componentHub;

        /// <summary>
        /// Gets the method id the caller picks the verifier by.
        /// </summary>
        public string Method => MethodId;

        /// <summary>
        /// Gets the name the prompt shows for the method.
        /// </summary>
        public string Name => "webexpress.webcore:elevation.method.password";

        /// <summary>
        /// Gets the level a successful proof reaches.
        /// </summary>
        public ElevationAssurance Assurance => ElevationAssurance.Credential;

        /// <summary>
        /// Gets the inputs the caller is asked for: the password.
        /// </summary>
        public IEnumerable<ElevationPromptField> Fields =>
            [new ElevationPromptField(PasswordField, "password", "webexpress.webcore:elevation.field.password")];

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="componentHub">The component hub that supplies the identity providers.</param>
        public PasswordElevationVerifier(IComponentHub componentHub)
        {
            _componentHub = componentHub;
        }

        /// <summary>
        /// Serves a caller whose identity a local directory of the application holds.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <returns>True when a local directory knows the identity.</returns>
        public bool CanVerify(ElevationVerificationContext context)
        {
            return Find(context).Provider is not null;
        }

        /// <summary>
        /// Checks the password for the account that signed in.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <param name="proof">The password under <see cref="PasswordField"/>.</param>
        /// <returns>True when the password belongs to the signed-in account.</returns>
        public bool Verify(ElevationVerificationContext context, IReadOnlyDictionary<string, string> proof)
        {
            var (provider, account) = Find(context);

            if (provider is null || proof is null || !proof.TryGetValue(PasswordField, out var password))
            {
                return false;
            }

            return provider.Authenticate(account.Name, password)?.Id == context.Identity.Id;
        }

        /// <summary>
        /// Finds the local directory that holds the identity, and its entry there.
        /// </summary>
        /// <param name="context">The caller and the action.</param>
        /// <returns>The provider and the account, or nulls when no local directory knows the identity.</returns>
        private (LocalIdentityProvider Provider, IIdentity Account) Find(ElevationVerificationContext context)
        {
            if (context?.Identity is null || context.ApplicationContext is null)
            {
                return (null, null);
            }

            var providers = _componentHub?.IdentityProviderManager?.GetProviders(context.ApplicationContext)
                .OfType<LocalIdentityProvider>() ?? [];

            foreach (var provider in providers)
            {
                var account = provider.GetIdentities()?.FirstOrDefault(x => x?.Id == context.Identity.Id);

                if (account is not null)
                {
                    return (provider, account);
                }
            }

            return (null, null);
        }
    }
}
