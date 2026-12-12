using System;

namespace WebExpress.WebCore.WebIdentity
{
    /// <summary>
    /// Limits attempts in the token store every instance of a deployment shares, so a limit holds
    /// for the deployment as a whole and not once per instance. The store offers no counter, only
    /// a marker added exactly once; an attempt therefore takes the next free slot of its window,
    /// atomically and before the guarded work runs, so concurrent requests can never pass a limit
    /// that only one of them still fits under.
    /// </summary>
    internal static class IdentityTokenStoreThrottle
    {
        /// <summary>
        /// Reserves an attempt in the current window.
        /// </summary>
        /// <param name="store">The token store the instances share.</param>
        /// <param name="key">What is limited, such as an identity or a client address.</param>
        /// <param name="limit">How many attempts that are not given back fit into one window.</param>
        /// <param name="slots">How many attempts are counted at most; more than the limit only when attempts are given back.</param>
        /// <param name="window">The length of a window.</param>
        /// <param name="now">The current time.</param>
        /// <returns>The marker that gives the attempt back and when it may be forgotten, or null when the limit is reached.</returns>
        internal static (string Refund, DateTimeOffset Until)? Reserve(IIdentityTokenStore store, string key, int limit, int slots,
            TimeSpan window, DateTimeOffset now)
        {
            var seconds = (long)window.TotalSeconds;
            var index = now.ToUnixTimeSeconds() / seconds;
            var until = DateTimeOffset.FromUnixTimeSeconds((index + 1) * seconds);
            var prefix = $"throttle:{key}:{index}:";
            var used = 0;

            for (var slot = 0; slot < slots && used < limit; slot++)
            {
                if (store.TryConsume(prefix + slot, until))
                {
                    return (prefix + slot + ":refund", until);
                }

                // a slot taken counts until its attempt was given back, also while it is still
                // under way: that is what keeps concurrent attempts within the limit
                if (!store.IsRevoked(prefix + slot + ":refund"))
                {
                    used++;
                }
            }

            return null;
        }

        /// <summary>
        /// Gives an attempt back, so it no longer counts against the limit.
        /// </summary>
        /// <param name="store">The token store the instances share.</param>
        /// <param name="attempt">The reserved attempt.</param>
        internal static void GiveBack(IIdentityTokenStore store, (string Refund, DateTimeOffset Until) attempt)
        {
            store.Revoke(attempt.Refund, attempt.Until);
        }
    }
}
