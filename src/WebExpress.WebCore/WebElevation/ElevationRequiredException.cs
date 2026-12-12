using System;

namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Represents an exception that is thrown when a privileged action is about to run without
    /// a current confirmation. The server answers it like an endpoint's own elevation
    /// requirement: with the challenge the caller confirms, at the address that was asked for,
    /// so the request can be repeated unchanged once the confirmation is given.
    /// </summary>
    /// <remarks>
    /// Thrown by <see cref="IElevationManager.Demand{TAction}"/>; code that wants to decide
    /// without the exception asks <see cref="IElevationManager.IsElevated"/> first.
    /// </remarks>
    public class ElevationRequiredException : Exception
    {
        /// <summary>
        /// Gets the confirmation the request lacks.
        /// </summary>
        public ElevationDemand Demand { get; }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="demand">The confirmation the request lacks.</param>
        public ElevationRequiredException(ElevationDemand demand)
            : base($"The privileged action '{demand?.Action?.ActionId}' has not been confirmed.")
        {
            Demand = demand ?? throw new ArgumentNullException(nameof(demand));
        }
    }
}
