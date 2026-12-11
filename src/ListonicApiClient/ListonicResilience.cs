using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Timeout;

namespace ListonicApiClient;

/// <summary>
/// Binds the <c>Resilience</c> section: time limit and retries of one Listonic call. Worst case with the defaults:
/// 3 attempts × 3 s + 2 pauses × 0.5 s = 10 s (waiting in the rate-limit queue comes on top).
/// </summary>
public sealed class ListonicResilienceOptions
{
    public const string Section = "Resilience";

    /// <summary>Time limit of one attempt, response body included. Default 3 s (slowest call seen: 0.7 s).</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Extra attempts after a temporary failure; 0 turns retries off. Login retries at most once. Default 2.</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>Longest pause before a retry (pauses start around 0.2 s and grow, with jitter). Default 0.5 s.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);
}

/// <summary>Sane values only — a typo must not make every call time out or hang.</summary>
public sealed class ListonicResilienceOptionsValidator : IValidateOptions<ListonicResilienceOptions>
{
    public ValidateOptionsResult Validate(string? name, ListonicResilienceOptions options)
    {
        var failures = new List<string>();
        if (options.AttemptTimeout < TimeSpan.FromMilliseconds(100) || options.AttemptTimeout > TimeSpan.FromMinutes(1))
            failures.Add($"Resilience:AttemptTimeout must be between 00:00:00.1 and 00:01:00 (got {options.AttemptTimeout}).");
        if (options.MaxRetries is < 0 or > 5)
            failures.Add($"Resilience:MaxRetries must be between 0 and 5 (got {options.MaxRetries}).");
        if (options.MaxRetryDelay < TimeSpan.Zero || options.MaxRetryDelay > TimeSpan.FromSeconds(10))
            failures.Add($"Resilience:MaxRetryDelay must be between 00:00:00 and 00:00:10 (got {options.MaxRetryDelay}).");
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>Listonic didn't answer within the attempt timeout, retries included.</summary>
public sealed class ListonicTimeoutException(Exception inner)
    : HttpRequestException("Listonic did not answer in time.", inner);

/// <summary>
/// A create/add/delete was sent but its answer never arrived (timeout, dropped connection): Listonic may or may not
/// have applied it, so it was not repeated and the caller has to look before trying again.
/// </summary>
public sealed class ListonicUncertainWriteException(Exception inner)
    : HttpRequestException("Listonic did not confirm the change.", inner);

/// <summary>
/// The HTTP pipeline of both clients: failure translation → retry → rate limit → attempt timeout → body buffering →
/// network. Each attempt takes a rate-limit permit; waiting for one doesn't count towards the attempt timeout.
/// </summary>
internal static class ListonicResilience
{
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMilliseconds(200);

    /// <param name="builder">The API or the login client.</param>
    /// <param name="isLogin">Login: a POST, but always safe to repeat; retried at most once.</param>
    public static void AddListonicResilience(this IHttpClientBuilder builder, bool isLogin = false)
    {
        // Attempts are bounded below. HttpClient's own 100 s limit would also count time spent queuing for the rate limit.
        builder.ConfigureHttpClient(c => c.Timeout = Timeout.InfiniteTimeSpan);
        builder.AddHttpMessageHandler(() => new FailureHandler(isLogin));
        builder.AddResilienceHandler("listonic", (pipeline, context) =>
        {
            var options = context.ServiceProvider.GetRequiredService<IOptions<ListonicResilienceOptions>>().Value;
            var retries = isLogin ? Math.Min(1, options.MaxRetries) : options.MaxRetries;
            if (retries > 0)
                pipeline.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = retries,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = FirstRetryDelay,
                    MaxDelay = options.MaxRetryDelay,
                    ShouldRetryAfterHeader = false,   // a long Retry-After would break the time limit
                    ShouldHandle = args => ValueTask.FromResult(
                        ShouldRetry(args.Context.GetRequestMessage()?.Method, args.Outcome, isLogin)),
                    OnRetry = args =>
                    {
                        ListonicTelemetry.Event("listonic.retrying",
                            ("url.path", args.Context.GetRequestMessage()?.RequestUri?.AbsolutePath),
                            ("reason", args.Outcome.Exception?.GetType().Name ?? $"HTTP {(int)args.Outcome.Result!.StatusCode}"));
                        return default;
                    },
                });
            pipeline.AddRateLimiter(context.ServiceProvider.GetRequiredService<ListonicRateLimiter>().Limiter);
            pipeline.AddTimeout(options.AttemptTimeout);
        });
        builder.AddHttpMessageHandler(() => new BufferResponseHandler());
    }

    /// <summary>
    /// Whether repeating the call is harmless even if the first one was applied. Not for POST (a second list / second
    /// rows) or DELETE (the repeat answers 404 / 400 "not found", reported as if nothing had been deleted). PATCH sends
    /// absolute values.
    /// </summary>
    public static bool IsRepeatable(HttpMethod? method) => method == HttpMethod.Get || method == HttpMethod.Patch;

    private static bool ShouldRetry(HttpMethod? method, Outcome<HttpResponseMessage> outcome, bool isLogin) => outcome switch
    {
        { Exception: HttpRequestException ex } when NeverSent(ex) => true,
        { Exception: HttpRequestException or TimeoutRejectedException } => isLogin || IsRepeatable(method),
        // Not 429: retrying within seconds only adds to the problem.
        { Result.StatusCode: >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout } => isLogin || IsRepeatable(method),
        _ => false,
    };

    /// <summary>The connection was never made, so Listonic can't have seen the request.</summary>
    private static bool NeverSent(HttpRequestException ex) => ex.HttpRequestError is
        HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or
        HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError;

    /// <summary>
    /// Turns the final failure into an <see cref="HttpRequestException"/> that says what is known: so callers need no
    /// Polly types, and a write that may have been applied is never reported as a plain failure.
    /// </summary>
    private sealed class FailureHandler(bool isLogin) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            try
            {
                return await base.SendAsync(request, ct);
            }
            catch (Exception ex) when (!isLogin && !IsRepeatable(request.Method)
                && (ex is TimeoutRejectedException || ex is HttpRequestException http && !NeverSent(http)))
            {
                throw new ListonicUncertainWriteException(ex);
            }
            catch (TimeoutRejectedException ex)
            {
                throw new ListonicTimeoutException(ex);
            }
        }
    }

    /// <summary>Reads the whole body inside the attempt, so a stalled body times out and is retried too.</summary>
    private sealed class BufferResponseHandler : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            try
            {
                await response.Content.LoadIntoBufferAsync(ct);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }
}
