using System;
using WebExpress.WebCore.WebMessage;

namespace WebExpress.WebCore.WebAttribute
{
    /// <summary>
    /// Lets the server find the elevation requirements among an endpoint's attributes without
    /// knowing the generic action type each of them was declared with.
    /// </summary>
    public interface IElevationAttribute
    {
        /// <summary>
        /// Gets the privileged action the endpoint performs.
        /// </summary>
        Type Action { get; }

        /// <summary>
        /// Gets the request method the requirement is limited to, or null for every method.
        /// </summary>
        RequestMethod? Method { get; }
    }
}
