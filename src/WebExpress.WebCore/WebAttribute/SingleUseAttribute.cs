using System;

namespace WebExpress.WebCore.WebAttribute
{
    /// <summary>
    /// Declares that a confirmation of a privileged action is spent on its first execution, so
    /// each execution is confirmed on its own - for an action whose repetition is itself the
    /// danger, such as a transfer or the deletion of an account.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public class SingleUseAttribute : Attribute
    {
    }
}
