using System;
using WebExpress.WebCore.WebElevation;

namespace WebExpress.WebCore.WebAttribute
{
    /// <summary>
    /// Declares how much a caller has to prove before a privileged action runs. An action
    /// without the attribute asks for <see cref="ElevationAssurance.Credential"/>, so forgetting
    /// it never weakens the action to a mere confirmation.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public class AssuranceAttribute : Attribute
    {
        /// <summary>
        /// Gets the level a verifier has to reach for the action.
        /// </summary>
        public ElevationAssurance Assurance { get; }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="assurance">The level a verifier has to reach for the action.</param>
        public AssuranceAttribute(ElevationAssurance assurance)
        {
            Assurance = assurance;
        }
    }
}
