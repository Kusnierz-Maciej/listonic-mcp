using ListonicApiClient.Models.Login;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ListonicApiClient.Tests;

internal static class ApiClientFactory
{
    private sealed class Marker;

    private static readonly Lazy<(IListonicApi Api, ListonicClientOptions Options, IServiceProvider Services)> _instance = new(Build);

    public static IListonicApi Api => _instance.Value.Api;
    public static ListonicClientOptions Options => _instance.Value.Options;

    /// <summary>The container behind <see cref="Api"/> (same handler chain: rate limit, factory login client).</summary>
    public static IServiceProvider Services => _instance.Value.Services;

    private static readonly Lazy<IConfiguration> Config = new(() => new ConfigurationBuilder()
        .AddUserSecrets<Marker>(optional: true)
        .AddEnvironmentVariables()
        .Build());

    /// <summary>
    /// Live-test preflight: the account's email and password are set and not blank (an unset GitHub secret
    /// arrives as an empty string, which would otherwise fail later as a refused login that looks like an API
    /// change). Throws with how to set them — never the values. Calls no API.
    /// </summary>
    public static (string Email, string Password) RequireCredentials()
    {
        var (email, password) = (Get("Listonic:Email"), Get("Listonic:Password"));
        string[] missing = [.. new[] { email is null ? "Listonic:Email" : null, password is null ? "Listonic:Password" : null }.OfType<string>()];
        if (missing.Length > 0)
            throw new InvalidOperationException(
                $"Live API tests need a Listonic test account, but {string.Join(" and ", missing)} is not set or is blank. " +
                "Locally: dotnet user-secrets --id listonic-api-tests set \"Listonic:Email\" \"…\" (and \"Listonic:Password\"), " +
                "or env vars Listonic__Email / Listonic__Password. " +
                "In CI: repository secrets TEST_LISTONIC_EMAIL / TEST_LISTONIC_PASSWORD.");
        return (email!, password!);
    }

    /// <summary>Both credentials are set and not blank (see <see cref="RequireCredentials"/>).</summary>
    public static bool HasCredentials => Get("Listonic:Email") is not null && Get("Listonic:Password") is not null;

    private static string? Get(string key) => Config.Value[key] is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static (IListonicApi, ListonicClientOptions, IServiceProvider) Build()
    {
        var (email, password) = RequireCredentials();

        var options = new ListonicClientOptions { Email = email, Password = password };
        var services = new ServiceCollection();
        services.AddSingleton<IListonicCredentialProvider>(new StaticCredentialProvider(options));
        services.AddListonicApiClient();
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<IListonicApi>(), options, provider);
    }

    private sealed class StaticCredentialProvider(ListonicClientOptions options) : IListonicCredentialProvider
    {
        public ListonicClientOptions GetCredentials() => options;
    }

    public static LoginRequest CreateLoginRequest() => new()
    {
        Username = Options.Email,
        Password = Options.Password
    };
}
