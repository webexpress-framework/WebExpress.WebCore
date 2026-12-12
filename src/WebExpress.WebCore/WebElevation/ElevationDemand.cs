namespace WebExpress.WebCore.WebElevation
{
    /// <summary>
    /// Names the confirmation a request still lacks: the action and the resource it concerns.
    /// </summary>
    /// <param name="Action">The privileged action to be confirmed.</param>
    /// <param name="Subject">The resource the action concerns, or null for the action as a whole.</param>
    public sealed record ElevationDemand(IPrivilegedActionContext Action, string Subject = null);
}
