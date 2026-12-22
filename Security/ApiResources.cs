namespace CargoHUB.Security;

// The resources and methods a right can refer to. ApiKeyAuthorization takes the resource from
// the path (/api/v1/orders -> orders), so a right with any other name would never match.
// The item routes (orderitems, ...) follow their parent resource and are not listed on purpose.
public static class ApiResources
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "warehouses", "locations", "transfers", "items", "item_lines", "item_groups", "item_types",
        "suppliers", "orders", "clients", "shipments", "inventories",
        "users", "roles",
    };

    public static readonly IReadOnlySet<string> Methods = new HashSet<string>(StringComparer.Ordinal)
    {
        "get", "post", "put", "delete",
    };
}
