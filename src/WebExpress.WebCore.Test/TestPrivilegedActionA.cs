using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebElevation;

namespace WebExpress.WebCore.Test
{
    /// <summary>
    /// A privileged action that a confirmation suffices for and that may be repeated while the
    /// confirmation lasts.
    /// </summary>
    [Name("Archive data")]
    [Description("Moves data out of the active set.")]
    [Assurance(ElevationAssurance.Consent)]
    public sealed class TestPrivilegedActionA : IPrivilegedAction
    {
    }
}
