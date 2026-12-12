using System;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebPlugin;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Describes a registered privileged action of one application.
    /// </summary>
    public class PrivilegedActionContext : IPrivilegedActionContext
    {
        /// <summary>
        /// Gets the action id, which a confirmation is bound to.
        /// </summary>
        public IComponentId ActionId { get; internal set; }

        /// <summary>
        /// Gets the action type.
        /// </summary>
        public Type Action { get; internal set; }

        /// <summary>
        /// Gets the name the prompt shows, as written (a translation key or a text).
        /// </summary>
        public string Name { get; internal set; }

        /// <summary>
        /// Gets the description the prompt shows, as written (a translation key or a text).
        /// </summary>
        public string Description { get; internal set; }

        /// <summary>
        /// Gets the level a verifier has to reach for the action.
        /// </summary>
        public ElevationAssurance Assurance { get; internal set; } = ElevationAssurance.Credential;

        /// <summary>
        /// Gets how long a confirmation lasts.
        /// </summary>
        public TimeSpan Lifetime { get; internal set; } = ElevationManager.DefaultLifetime;

        /// <summary>
        /// Gets whether a confirmation is spent on the first execution.
        /// </summary>
        public bool SingleUse { get; internal set; }

        /// <summary>
        /// Gets the plugin that defines the action.
        /// </summary>
        public IPluginContext PluginContext { get; internal set; }

        /// <summary>
        /// Gets the application the action is registered for.
        /// </summary>
        public IApplicationContext ApplicationContext { get; internal set; }

        /// <summary>
        /// Gets a string that represents the current object.
        /// </summary>
        /// <returns>A string that represents the current object.</returns>
        public override string ToString()
        {
            return $"PrivilegedAction: {ActionId}";
        }
    }
}
