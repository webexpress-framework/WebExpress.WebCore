using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebElevation;

namespace WebExpress.WebCore.Test
{
    /// <summary>
    /// A privileged action that needs the password again and is confirmed for one execution.
    /// </summary>
    [Name("Delete data")]
    [Description("Removes data for good.")]
    [Assurance(ElevationAssurance.Credential)]
    [ElevationLifetime(60)]
    [SingleUse]
    public sealed class TestPrivilegedActionB : IPrivilegedAction
    {
    }
}
