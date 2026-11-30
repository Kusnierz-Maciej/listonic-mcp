using System.Text.Json.Serialization;

namespace ListonicApiClient.Models.Items;

/// <summary>Body of <c>POST /lists/{id}/multipleitems</c>: the items to add, each shaped like a single add.</summary>
public class AddItemsRequest
{
    [JsonPropertyName("Items")]
    public required IReadOnlyList<AddItemRequest> Items { get; init; }
}
