using ListonicApiClient;
using ListonicApiClient.Models.Lists;
using ListonicMcp.Tools;
using NSubstitute;

namespace ListonicMcp.Tests;

public class ToolOutputTests
{
    private readonly IListonicApi _api = Substitute.For<IListonicApi>();
    private ListonicTools Tools => new(_api, Microsoft.Extensions.Logging.Abstractions.NullLogger<ListonicTools>.Instance);

    [Test]
    public async Task GetLists_FormatsPrivateSharedAndUncheckedCount()
    {
        _api.GetListsAsync(Arg.Any<GetListsRequest>(), Arg.Any<CancellationToken>()).Returns(
        [
            Fake.List("1", "Zakupy", items: 5, checkedItems: 2, shares: 1),
            Fake.List("2", "Wspólna", items: 3, checkedItems: 0, shares: 2),
        ]);

        var result = await Tools.GetListsAsync();

        await Assert.That(result).IsEqualTo("[1] Zakupy (private) - 3 unchecked\n[2] Wspólna (shared) - 3 unchecked");
    }

    [Test]
    public async Task GetItems_UncheckedFirst_AndSuppressesZeroAmount()
    {
        _api.GetItemsAsync("1", Arg.Any<CancellationToken>()).Returns(
        [
            Fake.Item("a", "chleb", isChecked: true),
            Fake.Item("b", "mleko", amount: "2", unit: "l"),
            Fake.Item("c", "masło", amount: "0"),
        ]);

        var result = await Tools.GetItemsAsync("1", "Zakupy");

        await Assert.That(result).IsEqualTo("[ ] [b] mleko (2 l)\n[ ] [c] masło\n[x] [a] chleb");
    }

    [Test]
    public async Task GetItems_EmptyList()
    {
        _api.GetItemsAsync("1", Arg.Any<CancellationToken>()).Returns([]);

        await Assert.That(await Tools.GetItemsAsync("1", "Zakupy")).IsEqualTo("List is empty.");
    }
}

public class CreateListToolTests
{
    [Test]
    public async Task CreateList_ReturnsGetListsFormat_AndTrimsName()
    {
        var api = NSubstitute.Substitute.For<ListonicApiClient.IListonicApi>();
        api.CreateListAsync(NSubstitute.Arg.Is<CreateListRequest>(r => r != null && r.Name == "Weekend"), NSubstitute.Arg.Any<CancellationToken>())
            .Returns(Fake.List("42", "Weekend"));
        var tools = new ListonicTools(api, Microsoft.Extensions.Logging.Abstractions.NullLogger<ListonicTools>.Instance);

        await Assert.That(await tools.CreateListAsync("  Weekend ")).IsEqualTo("[42] Weekend (private) - 0 unchecked");
    }

    [Test]
    public async Task CreateList_EmptyName_IsRejected()
    {
        var api = NSubstitute.Substitute.For<ListonicApiClient.IListonicApi>();
        var tools = new ListonicTools(api, Microsoft.Extensions.Logging.Abstractions.NullLogger<ListonicTools>.Instance);

        await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => tools.CreateListAsync(" "));
        await api.DidNotReceiveWithAnyArgs().CreateListAsync(default!, default);
    }
}

public class SilentApiCasesTests
{
    private readonly ListonicApiClient.IListonicApi _api = NSubstitute.Substitute.For<ListonicApiClient.IListonicApi>();
    private ListonicTools Tools => new(_api, Microsoft.Extensions.Logging.Abstractions.NullLogger<ListonicTools>.Instance);

    [Test]
    public async Task GetItems_EmptyResult_ChecksListExists()
    {
        _api.GetItemsAsync("404", NSubstitute.Arg.Any<CancellationToken>()).Returns([]);
        var notFound = await Refit.ApiException.Create(
            new HttpRequestMessage(HttpMethod.Get, "https://api.listonic.com/api/lists/404"), HttpMethod.Get,
            new HttpResponseMessage(System.Net.HttpStatusCode.NotFound), new Refit.RefitSettings());
        NSubstitute.ExceptionExtensions.ExceptionExtensions.ThrowsAsync(
            _api.GetListAsync("404", NSubstitute.Arg.Any<CancellationToken>()), notFound);

        var ex = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => Tools.GetItemsAsync("404", "Nope"));

        await Assert.That(ex!.Message).Contains("couldn't find that list or item");
    }

    [Test]
    public async Task DeleteItems_UnknownId_IsReported_NotDeleted()
    {
        _api.GetItemsAsync("1", NSubstitute.Arg.Any<CancellationToken>()).Returns([Fake.Item("a", "mleko")]);

        var result = await Tools.DeleteItemsAsync("1", "Zakupy",
            [new ListonicTools.DeleteItemInput("a", "mleko"), new ListonicTools.DeleteItemInput("zzz", "chleb")]);

        await Assert.That(result).IsEqualTo(
            "[ ] [a] mleko\nNot on this list (nothing deleted; call get_items for current ids):\n[zzz] chleb");
        // One batch delete with only the id that is on the list (the batch is all or nothing).
        await _api.Received(1).DeleteItemsAsync("1",
            NSubstitute.Arg.Is<IReadOnlyList<string>>(ids => ids != null && ids.SequenceEqual(new[] { "a" })), NSubstitute.Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DeleteItems_ItemGoneSinceLookup_RetriesOnceWithTheRest()
    {
        // The batch delete refuses everything when one id is gone (400 "…were not found…"): re-read, report it, retry.
        _api.GetItemsAsync("1", NSubstitute.Arg.Any<CancellationToken>())
            .Returns([Fake.Item("a", "mleko"), Fake.Item("b", "chleb")], [Fake.Item("a", "mleko")]);
        var notFound = await Refit.ApiException.Create(
            new HttpRequestMessage(HttpMethod.Delete, "https://api.listonic.com/api/lists/1/multipleitems"), HttpMethod.Delete,
            new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"title":"Items with following ids were not found: b","status":400}"""),
            }, new Refit.RefitSettings());
        _api.DeleteItemsAsync("1", NSubstitute.Arg.Is<IReadOnlyList<string>>(ids => ids != null && ids.Count == 2), NSubstitute.Arg.Any<CancellationToken>())
            .Returns(Task.FromException(notFound));

        var result = await Tools.DeleteItemsAsync("1", "Zakupy",
            [new ListonicTools.DeleteItemInput("a", "mleko"), new ListonicTools.DeleteItemInput("b", "chleb")]);

        await Assert.That(result).IsEqualTo(
            "[ ] [a] mleko\nNot on this list (nothing deleted; call get_items for current ids):\n[b] chleb");
        await _api.Received(1).DeleteItemsAsync("1",
            NSubstitute.Arg.Is<IReadOnlyList<string>>(ids => ids != null && ids.SequenceEqual(new[] { "a" })), NSubstitute.Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AddItems_OneBatchCall_ReportsOnlyTheNewRows()
    {
        // "mleko" is already on the list; the batch adds another "mleko" and "chleb" — only the new rows are reported.
        _api.GetItemsAsync("1", NSubstitute.Arg.Any<CancellationToken>()).Returns(
            [Fake.Item("old", "mleko")],
            [Fake.Item("old", "mleko"), Fake.Item("n2", "chleb"), Fake.Item("n1", "mleko", amount: "2", unit: "l")]);

        var result = await Tools.AddItemsAsync("1", "Zakupy", [new("mleko", 2, "l"), new("chleb")]);

        await Assert.That(result).IsEqualTo("[ ] [n1] mleko (2 l)\n[ ] [n2] chleb");
        await _api.Received(1).AddItemsAsync("1",
            NSubstitute.Arg.Is<ListonicApiClient.Models.Items.AddItemsRequest>(r => r != null && r.Items.Count == 2 && r.Items[0].Name == "mleko"
                && r.Items[0].Quantity == 2 && r.Items[0].Unit == "l" && r.Items[1].Name == "chleb"),
            NSubstitute.Arg.Any<CancellationToken>());
        await _api.DidNotReceiveWithAnyArgs().AddItemAsync(default!, default!, default);
    }

    [Test]
    public async Task AddItems_NewRowsNotFoundOnReread_SaysHowManyWereAdded()
    {
        // The batch went through but the re-read shows no new rows (removed elsewhere meanwhile): documented fallback.
        _api.GetItemsAsync("1", NSubstitute.Arg.Any<CancellationToken>()).Returns([Fake.Item("old", "mleko")]);

        await Assert.That(await Tools.AddItemsAsync("1", "Zakupy", [new("chleb"), new("masło")])).IsEqualTo("Added 2 item(s).");
    }

    [Test]
    public async Task AddItems_RereadFails_StillReportsTheAdd()
    {
        // The add went through: an error here would make the model add the items a second time.
        _api.GetItemsAsync("1", Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromResult<List<ListonicApiClient.Models.Items.ShoppingItem>>([]),
            _ => Task.FromException<List<ListonicApiClient.Models.Items.ShoppingItem>>(new HttpRequestException("dropped")));

        await Assert.That(await Tools.AddItemsAsync("1", "Zakupy", [new("chleb")])).IsEqualTo("Added 1 item(s).");
    }

    [Test]
    public async Task AddItems_NoItems_CallsNothing()
    {
        await Assert.That(await Tools.AddItemsAsync("1", "Zakupy", [])).IsEqualTo("No items added.");
        await _api.DidNotReceiveWithAnyArgs().AddItemsAsync(default!, default!, default);
        await _api.DidNotReceiveWithAnyArgs().GetItemsAsync(default!, default);
    }

    [Test]
    public async Task NewRows_IgnoresRowsSomeoneElseAddedMeanwhile()
    {
        var before = new List<ListonicApiClient.Models.Items.ShoppingItem> { Fake.Item("old", "mleko") };
        var after = new List<ListonicApiClient.Models.Items.ShoppingItem>
            { Fake.Item("old", "mleko"), Fake.Item("x", "piwo"), Fake.Item("n", "Chleb") };

        var rows = ListonicTools.NewRows(before, after, ["chleb"]);

        await Assert.That(rows.Select(r => r.Id)).IsEquivalentTo(new[] { "n" });
    }
}

public class RenameListToolTests
{
    [Test]
    public async Task RenameList_ReportsTheNameListonicStored()
    {
        // Read back after the write (guideline §3.6): the reply shows the stored name, not the requested one.
        var api = NSubstitute.Substitute.For<ListonicApiClient.IListonicApi>();
        api.GetListAsync("1", NSubstitute.Arg.Any<CancellationToken>())
            .Returns(Fake.List("1", "Old"), Fake.List("1", "Zakupy na weekend"));
        var tools = new ListonicTools(api, Microsoft.Extensions.Logging.Abstractions.NullLogger<ListonicTools>.Instance);

        var result = await tools.RenameListAsync("1", "Old", " Zakupy na weekend ");

        await Assert.That(result).IsEqualTo("List 1 renamed to \"Zakupy na weekend\".");
        await api.Received(1).RenameListAsync("1", NSubstitute.Arg.Any<ListonicApiClient.Models.Lists.RenameListRequest>(), NSubstitute.Arg.Any<CancellationToken>());
        await api.Received(2).GetListAsync("1", NSubstitute.Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RenameList_UnknownId_IsNotFound_AndDoesNotRename()
    {
        var api = NSubstitute.Substitute.For<ListonicApiClient.IListonicApi>();
        var notFound = await Refit.ApiException.Create(
            new HttpRequestMessage(HttpMethod.Get, "https://api.listonic.com/api/lists/404"), HttpMethod.Get,
            new HttpResponseMessage(System.Net.HttpStatusCode.NotFound), new Refit.RefitSettings());
        NSubstitute.ExceptionExtensions.ExceptionExtensions.ThrowsAsync(
            api.GetListAsync("404", NSubstitute.Arg.Any<CancellationToken>()), notFound);
        var tools = new ListonicTools(api, Microsoft.Extensions.Logging.Abstractions.NullLogger<ListonicTools>.Instance);

        var ex = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => tools.RenameListAsync("404", "Old", "New"));

        await Assert.That(ex!.Message).Contains("couldn't find that list or item");
        await api.DidNotReceiveWithAnyArgs().RenameListAsync(default!, default!, default);
    }
}
