using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using ListonicApiClient;
using ListonicApiClient.Models.Lists;
using ListonicMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;

namespace ListonicMcp.Tests;

/// <summary>Timeout and retries, through the real client (Refit, auth, pipeline) over a fake network.</summary>
public class ResilienceTests
{
    public enum Fault { None, ConnectFailed, ConnectionDropped, Timeout, BodyStalls, Http503, Http503RetryAfter, Http429, Http404 }

    private sealed class Network(Fault fault, int failures, bool onLogin)
    {
        private int _failed;
        public ConcurrentQueue<string> Bodies { get; } = new();
        public TaskCompletionSource ApiCallStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ApiCalls, LoginCalls;

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var login = request.RequestUri!.AbsolutePath.EndsWith("/loginextended", StringComparison.Ordinal);
            Interlocked.Increment(ref login ? ref LoginCalls : ref ApiCalls);
            if (!login)
            {
                Bodies.Enqueue(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
                ApiCallStarted.TrySetResult();
            }

            if (login == onLogin && Interlocked.Increment(ref _failed) <= failures)
                switch (fault)
                {
                    case Fault.ConnectFailed: throw new HttpRequestException(HttpRequestError.ConnectionError, "refused");
                    case Fault.ConnectionDropped: throw new HttpRequestException(HttpRequestError.ResponseEnded, "dropped");
                    case Fault.Timeout: await Task.Delay(Timeout.Infinite, ct); break;
                    case Fault.BodyStalls: return new(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) };
                    case Fault.Http503: return new(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
                    case Fault.Http503RetryAfter:
                        var later = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
                        later.Headers.RetryAfter = new(TimeSpan.FromMinutes(2));
                        return later;
                    case Fault.Http429: return new(HttpStatusCode.TooManyRequests) { RequestMessage = request };
                    case Fault.Http404: return new(HttpStatusCode.NotFound) { RequestMessage = request };
                }

            var json = login ? """{"access_token":"t","token_type":"Bearer","expires_in":86400}"""
                : request.Method == HttpMethod.Get ? "[]" : "{}";
            return new(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class NetworkHandler(Network network) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            network.SendAsync(request, ct);
    }

    /// <summary>Headers arrived, the body never does.</summary>
    private sealed class StalledStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken ct) =>
            await Task.Delay(Timeout.Infinite, ct);
    }

    private sealed class Credentials : IListonicCredentialProvider
    {
        public ListonicClientOptions GetCredentials() => new() { Email = "someone@example.com", Password = "p" };
    }

    private static (ServiceProvider Provider, IListonicApi Api, Network Network) Build(
        Fault fault, int failures = int.MaxValue, bool onLogin = false,
        Action<ListonicResilienceOptions>? configure = null, Action<ListonicRateLimitOptions>? rateLimit = null)
    {
        var network = new Network(fault, failures, onLogin);
        var services = new ServiceCollection();
        services.AddSingleton<IListonicCredentialProvider>(new Credentials());
        services.AddListonicApiClient(client => client.AddHttpMessageHandler(() => new NetworkHandler(network)));
        services.Configure<ListonicResilienceOptions>(o =>
        {
            o.AttemptTimeout = TimeSpan.FromSeconds(1);
            o.MaxRetryDelay = TimeSpan.FromMilliseconds(20);
            configure?.Invoke(o);
        });
        if (rateLimit is not null)
            services.Configure(rateLimit);
        var provider = services.BuildServiceProvider();
        return (provider, provider.GetRequiredService<IListonicApi>(), network);
    }

    private static Task Call(IListonicApi api, string method) => method switch
    {
        "GET" => api.GetItemsAsync("1"),
        "PATCH" => api.UpdateItemAsync("1", "2", new() { IsChecked = true }),
        "POST" => api.CreateListAsync(new CreateListRequest { Name = "x" }),
        _ => api.DeleteItemsAsync("1", ["2"]),
    };

    private static async Task<Exception?> Catch(Func<Task> call)
    {
        try { await call(); return null; }
        catch (Exception ex) { return ex; }
    }

    [Test]
    [MatrixDataSource]
    public async Task ReadsAndPatches_AreRetried_UntilTheySucceed(
        [Matrix("GET", "PATCH")] string method,
        [Matrix(Fault.ConnectFailed, Fault.ConnectionDropped, Fault.Timeout, Fault.BodyStalls, Fault.Http503)] Fault fault)
    {
        var (provider, api, network) = Build(fault, failures: 2);
        await using var _ = provider;

        await Call(api, method);

        await Assert.That(network.ApiCalls).IsEqualTo(3);
        await Assert.That(network.Bodies.Distinct().Count()).IsEqualTo(1);   // the body is sent again in full
        if (method == "PATCH")
            await Assert.That(network.Bodies.First()).IsNotEmpty();
    }

    [Test]
    [MatrixDataSource]
    public async Task CreatesAndDeletes_AreNotRepeated_OnceListonicMayHaveSeenThem(
        [Matrix("POST", "DELETE")] string method,
        [Matrix(Fault.ConnectionDropped, Fault.Timeout, Fault.BodyStalls, Fault.Http503)] Fault fault)
    {
        var (provider, api, network) = Build(fault, failures: 1);
        await using var _ = provider;

        var error = await Catch(() => Call(api, method));

        await Assert.That(network.ApiCalls).IsEqualTo(1);
        await Assert.That(ToolErrors.Map(error!)!.Outcome).IsEqualTo("uncertain");
    }

    [Test]
    [Arguments("POST")]
    [Arguments("DELETE")]
    public async Task CreatesAndDeletes_AreRetried_WhenTheConnectionWasNeverMade(string method)
    {
        var (provider, api, network) = Build(Fault.ConnectFailed, failures: 2);
        await using var _ = provider;
        await Call(api, method);
        await Assert.That(network.ApiCalls).IsEqualTo(3);

        var (provider2, api2, _) = Build(Fault.ConnectFailed);
        await using var __ = provider2;
        var error = await Catch(() => Call(api2, method));
        await Assert.That(ToolErrors.Map(error!)!.Outcome).IsEqualTo("unavailable");   // certainly not applied
    }

    [Test]
    [Arguments(Fault.Http429, "rate_limited")]
    [Arguments(Fault.Http404, "not_found")]
    public async Task OtherAnswers_AreNotRetried(Fault fault, string outcome)
    {
        var (provider, api, network) = Build(fault);
        await using var _ = provider;
        var error = await Catch(() => Call(api, "GET"));
        await Assert.That(network.ApiCalls).IsEqualTo(1);
        await Assert.That(ToolErrors.Map(error!)!.Outcome).IsEqualTo(outcome);
    }

    [Test]
    public async Task Timeout_GivesUpAfterTheLastAttempt_WithAClearError()
    {
        var (provider, api, network) = Build(Fault.Timeout);
        await using var _ = provider;
        var tools = new ListonicTools(api, NullLogger<ListonicTools>.Instance);

        var sw = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<McpException>(() => tools.GetItemsAsync("1", "Zakupy"));

        await Assert.That(network.ApiCalls).IsEqualTo(3);
        await Assert.That(sw.Elapsed).IsLessThan(TimeSpan.FromSeconds(10));
        await Assert.That(error!.Message).Contains("didn't answer in time");
    }

    [Test]
    public async Task RetryAfter_IsIgnored_SoTheTimeLimitHolds()
    {
        var (provider, api, network) = Build(Fault.Http503RetryAfter, failures: 1);
        await using var _ = provider;
        await Call(api, "GET").WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(network.ApiCalls).IsEqualTo(2);
    }

    [Test]
    public async Task CallerCancellation_IsNotRetried_OrReportedAsATimeout()
    {
        var (provider, api, network) = Build(Fault.Timeout, configure: o => o.AttemptTimeout = TimeSpan.FromSeconds(30));
        await using var _ = provider;
        using var cts = new CancellationTokenSource();
        var call = Catch(() => api.CreateListAsync(new CreateListRequest { Name = "x" }, cts.Token));
        await network.ApiCallStarted.Task;
        await cts.CancelAsync();
        var error = await call;
        await Assert.That(ListonicAuthErrors.Find<OperationCanceledException>(error)).IsNotNull();
        await Assert.That(ListonicAuthErrors.Find<ListonicUncertainWriteException>(error)).IsNull();
        await Assert.That(network.ApiCalls).IsEqualTo(1);
    }

    [Test]
    public async Task RateLimitQueue_DoesNotCountTowardsTheTimeout()
    {
        // Login takes the only permit; the call then waits longer than a whole attempt may take.
        var (provider, api, network) = Build(Fault.None, rateLimit: o =>
        {
            o.TokenLimit = 1;
            o.ReplenishmentPeriod = TimeSpan.FromSeconds(2);
        });
        await using var _ = provider;
        await Call(api, "GET");
        await Call(api, "GET");
        await Assert.That(network.ApiCalls).IsEqualTo(2);
    }

    [Test]
    public async Task Login_IsRetriedOnce()
    {
        var (provider, api, network) = Build(Fault.Timeout, failures: 1, onLogin: true);
        await using var _ = provider;
        await Call(api, "POST");
        await Assert.That(network.LoginCalls).IsEqualTo(2);

        var (provider2, api2, network2) = Build(Fault.Timeout, onLogin: true);
        await using var __ = provider2;
        var error = await Catch(() => Call(api2, "POST"));
        await Assert.That(network2.LoginCalls).IsEqualTo(2);
        await Assert.That(network2.ApiCalls).IsEqualTo(0);
        await Assert.That(ToolErrors.Map(error!)!.Outcome).IsEqualTo("unavailable");   // the write was never sent
    }

    [Test]
    [Arguments(Fault.Timeout, "timeout")]
    [Arguments(Fault.ConnectFailed, "transport error")]
    public async Task SignInPageLogin_WithoutAnAnswer_IsAnApiError_NotAnException(Fault fault, string detail)
    {
        var (provider, _, _) = Build(fault, onLogin: true);
        await using var __ = provider;
        var outcome = await provider.GetRequiredService<IListonicLoginValidator>().ValidateAsync("someone@example.com", "p");
        await Assert.That(outcome.Kind).IsEqualTo(LoginOutcomeKind.ApiError);
        await Assert.That(outcome.Detail).IsEqualTo(detail);
    }

    [Test]
    public async Task MaxRetriesZero_TurnsRetriesOff()
    {
        var (provider, api, network) = Build(Fault.Http503, configure: o => o.MaxRetries = 0);
        await using var _ = provider;
        await Catch(() => Call(api, "GET"));
        await Assert.That(network.ApiCalls).IsEqualTo(1);
    }

    [Test]
    public async Task Defaults_KeepOneCallWithin10Seconds()
    {
        var o = new ListonicResilienceOptions();
        await Assert.That((o.MaxRetries + 1) * o.AttemptTimeout + o.MaxRetries * o.MaxRetryDelay)
            .IsLessThanOrEqualTo(TimeSpan.FromSeconds(10));
        await Assert.That(new ListonicResilienceOptionsValidator().Validate(null, o).Succeeded).IsTrue();
    }

    [Test]
    [Arguments(0, 2, 500)]
    [Arguments(61_000, 2, 500)]
    [Arguments(3000, -1, 500)]
    [Arguments(3000, 6, 500)]
    [Arguments(3000, 2, -1)]
    [Arguments(3000, 2, 11_000)]
    public async Task Validator_RejectsNonsense(int timeoutMs, int retries, int delayMs) =>
        await Assert.That(new ListonicResilienceOptionsValidator().Validate(null, new ListonicResilienceOptions
        {
            AttemptTimeout = TimeSpan.FromMilliseconds(timeoutMs), MaxRetries = retries,
            MaxRetryDelay = TimeSpan.FromMilliseconds(delayMs),
        }).Failed).IsTrue();
}
