using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebElevation;

namespace WebExpress.WebCore.Test
{
    /// <summary>
    /// A privileged action that needs a second factor, which neither built-in verifier reaches.
    /// </summary>
    [Name("Rotate keys")]
    [Assurance(ElevationAssurance.MultiFactor)]
    public sealed class TestPrivilegedActionC : IPrivilegedAction
    {
    }
}
