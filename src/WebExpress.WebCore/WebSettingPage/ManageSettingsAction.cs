using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebElevation;

namespace WebExpress.WebCore.WebSettingPage
{
    /// <summary>
    /// Working in the settings of an application. The settings change how the application
    /// behaves for everybody, and a sign-in lasts for days on a browser that may no longer be in
    /// the hands of the person who signed in, so every setting page asks for the password again
    /// before it opens. The confirmation lasts a quarter of an hour, long enough to change a few
    /// settings without being asked on every page, and it can be given up at any time.
    /// </summary>
    /// <remarks>
    /// Every setting page requires it, unless the page declares an elevation of its own or the
    /// setting <c>WebExpress:Security:ElevateSettings</c> is <c>false</c>.
    /// </remarks>
    [Name("webexpress.webcore:elevation.settings.name")]
    [Description("webexpress.webcore:elevation.settings.description")]
    [Assurance(ElevationAssurance.Credential)]
    [ElevationLifetime(900)]
    public sealed class ManageSettingsAction : IPrivilegedAction
    {
    }
}
