using System;

namespace WebExpress.WebCore.WebAttribute
{
    /// <summary>
    /// Declares after how long a pause a confirmed privileged action is asked for again; every
    /// use extends the confirmation by this much. Without the attribute the pause is five
    /// minutes; the value is capped at one hour, because a long window turns the confirmation
    /// back into the standing right it was meant to narrow.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public class ElevationLifetimeAttribute : Attribute
    {
        /// <summary>
        /// Gets the pause after which a confirmation ends.
        /// </summary>
        public TimeSpan Lifetime { get; }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="seconds">The pause after which a confirmation ends, in seconds.</param>
        public ElevationLifetimeAttribute(int seconds)
        {
            Lifetime = TimeSpan.FromSeconds(seconds);
        }
    }
}
