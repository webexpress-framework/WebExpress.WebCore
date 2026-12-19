using System;
using WebExpress.WebCore.WebElevation;
using WebExpress.WebCore.WebMessage;

namespace WebExpress.WebCore.WebAttribute
{
    /// <summary>
    /// Requires a confirmed privileged action before the endpoint runs. The check follows the
    /// policies: a caller who may not use the endpoint at all is refused as before and never
    /// asked to confirm anything.
    /// </summary>
    /// <remarks>
    /// An endpoint whose reads are harmless and whose writes are privileged names the methods
    /// that need it, one attribute per method; without a method every request needs it. The
    /// requirement binds the confirmation to the action only - an endpoint that acts on a
    /// resource it learns from the request calls <see cref="IElevationManager.Demand{TAction}"/>
    /// with the resource as subject instead, so a confirmation for one record cannot be spent on
    /// another.
    /// </remarks>
    /// <typeparam name="TAction">The privileged action the endpoint performs.</typeparam>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class ElevationAttribute<TAction> : Attribute, IElevationAttribute
        where TAction : class, IPrivilegedAction
    {
        /// <summary>
        /// Gets the privileged action the endpoint performs.
        /// </summary>
        public Type Action => typeof(TAction);

        /// <summary>
        /// Gets the request method the requirement is limited to, or null for every method.
        /// </summary>
        public RequestMethod? Method { get; }

        /// <summary>
        /// Initializes a new instance of the class for every request method.
        /// </summary>
        public ElevationAttribute()
        {
        }

        /// <summary>
        /// Initializes a new instance of the class for one request method.
        /// </summary>
        /// <param name="method">The request method that needs the confirmation.</param>
        public ElevationAttribute(RequestMethod method)
        {
            Method = method;
        }
    }
}
