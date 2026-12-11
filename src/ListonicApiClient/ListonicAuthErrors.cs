namespace ListonicApiClient;

/// <summary>Finding auth failures behind Refit's wrapping (framework guideline §3.5).</summary>
public static class ListonicAuthErrors
{
    /// <summary>
    /// Refit can wrap an exception thrown inside the handler chain (the token store, the auth handler) in an
    /// <c>ApiRequestException</c> — it does behind <c>IApiResponse&lt;T&gt;</c> methods; with plain
    /// <c>Task</c>/<c>Task&lt;T&gt;</c> methods (all of <see cref="IListonicApi"/> today, Refit 13.1) it arrives
    /// unwrapped. An <see cref="HttpRequestException"/> (transport error, timeout) arrives wrapped from those too, so
    /// <c>catch (HttpRequestException)</c> around a client call never matches. Callers look through the inner chain either way: this returns the <typeparamref name="T"/>
    /// anywhere in it, or null.
    /// </summary>
    public static T? Find<T>(Exception? ex) where T : Exception
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is T match)
                return match;
        return null;
    }
}
