using System.Net;
using ListonicApiClient;
using ListonicMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Refit;

namespace ListonicMcp.Tests;

public class ToolErrorTests
{
    private static async Task<ApiException> Api(HttpStatusCode status) =>
        await ApiException.Create(
            new HttpRequestMessage(HttpMethod.Get, "https://api.listonic.com/api/lists/1/items"),
            HttpMethod.Get,
            new HttpResponseMessage(status) { Content = new StringContent("{}") },
            new RefitSettings());

    [Test]
    [Arguments(HttpStatusCode.NotFound, "not_found")]
    [Arguments(HttpStatusCode.Forbidden, "forbidden")]
    [Arguments(HttpStatusCode.Unauthorized, "credentials_rejected")]
    [Arguments(HttpStatusCode.TooManyRequests, "rate_limited")]
    [Arguments(HttpStatusCode.BadGateway, "unavailable")]
    [Arguments(HttpStatusCode.BadRequest, "rejected_request")]
    public async Task ApiStatus_MapsToOutcome(HttpStatusCode status, string outcome) =>
        await Assert.That(ToolErrors.Map(await Api(status))!.Outcome).IsEqualTo(outcome);

    [Test]
    public async Task RejectedCredentials_FoundInsideWrapper()
    {
        // Refit may wrap handler exceptions (ApiRequestException → inner; ListonicAuthErrors.Find).
        var wrapped = new InvalidOperationException("outer", new ListonicCredentialsRejectedException("HTTP 400"));
        await Assert.That(ToolErrors.Map(wrapped)!.Outcome).IsEqualTo("credentials_rejected");
    }

    [Test]
    [Arguments(FakeNetwork.Mode.LoginRefused)]
    [Arguments(FakeNetwork.Mode.Still401AfterReLogin)]
    public async Task RejectedCredentials_ThroughTheRealRefitChain_AskToReconnect(FakeNetwork.Mode mode)
    {
        // Guideline §3.5: the auth handler throws ListonicCredentialsRejectedException inside Refit's handler
        // chain. Real client over a fake network, so whatever wrapping happens is Refit's own (see
        // ListonicAuthErrors.Find): the tool must ask the user to reconnect.
        var services = new ServiceCollection();
        services.AddSingleton<IListonicCredentialProvider>(new FixedCredentials());
        services.AddListonicApiClient(client => client.AddHttpMessageHandler(() => new FakeNetwork(mode)));
        await using var provider = services.BuildServiceProvider();
        var api = provider.GetRequiredService<IListonicApi>();

        Exception? raw = null;
        try { await api.DeleteListAsync("1"); }
        catch (Exception ex) { raw = ex; }
        await Assert.That(ListonicAuthErrors.Find<ListonicCredentialsRejectedException>(raw)).IsNotNull();

        var tools = new ListonicTools(api, NullLogger<ListonicTools>.Instance);
        var error = await Assert.ThrowsAsync<McpException>(() => tools.DeleteListAsync("1", "Zakupy"));
        await Assert.That(error!.Message).IsEqualTo(ToolErrors.CredentialsRejected);
    }

    private sealed class FixedCredentials : IListonicCredentialProvider
    {
        public ListonicClientOptions GetCredentials() => new() { Email = "someone@example.com", Password = "old-password" };
    }

    /// <summary>Stands in for api.listonic.com, innermost in both the API and the login pipelines.</summary>
    public sealed class FakeNetwork(FakeNetwork.Mode mode) : DelegatingHandler
    {
        public enum Mode { LoginRefused, Still401AfterReLogin }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var login = request.RequestUri!.AbsolutePath.EndsWith("/loginextended", StringComparison.Ordinal);
            var response = (login, mode) switch
            {
                // Listonic's real answer to a bad login (docs/API-NOTES.md, live-tested).
                (true, Mode.LoginRefused) => Json(HttpStatusCode.BadRequest, """{"Message":"Unauthorized token. Token is invalid"}"""),
                (true, _) => Json(HttpStatusCode.OK, """{"access_token":"t","token_type":"Bearer","expires_in":86400}"""),
                (false, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized),
            };
            response.RequestMessage = request;
            return Task.FromResult(response);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
    }

    [Test]
    public async Task Transport_IsUnavailable_Cancellation_And_Unknown_AreNotMapped()
    {
        await Assert.That(ToolErrors.Map(new HttpRequestException("dns"))!.Outcome).IsEqualTo("unavailable");
        await Assert.That(ToolErrors.Map(new OperationCanceledException())).IsNull();
        await Assert.That(ToolErrors.Map(new InvalidOperationException("bug"))).IsNull();
    }

    [Test]
    public async Task Tool_404_ThrowsMcpException_WithPlainMessage()
    {
        var api = Substitute.For<IListonicApi>();
        api.GetItemsAsync("1", Arg.Any<CancellationToken>()).ThrowsAsync(await Api(HttpStatusCode.NotFound));
        var tools = new ListonicTools(api, NullLogger<ListonicTools>.Instance);

        var ex = await Assert.ThrowsAsync<McpException>(() => tools.GetItemsAsync("1", "Zakupy"));

        await Assert.That(ex!.Message).Contains("couldn't find that list or item");
    }

    [Test]
    public async Task Tool_RejectedCredentials_AsksToReconnect()
    {
        var api = Substitute.For<IListonicApi>();
        api.DeleteListAsync("1", Arg.Any<CancellationToken>()).ThrowsAsync(new ListonicCredentialsRejectedException());
        var tools = new ListonicTools(api, NullLogger<ListonicTools>.Instance);

        var ex = await Assert.ThrowsAsync<McpException>(() => tools.DeleteListAsync("1", "Zakupy"));

        await Assert.That(ex!.Message).IsEqualTo(ToolErrors.CredentialsRejected);
    }
}
