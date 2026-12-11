using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Refit;

namespace ListonicApiClient;

public static class ServiceCollectionExtensions
{
    /// <summary>Named <see cref="HttpClient"/> used for the login call (no auth handler, same rate limit and timeout).</summary>
    public const string LoginClientName = "ListonicLogin";

    /// <param name="services">The service collection.</param>
    /// <param name="configureClient">
    /// Optional extension point: lets a caller (e.g. the diagnostic sandbox) append extra handlers to both
    /// the API and the login pipelines. Handlers added here land AFTER the built-in ones — i.e. innermost,
    /// closest to the socket — so a dump handler sees the fully-decorated request and fires once per
    /// physical send, including the auth handler's retry re-send and the pipeline's retries.
    /// </param>
    /// <param name="rateLimit">
    /// Optional <c>RateLimit</c> configuration section (<see cref="ListonicRateLimitOptions"/>); defaults apply when
    /// omitted. Values are validated at host start.
    /// </param>
    /// <param name="resilience">
    /// Optional <c>Resilience</c> configuration section (<see cref="ListonicResilienceOptions"/>: attempt timeout,
    /// retries); defaults apply when omitted. Values are validated at host start.
    /// </param>
    public static IServiceCollection AddListonicApiClient(
        this IServiceCollection services,
        Action<IHttpClientBuilder>? configureClient = null,
        IConfiguration? rateLimit = null,
        IConfiguration? resilience = null)
    {
        var rateLimitOptions = services.AddOptions<ListonicRateLimitOptions>();
        if (rateLimit is not null)
            rateLimitOptions.Bind(rateLimit);
        rateLimitOptions.ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ListonicRateLimitOptions>, ListonicRateLimitOptionsValidator>());

        var resilienceOptions = services.AddOptions<ListonicResilienceOptions>();
        if (resilience is not null)
            resilienceOptions.Bind(resilience);
        resilienceOptions.ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ListonicResilienceOptions>, ListonicResilienceOptionsValidator>());

        services.AddSingleton<ListonicTokenStore>();
        services.TryAddSingleton<ListonicRateLimiter>();
        services.AddTransient<ListonicAuthHandler>();
        services.TryAddTransient<IListonicLoginValidator, ListonicLoginValidator>();

        var api = services
            .AddRefitClient<IListonicApi>()
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(ListonicClientOptions.BaseUrl))
            .AddHttpMessageHandler<ListonicAuthHandler>();
        // Inside the auth handler, so its re-send after a 401 gets its own attempts and rate-limit permits.
        api.AddListonicResilience();
        configureClient?.Invoke(api);

        var login = services
            .AddHttpClient(LoginClientName, c => c.BaseAddress = new Uri(ListonicClientOptions.BaseUrl));
        login.AddListonicResilience(isLogin: true);
        configureClient?.Invoke(login);

        return services;
    }
}
