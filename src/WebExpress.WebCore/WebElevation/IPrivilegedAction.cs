using WebExpress.WebCore.WebComponent;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// A component that names an operation important enough that holding the right to it is not
    /// enough: the caller has to confirm it, or prove again who they are, right before it runs.
    /// </summary>
    /// <remarks>
    /// Permissions and policies decide whether a caller may do something at all; an action
    /// decides how freshly that has to be shown. A plugin's public sealed class implementing the
    /// interface is registered for every application the plugin serves and described by
    /// attributes: <c>Name</c> and <c>Description</c> for the prompt the caller sees,
    /// <c>Assurance</c> for how much has to be proven, <c>ElevationLifetime</c> for how long a
    /// confirmation lasts and <c>SingleUse</c> for a confirmation that is spent on the first
    /// execution. An endpoint requires the action with <c>[Elevation&lt;TAction&gt;]</c>; code
    /// that only knows at run time which resource is concerned calls
    /// <see cref="IElevationManager.Demand{TAction}"/> with that resource as subject.
    /// </remarks>
    public interface IPrivilegedAction : IComponent
    {
    }
}
