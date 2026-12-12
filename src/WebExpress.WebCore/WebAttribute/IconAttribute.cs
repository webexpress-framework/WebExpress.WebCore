using System;

namespace WebExpress.WebCore.WebAttribute
{
    /// <summary>
    /// Attribute to specify an icon for a plugin, application, or status page.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = false)]
    public class IconAttribute : Attribute, IPluginAttribute, IApplicationAttribute, IStatusPageAttribute
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="icon">The icon.</param>
        public IconAttribute(string icon)
        {

        }
    }
}
