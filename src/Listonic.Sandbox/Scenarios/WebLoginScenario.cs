using System.Text.Json;
using Listonic.Sandbox.Dumping;
using ListonicApiClient;
using ListonicApiClient.Models.Login;
using Microsoft.Extensions.DependencyInjection;
using Refit;

namespace Listonic.Sandbox.Scenarios;

/// <summary>
/// WHAT: Signs the test account in for the Listonic web app (https://app.listonic.com) driven by the Chrome DevTools
/// MCP — one login on the dumped login client, then writes <c>web-login.js</c> (owner-only) into the run directory: a
/// function that stores the tokens the way the web app does. Copies <c>tools/chrome/guard.js</c> next to it.
/// Touches no lists. Steps in docs/RECON.md ("Driving the web app").
///
/// WHY: the app's own sign-in form posts to <c>loginextended?…&amp;autoMerge=1</c> while the browser holds the
/// anonymous account the app creates on first visit (<c>POST /anonymousaccount</c>), so signing in by hand could
/// merge that account's data into the test account. Injecting a token signs in without the merge, and nobody types
/// the password into the browser.
///
/// FOUND (2026-11-30): the web app (Next.js) calls the same <c>api.listonic.com/api</c> as this client. It keeps the
/// tokens in <c>localStorage["auth-persist"]</c> (<c>{state:{token, refreshToken, username, email, …}, version:0}</c>,
/// <c>username</c> = the e-mail) and mirrors the login response plus <c>email</c> in the <c>ls.authorizationData</c>
/// cookie; <c>user-persist</c>, <c>list-persist</c> and the <c>ls.username</c> / <c>userInfo</c> cookies hold the
/// previous account's cached profile and are cleared so the app reloads them. **The cookie decides**: on start the
/// app deletes a host-only <c>ls.authorizationData</c> (legacy clean-up), then signs in with the tokens from the
/// <c>.app.listonic.com</c> cookie, or — without one — creates and signs in a new anonymous account. So the cookie must
/// carry <c>domain=.app.listonic.com; secure; samesite=lax</c>, as the app's own helper sets it.
/// </summary>
public sealed class WebLoginScenario : IScenario
{
    public string Name => "web-login";
    public string Description => "Sign in for the web app in the Chrome MCP: writes web-login.js + guard.js (no data touched).";

    public async Task RunAsync(IServiceProvider services, DumpRun run, string[] args, CancellationToken ct)
    {
        var options = services.GetRequiredService<ListonicClientOptions>();
        var factory = services.GetRequiredService<IHttpClientFactory>();
        var api = RestService.For<IListonicApi>(factory.CreateClient(ServiceCollectionExtensions.LoginClientName));
        var login = await api.LoginAsync(new LoginRequest { Username = options.Email, Password = options.Password }, ct);

        var authorizationData = JsonSerializer.Serialize(new
        {
            access_token = login.AccessToken,
            refresh_token = login.RefreshToken,
            token_type = login.TokenType,
            expires_in = login.ExpiresIn,
            email = options.Email,
        });
        var authPersist = JsonSerializer.Serialize(new
        {
            state = new
            {
                token = login.AccessToken,
                refreshToken = login.RefreshToken,
                username = options.Email,
                email = options.Email,
                tokenRefreshed = false,
                tokenRefreshDate = (string?)null,
            },
            version = 0,
        });

        var script = $$"""
            () => {
              if (location.hostname !== "app.listonic.com") return "open https://app.listonic.com first";
              const expire = (name) => {
                for (const domain of ["", "; domain=.listonic.com", "; domain=app.listonic.com"])
                  document.cookie = name + "=; path=/; max-age=0" + domain;
              };
              ["user-persist", "list-persist", "sessionStore-persist"].forEach((k) => localStorage.removeItem(k));
              ["ls.authorizationData", "ls.username", "userInfo"].forEach(expire);
              localStorage.setItem("auth-persist", {{JsonSerializer.Serialize(authPersist)}});
              // Exactly as the app sets it: on every load it deletes a host-only ls.authorizationData cookie (legacy
              // clean-up) and, without one on .app.listonic.com, signs in as a new anonymous account instead.
              document.cookie = "ls.authorizationData=" + encodeURIComponent({{JsonSerializer.Serialize(authorizationData)}}) +
                "; path=/; domain=.app.listonic.com; secure; samesite=lax; max-age=31536000";
              return "injected (token expires in {{login.ExpiresIn}} s); delete web-login.js, reload, check the account, then install guard.js";
            }
            """;

        var scriptPath = Path.Combine(run.Directory, "web-login.js");
        await File.WriteAllTextAsync(scriptPath, script, ct);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var guard = FindRepoFile(Path.Combine("tools", "chrome", "guard.js"));
        if (guard is not null)
            File.Copy(guard, Path.Combine(run.Directory, "guard.js"), overwrite: true);

        run.Log($"signed in as {options.Email[..Math.Min(2, options.Email.Length)]}…; wrote {scriptPath}" +
                (guard is null ? " (guard.js not found — copy tools/chrome/guard.js yourself)" : " and guard.js"));
        run.Log("next: evaluate_script(sourcePath=web-login.js) on https://app.listonic.com, delete it, reload, " +
                "check the lists match get_lists, evaluate_script(sourcePath=guard.js, format=script) after every load");
    }

    private static string? FindRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }
}
