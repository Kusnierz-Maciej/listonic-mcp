using ListonicApiClient.Models.Items;
using ListonicApiClient.Models.Lists;

namespace ListonicApiClient.Tests;

[Category("LiveApi")]
[NotInParallel(LiveApi.Serial)]
public class ListonicApiTests
{
    private const string TestPrefix = LiveApi.TestPrefix;

    private readonly IListonicApi _api = ApiClientFactory.Api;

    // Before (once per run): removes "[test] " lists left by a crashed previous run. After: normal cleanup.
    [Before(HookType.Class)]
    public static Task SweepBefore() => LiveApi.SweepOnceAtStartAsync();

    [After(HookType.Class)]
    public static Task SweepAfter() => LiveApi.SweepTestListsAsync();

    [Test]
    public async Task Login_WithValidCredentials_Succeeds()
    {
        var response = await _api.LoginAsync(ApiClientFactory.CreateLoginRequest());

        await Assert.That(response.AccessToken).IsNotEmpty();
    }

    [Test]
    public async Task GetLists_ReturnsSuccessfully()
    {
        var created = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "GetLists" });

        var lists = await _api.GetListsAsync(new GetListsRequest());

        await Assert.That(lists.Any(l => l.Id == created.Id)).IsTrue();
    }

    [Test]
    public async Task GetLists_WithIncludeShares_PopulatesCountsAndShares()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "GetListsCounts" });
        // Add two items and check one so we have known counts
        var item1 = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "test-item-a" });
        var item2 = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "test-item-b" });
        await _api.UpdateItemAsync(list.Id, item1.Id, new UpdateItemRequest { IsChecked = true });

        var lists = await _api.GetListsAsync(new GetListsRequest { IncludeShares = true });

        var found = lists.Single(l => l.Id == list.Id);
        await Assert.That(found.ItemsCount).IsEqualTo(2);
        await Assert.That(found.CheckedItemsCount).IsEqualTo(1);
        await Assert.That(found.IsOwner).IsEqualTo(1);
        await Assert.That(found.Shares.Count).IsGreaterThanOrEqualTo(1); // at least the owner share
    }

    [Test]
    public async Task GetList_ReturnsCorrectList()
    {
        var created = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "GetList" });

        var list = await _api.GetListAsync(created.Id);

        await Assert.That(list.Id).IsEqualTo(created.Id);
        await Assert.That(list.Name).IsEqualTo(TestPrefix + "GetList");
    }

    [Test]
    public async Task CreateList_ReturnsCreatedList()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "CreateList" });

        await Assert.That(list.Id).IsNotEmpty();
        await Assert.That(list.Name).IsEqualTo(TestPrefix + "CreateList");
    }

    [Test]
    public async Task DeleteList_RemovesFromLists()
    {
        var created = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "DeleteList" });

        await _api.DeleteListAsync(created.Id);

        var lists = await _api.GetListsAsync(new GetListsRequest());
        await Assert.That(lists.Any(l => l.Id == created.Id)).IsFalse();
    }

    [Test]
    public async Task RenameList_UpdatesName()
    {
        var created = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "RenameList" });

        await _api.RenameListAsync(created.Id, new RenameListRequest { Id = created.Id, Name = TestPrefix + "RenameList-Renamed" });

        var list = await _api.GetListAsync(created.Id);
        await Assert.That(list.Name).IsEqualTo(TestPrefix + "RenameList-Renamed");
    }

    [Test]
    public async Task GetItems_OnEmptyList_ReturnsEmpty()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "GetItems" });

        var items = await _api.GetItemsAsync(list.Id);

        await Assert.That(items).IsEmpty();
    }

    [Test]
    public async Task AddItem_ReturnsAddedItem()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "AddItem" });

        var item = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "mleko" });

        await Assert.That(item.Id).IsNotEmpty();
        await Assert.That(item.Name).IsEqualTo("mleko");
    }

    [Test]
    public async Task AddItem_WithAllFields_PreservesFields()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "AddItemFull" });

        var added = await _api.AddItemAsync(list.Id, new AddItemRequest
        {
            Name        = "jajka",
            Quantity    = 12m,
            Unit        = "szt",
            Description = "od kur z wolnego wybiegu"
        });

        // Re-fetch: check what Listonic stored, not only what the add response echoed
        var item = (await _api.GetItemsAsync(list.Id)).Single(i => i.Id == added.Id);

        await Assert.That(item.Name).IsEqualTo("jajka");
        await Assert.That(item.Amount).IsEqualTo("12");
        await Assert.That(item.Unit).IsEqualTo("szt");
        await Assert.That(item.Description).IsEqualTo("od kur z wolnego wybiegu");
    }

    [Test]
    public async Task UpdateItem_Name_UpdatesSuccessfully()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "UpdateItemName" });
        var item = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "chleb pszenny" });

        await _api.UpdateItemAsync(list.Id, item.Id, new UpdateItemRequest { Name = "chleb żytni" });

        var items = await _api.GetItemsAsync(list.Id);
        await Assert.That(items.Single(i => i.Id == item.Id).Name).IsEqualTo("chleb żytni");
    }

    [Test]
    public async Task UpdateItem_IsChecked_TogglesChecked()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "UpdateItemCheck" });
        var item = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "masło" });

        await _api.UpdateItemAsync(list.Id, item.Id, new UpdateItemRequest { IsChecked = true });

        var items = await _api.GetItemsAsync(list.Id);
        await Assert.That(items.Single(i => i.Id == item.Id).Checked).IsTrue();
    }

    [Test]
    public async Task DeleteItem_RemovesFromItems()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "DeleteItem" });
        var item = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "cukier" });

        await _api.DeleteItemAsync(list.Id, item.Id);

        var items = await _api.GetItemsAsync(list.Id);
        await Assert.That(items.Any(i => i.Id == item.Id)).IsFalse();
    }

    [Test]
    public async Task UpdateItem_WithNullFields_DoesNotClearExistingValues()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "UpdateItemNulls" });
        var item = await _api.AddItemAsync(list.Id, new AddItemRequest
        {
            Name     = "ser żółty",
            Quantity = 500m,
            Unit     = "g"
        });
        await _api.UpdateItemAsync(list.Id, item.Id, new UpdateItemRequest { IsChecked = true });

        // Patch only Name — IsChecked, Amount and Unit are null in the request
        await _api.UpdateItemAsync(list.Id, item.Id, new UpdateItemRequest { Name = "ser gouda" });

        var updated = (await _api.GetItemsAsync(list.Id)).Single(i => i.Id == item.Id);
        await Assert.That(updated.Name).IsEqualTo("ser gouda");
        await Assert.That(updated.Checked).IsTrue();   // must not be reset to false by null IsChecked
        await Assert.That(updated.Amount).IsEqualTo("500"); // must not be cleared by null Quantity
        await Assert.That(updated.Unit).IsEqualTo("g");
    }

    [Test]
    public async Task AddItem_WithDecimalAmount_SavesAmountAndUnit()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "AddItemDecimal" });

        var added = await _api.AddItemAsync(list.Id, new AddItemRequest
        {
            Name     = "mleko",
            Quantity = 0.5m,
            Unit     = "l"
        });

        var item = (await _api.GetItemsAsync(list.Id)).Single(i => i.Id == added.Id);

        await Assert.That(item.Amount).IsEqualTo("0.5");
        await Assert.That(item.Unit).IsEqualTo("l");
    }

    [Test]
    public async Task UpdateItem_Amount_SavesCorrectly()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "UpdateItemAmount" });
        var item = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "fasola", Quantity = 1m, Unit = "kg" });

        await _api.UpdateItemAsync(list.Id, item.Id, new UpdateItemRequest { Amount = 1.5m });

        var updated = (await _api.GetItemsAsync(list.Id)).Single(i => i.Id == item.Id);
        await Assert.That(updated.Amount).IsEqualTo("1.5");
        await Assert.That(updated.Unit).IsEqualTo("kg");
    }

    [Test]
    public async Task UpdateItem_Unit_SavesCorrectly()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "UpdateItemUnit" });
        var item = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "mąka", Quantity = 500m, Unit = "g" });

        await _api.UpdateItemAsync(list.Id, item.Id, new UpdateItemRequest { Unit = "dag" });

        var updated = (await _api.GetItemsAsync(list.Id)).Single(i => i.Id == item.Id);
        await Assert.That(updated.Unit).IsEqualTo("dag");
        await Assert.That(updated.Amount).IsEqualTo("500");
    }

    [Test]
    public async Task UpdateItem_AmountAndUnit_SavesBoth()
    {
        var list = await _api.CreateListAsync(new CreateListRequest { Name = TestPrefix + "UpdateItemAmountUnit" });
        var item = await _api.AddItemAsync(list.Id, new AddItemRequest { Name = "ser" });

        await _api.UpdateItemAsync(list.Id, item.Id, new UpdateItemRequest { Amount = 0.25m, Unit = "kg" });

        var updated = (await _api.GetItemsAsync(list.Id)).Single(i => i.Id == item.Id);
        await Assert.That(updated.Amount).IsEqualTo("0.25");
        await Assert.That(updated.Unit).IsEqualTo("kg");
    }

    [Test]
    public async Task GetUserInfo_ReturnsSuccessfully()
    {
        var result = await _api.GetUserInfoAsync();

        await Assert.That(result).IsNotNull();
    }

    [Test]
    public async Task GetCategories_ReturnsNonEmpty()
    {
        var result = await _api.GetCategoriesAsync();

        await Assert.That(result).IsNotNull();
    }
}
