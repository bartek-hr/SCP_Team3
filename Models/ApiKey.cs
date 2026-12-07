namespace CargoHUB.Models;

// An app that may call the API. Only the hash of its key is stored.
public sealed class ApiKey
{
    public int Id { get; set; }

    public string App { get; set; } = string.Empty;

    public string KeyHash { get; set; } = string.Empty;

    public List<ApiKeyPermission> Permissions { get; set; } = [];
}

// One allowed combination of resource and HTTP method, e.g. "orders" + "put".
public sealed class ApiKeyPermission
{
    public int Id { get; set; }

    public int ApiKeyId { get; set; }

    public string Resource { get; set; } = string.Empty;

    public string Method { get; set; } = string.Empty;
}
