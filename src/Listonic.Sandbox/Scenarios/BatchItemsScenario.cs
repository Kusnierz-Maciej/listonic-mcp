using System.Net.Http.Headers;
using System.Text;
using Listonic.Sandbox.Dumping;
using ListonicApiClient;
using ListonicApiClient.Models.Lists;
using ListonicApiClient.Models.Login;
using Microsoft.Extensions.DependencyInjection;
using Refit;

namespace Listonic.Sandbox.Scenarios;

/// <summary>
/// WHAT: WRITES, but only to its own list. Creates "[test] batch …" and probes the batch item endpoints the web app
/// has (app.listonic.com code, 2026-11-30): <c>POST /lists/{id}/multipleitems</c> <c>{Items:[…]}</c> and
/// <c>DELETE /lists/{id}/multipleitems</c> (the app never calls it). Probes unknown ids, an id of another list, empty
/// batches, an unknown list and a 60-item batch, re-reading the list after each step. Deletes its lists.
///
/// WHY: add_items / delete_items use these (one call instead of one per item). Re-run after an API change to see the
/// shapes and error answers the tools rely on.
///
/// FOUND (2026-11-30): batch add → 200 with an EMPTY body (no ids); camelCase and PascalCase fields both work; amounts
/// stored as sent; empty Items → 400; unknown list → 404; 60 items fine. Batch delete body = plain JSON array of ids
/// (numbers or strings); wrapped shapes → 400. All or nothing: any id not on this list (unknown or another list's) →
/// 400 "Items with following ids were not found: …", nothing deleted; [] → 400; unknown list → silent 200. Pinned by
/// the AddItemsBatch_* / DeleteItemsBatch_* live contract tests; used by add_items / delete_items.
/// </summary>
public sealed class BatchItemsScenario : IScenario
{
    public string Name => "batch-items";
    public string Description => "Writes to its own [test] list only: probes the batch add/delete item endpoints.";

    public async Task RunAsync(IServiceProvider services, DumpRun run, string[] args, CancellationToken ct)
    {
        var api = services.GetRequiredService<IListonicApi>();
        var options = services.GetRequiredService<ListonicClientOptions>();
        var factory = services.GetRequiredService<IHttpClientFactory>();
        var http = factory.CreateClient(ServiceCollectionExtensions.LoginClientName);
        var login = await RestService.For<IListonicApi>(http)
            .LoginAsync(new LoginRequest { Username = options.Email, Password = options.Password }, ct);

        async Task<(int Status, string Body)> Send(HttpMethod method, string path, string? json)
        {
            using var request = new HttpRequestMessage(method, "/api" + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            if (json is not null)
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            return ((int)response.StatusCode, body);
        }

        async Task<string> Items(string listId) => string.Join(", ",
            (await api.GetItemsAsync(listId, ct)).Select(i => $"[{i.Id}] {i.Name} ({i.Amount} {i.Unit}){(i.Checked ? " x" : "")}"));

        string Short(string body) => body.Length <= 400 ? body : body[..400] + "…";

        var list = await api.CreateListAsync(new CreateListRequest { Name = $"[test] batch {DateTime.UtcNow:yyyyMMdd-HHmmss}" }, ct);
        run.Log($"created [{list.Id}] '{list.Name}'");
        try
        {
            // ── Batch add ──────────────────────────────────────────────────────────────────────────────
            var (s, b) = await Send(HttpMethod.Post, $"/lists/{list.Id}/multipleitems",
                """{"Items":[{"name":"mleko","amount":"2","unit":"l"},{"name":"chleb"},{"name":"żółty ser","amount":"0,5","unit":"kg"}]}""");
            run.Log($"ADD camelCase -> {s} {Short(b)}");
            run.Log($"  items: {await Items(list.Id)}");

            (s, b) = await Send(HttpMethod.Post, $"/lists/{list.Id}/multipleitems",
                """{"Items":[{"Name":"jajka","Amount":"10","Unit":"szt."},{"Name":"masło"}]}""");
            run.Log($"ADD PascalCase -> {s} {Short(b)}");
            run.Log($"  items: {await Items(list.Id)}");

            (s, b) = await Send(HttpMethod.Post, $"/lists/{list.Id}/multipleitems", """{"Items":[]}""");
            run.Log($"ADD empty -> {s} {Short(b)}");

            (s, b) = await Send(HttpMethod.Post, $"/lists/{LiveUnknownId}/multipleitems", """{"Items":[{"name":"x"}]}""");
            run.Log($"ADD unknown list -> {s} {Short(b)}");

            // ── Batch delete: the body is a plain JSON array of item ids ────────────────────────────────
            // (2026-11-30: numbers and strings both work; {"Items":[…]}, {"Ids":[…]}, [{"Id":…}] → 400 "item_ids are required")
            var x = await api.AddItemAsync(list.Id, new() { Name = "del-a" }, ct);
            var y = await api.AddItemAsync(list.Id, new() { Name = "del-b" }, ct);
            (s, b) = await Send(HttpMethod.Delete, $"/lists/{list.Id}/multipleitems", $"[\"{x.Id}\",\"{y.Id}\"]");
            run.Log($"DELETE [a,b] -> {s} {Short(b)} | left: {await Items(list.Id)}");

            (s, b) = await Send(HttpMethod.Delete, $"/lists/{list.Id}/multipleitems", $"[\"{LiveUnknownId}\"]");
            run.Log($"DELETE [unknown] -> {s} {Short(b)}");

            var z = await api.AddItemAsync(list.Id, new() { Name = "del-c" }, ct);
            (s, b) = await Send(HttpMethod.Delete, $"/lists/{list.Id}/multipleitems", $"[\"{z.Id}\",\"{LiveUnknownId}\"]");
            run.Log($"DELETE [known, unknown] -> {s} {Short(b)} | known deleted: {!(await api.GetItemsAsync(list.Id, ct)).Any(i => i.Id == z.Id)}");

            (s, b) = await Send(HttpMethod.Delete, $"/lists/{list.Id}/multipleitems", "[]");
            run.Log($"DELETE [] -> {s} {Short(b)}");

            (s, b) = await Send(HttpMethod.Delete, $"/lists/{LiveUnknownId}/multipleitems", $"[\"{LiveUnknownId}\"]");
            run.Log($"DELETE unknown list -> {s} {Short(b)}");

            // An item of ANOTHER [test] list: does the batch delete check the list?
            var other = await api.CreateListAsync(new CreateListRequest { Name = $"[test] batch other {DateTime.UtcNow:HHmmss}" }, ct);
            try
            {
                var o = await api.AddItemAsync(other.Id, new() { Name = "elsewhere" }, ct);
                (s, b) = await Send(HttpMethod.Delete, $"/lists/{list.Id}/multipleitems", $"[\"{o.Id}\"]");
                run.Log($"DELETE other list's item via this list -> {s} {Short(b)} | still there: {(await api.GetItemsAsync(other.Id, ct)).Any(i => i.Id == o.Id)}");
            }
            finally { await api.DeleteListAsync(other.Id, ct); }

            // ── Size: 60 items in one add, then one delete ──────────────────────────────────────────────
            var many = string.Join(",", Enumerable.Range(1, 60).Select(n => $"{{\"name\":\"bulk {n}\"}}"));
            (s, b) = await Send(HttpMethod.Post, $"/lists/{list.Id}/multipleitems", $"{{\"Items\":[{many}]}}");
            var bulk = (await api.GetItemsAsync(list.Id, ct)).Where(i => i.Name.StartsWith("bulk ", StringComparison.Ordinal)).ToList();
            run.Log($"ADD 60 -> {s} {Short(b)} | stored: {bulk.Count}");
            (s, b) = await Send(HttpMethod.Delete, $"/lists/{list.Id}/multipleitems", "[" + string.Join(",", bulk.Select(i => $"\"{i.Id}\"")) + "]");
            run.Log($"DELETE 60 -> {s} {Short(b)} | left: {(await api.GetItemsAsync(list.Id, ct)).Count(i => i.Name.StartsWith("bulk ", StringComparison.Ordinal))}");

            run.Log($"  items now: {await Items(list.Id)}");
        }
        finally
        {
            await api.DeleteListAsync(list.Id, ct);
            run.Log($"deleted [{list.Id}]");
        }
    }

    private const string LiveUnknownId = "999999999";
}
