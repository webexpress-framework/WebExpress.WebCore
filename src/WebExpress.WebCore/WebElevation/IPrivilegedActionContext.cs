using System;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebPlugin;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Describes a registered privileged action of one application: what the caller is shown
    /// and what a confirmation of it is worth.
    /// </summary>
    public interface IPrivilegedActionContext : IContext
    {
        /// <summary>
        /// Gets the action id, which a confirmation is bound to.
        /// </summary>
        IComponentId ActionId { get; }

        /// <summary>
        /// Gets the action type.
        /// </summary>
        Type Action { get; }

        /// <summary>
        /// Gets the name the prompt shows, as written (a translation key or a text).
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Gets the description the prompt shows, as written (a translation key or a text).
        /// </summary>
        string Description { get; }

        /// <summary>
        /// Gets the level a verifier has to reach for the action.
        /// </summary>
        ElevationAssurance Assurance { get; }

        /// <summary>
        /// Gets how long a confirmation lasts.
        /// </summary>
        TimeSpan Lifetime { get; }

        /// <summary>
        /// Gets whether a confirmation is spent on the first execution.
        /// </summary>
        bool SingleUse { get; }

        /// <summary>
        /// Gets the plugin that defines the action.
        /// </summary>
        IPluginContext PluginContext { get; }

        /// <summary>
        /// Gets the application the action is registered for.
        /// </summary>
        IApplicationContext ApplicationContext { get; }
    }
}
