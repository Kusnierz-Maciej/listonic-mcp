namespace ListonicApiClient;

/// <summary>
/// Thrown when Listonic rejects the stored credentials — either the login itself is refused, or an API
/// call still returns 401 right after a fresh re-login (typically the user changed their password after
/// authorizing). The MCP tool layer (<c>ToolErrors</c>) turns it into a tool error that asks the user to
/// reconnect; find it with <see cref="ListonicAuthErrors.Find{T}"/>, as Refit may wrap it. A transient API error
/// is NOT represented by this exception.
/// </summary>
public sealed class ListonicCredentialsRejectedException(string? detail = null)
    : Exception("Listonic rejected the stored credentials; re-authentication is required." +
                (detail is null ? "" : $" ({detail})"));
